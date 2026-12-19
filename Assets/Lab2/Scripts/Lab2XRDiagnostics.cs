using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Management;

namespace VRLabs
{
    /// <summary>Opt-in observations of the active XR runtime. It never injects input or moves a device.</summary>
    public sealed class Lab2XRDiagnostics : MonoBehaviour
    {
        [Serializable]
        public sealed class DeviceObservation
        {
            public string node;
            public string name = "";
            public string manufacturer = "";
            public bool valid;
            public bool tracked;
            public bool positionAvailable;
            public bool rotationAvailable;
            public bool trackingStateAvailable;
            public string trackingState = "None";
            public int trackedPoseSamples;
            public Vector3 position;
            public Quaternion rotation = Quaternion.identity;
            public Vector3 firstPosition;
            public Vector3 positionMin;
            public Vector3 positionMax;
            public Vector3 positionDelta;
            public float maxPositionDeltaMeters;
            public float maxRotationDeltaDegrees;
            public bool gripAvailable;
            public bool triggerAvailable;
            public bool gripPressed;
            public bool triggerPressed;
            public bool gripEverPressed;
            public bool triggerEverPressed;

            [NonSerialized] public Quaternion firstRotation = Quaternion.identity;
            [NonSerialized] public bool hasFirstRotation;
        }

        [Serializable]
        public sealed class ProgressObservation
        {
            public bool available;
            public int grabs;
            public int throws;
            public int socketInstallations;
            public int teleports;
            public int collisions;
        }

        [Serializable]
        public sealed class Observation
        {
            public string utc;
            public string unityVersion;
            public bool editor;
            public float elapsedSeconds;
            public int sampledFrames;
            public string activeLoader = "";
            public bool displayRunning;
            public bool runtimeValidated;
            public bool hardwareValidated = false;
            public string validationScope = "Observed Unity XR display and three tracked devices; no injected input. Physical hardware and complete interaction workflow are not certified.";
            public DeviceObservation head = new DeviceObservation { node = "Head" };
            public DeviceObservation left = new DeviceObservation { node = "LeftHand" };
            public DeviceObservation right = new DeviceObservation { node = "RightHand" };
            public ProgressObservation progress = new ProgressObservation();
            public string capturePath = "";
            public bool captureRequested;
            public bool captureFileExists;
        }

        string outputPath;
        string capturePath;
        readonly Observation observation = new Observation();
        readonly List<XRDisplaySubsystem> displays = new List<XRDisplaySubsystem>();
        float startedAt;
        float nextWriteAt;
        bool writeFailureReported;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            var args = Environment.GetCommandLineArgs();
            var resultIndex = Array.IndexOf(args, "--lab2-xr-results");
            if (resultIndex < 0)
                return;
            if (!TryReadAbsolutePath(args, resultIndex, out var resultPath))
            {
                Debug.LogError("--lab2-xr-results requires an absolute JSON output path; XR diagnostics were not started.");
                return;
            }
            var captureIndex = Array.IndexOf(args, "--lab2-xr-capture");
            var screenshotPath = "";
            if (captureIndex >= 0 && !TryReadAbsolutePath(args, captureIndex, out screenshotPath))
            {
                Debug.LogError("--lab2-xr-capture requires an absolute PNG output path; XR diagnostics were not started.");
                return;
            }
            var monitor = new GameObject("Lab 2 XR runtime diagnostics").AddComponent<Lab2XRDiagnostics>();
            monitor.outputPath = resultPath;
            monitor.capturePath = screenshotPath;
            DontDestroyOnLoad(monitor.gameObject);
        }

        static bool TryReadAbsolutePath(string[] args, int index, out string path)
        {
            path = "";
            try
            {
                if (index + 1 >= args.Length || !Path.IsPathRooted(args[index + 1]))
                    return false;
                path = Path.GetFullPath(args[index + 1]);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        void Start()
        {
            startedAt = Time.realtimeSinceStartup;
            observation.unityVersion = Application.unityVersion;
            observation.editor = Application.isEditor;
            observation.capturePath = capturePath;
            Debug.Log("LAB2_XR_DIAGNOSTICS: observing actual XR devices; output " + outputPath);
        }

        void Update()
        {
            SampleDevice(XRNode.Head, observation.head);
            SampleDevice(XRNode.LeftHand, observation.left);
            SampleDevice(XRNode.RightHand, observation.right);
            ++observation.sampledFrames;

            displays.Clear();
            SubsystemManager.GetSubsystems(displays);
            observation.displayRunning = false;
            foreach (var display in displays)
                observation.displayRunning |= display.running;
            var manager = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
            observation.activeLoader = manager != null && manager.activeLoader != null ? manager.activeLoader.name : "";
            observation.runtimeValidated = observation.displayRunning &&
                observation.head.valid && observation.head.tracked &&
                observation.left.valid && observation.left.tracked &&
                observation.right.valid && observation.right.tracked;

            if (observation.runtimeValidated && !observation.captureRequested && !string.IsNullOrEmpty(capturePath))
                RequestCapture();
            if (Time.realtimeSinceStartup >= nextWriteAt)
            {
                nextWriteAt = Time.realtimeSinceStartup + 1f;
                WriteObservation();
            }
        }

        static void SampleDevice(XRNode node, DeviceObservation sample)
        {
            var device = InputDevices.GetDeviceAtXRNode(node);
            sample.valid = device.isValid;
            sample.name = device.isValid ? device.name ?? "" : "";
            sample.manufacturer = device.isValid ? device.manufacturer ?? "" : "";
            sample.tracked = device.TryGetFeatureValue(CommonUsages.isTracked, out var isTracked) && isTracked;
            sample.trackingStateAvailable = device.TryGetFeatureValue(CommonUsages.trackingState, out var trackingState);
            sample.trackingState = sample.trackingStateAvailable ? trackingState.ToString() : "Unavailable";

            sample.positionAvailable = device.TryGetFeatureValue(CommonUsages.devicePosition, out var position);
            sample.rotationAvailable = device.TryGetFeatureValue(CommonUsages.deviceRotation, out var rotation);
            if (node == XRNode.Head)
            {
                if (device.TryGetFeatureValue(CommonUsages.centerEyePosition, out var eyePosition))
                {
                    position = eyePosition;
                    sample.positionAvailable = true;
                }
                if (device.TryGetFeatureValue(CommonUsages.centerEyeRotation, out var eyeRotation))
                {
                    rotation = eyeRotation;
                    sample.rotationAvailable = true;
                }
            }
            if (sample.positionAvailable)
                sample.position = position;
            if (sample.rotationAvailable)
                sample.rotation = rotation;
            if (sample.tracked && sample.positionAvailable)
            {
                if (sample.trackedPoseSamples == 0)
                    sample.firstPosition = sample.positionMin = sample.positionMax = position;
                ++sample.trackedPoseSamples;
                sample.positionMin = Vector3.Min(sample.positionMin, position);
                sample.positionMax = Vector3.Max(sample.positionMax, position);
                sample.positionDelta = position - sample.firstPosition;
                sample.maxPositionDeltaMeters = Mathf.Max(sample.maxPositionDeltaMeters, sample.positionDelta.magnitude);
            }
            if (sample.tracked && sample.rotationAvailable)
            {
                if (!sample.hasFirstRotation)
                {
                    sample.firstRotation = rotation;
                    sample.hasFirstRotation = true;
                }
                sample.maxRotationDeltaDegrees = Mathf.Max(sample.maxRotationDeltaDegrees,
                    Quaternion.Angle(sample.firstRotation, rotation));
            }
            sample.gripAvailable = ReadButton(device, CommonUsages.gripButton, CommonUsages.grip, out var grip);
            sample.triggerAvailable = ReadButton(device, CommonUsages.triggerButton, CommonUsages.trigger, out var trigger);
            sample.gripPressed = grip;
            sample.triggerPressed = trigger;
            sample.gripEverPressed |= grip;
            sample.triggerEverPressed |= trigger;
        }

        static bool ReadButton(InputDevice device, InputFeatureUsage<bool> buttonUsage,
            InputFeatureUsage<float> axisUsage, out bool pressed)
        {
            if (device.TryGetFeatureValue(buttonUsage, out pressed))
                return true;
            if (device.TryGetFeatureValue(axisUsage, out var axis))
            {
                pressed = axis >= 0.5f;
                return true;
            }
            pressed = false;
            return false;
        }

        void RequestCapture()
        {
            observation.captureRequested = true;
            try
            {
                EnsureDirectory(capturePath);
                ScreenCapture.CaptureScreenshot(capturePath);
            }
            catch (Exception exception)
            {
                Debug.LogError("LAB2_XR_DIAGNOSTICS: screenshot could not be requested: " + exception.Message);
            }
        }

        void WriteObservation()
        {
            observation.utc = DateTime.UtcNow.ToString("O");
            observation.elapsedSeconds = Time.realtimeSinceStartup - startedAt;
            observation.captureFileExists = !string.IsNullOrEmpty(capturePath) && File.Exists(capturePath);
            var progress = Lab2Progress.Instance;
            observation.progress.available = progress != null;
            if (progress != null)
            {
                observation.progress.grabs = progress.grabCount;
                observation.progress.throws = progress.throwCount;
                observation.progress.socketInstallations = progress.socketCount;
                observation.progress.teleports = progress.teleportCount;
                observation.progress.collisions = progress.collisionCount;
            }
            try
            {
                EnsureDirectory(outputPath);
                File.WriteAllText(outputPath, JsonUtility.ToJson(observation, true));
                writeFailureReported = false;
            }
            catch (Exception exception)
            {
                if (!writeFailureReported)
                    Debug.LogError("LAB2_XR_DIAGNOSTICS: cannot write observations: " + exception.Message);
                writeFailureReported = true;
            }
        }

        static void EnsureDirectory(string path)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
        }
    }
}
