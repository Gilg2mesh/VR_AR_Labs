using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Management;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace VRLabs
{
    public sealed class Lab5Dashboard : MonoBehaviour
    {
        public Lab3Panel panel;
        public Lab5NetworkClient client;
        public Canvas Canvas { get; private set; }
        public Button RefreshButton { get; private set; }
        public Button RetryButton { get; private set; }
        public Button WizardButton { get; private set; }
        public Text SensorText { get; private set; }
        public Text GetStatusText { get; private set; }
        public Text PostStatusText { get; private set; }
        public Text ReceiptText { get; private set; }
        public bool NetworkVisible => networkMode && panel != null && panel.IsOpen;
        bool networkMode = true;
        string lastCompletedId;
        Font font;
        string observationPath;
        float nextObservation;
        static readonly Color Ink = new Color32(13, 22, 34, 255);
        static readonly Color Card = new Color32(23, 37, 53, 255);
        static readonly Color Cyan = new Color32(73, 211, 232, 255);
        static readonly Color Muted = new Color32(166, 186, 207, 255);
        static readonly Color White = new Color32(237, 244, 251, 255);

        IEnumerator Start()
        {
            panel.EnsureBuilt();
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var go = new GameObject("Lab5 Network World Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            go.transform.SetParent(transform, false);
            var root = go.GetComponent<RectTransform>();
            root.sizeDelta = new Vector2(1000, 700);
            root.localScale = Vector3.one * .00115f;
            Canvas = go.GetComponent<Canvas>();
            Canvas.renderMode = RenderMode.WorldSpace; Canvas.worldCamera = panel.userCamera; Canvas.sortingOrder = 21;
            var raycaster = go.AddComponent<TrackedDeviceGraphicRaycaster>();
            raycaster.checkFor3DOcclusion = true; raycaster.checkFor2DOcclusion = false;
            go.AddComponent<GraphicRaycaster>();
            Box("Background", root, 0, 0, 1000, 700, Ink);
            Box("Header", root, 0, 0, 1000, 88, Card);
            Box("Accent", root, 0, 0, 6, 700, Cyan);
            Label("Title", root, "Стан майстерні", 28, 13, 830, 36, 29, White);
            Label("Subtitle", root, "ЛР5  /  ДАНІ ДАТЧИКІВ І РЕЗУЛЬТАТ НАВЧАННЯ", 28, 53, 880, 25, 17, Muted);
            ButtonAt("Close", root, "×", 932, 20, 44, 44, () => panel.SetOpen(false));
            Box("SensorCard", root, 24, 108, 952, 208, Card);
            Label("SensorTitle", root, "ПОТОЧНІ ПОКАЗНИКИ", 44, 123, 800, 27, 20, Cyan);
            SensorText = Label("Sensors", root, "Очікуємо перші дані…", 44, 160, 900, 94, 27, White);
            GetStatusText = Label("GetStatus", root, "", 44, 263, 900, 43, 17, Muted);
            Box("ReportCard", root, 24, 332, 952, 226, Card);
            Label("ReportTitle", root, "РЕЗУЛЬТАТ ВПРАВИ", 44, 347, 900, 27, 20, Cyan);
            PostStatusText = Label("PostStatus", root, "", 44, 383, 900, 49, 19, White);
            ReceiptText = Label("Receipt", root, "", 44, 441, 900, 104, 17, Muted);
            Label("Hint", root, "Пройдіть майстер: звіт надішлеться автоматично.\nПоказники оновлюються кожні 15 секунд; це навчальні датчики локального сервера.", 28, 576, 940, 50, 17, Muted);
            RefreshButton = ButtonAt("RefreshSensors", root, "Оновити показники", 28, 642, 270, 42, () => client.RefreshSensors());
            RetryButton = ButtonAt("RetryReport", root, "Повторити відправлення", 314, 642, 320, 42, () => client.RetrySubmission());
            WizardButton = ButtonAt("OpenWizard", root, "Відкрити майстер →", 650, 642, 322, 42, ShowWizard);
            ButtonAt("ShowNetworkDashboard", panel.Canvas.transform, "Датчики", 752, 20, 164, 44, ShowNetwork);
            var subtitle = panel.Canvas.transform.Find("Subtitle")?.GetComponent<Text>();
            if (subtitle != null) subtitle.text = "ЛР5 / МАЙСТЕР ПІДГОТОВКИ RAM ТА ВІДПРАВЛЕННЯ ЗВІТУ";
            client.Changed += Refresh;
            panel.State.Changed += WizardChanged;
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "--lab5-observe");
            if (i >= 0 && i + 1 < args.Length && Path.IsPathFullyQualified(args[i + 1])) observationPath = args[i + 1];
            Refresh();
            if (!Array.Exists(args, a => a == "--lab5-self-test")) yield return new WaitForSecondsRealtime(2);
            panel.SetOpen(true);
        }

        void OnDestroy()
        {
            if (client != null) client.Changed -= Refresh;
            if (panel != null && panel.State != null) panel.State.Changed -= WizardChanged;
        }
        public void ShowNetwork() { networkMode = true; panel.SetOpen(true); Refresh(); }
        public void ShowWizard() { networkMode = false; panel.SetOpen(true); panel.Canvas.gameObject.SetActive(true); }
        void WizardChanged()
        {
            if (panel.State.Stage == Lab3Stage.Result && panel.State.LastResult != null && panel.State.LastResult.id != lastCompletedId)
            { lastCompletedId = panel.State.LastResult.id; ShowNetwork(); }
            Refresh();
        }
        void LateUpdate()
        {
            if (Canvas == null || panel.Canvas == null) return;
            Canvas.transform.SetPositionAndRotation(panel.Canvas.transform.position, panel.Canvas.transform.rotation);
            Canvas.gameObject.SetActive(NetworkVisible);
            panel.Canvas.gameObject.SetActive(panel.IsOpen && !networkMode);
            if (observationPath != null && Time.unscaledTime >= nextObservation)
            { nextObservation = Time.unscaledTime + .5f; WriteObservation(); }
        }
        public void Refresh()
        {
            if (SensorText == null) return;
            var s = client.Sensors;
            SensorText.text = s == null ? "Температура: —     Вологість: —\nНапруга: —" :
                $"Температура: {s.temperatureC:F1} °C      Вологість: {s.humidityPercent:F1}%\nНапруга: {s.voltageV:F2} В";
            GetStatusText.text = client.GetMessage + (s == null ? "" : $"\n{(client.GetState == Lab5RequestState.Error ? "Останні підтверджені дані · " : "")}Вимір #{s.sequence} · {s.serverUtc}");
            GetStatusText.color = StatusColor(client.GetState);
            PostStatusText.text = client.PostMessage;
            PostStatusText.color = StatusColor(client.PostState);
            var r = client.Receipt;
            var completed = panel.State.Stage == Lab3Stage.Result ? panel.State.LastResult : null;
            ReceiptText.text = completed == null ? "Спершу заповніть ім’я, підтвердження та два запитання майстра." :
                $"Учасник: {completed.participantName} · RAM: {completed.ramCapacityGb} ГБ\nЧас: {completed.durationSeconds:F1} с · Помилки: {completed.errors}\nСеанс: {completed.id}";
            if (r != null && completed != null && r.sessionId == completed.id) ReceiptText.text += $"\nКвитанція сервера: {r.receiptId}";
            RefreshButton.interactable = client.GetState != Lab5RequestState.Loading;
            RetryButton.interactable = client.QueueCount > 0 && client.PostState != Lab5RequestState.Loading;
        }
        static Color StatusColor(Lab5RequestState state) => state == Lab5RequestState.Error ? new Color32(255, 177, 122, 255) : state == Lab5RequestState.Success ? new Color32(126, 229, 167, 255) : Muted;

        [Serializable] public sealed class Observation
        {
            public string utc, source, getState, postState, getMessage, postMessage;
            public bool editor, automatedUi, openXRActive, headTracked, leftTracked, rightTracked, dashboardVisible;
            public int getAttempts, postAttempts, getSuccesses, postSuccesses, queueCount, rayClicks, mouseClicks;
            public Lab5SensorData sensors;
            public Lab5SessionReceipt receipt;
            public Lab3Result wizardResult;
        }
        public Observation Snapshot()
        {
            var probe = FindFirstObjectByType<Lab3UiDiagnostics>();
            return new Observation {
                utc = DateTime.UtcNow.ToString("O"), source = "UnityWebRequest HTTP to configured server",
                editor = Application.isEditor, automatedUi = Array.IndexOf(Environment.GetCommandLineArgs(), "--lab5-self-test") >= 0,
                openXRActive = XRGeneralSettings.Instance != null && XRGeneralSettings.Instance.Manager.activeLoader != null,
                headTracked = Tracked(XRNode.Head), leftTracked = Tracked(XRNode.LeftHand), rightTracked = Tracked(XRNode.RightHand),
                dashboardVisible = NetworkVisible, getState = client.GetState.ToString(), postState = client.PostState.ToString(),
                getMessage = client.GetMessage, postMessage = client.PostMessage,
                getAttempts = client.GetAttempts, postAttempts = client.PostAttempts, getSuccesses = client.GetSuccesses, postSuccesses = client.PostSuccesses,
                queueCount = client.QueueCount, sensors = client.Sensors, receipt = client.Receipt,
                wizardResult = panel.State.LastResult, rayClicks = probe != null ? probe.rayClicks : 0, mouseClicks = probe != null ? probe.mouseClicks : 0
            };
        }
        static bool Tracked(XRNode node) => InputDevices.GetDeviceAtXRNode(node).TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked;
        void WriteObservation()
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(observationPath)); File.WriteAllText(observationPath, JsonUtility.ToJson(Snapshot(), true)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException e) { Debug.LogWarning("Lab5 observation: " + e.Message); observationPath = null; }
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
            t.font = font; t.fontSize = size; t.color = color; t.text = text; t.raycastTarget = false;
            t.supportRichText = false; t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Truncate;
            return t;
        }
        Button ButtonAt(string name, Transform parent, string title, float x, float y, float w, float h, UnityEngine.Events.UnityAction action)
        {
            var bg = Box(name, parent, x, y, w, h, new Color32(38, 69, 87, 255));
            var b = bg.gameObject.AddComponent<Button>(); b.targetGraphic = bg; b.navigation = new Navigation { mode = Navigation.Mode.None };
            b.onClick.AddListener(action);
            Label("Label", bg.transform, title, 5, 0, w - 10, h, 18, White).alignment = TextAnchor.MiddleCenter;
            return b;
        }
    }
}
