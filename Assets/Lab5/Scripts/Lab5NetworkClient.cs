using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace VRLabs
{
    public enum Lab5RequestState { Idle, Loading, Success, Error }

    [Serializable]
    public sealed class Lab5SensorData
    {
        public float temperatureC = float.NaN;
        public float humidityPercent = float.NaN;
        public float voltageV = float.NaN;
        public string serverUtc;
        public long sequence = -1;
    }

    // This DTO is the complete POST body: no local wizard state or extra fields.
    [Serializable]
    public sealed class Lab5SessionReport
    {
        public string sessionId;
        public string participantId;
        public double durationSeconds;
        public int errors;
        public int ramCapacityGb;
        public string completedUtc;
    }

    [Serializable]
    public sealed class Lab5SessionReceipt
    {
        public bool accepted;
        public string receiptId;
        public string sessionId;
        public string receivedUtc;
    }

    [DisallowMultipleComponent]
    public sealed class Lab5NetworkClient : MonoBehaviour
    {
        public Lab3TrainingState trainingState;
        public string baseUrl = "http://127.0.0.1:8765";
        public string sensorPath = "/api/sensors";
        public string sessionPath = "/api/sessions";
        public int timeoutSeconds = 3;
        public bool autoFetch = true;
        public float refreshIntervalSeconds = 15f;

        public event Action Changed;
        public Lab5RequestState GetState { get; private set; } = Lab5RequestState.Idle;
        public Lab5RequestState PostState { get; private set; } = Lab5RequestState.Idle;
        public string GetMessage { get; private set; } = "Показання ще не запитано.";
        public string PostMessage { get; private set; } = "Завершіть інструктаж, щоб надіслати результат.";
        public Lab5SensorData Sensors { get; private set; }
        public Lab5SessionReceipt Receipt { get; private set; }
        public Lab5SessionReport PendingReport => pending.Count == 0 ? null : Copy(pending.Peek());
        public int GetAttempts { get; private set; }
        public int PostAttempts { get; private set; }
        public int GetSuccesses { get; private set; }
        public int PostSuccesses { get; private set; }
        public int QueueCount => pending.Count;

        const int MaximumResponseBytes = 64 * 1024;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        readonly Queue<Lab5SessionReport> pending = new Queue<Lab5SessionReport>();
        readonly HashSet<string> observedSessionIds = new HashSet<string>(StringComparer.Ordinal);
        Lab3TrainingState subscribedState;
        UnityWebRequest getRequest, postRequest;
        bool getRunning, postRunning, submissionPaused;
        float nextRefresh;

        void OnEnable()
        {
            SynchronizeSubscription();
            nextRefresh = Time.unscaledTime;
        }

        void Update()
        {
            // Supports a reference assigned after AddComponent, without replacing
            // or changing the Lab 3 model. Scene-authored references bind on enable.
            SynchronizeSubscription();
            if (autoFetch && !getRunning && Time.unscaledTime >= nextRefresh)
                RefreshSensors();
        }

        void OnDisable()
        {
            if (subscribedState != null) subscribedState.Changed -= OnTrainingChanged;
            subscribedState = null;
            StopAllCoroutines();
            AbortAndDispose(ref getRequest);
            AbortAndDispose(ref postRequest);
            if (getRunning)
            {
                GetState = Lab5RequestState.Error;
                GetMessage = "Оновлення перервано. Останні коректні показання збережено.";
            }
            if (pending.Count > 0)
            {
                submissionPaused = true;
                PostState = Lab5RequestState.Error;
                PostMessage = "Надсилання призупинено. Результати в черзі; натисніть «Повторити».";
            }
            getRunning = false;
            postRunning = false;
            Notify();
        }

        void SynchronizeSubscription()
        {
            if (ReferenceEquals(subscribedState, trainingState)) return;
            if (subscribedState != null) subscribedState.Changed -= OnTrainingChanged;
            subscribedState = trainingState;
            if (subscribedState != null)
            {
                subscribedState.Changed += OnTrainingChanged;
                OnTrainingChanged();
            }
        }

        void OnTrainingChanged()
        {
            if (!isActiveAndEnabled || subscribedState == null || subscribedState.Stage != Lab3Stage.Result)
                return;
            var completed = subscribedState.LastResult;
            if (completed == null || !completed.passed || observedSessionIds.Contains(completed.id ?? ""))
                return;
            var report = new Lab5SessionReport {
                sessionId = completed.id, participantId = completed.participantName,
                durationSeconds = completed.durationSeconds, errors = completed.errors,
                ramCapacityGb = completed.ramCapacityGb, completedUtc = completed.completedUtc
            };
            if (!ValidReport(report))
            {
                if (!postRunning)
                {
                    PostState = Lab5RequestState.Error;
                    PostMessage = "Результат містить некоректні дані й не може бути надісланий.";
                }
                Notify();
                return;
            }
            // A distinct immutable snapshot per completion survives a rapid restart.
            // Keep the identifier after acknowledgment, too, so another Changed
            // notification can never send this completed session twice.
            observedSessionIds.Add(report.sessionId);
            pending.Enqueue(report);
            Notify();
            TryStartSubmission();
        }

        public void RefreshSensors()
        {
            if (!isActiveAndEnabled || getRunning) return;
            getRunning = true;
            ++GetAttempts;
            GetState = Lab5RequestState.Loading;
            GetMessage = "Отримуємо показання датчиків…";
            Notify();
            if (isActiveAndEnabled && getRunning) StartCoroutine(FetchSensors());
        }

        public void RetrySubmission()
        {
            if (!isActiveAndEnabled || postRunning) return;
            SynchronizeSubscription();
            if (pending.Count == 0) return;
            submissionPaused = false;
            TryStartSubmission();
        }

        void TryStartSubmission()
        {
            if (!isActiveAndEnabled || postRunning || submissionPaused || pending.Count == 0) return;
            postRunning = true;
            ++PostAttempts;
            PostState = Lab5RequestState.Loading;
            PostMessage = "Надсилаємо результат. У черзі: " + pending.Count + ".";
            Notify();
            if (isActiveAndEnabled && postRunning) StartCoroutine(Submit(pending.Peek()));
        }

        IEnumerator FetchSensors()
        {
            if (!TryBuildUrl(sensorPath, out string url))
            {
                FinishGetError("Некоректна адреса сервера або шлях показань.");
                yield break;
            }
            var download = new BoundedDownloadHandler();
            string setupError = null;
            UnityWebRequestAsyncOperation operation = null;
            int timeout = Mathf.Clamp(timeoutSeconds, 1, 60);
            try
            {
                getRequest = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET) {
                    downloadHandler = download, timeout = timeout, redirectLimit = 0
                };
                getRequest.SetRequestHeader("Accept", "application/json");
                operation = getRequest.SendWebRequest();
            }
            catch (Exception exception) when (IsRequestException(exception))
            {
                setupError = "Не вдалося розпочати запит до сервера.";
            }
            if (setupError != null)
            {
                DisposeRequest(ref getRequest);
                download.Dispose();
                FinishGetError(setupError);
                yield break;
            }
            bool timedOut = false;
            float deadline = Time.realtimeSinceStartup + timeout;
            while (!operation.isDone)
            {
                if (Time.realtimeSinceStartup >= deadline)
                {
                    timedOut = true;
                    getRequest.Abort();
                    break;
                }
                yield return null;
            }
            string error = RequestError(getRequest, download, timedOut, timeout);
            Lab5SensorData parsed = null;
            if (error == null && !TrySensors(download, out parsed))
                error = "Сервер повернув некоректні показання: перевірте JSON, діапазони й час UTC.";
            DisposeRequest(ref getRequest);
            if (error != null)
            {
                FinishGetError(error);
                yield break;
            }
            Sensors = parsed;
            ++GetSuccesses;
            getRunning = false;
            GetState = Lab5RequestState.Success;
            GetMessage = "Показання отримано. Вимірювання № " + parsed.sequence + ".";
            ScheduleRefresh();
            Notify();
        }

        IEnumerator Submit(Lab5SessionReport report)
        {
            if (!TryBuildUrl(sessionPath, out string url))
            {
                FinishPostError("Некоректна адреса сервера або шлях надсилання.");
                yield break;
            }
            var download = new BoundedDownloadHandler();
            string setupError = null;
            UnityWebRequestAsyncOperation operation = null;
            int timeout = Mathf.Clamp(timeoutSeconds, 1, 60);
            try
            {
                postRequest = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST) {
                    downloadHandler = download,
                    uploadHandler = new UploadHandlerRaw(Utf8.GetBytes(JsonUtility.ToJson(report))),
                    timeout = timeout, redirectLimit = 0
                };
                postRequest.SetRequestHeader("Accept", "application/json");
                postRequest.SetRequestHeader("Content-Type", "application/json; charset=utf-8");
                operation = postRequest.SendWebRequest();
            }
            catch (Exception exception) when (IsRequestException(exception))
            {
                setupError = "Не вдалося розпочати надсилання результату.";
            }
            if (setupError != null)
            {
                DisposeRequest(ref postRequest);
                download.Dispose();
                FinishPostError(setupError);
                yield break;
            }
            bool timedOut = false;
            float deadline = Time.realtimeSinceStartup + timeout;
            while (!operation.isDone)
            {
                if (Time.realtimeSinceStartup >= deadline)
                {
                    timedOut = true;
                    postRequest.Abort();
                    break;
                }
                yield return null;
            }
            string error = RequestError(postRequest, download, timedOut, timeout);
            Lab5SessionReceipt receipt = null;
            if (error == null && !TryReceipt(download, report.sessionId, out receipt))
                error = "Сервер не надав коректного підтвердження саме цієї сесії.";
            DisposeRequest(ref postRequest);
            if (error != null)
            {
                FinishPostError(error);
                yield break;
            }
            Receipt = receipt;
            pending.Dequeue();
            ++PostSuccesses;
            postRunning = false;
            PostState = Lab5RequestState.Success;
            PostMessage = "Результат прийнято. Квитанція: " + receipt.receiptId + ".";
            Notify();
            // Drain distinct completed sessions, but never retry an unconfirmed POST
            // automatically. An error or interrupted request pauses the entire FIFO.
            TryStartSubmission();
        }

        void FinishGetError(string message)
        {
            getRunning = false;
            GetState = Lab5RequestState.Error;
            GetMessage = message + (Sensors != null ? " Показано останні коректні дані." : "");
            ScheduleRefresh();
            Notify();
        }

        void FinishPostError(string message)
        {
            postRunning = false;
            submissionPaused = true;
            PostState = Lab5RequestState.Error;
            PostMessage = message + " Результат залишився в черзі. Натисніть «Повторити».";
            Notify();
        }

        void ScheduleRefresh()
        {
            float interval = Finite(refreshIntervalSeconds) ? Mathf.Clamp(refreshIntervalSeconds, 1f, 3600f) : 15f;
            nextRefresh = Time.unscaledTime + interval;
        }

        bool TryBuildUrl(string path, out string url)
        {
            url = null;
            if (string.IsNullOrWhiteSpace(baseUrl) || baseUrl.Length > 2048 || string.IsNullOrWhiteSpace(path) ||
                path.Length > 1024 || !path.StartsWith("/", StringComparison.Ordinal) ||
                path.StartsWith("//", StringComparison.Ordinal)) return false;
            if (!Uri.TryCreate(baseUrl.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var root) ||
                (root.Scheme != Uri.UriSchemeHttp && root.Scheme != Uri.UriSchemeHttps) ||
                root.UserInfo.Length > 0 || root.Fragment.Length > 0 || root.Query.Length > 0) return false;
            if (!Uri.TryCreate(root, path.Substring(1), out var target) || target.Fragment.Length > 0 ||
                target.Scheme != root.Scheme || target.Authority != root.Authority) return false;
            url = target.AbsoluteUri;
            return true;
        }

        static string RequestError(UnityWebRequest request, BoundedDownloadHandler download, bool timedOut, int timeout)
        {
            if (download.TooLarge) return "Відповідь сервера перевищує допустимі 64 КіБ.";
            string detail = request.error ?? "";
            if (timedOut || detail.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0 ||
                detail.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Час очікування вичерпано (" + timeout + " с).";
            if (request.responseCode == 503) return "Сервіс тимчасово недоступний (HTTP 503).";
            if (request.responseCode >= 300) return "Сервер відхилив запит (HTTP " + request.responseCode + ").";
            if (request.result != UnityWebRequest.Result.Success || request.responseCode < 200)
                return "Немає зв’язку із сервером. Перевірте його запуск та адресу.";
            return null;
        }

        static bool TrySensors(BoundedDownloadHandler download, out Lab5SensorData sensors)
        {
            sensors = null;
            if (!TryJson(download, out string json)) return false;
            var value = new Lab5SensorData();
            try { JsonUtility.FromJsonOverwrite(json, value); }
            catch (ArgumentException) { return false; }
            if (!Finite(value.temperatureC) || value.temperatureC < -50f || value.temperatureC > 150f ||
                !Finite(value.humidityPercent) || value.humidityPercent < 0f || value.humidityPercent > 100f ||
                !Finite(value.voltageV) || value.voltageV < 0f || value.voltageV > 30f ||
                value.sequence < 1 || !UtcTimestamp(value.serverUtc)) return false;
            sensors = value;
            return true;
        }

        static bool TryReceipt(BoundedDownloadHandler download, string sessionId, out Lab5SessionReceipt receipt)
        {
            receipt = null;
            if (!TryJson(download, out string json)) return false;
            var value = new Lab5SessionReceipt();
            try { JsonUtility.FromJsonOverwrite(json, value); }
            catch (ArgumentException) { return false; }
            if (!value.accepted || !string.Equals(value.sessionId, sessionId, StringComparison.Ordinal) ||
                !PlainText(value.receiptId, 1, 128) || !UtcTimestamp(value.receivedUtc)) return false;
            receipt = value;
            return true;
        }

        static bool TryJson(BoundedDownloadHandler download, out string json)
        {
            json = null;
            if (download.TooLarge || download.ByteCount == 0) return false;
            try { json = download.ReadUtf8().Trim(); }
            catch (DecoderFallbackException) { return false; }
            return json.Length >= 2 && json[0] == '{' && json[json.Length - 1] == '}';
        }

        static bool ValidReport(Lab5SessionReport value)
        {
            if (!PlainText(value.sessionId, 1, 128) || !PlainText(value.participantId, 1, 80) ||
                double.IsNaN(value.durationSeconds) || double.IsInfinity(value.durationSeconds) ||
                value.durationSeconds < 0 || value.durationSeconds > 86400 || value.errors < 0 || value.errors > 1000000 ||
                !UtcTimestamp(value.completedUtc)) return false;
            foreach (char c in value.sessionId)
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-'))
                    return false;
            return value.ramCapacityGb == 8 || value.ramCapacityGb == 16 || value.ramCapacityGb == 32 || value.ramCapacityGb == 64;
        }

        static bool UtcTimestamp(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 40 || value.IndexOf('T') < 0 ||
                !(value.EndsWith("Z", StringComparison.Ordinal) || value.EndsWith("+00:00", StringComparison.Ordinal))) return false;
            return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) &&
                   parsed.Offset == TimeSpan.Zero;
        }

        static bool PlainText(string value, int minimum, int maximum)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length < minimum || value.Length > maximum) return false;
            foreach (char c in value) if (char.IsControl(c)) return false;
            return true;
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool IsRequestException(Exception exception) => exception is ArgumentException ||
            exception is InvalidOperationException || exception is UnityException || exception is IOException;
        static Lab5SessionReport Copy(Lab5SessionReport report) => new Lab5SessionReport {
            sessionId = report.sessionId, participantId = report.participantId, durationSeconds = report.durationSeconds,
            errors = report.errors, ramCapacityGb = report.ramCapacityGb, completedUtc = report.completedUtc
        };
        static void DisposeRequest(ref UnityWebRequest request)
        {
            if (request == null) return;
            request.Dispose();
            request = null;
        }
        static void AbortAndDispose(ref UnityWebRequest request)
        {
            if (request == null) return;
            request.Abort();
            DisposeRequest(ref request);
        }
        void Notify() { Changed?.Invoke(); }

        // Stops excessive bodies as they arrive, before buffering the complete response.
        sealed class BoundedDownloadHandler : DownloadHandlerScript
        {
            readonly byte[] contents = new byte[MaximumResponseBytes];
            public int ByteCount { get; private set; }
            public bool TooLarge { get; private set; }
            public BoundedDownloadHandler() : base(new byte[4096]) { }
            protected override bool ReceiveData(byte[] data, int dataLength)
            {
                if (dataLength <= 0) return true;
                if (data == null || dataLength > contents.Length - ByteCount)
                {
                    TooLarge = true;
                    return false;
                }
                Buffer.BlockCopy(data, 0, contents, ByteCount, dataLength);
                ByteCount += dataLength;
                return true;
            }
            protected override void ReceiveContentLengthHeader(ulong contentLength)
            {
                if (contentLength > MaximumResponseBytes) TooLarge = true;
            }
            public string ReadUtf8() => Utf8.GetString(contents, 0, ByteCount);
        }
    }
}
