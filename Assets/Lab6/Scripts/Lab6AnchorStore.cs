using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace VRLabs
{
    /// <summary>One locally persisted Meta spatial anchor; JSON stores its identity, never a pose fallback.</summary>
    [DisallowMultipleComponent]
    public sealed class Lab6AnchorStore : MonoBehaviour
    {
        [Serializable]
        sealed class AnchorRecord
        {
            public int version = 1;
            public string uuid;
            public string savedUtc;
            public Vector3 diagnosticPosition;
            public Quaternion diagnosticRotation;
        }

        public event Action Changed;
        public OVRSpatialAnchor Anchor { get; private set; }
        public string State { get; private set; } = "Idle";
        public string Status { get; private set; } = "Створіть і збережіть просторовий якір біля об’єкта.";
        public string SavedUuid { get; private set; } = "";
        public string StoragePath { get; private set; }
        public bool Busy { get; private set; }
        public bool Restored { get; private set; }
        public int Saves { get; private set; }
        public int Loads { get; private set; }
        public int Erases { get; private set; }

        const double TimeoutSeconds = 25;
        int generation;
        bool destroyed, storageMutation;
        GameObject ownedAnchorObject;

        void Awake()
        {
            StoragePath = Path.Combine(Application.persistentDataPath, "Lab6", "anchor.json");
            ReadRecord();
        }

        void OnEnable()
        {
            if (!Busy && StoragePath != null) ReadRecord();
        }

        void OnDisable()
        {
            if (!Busy) return;
            // Native save/erase cannot be cancelled. Let an already dispatched mutation
            // finish its bounded transaction, including disk bookkeeping, while disabled.
            // Read/create operations can be abandoned without altering persisted data.
            if (storageMutation)
            {
                Status = "Очікуємо завершення запиту Meta. Не зупиняйте Play до завершення операції.";
                return;
            }
            ++generation;
            Busy = false;
            SetState("Error", "Операцію перервано. Збережений UUID залишено без змін.");
            if (Anchor != null && !Anchor.Created) DestroyOwnedAnchor();
        }

        void OnDestroy()
        {
            destroyed = true;
            ++generation;
            // Destroying a runtime object does not erase the persisted Meta anchor.
            DestroyOwnedAnchor();
            Changed = null;
        }

        public void SaveAt(Vector3 position, Quaternion rotation)
        {
            if (!CanStart()) return;
            if (!Finite(position) || !Finite(rotation) || Quaternion.Dot(rotation, rotation) < .0001f)
            { SetState("Error", "Некоректна позиція або орієнтація якоря."); return; }
            if (!ReadRecord()) return;
            // A saved world-locked anchor must not be moved by editing its Transform.
            // Explicitly erase it before placing a replacement at another location.
            if (!string.IsNullOrEmpty(SavedUuid) && Anchor == null)
            { RestoreSaved(); return; }
            Run(SaveOperation(position, rotation.normalized));
        }

        public void RestoreSaved()
        {
            if (!CanStart() || !ReadRecord()) return;
            if (!Guid.TryParse(SavedUuid, out Guid uuid))
            { SetState("Error", "Немає збереженого UUID. Спочатку збережіть якір через Meta API."); return; }
            Run(RestoreOperation(uuid));
        }

        public void EraseSaved()
        {
            if (!CanStart() || !ReadRecord()) return;
            if (!Guid.TryParse(SavedUuid, out Guid uuid))
            { SetState("Error", "Немає збереженого якоря для видалення."); return; }
            Run(EraseOperation(uuid));
        }

        bool CanStart() => this != null && isActiveAndEnabled && !Busy && !destroyed;

        async void Run(Func<int, Task> operation)
        {
            Busy = true;
            int ticket = ++generation;
            try { await operation(ticket); }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                if (Alive(ticket))
                {
                    SetState("Error", e.Message);
                    Debug.LogWarning("LAB6_ANCHOR_ERROR: " + e.Message);
                }
            }
            finally
            {
                if (Alive(ticket))
                {
                    storageMutation = false;
                    Busy = false;
                    Notify();
                }
            }
        }

        Func<int, Task> SaveOperation(Vector3 position, Quaternion rotation) => async ticket =>
        {
            Restored = false;
            if (Anchor == null)
            {
                DestroyOwnedAnchor();
                ownedAnchorObject = new GameObject("Lab 6 persisted information anchor");
                ownedAnchorObject.transform.SetPositionAndRotation(position, rotation);
                Anchor = ownedAnchorObject.AddComponent<OVRSpatialAnchor>();
                SetState("Creating", "Meta створює і локалізує просторовий якір…");
            }
            await WaitForAnchor(ticket, Anchor);
            Guid uuid = Anchor.Uuid;
            if (uuid == Guid.Empty) throw new InvalidOperationException("Meta не надав UUID створеного якоря.");
            if (!string.IsNullOrEmpty(SavedUuid) && SavedUuid != uuid.ToString("D"))
                throw new InvalidOperationException("Активний якір відрізняється від збереженого. Спочатку відновіть збережений якір.");

            storageMutation = true;
            SetState("Saving", "Зберігаємо якір у локальному сховищі Meta…");
            var result = await AwaitNative(Anchor.SaveAnchorAsync(), ticket);
            if (!result.Success) throw new InvalidOperationException("Meta не зберіг якір: " + result.Status);
            ++Saves;
            var record = new AnchorRecord {
                uuid = uuid.ToString("D"), savedUtc = DateTime.UtcNow.ToString("O"),
                diagnosticPosition = Anchor.transform.position, diagnosticRotation = Anchor.transform.rotation
            };
            AtomicWrite(record);
            SavedUuid = record.uuid;
            // Preserve the confirmed native save before waiting for a current pose.
            // A tracking timeout must not discard the UUID needed for later restore.
            await WaitForAnchor(ticket, Anchor);
            SetState("Saved", "Якір збережено через Meta API. UUID: " + SavedUuid + ". Можна перезапустити Play.");
            Debug.Log("LAB6_ANCHOR_SAVED: " + SavedUuid);
        };

        Func<int, Task> RestoreOperation(Guid uuid) => async ticket =>
        {
            Restored = false;
            SetState("Loading", "Завантажуємо збережений UUID із Meta і локалізуємо якір…");
            if (Anchor != null && Anchor.Created && Anchor.Uuid == uuid)
            {
                await WaitForAnchor(ticket, Anchor);
                // Reusing a live binding is not counted as a persistence restore.
                SetState("Saved", "Цей якір уже активний. Для перевірки відновлення перезапустіть Play.");
                return;
            }
            var unbound = new List<OVRSpatialAnchor.UnboundAnchor>();
            var result = await AwaitNative(OVRSpatialAnchor.LoadUnboundAnchorsAsync(new[] { uuid }, unbound), ticket);
            if (!result.Success) throw new InvalidOperationException("Meta не завантажив якір: " + result.Status);
            int index = unbound.FindIndex(a => a.Uuid == uuid);
            if (index < 0) throw new InvalidOperationException("У сховищі Meta немає якоря з цим UUID. Координати з JSON не використовуються.");
            var loaded = unbound[index];
            if (!loaded.Localized && !await AwaitNative(loaded.LocalizeAsync(TimeoutSeconds), ticket))
                throw new InvalidOperationException("Meta не вдалося локалізувати збережений якір.");
            Pose pose = default;
            double deadline = Time.realtimeSinceStartupAsDouble + TimeoutSeconds;
            while (!loaded.TryGetPose(out pose))
            {
                RequireAlive(ticket);
                if (Time.realtimeSinceStartupAsDouble >= deadline)
                    throw new TimeoutException("Meta локалізував якір, але його відстежувана позиція поки недоступна.");
                await Task.Yield();
            }
            RequireAlive(ticket);
            DestroyOwnedAnchor();
            ownedAnchorObject = new GameObject("Lab 6 restored information anchor");
            ownedAnchorObject.transform.SetPositionAndRotation(pose.position, pose.rotation);
            Anchor = ownedAnchorObject.AddComponent<OVRSpatialAnchor>();
            // Bind in this same frame, before OVRSpatialAnchor.Start can create a new UUID.
            loaded.BindTo(Anchor);
            await WaitForAnchor(ticket, Anchor);
            if (Anchor.Uuid != uuid) throw new InvalidOperationException("Meta відновив інший UUID.");
            ++Loads;
            Restored = true;
            SetState("Restored", "Якір відновлено з Meta за тим самим UUID: " + SavedUuid);
            Debug.Log("LAB6_ANCHOR_RESTORED: " + SavedUuid);
        };

        Func<int, Task> EraseOperation(Guid uuid) => async ticket =>
        {
            storageMutation = true;
            SetState("Erasing", "Видаляємо тільки збережений якір цієї лабораторної роботи…");
            var request = Anchor != null && Anchor.Created && Anchor.Uuid == uuid
                ? Anchor.EraseAnchorAsync()
                : OVRSpatialAnchor.EraseAnchorsAsync(Array.Empty<OVRSpatialAnchor>(), new[] { uuid });
            var result = await AwaitNative(request, ticket);
            if (!result.Success) throw new InvalidOperationException("Meta не видалив якір: " + result.Status);
            ++Erases;
            // Delete the single UUID file only after native erasure succeeds.
            if (File.Exists(StoragePath)) File.Delete(StoragePath);
            SavedUuid = "";
            Restored = false;
            if (Anchor != null && Anchor.Created && Anchor.Uuid == uuid) DestroyOwnedAnchor();
            SetState("Idle", "Збережений якір видалено. Можна створити новий.");
            Debug.Log("LAB6_ANCHOR_ERASED: " + uuid);
        };

        async Task WaitForAnchor(int ticket, OVRSpatialAnchor candidate)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + TimeoutSeconds;
            while (candidate != null && (!candidate.Created || !candidate.Localized || !candidate.IsTracked))
            {
                RequireAlive(ticket);
                if (Time.realtimeSinceStartupAsDouble >= deadline)
                    throw new TimeoutException("Час створення, локалізації або відстеження якоря Meta вичерпано. Перевірте OpenXR і трекінг. Збережений UUID залишено без змін.");
                await Task.Yield();
            }
            RequireAlive(ticket);
            if (candidate == null) throw new InvalidOperationException("Meta не створив просторовий якір.");
        }

        async Task<T> AwaitNative<T>(OVRTask<T> request, int ticket)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + TimeoutSeconds;
            try
            {
                while (!request.IsCompleted)
                {
                    RequireAlive(ticket);
                    if (Time.realtimeSinceStartupAsDouble >= deadline)
                        throw new TimeoutException("Час відповіді Meta вичерпано. Результат запиту не підтверджено; UUID-файл не змінено.");
                    await Task.Yield();
                }
                RequireAlive(ticket);
                return request.GetResult();
            }
            finally { request.Dispose(); }
        }

        bool Alive(int ticket) => !destroyed && this != null && ticket == generation;
        void RequireAlive(int ticket)
        { if (!Alive(ticket) || !Application.isPlaying) throw new OperationCanceledException(); }

        bool ReadRecord()
        {
            try
            {
                if (!File.Exists(StoragePath)) { SavedUuid = ""; return true; }
                if (new FileInfo(StoragePath).Length > 8192) throw new InvalidDataException("Завеликий файл UUID якоря.");
                var record = JsonUtility.FromJson<AnchorRecord>(File.ReadAllText(StoragePath, Encoding.UTF8));
                if (record == null || record.version != 1 || !Guid.TryParse(record.uuid, out Guid uuid) || uuid == Guid.Empty)
                    throw new InvalidDataException("Файл якоря пошкоджений. Його не було перезаписано.");
                SavedUuid = uuid.ToString("D");
                if (State == "Idle") Status = "Знайдено UUID. Відновіть якір із локального сховища Meta.";
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
            { SetState("Error", "Не вдалося прочитати файл якоря: " + e.Message); return false; }
        }

        void AtomicWrite(AnchorRecord record)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StoragePath));
            string temporary = StoragePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes(JsonUtility.ToJson(record, true));
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
                if (File.Exists(StoragePath)) File.Replace(temporary, StoragePath, null);
                else File.Move(temporary, StoragePath);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        void DestroyOwnedAnchor()
        {
            if (ownedAnchorObject != null) Destroy(ownedAnchorObject);
            ownedAnchorObject = null;
            Anchor = null;
        }
        void SetState(string state, string status) { State = state; Status = status; Notify(); }
        void Notify() { if (!destroyed && isActiveAndEnabled) Changed?.Invoke(); }
        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
        static bool Finite(Quaternion q) => Finite(q.x) && Finite(q.y) && Finite(q.z) && Finite(q.w);
    }
}
