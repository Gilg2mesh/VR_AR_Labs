using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace VRLabs
{
    public sealed class Lab6Experience : MonoBehaviour
    {
        public Camera userCamera;
        public Lab6Bootstrap bootstrap;
        public Lab6RoomLocator room;
        public Lab6AnchorStore anchors;
        public GameObject modulePrefab;
        public InputActionReference menuAction;
        public string RunId { get; private set; }
        public int RayClicks, MouseClicks;
        public int PassthroughResumes { get; private set; }
        public bool ObjectPlaced => model != null;
        public float SurfaceGap { get; private set; }
        public Canvas Dashboard { get; private set; }
        Font font;
        Text roomText, anchorText, runtimeText, infoText;
        Button scanButton, saveButton, restoreButton, eraseButton;
        Transform model, anchorPanel;
        OVRSpatialAnchor panelOwner;
        string tableId, observationPath;
        bool begun;
        OVRPassthroughLayer passthrough;
        float nextRefresh;
        readonly List<Material> materials = new List<Material>();
        static readonly Color Ink = new Color32(14, 24, 35, 248), Card = new Color32(24, 43, 58, 255), Cyan = new Color32(85, 224, 222, 255), White = new Color32(237, 245, 250, 255);

        void Awake()
        {
            RunId = Guid.NewGuid().ToString();
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "--lab6-observe");
            if (index >= 0 && index + 1 < args.Length && Path.IsPathFullyQualified(args[index + 1])) observationPath = args[index + 1];
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildDashboard();
            room.Changed += RoomChanged;
            anchors.Changed += AnchorChanged;
            passthrough = FindFirstObjectByType<OVRPassthroughLayer>(FindObjectsInactive.Include);
            if (passthrough != null) passthrough.passthroughLayerResumed.AddListener(PassthroughResumed);
            Recenter();
        }
        void PassthroughResumed(OVRPassthroughLayer layer) { ++PassthroughResumes; }

        public void Begin()
        {
            begun = true;
            Recenter();
            room.ScanRoom();
            if (!string.IsNullOrEmpty(anchors.SavedUuid)) anchors.RestoreSaved();
        }

        void Update()
        {
            if ((menuAction != null && menuAction.action.WasPressedThisFrame()) ||
                (menuAction == null && Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame)) Recenter();
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + .25f;
            Refresh();
            WriteObservation();
        }

        public void Recenter()
        {
            if (Dashboard == null || userCamera == null) return;
            Dashboard.gameObject.SetActive(true);
            Vector3 forward = Vector3.ProjectOnPlane(userCamera.transform.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < .1f) forward = Vector3.forward;
            Dashboard.transform.SetPositionAndRotation(userCamera.transform.position + forward * 1.25f + Vector3.up * .08f,
                Quaternion.LookRotation(forward, Vector3.up));
        }

        void RoomChanged()
        {
            if (room.Ready && (model == null || tableId != room.SelectedTableUuid)) PlaceObject();
            if (!room.Ready)
            {
                if (model != null) Destroy(model.gameObject);
                model = null; tableId = null; SurfaceGap = 0;
            }
            Refresh();
        }

        void PlaceObject()
        {
            if (model != null) Destroy(model.gameObject);
            model = new GameObject("Digital PC assembly on runtime TABLE").transform;
            model.SetParent(room.Table.transform, true);
            model.SetPositionAndRotation(room.TableSurface.position, room.TableSurface.rotation);
            float scale = Mathf.Min(1, Mathf.Min(room.SurfaceSize.x / .58f, room.SurfaceSize.y / .42f));
            model.localScale = Vector3.one * scale;
            var green = Material(new Color32(30, 122, 98, 255));
            var dark = Material(new Color32(24, 34, 46, 255));
            var cyan = Material(Cyan);
            var gold = Material(new Color32(243, 187, 70, 255));
            Cube("Mainboard", new Vector3(0, .012f, 0), new Vector3(.48f, .024f, .31f), green);
            Cube("CPU socket", new Vector3(-.11f, .035f, 0), new Vector3(.13f, .022f, .13f), dark);
            Cube("CPU cooler", new Vector3(-.11f, .067f, 0), new Vector3(.1f, .042f, .1f), cyan);
            for (int i = 0; i < 3; ++i) Cube("Expansion slot " + i, new Vector3(.055f, .029f, -.09f + .035f * i), new Vector3(.22f, .012f, .012f), gold);
            if (modulePrefab != null)
            {
                var ram = Instantiate(modulePrefab, model);
                ram.name = "RAM digital twin";
                foreach (var behaviour in ram.GetComponentsInChildren<MonoBehaviour>()) behaviour.enabled = false;
                foreach (var body in ram.GetComponentsInChildren<Rigidbody>()) { body.isKinematic = true; body.detectCollisions = false; }
                foreach (var col in ram.GetComponentsInChildren<Collider>()) col.enabled = false;
                ram.transform.localPosition = new Vector3(.08f, .09f, .075f);
                ram.transform.localRotation = Quaternion.identity;
                ram.transform.localScale = Vector3.one * .45f;
            }
            // Correct the full renderer bounds along the surface normal, including prefab details.
            float bottom = MeasureSurfaceGap();
            model.position += room.SurfaceNormal * (.002f - bottom);
            SurfaceGap = MeasureSurfaceGap();
            tableId = room.SelectedTableUuid;
            Debug.Log("LAB6_OBJECT_PLACED: " + tableId + " surface=" + room.TableSurface.position);
        }

        float MeasureSurfaceGap()
        {
            if (model == null || !room.Ready) return 0;
            float bottom = float.PositiveInfinity;
            foreach (var mesh in model.GetComponentsInChildren<MeshFilter>())
            {
                if (mesh.sharedMesh == null) continue;
                Bounds b = mesh.sharedMesh.bounds;
                for (int i = 0; i < 8; ++i)
                {
                    Vector3 p = mesh.transform.TransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    bottom = Mathf.Min(bottom, Vector3.Dot(p - room.TableSurface.position, room.SurfaceNormal));
                }
            }
            return float.IsPositiveInfinity(bottom) ? 0 : bottom;
        }

        void Cube(string name, Vector3 position, Vector3 size, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = name;
            go.transform.SetParent(model, false); go.transform.localPosition = position; go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = material; Destroy(go.GetComponent<Collider>());
        }

        Material Material(Color color)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit")); m.color = color;
            materials.Add(m); return m;
        }

        public void SavePanel()
        {
            if (!room.Ready) return;
            Vector3 p = room.TableSurface.position + room.TableSurface.rotation * new Vector3(0, .40f, .04f);
            Vector3 forward = Vector3.ProjectOnPlane(p - userCamera.transform.position, Vector3.up).normalized;
            if (forward.sqrMagnitude < .1f) forward = room.TableSurface.rotation * Vector3.forward;
            anchors.SaveAt(p, Quaternion.LookRotation(forward, Vector3.up));
        }

        void AnchorChanged()
        {
            if (anchors.Anchor != null && anchors.Anchor.Created && anchors.Anchor.Localized &&
                (anchors.State == "Saved" || anchors.State == "Restored") && panelOwner != anchors.Anchor)
            {
                if (anchorPanel != null) Destroy(anchorPanel.gameObject);
                panelOwner = anchors.Anchor;
                var canvas = CanvasAt("Persisted spatial information panel", new Vector2(680, 240), .0008f);
                anchorPanel = canvas.transform; anchorPanel.SetParent(panelOwner.transform, false);
                Box("Background", anchorPanel, 0, 0, 680, 240, Ink);
                Label("Title", anchorPanel, "ЦИФРОВИЙ ПК / ПРОСТОРОВИЙ ЯКІР", 20, 18, 640, 32, 24, Cyan);
                infoText = Label("Anchor info", anchorPanel, "", 20, 62, 640, 160, 22, White);
            }
            if (anchors.Anchor == null) { anchorPanel = null; panelOwner = null; infoText = null; }
            Refresh();
        }

        void Refresh()
        {
            if (roomText == null) return;
            runtimeText.text = (bootstrap != null ? bootstrap.Status : "") +
                "  •  Passthrough: " + (OVRManager.IsInsightPassthroughInitialized() ? "активний" : "очікування");
            roomText.text = $"Кімнати: {room.RoomCount}    Підлога: {room.FloorCount}    Стіни: {room.WallCount}    Столи: {room.TableCount}\n" +
                $"Runtime-якорі: {room.RuntimeAnchorCount}    Об’єкт на столі: {(ObjectPlaced ? "так" : "ні")}\n" + room.Status;
            anchorText.text = anchors.Status + "\nUUID: " + (string.IsNullOrEmpty(anchors.SavedUuid) ? "ще не збережено" : anchors.SavedUuid) +
                $"\nЗбереження: {anchors.Saves}    Відновлення: {anchors.Loads}";
            scanButton.interactable = begun && !room.Busy;
            saveButton.interactable = room.Ready && !anchors.Busy;
            restoreButton.interactable = begun && !anchors.Busy && !string.IsNullOrEmpty(anchors.SavedUuid);
            eraseButton.interactable = restoreButton.interactable;
            if (infoText != null) infoText.text = "Материнська плата й модуль RAM\n" +
                (anchors.Restored ? "Якір відновлено з Meta runtime ✓" : "Якір збережено в Meta runtime ✓") + "\n" + anchors.SavedUuid;
        }

        void BuildDashboard()
        {
            Dashboard = CanvasAt("Lab6 MR control panel", new Vector2(960, 600), .00085f);
            var p = Dashboard.transform;
            Box("Background", p, 0, 0, 960, 600, Ink);
            Box("Accent", p, 0, 0, 6, 600, Cyan);
            Label("Title", p, "Майстерня у вашій кімнаті", 26, 18, 900, 42, 32, White);
            ButtonAt(p, "Hide", "×", 882, 12, 52, () => Dashboard.gameObject.SetActive(false));
            Label("Subtitle", p, "ЛР6.2 / ЗМІШАНА РЕАЛЬНІСТЬ ТА ПРОСТОРОВІ ЯКОРІ", 26, 64, 900, 28, 18, Cyan);
            runtimeText = Label("Runtime", p, "", 26, 103, 908, 50, 19, White);
            Box("RoomCard", p, 24, 158, 912, 135, Card);
            roomText = Label("Room", p, "Очікуємо Meta Scene API…", 40, 171, 880, 115, 22, White);
            Box("AnchorCard", p, 24, 308, 912, 132, Card);
            anchorText = Label("Anchor", p, "", 40, 320, 880, 110, 20, White);
            scanButton = ButtonAt(p, "Scan", "Оновити кімнату", 24, 456, 216, () => room.ScanRoom());
            saveButton = ButtonAt(p, "Save", "Зберегти панель", 256, 456, 216, SavePanel);
            restoreButton = ButtonAt(p, "Restore", "Відновити", 488, 456, 216, () => anchors.RestoreSaved());
            eraseButton = ButtonAt(p, "Erase", "Видалити якір", 720, 456, 216, () => anchors.EraseSaved());
            Label("Help", p, "Trigger — натиснути  •  F1 / A / Menu — панель перед вами\nЗбережіть якір, зупиніть Play і запустіть знову: панель повернеться на місце.", 26, 527, 908, 60, 20, White);
        }

        Canvas CanvasAt(string name, Vector2 size, float scale)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(TrackedDeviceGraphicRaycaster), typeof(GraphicRaycaster));
            go.transform.SetParent(transform, false);
            var r = go.GetComponent<RectTransform>(); r.sizeDelta = size; r.localScale = Vector3.one * scale;
            var c = go.GetComponent<Canvas>(); c.renderMode = RenderMode.WorldSpace; c.worldCamera = userCamera;
            go.GetComponent<TrackedDeviceGraphicRaycaster>().checkFor3DOcclusion = false;
            return c;
        }
        RectTransform Rect(string name, Transform parent, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform)); go.transform.SetParent(parent, false);
            var r = go.GetComponent<RectTransform>(); r.anchorMin = r.anchorMax = new Vector2(0, 1); r.pivot = new Vector2(0, 1);
            r.anchoredPosition = new Vector2(x, -y); r.sizeDelta = new Vector2(w, h); return r;
        }
        Image Box(string name, Transform parent, float x, float y, float w, float h, Color color)
        { var image = Rect(name, parent, x, y, w, h).gameObject.AddComponent<Image>(); image.color = color; return image; }
        Text Label(string name, Transform parent, string text, float x, float y, float w, float h, int size, Color color)
        {
            var t = Rect(name, parent, x, y, w, h).gameObject.AddComponent<Text>();
            t.font = font; t.fontSize = size; t.color = color; t.text = text; t.raycastTarget = false; t.supportRichText = false;
            return t;
        }
        Button ButtonAt(Transform parent, string name, string title, float x, float y, float width, UnityEngine.Events.UnityAction action)
        {
            var bg = Box(name, parent, x, y, width, 52, new Color32(35, 84, 99, 255));
            var button = bg.gameObject.AddComponent<Button>(); button.targetGraphic = bg;
            button.navigation = new Navigation { mode = Navigation.Mode.None }; button.onClick.AddListener(action);
            var probe = bg.gameObject.AddComponent<Lab6UiClick>(); probe.owner = this;
            Label("Label", bg.transform, title, 4, 0, width - 8, 52, 21, White).alignment = TextAnchor.MiddleCenter;
            return button;
        }

        [Serializable] public sealed class Observation
        {
            public string utc, runId, source, bootstrap, roomStatus, tableUuid, anchorState, anchorStatus, savedUuid, storagePath;
            public bool editor, xrReady, passthroughInitialized, passthroughSupported, passthroughExtensionEnabled, headTracked, leftTracked, rightTracked, objectPlaced, anchorCreated, anchorLocalized, anchorTracked, restored;
            public int rooms, floors, walls, tables, runtimeAnchors, invalidHandles, saves, loads, erases, rayClicks, mouseClicks, passthroughResumes;
            public Vector3 tablePosition, tableNormal, objectPosition, anchorPosition, anchorInTable;
            public Quaternion tableRotation, anchorRotation, anchorRotationInTable;
            public Vector2 tableSize;
            public float surfaceGapMeters;
            public List<Lab6RoomLocator.AnchorDiagnostic> sceneAnchors;
        }
        public Observation Snapshot()
        {
            var a = anchors.Anchor;
            var t = room.Table != null ? room.Table.transform : null;
            return new Observation {
                utc = DateTime.UtcNow.ToString("O"), runId = RunId, source = "Meta runtime: MRUK LoadSceneFromDevice + OVRSpatialAnchor", editor = Application.isEditor,
                bootstrap = bootstrap.Status, xrReady = bootstrap.Ready, passthroughInitialized = OVRManager.IsInsightPassthroughInitialized(),
                passthroughSupported = OVRManager.IsInsightPassthroughSupported(), passthroughExtensionEnabled = OpenXRRuntime.IsExtensionEnabled("XR_FB_passthrough"), passthroughResumes = PassthroughResumes,
                headTracked = Tracked(XRNode.Head), leftTracked = Tracked(XRNode.LeftHand), rightTracked = Tracked(XRNode.RightHand),
                roomStatus = room.Status, rooms = room.RoomCount, floors = room.FloorCount, walls = room.WallCount, tables = room.TableCount,
                runtimeAnchors = room.RuntimeAnchorCount, invalidHandles = room.InvalidHandleCount, tableUuid = room.SelectedTableUuid,
                tablePosition = room.TableSurface.position, tableRotation = room.TableSurface.rotation, tableNormal = room.SurfaceNormal, tableSize = room.SurfaceSize,
                objectPlaced = ObjectPlaced, objectPosition = model != null ? model.position : Vector3.zero, surfaceGapMeters = MeasureSurfaceGap(),
                anchorState = anchors.State, anchorStatus = anchors.Status, savedUuid = anchors.SavedUuid, storagePath = anchors.StoragePath,
                anchorCreated = a != null && a.Created, anchorLocalized = a != null && a.Localized, anchorTracked = a != null && a.IsTracked, restored = anchors.Restored,
                anchorPosition = a != null ? a.transform.position : Vector3.zero, anchorRotation = a != null ? a.transform.rotation : Quaternion.identity,
                anchorInTable = a != null && t != null ? t.InverseTransformPoint(a.transform.position) : Vector3.zero,
                anchorRotationInTable = a != null && t != null ? Quaternion.Inverse(t.rotation) * a.transform.rotation : Quaternion.identity,
                saves = anchors.Saves, loads = anchors.Loads, erases = anchors.Erases, rayClicks = RayClicks, mouseClicks = MouseClicks, sceneAnchors = room.AnchorDiagnostics
            };
        }
        static bool Tracked(XRNode node) => InputDevices.GetDeviceAtXRNode(node).TryGetFeatureValue(UnityEngine.XR.CommonUsages.isTracked, out bool value) && value;
        void WriteObservation()
        {
            if (observationPath == null) return;
            try { Directory.CreateDirectory(Path.GetDirectoryName(observationPath)); File.WriteAllText(observationPath, JsonUtility.ToJson(Snapshot(), true)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException e) { Debug.LogWarning(e.Message); observationPath = null; }
        }
        void OnDestroy()
        {
            if (room != null) room.Changed -= RoomChanged;
            if (anchors != null) anchors.Changed -= AnchorChanged;
            if (passthrough != null) passthrough.passthroughLayerResumed.RemoveListener(PassthroughResumed);
            foreach (var material in materials) if (material != null) Destroy(material);
        }
    }
    public sealed class Lab6UiClick : MonoBehaviour, IPointerDownHandler, IPointerClickHandler
    {
        public Lab6Experience owner;
        bool acceptedDown;
        public void OnPointerDown(PointerEventData data)
        {
            // Button.onClick may synchronously start a save and disable the button
            // before this component receives OnPointerClick.
            acceptedDown = GetComponent<Button>().IsInteractable() && data.button == PointerEventData.InputButton.Left;
        }
        public void OnPointerClick(PointerEventData data)
        {
            if (!acceptedDown) return;
            acceptedDown = false;
            if (data is TrackedDeviceEventData) ++owner.RayClicks; else ++owner.MouseClicks;
        }
    }
}
