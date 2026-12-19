using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR;
using UnityEngine.XR.Management;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.UI;
using CommonUsages = UnityEngine.XR.CommonUsages;

namespace VRLabs
{
    // Passive observer. Does not inject device input or invoke UI controls.
    public sealed class Lab3UiDiagnostics : MonoBehaviour
    {
        public Lab3Panel panel;
        public Lab3UiCoordinator coordinator;
        public Lab3InfoCards cards;
        public int rayClicks, pokeClicks, mouseClicks, drags;
        public string lastControl = "";
        private string output;
        private float nextWrite;
        private readonly InputHistory menuHistory = new InputHistory();
        private readonly Dictionary<XRRayInteractor, InputHistory> rayHistory = new Dictionary<XRRayInteractor, InputHistory>();
        private readonly RawHandSnapshot leftRaw = new RawHandSnapshot();
        private readonly RawHandSnapshot rightRaw = new RawHandSnapshot();
        private string[] deviceLayouts = Array.Empty<string>();
        private sealed class InputHistory
        {
            public bool everPressed, previous;
            public int pressEdges;
            public void Observe(bool pressed)
            {
                everPressed |= pressed;
                if (pressed && !previous) ++pressEdges;
                previous = pressed;
            }
        }
        [Serializable] public sealed class ActionSnapshot
        {
            public string name, phase, activeControl, readError;
            public bool exists, enabled, pressed, everPressed;
            public int controlCount, pressEdges;
            public float value;
            public string[] controlPaths;
        }
        [Serializable] public sealed class RawHandSnapshot
        {
            public string deviceName;
            public bool valid, triggerButton, primaryButton, menuButton;
            public bool everTrigger, everPrimary, everMenu;
            public float trigger;
        }
        [Serializable] public sealed class RaySnapshot
        {
            public string name, uiHit, pressSource;
            public bool active, uiEnabled, readerPressed, hasUiHit, positionActionEnabled, rotationActionEnabled;
            public int positionControlCount, rotationControlCount;
            public Vector3 position, forward, positionActionValue;
            public Quaternion rotationActionValue;
            public float uiHitDistance;
            public ActionSnapshot press;
        }
        [Serializable] public sealed class Snapshot
        {
            public string utc, scope, lastControl, stage;
            public bool editor, openXRActive, headTracked, leftTracked, rightTracked, panelOpen;
            public bool hardwareValidated = false;
            public int rayClicks, pokeClicks, mouseClicks, drags, menuOpens, cardsShown;
            public Lab3Counters formEvents;
            public Lab3Result result;
            public int ramCapacityGb;
            public ActionSnapshot menu;
            public RaySnapshot[] uiRays;
            public RawHandSnapshot leftRaw, rightRaw;
            public string[] inputSystemDevices;
        }

        void Start()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "--lab3-observe");
            if (i >= 0 && i + 1 < args.Length && Path.IsPathRooted(args[i + 1])) output = args[i + 1];
        }
        void Update()
        {
            if (output != null) SampleInputHistory();
            if (Time.unscaledTime < nextWrite) return;
            nextWrite = Time.unscaledTime + 1;
            foreach (var control in FindObjectsByType<Selectable>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var probe = control.GetComponent<Lab3UiEventProbe>();
                if (probe == null) probe = control.gameObject.AddComponent<Lab3UiEventProbe>();
                probe.observer = this;
            }
            if (output == null) return;
            var s = new Snapshot {
                utc = DateTime.UtcNow.ToString("o"), editor = Application.isEditor,
                scope = "Passive UI events from this session; automated fixture is separate; physical headset not tested",
                openXRActive = XRGeneralSettings.Instance != null && XRGeneralSettings.Instance.Manager != null && XRGeneralSettings.Instance.Manager.activeLoader != null,
                headTracked = Tracked(XRNode.Head), leftTracked = Tracked(XRNode.LeftHand), rightTracked = Tracked(XRNode.RightHand),
                panelOpen = panel.IsOpen, rayClicks = rayClicks, pokeClicks = pokeClicks, mouseClicks = mouseClicks,
                drags = drags, menuOpens = coordinator.menuOpenCount, cardsShown = cards.shownCount,
                lastControl = lastControl, stage = panel.State.Stage.ToString(), formEvents = panel.State.Counters,
                result = panel.State.LastResult, ramCapacityGb = panel.State.RamCapacityGb,
                menu = DescribeAction(coordinator.MenuAction != null ? coordinator.MenuAction.action : null, menuHistory),
                uiRays = DescribeRays(), leftRaw = leftRaw, rightRaw = rightRaw,
                inputSystemDevices = deviceLayouts
            };
            try { Directory.CreateDirectory(Path.GetDirectoryName(output)); File.WriteAllText(output, JsonUtility.ToJson(s, true)); }
            catch (IOException e) { Debug.LogWarning("Lab3 observation write: " + e.Message); }
        }
        void SampleInputHistory()
        {
            var action = coordinator != null && coordinator.MenuAction != null ? coordinator.MenuAction.action : null;
            menuHistory.Observe(action != null && action.IsPressed());
            if (coordinator != null && coordinator.UiRays != null)
                foreach (var ray in coordinator.UiRays)
                {
                    if (ray == null) continue;
                    if (!rayHistory.TryGetValue(ray, out var history))
                        rayHistory[ray] = history = new InputHistory();
                    history.Observe(ray.uiPressInput != null && ray.uiPressInput.ReadIsPerformed());
                }
            ReadRawHand(XRNode.LeftHand, leftRaw);
            ReadRawHand(XRNode.RightHand, rightRaw);
            if (deviceLayouts.Length == 0 && (leftRaw.valid || rightRaw.valid))
            {
                var descriptions = new List<string>();
                foreach (var device in InputSystem.devices)
                    if (device is XRController || device is XRHMD)
                        descriptions.Add(device.name + " | layout=" + device.layout + " | usages=" + string.Join(",", device.usages));
                deviceLayouts = descriptions.ToArray();
                if (deviceLayouts.Length > 0) Debug.Log("LAB3_INPUT_DEVICES: " + string.Join("; ", deviceLayouts));
            }
        }
        static void ReadRawHand(XRNode node, RawHandSnapshot target)
        {
            var device = InputDevices.GetDeviceAtXRNode(node);
            target.valid = device.isValid;
            target.deviceName = device.name;
            target.triggerButton = device.TryGetFeatureValue(CommonUsages.triggerButton, out bool trigger) && trigger;
            target.primaryButton = device.TryGetFeatureValue(CommonUsages.primaryButton, out bool primary) && primary;
            target.menuButton = device.TryGetFeatureValue(CommonUsages.menuButton, out bool menu) && menu;
            device.TryGetFeatureValue(CommonUsages.trigger, out target.trigger);
            target.everTrigger |= target.triggerButton;
            target.everPrimary |= target.primaryButton;
            target.everMenu |= target.menuButton;
        }
        static ActionSnapshot DescribeAction(InputAction action, InputHistory history)
        {
            var result = new ActionSnapshot { exists = action != null, everPressed = history.everPressed, pressEdges = history.pressEdges };
            if (action == null) return result;
            result.name = action.actionMap?.name + "/" + action.name;
            result.enabled = action.enabled;
            result.phase = action.phase.ToString();
            result.pressed = action.IsPressed();
            result.activeControl = action.activeControl?.path ?? "";
            result.controlCount = action.controls.Count;
            var paths = new List<string>();
            foreach (var control in action.controls) paths.Add(control.path);
            result.controlPaths = paths.ToArray();
            try { result.value = action.ReadValue<float>(); }
            catch (InvalidOperationException exception) { result.readError = exception.Message; }
            return result;
        }
        RaySnapshot[] DescribeRays()
        {
            var results = new List<RaySnapshot>();
            if (coordinator.UiRays == null) return results.ToArray();
            foreach (var ray in coordinator.UiRays)
            {
                if (ray == null) continue;
                var origin = ray.rayOriginTransform != null ? ray.rayOriginTransform : ray.transform;
                rayHistory.TryGetValue(ray, out var history);
                var reference = ray.uiPressInput?.inputActionReferencePerformed;
                var result = new RaySnapshot {
                    name = ray.name, active = ray.isActiveAndEnabled, uiEnabled = ray.enableUIInteraction,
                    position = origin.position, forward = origin.forward,
                    pressSource = ray.uiPressInput?.inputSourceMode.ToString(),
                    readerPressed = ray.uiPressInput != null && ray.uiPressInput.ReadIsPerformed(),
                    press = DescribeAction(reference != null ? reference.action : null, history ?? new InputHistory())
                };
                result.hasUiHit = ray.TryGetCurrentUIRaycastResult(out var hit);
                result.uiHit = result.hasUiHit && hit.gameObject != null ? hit.gameObject.name : "";
                result.uiHitDistance = result.hasUiHit ? hit.distance : 0f;
                var driver = ray.GetComponent<TrackedPoseDriver>();
                if (driver != null)
                {
                    var position = driver.positionInput.action;
                    var rotation = driver.rotationInput.action;
                    if (position != null)
                    {
                        result.positionActionEnabled = position.enabled;
                        result.positionControlCount = position.controls.Count;
                        result.positionActionValue = position.ReadValue<Vector3>();
                    }
                    if (rotation != null)
                    {
                        result.rotationActionEnabled = rotation.enabled;
                        result.rotationControlCount = rotation.controls.Count;
                        result.rotationActionValue = rotation.ReadValue<Quaternion>();
                    }
                }
                results.Add(result);
            }
            return results.ToArray();
        }
        static bool Tracked(XRNode node) { var d = InputDevices.GetDeviceAtXRNode(node); return d.isValid && d.TryGetFeatureValue(CommonUsages.isTracked, out bool t) && t; }
        public void Click(PointerEventData data, string name)
        {
            var device = data as TrackedDeviceEventData;
            if (device?.interactor is XRPokeInteractor) ++pokeClicks;
            else if (device?.interactor is XRRayInteractor) ++rayClicks;
            else ++mouseClicks;
            lastControl = name;
        }
    }
}
