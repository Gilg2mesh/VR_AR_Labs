using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace VRLabs
{
    public sealed class Lab4Progress : MonoBehaviour
    {
        public Lab4HandDriver left, right;
        public Lab4XRBootstrap bootstrap;
        public Lab4PhysicalControl button, toggle, slider;
        public Lab2Part ram;
        public Lab2RamSocket socket;
        public TextMesh statusText;
        public int GrabCount { get; private set; }
        public int InstallCount { get; private set; }
        public int RemoveCount { get; private set; }
        public bool SliderMoved { get; private set; }
        public bool Completed { get; private set; }
        public string LastEvent { get; private set; } = "Оберіть Hand для обох рук у Meta XR Simulator";
        public string ResultPath => Path.Combine(Application.persistentDataPath, "Lab4", "result.json");
        string observationPath;
        float nextUpdate, startTime;
        bool resultSaved;
        [NonSerialized] bool acceptingEvents;
        [NonSerialized] SelectEnterEvent grabEntered, socketEntered;
        [NonSerialized] SelectExitEvent socketExited;
        [NonSerialized] Lab4PhysicalControl subscribedButton, subscribedToggle, subscribedSlider;

        [Serializable] public sealed class Snapshot
        {
            public string utc, source, lastEvent, scene;
            public bool editor, hardwareValidated, programmaticJointFixture, openXR, handSubsystemRunning;
            public bool leftTracked, rightTracked, leftPinch, rightPinch, leftPoint, rightPoint;
            public int leftJoints, rightJoints, leftPinches, rightPinches;
            public float leftPinchDistance, rightPinchDistance;
            public Vector3 leftIndex, rightIndex, leftWrist, rightWrist;
            public int grabs, installations, removals, buttonPresses, toggleActivations, sliderInteractions;
            public bool powerIsolated, sliderMoved, socketOccupied, completed;
            public float sliderValue, durationSeconds;
        }
        void Start()
        {
            startTime = Time.realtimeSinceStartup;
            var args = Environment.GetCommandLineArgs(); int i = Array.IndexOf(args, "--lab4-observe");
            if (i >= 0 && i + 1 < args.Length && Path.IsPathFullyQualified(args[i + 1])) observationPath = args[i + 1];
        }
        void OnEnable()
        {
            Unsubscribe();
            // Retain the managed events so teardown never has to query a destroyed component.
            var grab = ram ? ram.Grab : null;
            if (grab) { grabEntered = grab.selectEntered; grabEntered.AddListener(Grabbed); }
            if (socket)
            {
                socketEntered = socket.selectEntered; socketEntered.AddListener(Installed);
                socketExited = socket.selectExited; socketExited.AddListener(Removed);
            }
            subscribedButton = button; subscribedToggle = toggle; subscribedSlider = slider;
            if (subscribedButton) subscribedButton.Changed += ControlChanged;
            if (subscribedToggle) subscribedToggle.Changed += ControlChanged;
            if (subscribedSlider) subscribedSlider.Changed += ControlChanged;
            acceptingEvents = true;
        }
        void Grabbed(SelectEnterEventArgs e)
        {
            if (!acceptingEvents || !this || !isActiveAndEnabled || !ram || e == null || e.interactorObject is XRSocketInteractor) return;
            ++GrabCount; LastEvent = "RAM захоплено щипком";
        }
        void Installed(SelectEnterEventArgs e)
        {
            if (!acceptingEvents || !this || !isActiveAndEnabled || !socket || e == null) return;
            ++InstallCount; LastEvent = "RAM встановлено — індикатор зелений";
        }
        void Removed(SelectExitEventArgs e)
        {
            if (!acceptingEvents || !this || !isActiveAndEnabled || !socket || e == null || e.isCanceled) return;
            ++RemoveCount; LastEvent = "RAM вийнято зі слота";
        }
        void ControlChanged(Lab4PhysicalControl c)
        {
            if (!acceptingEvents || !this || !isActiveAndEnabled || !c) return;
            if (c == slider && Mathf.Abs(slider.SliderValue - .5f) > .2f) SliderMoved = true;
            LastEvent = c == button ? "Об'ємну кнопку натиснуто пальцем" : c == toggle ? "Тумблер перемкнуто пальцем" : "Повзунок пересунуто пальцем";
        }
        void Update()
        {
            if (!left || !right || !bootstrap || !button || !toggle || !slider || !ram || !socket)
            {
                Completed = false;
                return;
            }
            if (Time.unscaledTime < nextUpdate) return;
            nextUpdate = Time.unscaledTime + .25f;
            Completed = button.ActivationCount > 0 && toggle.ToggleValue && SliderMoved && InstallCount >= 2 && RemoveCount >= 1 && socket.IsOccupied;
            if (Completed && !resultSaved && !Lab4HandDriver.TestMode)
            {
                try { Save(ResultPath, Capture()); resultSaved = true; }
                catch (Exception e) { LastEvent = "Не вдалося зберегти результат: " + e.Message; }
            }
            if (!string.IsNullOrEmpty(observationPath))
            {
                try { Save(observationPath, Capture()); }
                catch (IOException) { /* A reader can briefly hold the snapshot; retry next update. */ }
                catch (Exception e) { Debug.LogWarning("LAB4_OBSERVATION: " + e.Message); observationPath = null; }
            }
            if (!statusText) return;
            string tracking = left.TrackingValid || right.TrackingValid ?
                "Суглоби рук: L " + left.ValidJointCount + "/26 | R " + right.ValidJointCount + "/26" : bootstrap.Status + " — увімкніть Hands";
            statusText.text = "ЛР4 / ВЗАЄМОДІЯ РУКАМИ\n" + tracking +
                "\nКнопка: " + button.ActivationCount + " | Живлення: " + (toggle.ToggleValue ? "ВИМКНЕНО" : "не підтверджено") + " | Повзунок: " + Mathf.RoundToInt(slider.SliderValue * 100) + "%" +
                "\nЩипки RAM: " + GrabCount + " | Встановлення: " + InstallCount + " | Виймання: " + RemoveCount +
                "\n" + (Completed ? "УСІ ЕТАПИ ВИКОНАНО" : "Натисніть, перемкніть, пересуньте. RAM: встановіть → вийміть → встановіть.") +
                "\n" + LastEvent;
            statusText.transform.localScale = Vector3.one;
            var textRenderer = statusText.GetComponent<Renderer>();
            if (!textRenderer) return;
            var size = textRenderer.bounds.size;
            statusText.transform.localScale = Vector3.one * Mathf.Min(1, 2.9f / Mathf.Max(.001f, size.x), .57f / Mathf.Max(.001f, size.y));
        }
        public Snapshot Capture() => new Snapshot {
            utc = DateTime.UtcNow.ToString("O"), source = left ? left.Source : right ? right.Source : "Unavailable", scene = this ? gameObject.scene.path : "",
            editor = Application.isEditor, hardwareValidated = false, programmaticJointFixture = Lab4HandDriver.TestMode,
            openXR = bootstrap && bootstrap.Ready, handSubsystemRunning = left && left.Subsystem != null && left.Subsystem.running,
            leftTracked = left && left.TrackingValid, rightTracked = right && right.TrackingValid, leftJoints = left ? left.ValidJointCount : 0, rightJoints = right ? right.ValidJointCount : 0,
            leftPinch = left && left.IsPinching, rightPinch = right && right.IsPinching, leftPoint = left && left.IndexExtended, rightPoint = right && right.IndexExtended,
            leftPinches = left ? left.PinchCount : 0, rightPinches = right ? right.PinchCount : 0, leftPinchDistance = left ? left.PinchDistance : 0, rightPinchDistance = right ? right.PinchDistance : 0,
            leftIndex = left ? left.IndexTipPosition : Vector3.zero, rightIndex = right ? right.IndexTipPosition : Vector3.zero, leftWrist = left ? left.WristPosition : Vector3.zero, rightWrist = right ? right.WristPosition : Vector3.zero,
            grabs = GrabCount, installations = InstallCount, removals = RemoveCount, buttonPresses = button ? button.ActivationCount : 0,
            toggleActivations = toggle ? toggle.ActivationCount : 0, sliderInteractions = slider ? slider.ActivationCount : 0, powerIsolated = toggle && toggle.ToggleValue,
            sliderMoved = SliderMoved, sliderValue = slider ? slider.SliderValue : 0, socketOccupied = socket && socket.IsOccupied,
            completed = Completed, durationSeconds = Time.realtimeSinceStartup - startTime, lastEvent = LastEvent };
        static void Save(string path, Snapshot data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path + ".tmp", JsonUtility.ToJson(data, true));
            if (File.Exists(path)) File.Replace(path + ".tmp", path, null);
            else File.Move(path + ".tmp", path);
        }
        void Unsubscribe()
        {
            acceptingEvents = false;
            grabEntered?.RemoveListener(Grabbed); grabEntered = null;
            socketEntered?.RemoveListener(Installed); socketEntered = null;
            socketExited?.RemoveListener(Removed); socketExited = null;
            if (subscribedButton) subscribedButton.Changed -= ControlChanged;
            if (subscribedToggle) subscribedToggle.Changed -= ControlChanged;
            if (subscribedSlider) subscribedSlider.Changed -= ControlChanged;
            subscribedButton = null; subscribedToggle = null; subscribedSlider = null;
        }
        void OnDisable() { Unsubscribe(); }
        void OnDestroy() { Unsubscribe(); }
    }
}
