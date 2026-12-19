using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Networking;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace VRLabs
{
    // Real HTTP against the separate localhost server. UI input is an explicit programmatic fixture.
    public sealed class Lab5SelfTest : MonoBehaviour
    {
        [Serializable] sealed class Result
        {
            public bool passed, editor, realHttp = true, metaRuntimeValidated = false, hardwareValidated = false;
            public string inputSource = "Programmatic uGUI pointer events and InputField callbacks; no simulated HTTP responses";
            public string scene, server, resultStorage;
            public string[] checks, errors, screenshots;
            public Lab5Dashboard.Observation final;
        }
        readonly List<string> checks = new List<string>(), errors = new List<string>(), screenshots = new List<string>();
        string output, captures, storage;
        Lab5NetworkClient client;
        Lab5Dashboard dashboard;
        Lab3Panel panel;
        bool finished;
        float start;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--lab5-self-test") >= 0)
                new GameObject("Lab 5 HTTP and UI automated verification").AddComponent<Lab5SelfTest>();
        }
        IEnumerator Start()
        {
            string[] args = Environment.GetCommandLineArgs(); int i = Array.IndexOf(args, "--lab5-results");
            if (i < 0 || i + 1 >= args.Length || !Path.IsPathFullyQualified(args[i + 1])) { Exit(2); yield break; }
            output = args[i + 1]; captures = Path.Combine(Path.GetDirectoryName(output), "screens");
            storage = Path.Combine(Path.GetDirectoryName(output), "Lab5Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(captures); Directory.CreateDirectory(storage);
            start = Time.realtimeSinceStartup; Application.targetFrameRate = 60; QualitySettings.vSyncCount = 0;
            Application.logMessageReceived += OnLog;
            var stack = new Stack<IEnumerator>(); stack.Push(Run());
            while (stack.Count > 0 && !finished)
            {
                bool moved = false; object next = null; Exception error = null;
                try { moved = stack.Peek().MoveNext(); if (moved) next = stack.Peek().Current; }
                catch (Exception e) { error = e; }
                if (error != null) { errors.Add(error.ToString()); break; }
                if (!moved) { stack.Pop(); continue; }
                if (next is IEnumerator routine) stack.Push(routine); else yield return next;
            }
            Finish();
        }
        IEnumerator Run()
        {
            yield return null; yield return null;
            client = FindFirstObjectByType<Lab5NetworkClient>(); dashboard = FindFirstObjectByType<Lab5Dashboard>(); panel = dashboard.panel;
            // Isolate the reused Lab 3 state storage without changing its production API or old scene.
            typeof(Lab3TrainingState).GetField("storageOverride", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(panel.State, storage);
            panel.State.ResetForm();
            client.autoFetch = false;
            yield return Until(() => client.GetState != Lab5RequestState.Loading);
            dashboard.ShowNetwork(); yield return null;
            Check(dashboard.Canvas.renderMode == RenderMode.WorldSpace, "Network dashboard is a world-space canvas");
            Check(client.GetState == Lab5RequestState.Success && client.Sensors != null, "Initial UnityWebRequest GET receives valid sensors");
            Check(client.PostAttempts == 0, "An unfinished wizard does not send telemetry");
            Check(dashboard.SensorText.text.Contains("°C") && dashboard.SensorText.text.Contains("Вологість"), "Received metrics are rendered on the spatial dashboard");
            long sequence = client.Sensors.sequence;
            Click(dashboard.RefreshButton); Check(client.GetState == Lab5RequestState.Loading, "Refresh click immediately displays Loading");
            int attempts = client.GetAttempts; client.RefreshSensors(); Check(client.GetAttempts == attempts, "Concurrent refresh does not duplicate an active GET");
            yield return Until(() => client.GetState != Lab5RequestState.Loading);
            Check(client.Sensors.sequence > sequence, "A second GET receives a new dynamic measurement");
            yield return Capture("01-dashboard");
            var lastGood = client.Sensors;
            client.sensorPath = "/test/sensors/malformed"; client.RefreshSensors(); yield return Until(() => client.GetState != Lab5RequestState.Loading);
            Check(client.GetState == Lab5RequestState.Error, "Malformed JSON produces Error instead of fabricated data");
            Check(ReferenceEquals(lastGood, client.Sensors), "Failed parsing preserves the last confirmed measurement");
            client.sensorPath = "/test/sensors/error"; client.RefreshSensors(); yield return Until(() => client.GetState != Lab5RequestState.Loading);
            Check(client.GetState == Lab5RequestState.Error && client.GetMessage.Contains("503"), "HTTP 503 is shown with the response code");
            yield return Capture("03-error");
            client.sensorPath = "/test/sensors/slow"; client.timeoutSeconds = 1; client.RefreshSensors();
            Check(client.GetState == Lab5RequestState.Loading, "Slow server leaves the UI responsive in Loading");
            yield return Capture("02-loading"); yield return Until(() => client.GetState != Lab5RequestState.Loading);
            Check(client.GetState == Lab5RequestState.Error, "Timeout ends the pending request with Error");
            client.baseUrl = "http://127.0.0.1:1"; client.sensorPath = "/api/sensors"; client.RefreshSensors();
            yield return Until(() => client.GetState != Lab5RequestState.Loading);
            Check(client.GetState == Lab5RequestState.Error, "Connection refusal has a visible error state");
            client.baseUrl = "http://127.0.0.1:8765"; client.timeoutSeconds = 3; Click(dashboard.RefreshButton);
            yield return Until(() => client.GetState != Lab5RequestState.Loading);
            Check(client.GetState == Lab5RequestState.Success, "Refresh recovers after the server becomes reachable");

            yield return CompleteWizard("HTTP Fixture", true);
            yield return Until(() => client.PostState != Lab5RequestState.Loading);
            Check(client.PostState == Lab5RequestState.Success && client.Receipt != null, "Completed wizard automatically POSTs a report and receives a receipt");
            Check(client.Receipt.sessionId == panel.State.LastResult.id && client.Receipt.accepted, "Receipt acknowledges the exact completed session");
            Check(panel.State.LastResult.errors == 1 && panel.State.LastResult.durationSeconds > 0, "Report retains measured duration and the actual validation failure");
            Check(client.QueueCount == 0, "Acknowledged session leaves the pending queue");
            Check(dashboard.NetworkVisible && dashboard.ReceiptText.text.Contains(client.Receipt.receiptId), "Completion returns to a dashboard showing the server receipt");
            yield return Capture("04-post-confirmed");
            int posts = client.PostAttempts; panel.State.SetParticipantName("Changed after completion"); client.RetrySubmission();
            yield return new WaitForSecondsRealtime(.2f);
            Check(client.PostAttempts == posts, "Repeated state notifications and retry do not resend an acknowledged session");
            var r = panel.State.LastResult;
            string receiptId = client.Receipt.receiptId;
            var payload = new Lab5SessionReport { sessionId = r.id, participantId = r.participantName, durationSeconds = r.durationSeconds,
                errors = r.errors, ramCapacityGb = r.ramCapacityGb, completedUtc = r.completedUtc };
            using (var request = new UnityWebRequest(client.baseUrl + "/api/sessions", "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(payload)));
                request.downloadHandler = new DownloadHandlerBuffer(); request.SetRequestHeader("Content-Type", "application/json"); request.timeout = 3;
                yield return request.SendWebRequest();
                var receipt = JsonUtility.FromJson<Lab5SessionReceipt>(request.downloadHandler.text);
                Check(request.responseCode == 200 && receipt.receiptId == receiptId, "Server deduplicates a repeated real HTTP POST by sessionId");
            }

            client.sessionPath = "/missing";
            yield return CompleteWizard("Queued One", false); yield return Until(() => client.PostState != Lab5RequestState.Loading);
            Check(client.PostState == Lab5RequestState.Error && client.QueueCount == 1, "Rejected POST remains pending for a manual retry");
            yield return CompleteWizard("Queued Two", false); yield return new WaitForSecondsRealtime(.15f);
            Check(client.QueueCount == 2, "A new completed session does not overwrite an unacknowledged report");
            client.sessionPath = "/api/sessions"; Click(dashboard.RetryButton);
            yield return Until(() => client.QueueCount == 0 && client.PostState != Lab5RequestState.Loading, 15);
            Check(client.QueueCount == 0 && client.PostSuccesses == 3, "Manual retry drains both queued sessions through real HTTP");
            Check(client.Receipt.sessionId == panel.State.LastResult.id, "Queue processing ends with the newest session receipt");
            client.sensorPath = "/test/sensors/slow"; client.RefreshSensors(); yield return null; client.enabled = false;
            Check(client.GetState != Lab5RequestState.Loading, "Disabling the client cancels a pending GET");
            client.sensorPath = "/api/sensors"; client.enabled = true; client.RefreshSensors();
            yield return Until(() => client.GetState != Lab5RequestState.Loading);
            Check(client.GetState == Lab5RequestState.Success, "Client can fetch again after re-enabling");
        }
        IEnumerator CompleteWizard(string name, bool wrongAttempt)
        {
            dashboard.ShowWizard(); yield return null;
            if (panel.State.Stage == Lab3Stage.Result) Click(panel.RestartButton);
            if (wrongAttempt) { Click(panel.NextButton); Check(panel.State.Stage == Lab3Stage.Preparation && client.PostAttempts == 0, "Invalid preparation stays in the wizard and does not POST"); }
            panel.NameInput.text = name;
            if (!panel.EsdToggle.isOn) Click(panel.EsdToggle);
            if (!panel.PowerOffToggle.isOn) Click(panel.PowerOffToggle);
            Click(panel.NextButton); yield return null;
            panel.RamSlider.value = 2; Click(panel.NextButton); yield return null;
            Click(panel.GetAnswerButton(0, 1)); Click(panel.GetAnswerButton(1, 2)); Click(panel.NextButton); yield return null;
            Check(panel.State.Stage == Lab3Stage.Result, "Wizard completes via uGUI callbacks for " + name);
        }
        static void Click(Selectable control)
        { ExecuteEvents.Execute(control.gameObject, new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler); }
        IEnumerator Until(Func<bool> condition, float seconds = 10)
        { float end = Time.realtimeSinceStartup + seconds; while (!condition() && Time.realtimeSinceStartup < end) yield return null; if (!condition()) throw new TimeoutException("Awaited network state exceeded deadline"); }
        void Check(bool value, string label) { if (value) checks.Add(label); else errors.Add(label); Debug.Log("LAB5 " + (value ? "PASS: " : "FAIL: ") + label); }
        IEnumerator Capture(string name)
        {
            Canvas.ForceUpdateCanvases(); yield return null; yield return null;
            var camera = panel.userCamera; string path = Path.Combine(captures, name + ".png");
            var target = new RenderTexture(1440, 900, 24, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active; var previousTarget = camera.targetTexture; Texture2D image = null;
            try
            {
                target.Create(); var request = new RenderPipeline.StandardRequest { destination = target };
                if (GraphicsSettings.currentRenderPipeline != null) RenderPipeline.SubmitRenderRequest(camera, request);
                else { camera.targetTexture = target; camera.Render(); }
                RenderTexture.active = target; image = new Texture2D(1440, 900, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, 1440, 900), 0, 0); image.Apply(); File.WriteAllBytes(path, image.EncodeToPNG()); screenshots.Add(path);
            }
            finally { camera.targetTexture = previousTarget; RenderTexture.active = previous; if (image != null) Destroy(image); target.Release(); Destroy(target); }
        }
        void Update() { if (!finished && output != null && Time.realtimeSinceStartup - start > 100) { errors.Add("100-second watchdog"); Finish(); } }
        void OnLog(string condition, string stack, LogType type) { if (type == LogType.Exception || type == LogType.Assert) errors.Add(condition + "\n" + stack); }
        void Finish()
        {
            if (finished) return; finished = true; Application.logMessageReceived -= OnLog;
            var result = new Result { passed = errors.Count == 0, editor = Application.isEditor, scene = gameObject.scene.path,
                server = client != null ? client.baseUrl : "", resultStorage = storage, checks = checks.ToArray(), errors = errors.ToArray(), screenshots = screenshots.ToArray(), final = dashboard != null ? dashboard.Snapshot() : null };
            Directory.CreateDirectory(Path.GetDirectoryName(output)); File.WriteAllText(output, JsonUtility.ToJson(result, true));
            Debug.Log("LAB5_TEST_DONE " + checks.Count + " passed; " + errors.Count + " errors"); Exit(errors.Count == 0 ? 0 : 1);
        }
        static void Exit(int code)
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(code);
#else
            Application.Quit(code);
#endif
        }
    }
}
