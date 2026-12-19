using System;
using System.Collections.Generic;
using Meta.XR.MRUtilityKit;
using UnityEngine;

namespace VRLabs
{
    /// <summary>Loads semantic geometry from the active Meta runtime only.</summary>
    public sealed class Lab6RoomLocator : MonoBehaviour
    {
        [Serializable]
        public sealed class AnchorDiagnostic
        {
            public string roomUuid;
            public string uuid;
            public string labels;
            public bool hasValidHandle;
        }

        public Action Changed;
        public bool Ready { get; private set; }
        public bool Busy { get; private set; }
        public string Status { get; private set; } = "Кімнату ще не завантажено.";
        public string SelectedTableUuid { get; private set; } = "";
        public int RoomCount { get; private set; }
        public int FloorCount { get; private set; }
        public int WallCount { get; private set; }
        public int TableCount { get; private set; }
        public int RuntimeAnchorCount { get; private set; }
        public int InvalidHandleCount { get; private set; }
        public MRUKAnchor Table { get; private set; }
        public Pose TableSurface { get; private set; } = Pose.identity;
        public Vector3 SurfaceNormal { get; private set; } = Vector3.up;
        public Vector2 SurfaceSize { get; private set; }
        public List<AnchorDiagnostic> AnchorDiagnostics { get; } = new List<AnchorDiagnostic>();

        private MRUK _mruk;
        private bool _loadPending;
        private int _generation;

        // The caller waits for OVRManager/OpenXR initialization before requesting a scan.
        public async void ScanRoom()
        {
            if (!isActiveAndEnabled) return;
            if (_loadPending)
            {
                Status = "Попереднє завантаження кімнати ще триває.";
                NotifyChanged();
                return;
            }

            int generation = ++_generation;
            ResetSnapshot();
            Busy = true;
            _loadPending = true;
            Status = "Завантаження кімнати з Meta Scene API…";
            NotifyChanged();
            try
            {
                if (!FindAnyObjectByType<OVRCameraRig>())
                    throw new InvalidOperationException("Для MRUK потрібен активний OVRCameraRig.");

                _mruk = PrepareMruk();
                var result = await _mruk.LoadSceneFromDevice(
                    requestSceneCaptureIfNoDataFound: false,
                    removeMissingRooms: true,
                    sceneModel: MRUK.SceneModel.V1);

                if (!this || !isActiveAndEnabled || generation != _generation) return;
                if (!_mruk)
                    throw new InvalidOperationException("MRUK було закрито під час завантаження.");

                if (result != MRUK.LoadDeviceResult.Success)
                {
                    Status = "Meta Scene API: " + result + ". Виберіть Synthetic Room у симуляторі та повторіть сканування.";
                    return;
                }

                ReadRuntimeRoom();
            }
            catch (Exception exception)
            {
                if (this && isActiveAndEnabled && generation == _generation)
                {
                    Ready = false;
                    Status = "Не вдалося завантажити кімнату: " + exception.Message;
                    Debug.LogWarning("[Lab6RoomLocator] " + exception, this);
                }
            }
            finally
            {
                _loadPending = false;
                if (this)
                {
                    Busy = false;
                    if (isActiveAndEnabled) NotifyChanged();
                }
            }
        }

        private static MRUK PrepareMruk()
        {
            var mruk = MRUK.Instance;
            if (!mruk) mruk = FindFirstObjectByType<MRUK>(FindObjectsInactive.Include);
            GameObject created = null;
            if (!mruk)
            {
                // Set all loading settings before Awake can run.
                created = new GameObject("Lab6 MRUK Runtime");
                created.SetActive(false);
                mruk = created.AddComponent<MRUK>();
            }

            mruk.SceneSettings ??= new MRUK.MRUKSettings();
            mruk.SceneSettings.LoadSceneOnStartup = false;
            mruk.SceneSettings.DataSource = MRUK.SceneDataSource.Device;
            mruk.SceneSettings.RoomPrefabs = Array.Empty<GameObject>();
            mruk.SceneSettings.SceneJsons = Array.Empty<TextAsset>();
            mruk.SceneSettings.EnableHighFidelityScene = false;
            mruk.enabled = true;
            if (created) created.SetActive(true);
            if (!mruk.gameObject.activeInHierarchy)
                throw new InvalidOperationException("Наявний MRUK неактивний. Активуйте його перед скануванням.");
            return mruk;
        }

        private void ReadRuntimeRoom()
        {
            // Counts include only device-backed rooms/anchors. Rejected handles remain visible in diagnostics.
            foreach (var room in _mruk.Rooms)
            {
                if (!room) continue;
                if (room.IsLocal) RoomCount++;
                foreach (var anchor in room.Anchors)
                {
                    if (!anchor) continue;
                    bool valid = anchor.HasValidHandle;
                    AnchorDiagnostics.Add(new AnchorDiagnostic
                    {
                        roomUuid = room.Anchor.Uuid.ToString(),
                        uuid = anchor.Anchor.Uuid.ToString(),
                        labels = anchor.Label.ToString(),
                        hasValidHandle = valid
                    });
                    if (!valid)
                    {
                        InvalidHandleCount++;
                        continue;
                    }
                    if (!room.IsLocal) continue;
                    RuntimeAnchorCount++;
                    if ((anchor.Label & MRUKAnchor.SceneLabels.FLOOR) != 0) FloorCount++;
                    if ((anchor.Label & (MRUKAnchor.SceneLabels.WALL_FACE | MRUKAnchor.SceneLabels.INVISIBLE_WALL_FACE |
                                         MRUKAnchor.SceneLabels.INNER_WALL_FACE)) != 0) WallCount++;
                    if ((anchor.Label & MRUKAnchor.SceneLabels.TABLE) != 0) TableCount++;
                }
            }

            var roomNow = _mruk.GetCurrentRoom();
            if (!roomNow || !roomNow.IsLocal)
            {
                Status = "Meta runtime не повернув поточну кімнату з дійсним handle.";
                return;
            }
            var camera = Camera.main;
            if (!camera)
            {
                Status = "Не знайдено камеру MainCamera для вибору найближчого столу.";
                return;
            }

            float nearest = float.PositiveInfinity;
            foreach (var anchor in roomNow.Anchors)
            {
                if (!anchor || !anchor.HasValidHandle || anchor.Anchor.Uuid == Guid.Empty ||
                    (anchor.Label & MRUKAnchor.SceneLabels.TABLE) == 0) continue;
                if (!TryGetSurface(anchor, out var pose, out var normal, out var size)) continue;
                if (!HasReasonableHeight(roomNow, pose.position)) continue;

                // Distance to the bounded tabletop, not to the volume's centre below it.
                Vector3 local = Quaternion.Inverse(pose.rotation) * (camera.transform.position - pose.position);
                Vector3 closest = new Vector3(Mathf.Clamp(local.x, -size.x * 0.5f, size.x * 0.5f), 0f,
                    Mathf.Clamp(local.z, -size.y * 0.5f, size.y * 0.5f));
                float distance = (local - closest).sqrMagnitude;
                if (distance >= nearest) continue;
                nearest = distance;
                Table = anchor;
                TableSurface = pose;
                SurfaceNormal = normal;
                SurfaceSize = size;
            }

            if (!Table)
            {
                Status = "У поточній кімнаті немає придатного TABLE з дійсним runtime handle та горизонтальною поверхнею.";
                return;
            }
            SelectedTableUuid = Table.Anchor.Uuid.ToString();
            Ready = true;
            Status = $"Кімнат: {RoomCount}; Floor: {FloorCount}; Wall: {WallCount}; Table: {TableCount}. Стіл знайдено через Meta Scene API.";
        }

        private static bool TryGetSurface(MRUKAnchor anchor, out Pose pose, out Vector3 normal, out Vector2 size)
        {
            pose = Pose.identity;
            size = Vector2.zero;
            var frame = anchor.transform;
            normal = frame.forward.normalized;
            float upward = Vector3.Dot(normal, Vector3.up);
            if (Mathf.Abs(upward) < 0.95f) return false;
            if (upward < 0f) normal = -normal;

            Vector3 centre;
            Vector2 localSize;
            if (anchor.VolumeBounds.HasValue)
            {
                var bounds = anchor.VolumeBounds.Value;
                // MRUK volume local Z is the vertical axis; choose the physically upper face.
                centre = new Vector3(bounds.center.x, bounds.center.y, upward > 0f ? bounds.max.z : bounds.min.z);
                localSize = new Vector2(bounds.size.x, bounds.size.y);
            }
            else if (anchor.PlaneRect.HasValue)
            {
                var rect = anchor.PlaneRect.Value;
                centre = new Vector3(rect.center.x, rect.center.y, 0f);
                localSize = rect.size;
            }
            else return false;

            Vector3 position = frame.TransformPoint(centre);
            size = new Vector2(frame.TransformVector(Vector3.right * localSize.x).magnitude,
                frame.TransformVector(Vector3.up * localSize.y).magnitude);
            if (!Finite(position) || !Finite(size.x) || !Finite(size.y) ||
                size.x < 0.25f || size.y < 0.25f || size.x > 8f || size.y > 8f) return false;

            Vector3 right = Vector3.ProjectOnPlane(frame.right, Vector3.up).normalized;
            if (right.sqrMagnitude < 0.5f) return false;
            pose = new Pose(position, Quaternion.LookRotation(Vector3.Cross(right, Vector3.up), Vector3.up));
            return true;
        }

        private static bool HasReasonableHeight(MRUKRoom room, Vector3 surface)
        {
            float floorY = float.NegativeInfinity;
            foreach (var floor in room.FloorAnchors)
            {
                if (!floor || !floor.HasValidHandle || !floor.PlaneRect.HasValue) continue;
                var centre = floor.PlaneRect.Value.center;
                Vector3 position = floor.transform.TransformPoint(new Vector3(centre.x, centre.y, 0f));
                if (Finite(position) && position.y <= surface.y + 0.05f)
                    floorY = Mathf.Max(floorY, position.y);
            }
            if (float.IsNegativeInfinity(floorY)) return true;
            float height = surface.y - floorY;
            return height >= 0.25f && height <= 1.8f;
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);

        private void ResetSnapshot()
        {
            Ready = false;
            Table = null;
            SelectedTableUuid = "";
            TableSurface = Pose.identity;
            SurfaceNormal = Vector3.up;
            SurfaceSize = Vector2.zero;
            RoomCount = FloorCount = WallCount = TableCount = RuntimeAnchorCount = InvalidHandleCount = 0;
            AnchorDiagnostics.Clear();
        }

        private void OnDisable()
        {
            ++_generation;
            Busy = false;
            ResetSnapshot();
            Status = "Сканування зупинено; повторіть його після активації.";
        }

        private void Update()
        {
            if (!Ready || (Table && Table.HasValidHandle)) return;
            ResetSnapshot();
            Status = "Вибраний runtime-якір столу більше недоступний. Повторіть сканування.";
            NotifyChanged();
        }

        private void NotifyChanged()
        {
            var callbacks = Changed;
            if (callbacks == null) return;
            foreach (Action callback in callbacks.GetInvocationList())
            {
                try { callback(); }
                catch (Exception exception) { Debug.LogException(exception, this); }
            }
        }
    }
}
