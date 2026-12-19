using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace VRLabs
{
    /// <summary>Opt-in joint fixture; all interactions use the ordinary hand/contact/XRI pipeline.</summary>
    public sealed class Lab4SelfTest : MonoBehaviour
    {
        [Serializable]
        sealed class Result
        {
            public bool passed;
            public bool hardwareValidated = false;
            public bool metaRuntimeValidated = false;
            public string runtimeValidation = "Programmatic 26-joint poses through Lab4HandDriver.SetFixturePose; ordinary gesture, physics trigger and XRI selection callbacks. No direct control setters or SelectEnter calls. Meta runtime and physical hand tracking NOT validated.";
            public string visualCaptureScope = "Actual running Lab 4 scene with programmatic hand-joint poses and an explicitly positioned capture camera; not manual Meta or physical-device evidence.";
            public string scene;
            public int leftPinches, rightPinches, buttonEvents, toggleEvents, sliderEvents, ramGrabs;
            public bool exerciseCompleted;
            public string captureSkippedReason;
            public string[] checks, errors, screenshots;
        }

        const string FailurePrefix = "LAB4 CHECK FAIL: ";
        readonly List<string> checks = new List<string>();
        readonly List<string> errors = new List<string>();
        readonly List<string> screenshots = new List<string>();
        Lab4HandDriver left, right;
        Lab4PhysicalControl button, toggle, slider;
        Lab2Part ram;
        Lab2RamSocket socket;
        Lab4Progress progress;
        Camera captureCamera;
        string resultPath, captureDirectory, captureSkippedReason;
        bool finished;
        float startedAt, oldTimeScale;
        int oldVSync, oldFrameRate, buttonEvents, toggleEvents, sliderEvents;
        Vector3 socketHandTarget, socketHandBeforeRelease, socketRamBeforeRelease;
        readonly Vector3 parking = new Vector3(-2f, 3f, -2f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--lab4-self-test") >= 0)
                new GameObject("Lab 4 programmatic joint verification").AddComponent<Lab4SelfTest>();
        }

        IEnumerator Start()
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "--lab4-results");
            if (index < 0 || index + 1 >= args.Length || !Path.IsPathFullyQualified(args[index + 1]))
            {
                Debug.LogError("--lab4-self-test requires --lab4-results ABSOLUTE_JSON_PATH.");
                ExitProcess(2);
                yield break;
            }
            resultPath = Path.GetFullPath(args[index + 1]);
            int captureIndex = Array.IndexOf(args, "--lab4-capture-dir");
            if (captureIndex >= 0)
            {
                if (captureIndex + 1 >= args.Length || !Path.IsPathFullyQualified(args[captureIndex + 1]))
                {
                    Debug.LogError("--lab4-capture-dir requires an absolute directory.");
                    ExitProcess(2);
                    yield break;
                }
                captureDirectory = Path.GetFullPath(args[captureIndex + 1]);
            }
            startedAt = Time.realtimeSinceStartup;
            oldVSync = QualitySettings.vSyncCount;
            oldFrameRate = Application.targetFrameRate;
            oldTimeScale = Time.timeScale;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            Time.timeScale = 1f;
            Application.logMessageReceived += OnLog;

            var pending = new Stack<IEnumerator>();
            pending.Push(Run());
            while (pending.Count > 0 && !finished)
            {
                bool moved = false;
                object next = null;
                Exception failure = null;
                try
                {
                    moved = pending.Peek().MoveNext();
                    if (moved) next = pending.Peek().Current;
                }
                catch (Exception exception) { failure = exception; }
                if (failure != null) { errors.Add(failure.ToString()); break; }
                if (!moved) { pending.Pop(); continue; }
                if (next is IEnumerator nested) pending.Push(nested);
                else yield return next;
            }
            Finish();
        }

        void Update()
        {
            if (!finished && resultPath != null && Time.realtimeSinceStartup - startedAt > 120f)
            {
                errors.Add("Verification exceeded the 120-second watchdog deadline.");
                Finish();
            }
        }

        IEnumerator Run()
        {
            yield return Frames(3);
            var hands = FindObjectsByType<Lab4HandDriver>(FindObjectsSortMode.None);
            left = Array.Find(hands, h => h.leftHand);
            right = Array.Find(hands, h => !h.leftHand);
            var controls = FindObjectsByType<Lab4PhysicalControl>(FindObjectsSortMode.None);
            button = Array.Find(controls, c => c.kind == Lab4PhysicalControl.ControlKind.Button);
            toggle = Array.Find(controls, c => c.kind == Lab4PhysicalControl.ControlKind.Toggle);
            slider = Array.Find(controls, c => c.kind == Lab4PhysicalControl.ControlKind.Slider);
            ram = Array.Find(FindObjectsByType<Lab2Part>(FindObjectsSortMode.None), p => p.isRam);
            socket = FindAnyObjectByType<Lab2RamSocket>();
            progress = FindAnyObjectByType<Lab4Progress>();
            Check(left && right && button && toggle && slider, "Both joint-driven hands and all three physical controls exist");
            Check(ram && socket && socket.attachTransform, "Training RAM and a socket with an attachment pose exist");
            if (!left || !right || !button || !toggle || !slider || !ram || !socket || !socket.attachTransform)
                yield break;
            button.Changed += OnButton;
            toggle.Changed += OnToggle;
            slider.Changed += OnSlider;
            if (!string.IsNullOrEmpty(captureDirectory))
            {
                Directory.CreateDirectory(captureDirectory);
                File.WriteAllText(Path.Combine(captureDirectory, "README.txt"),
                    "Automatic capture of the actual Lab 4 scene. Programmatic joint poses exercise the real gesture, physics and XRI pipeline.\nNot evidence of Meta hand tracking or a physical headset.\n");
            }
            yield return VerifyGestures();
            yield return VerifyControls();
            yield return VerifyRam();
        }

        IEnumerator VerifyGestures()
        {
            Lost(left); Lost(right);
            yield return Frames(3);
            Check(!left.TrackingValid && !right.TrackingValid && !right.direct.enabled &&
                  !right.indexTip.GetComponent<Collider>().enabled, "No tracked hand disables grab and index-tip contact");
            PoseHand(right, parking, Quaternion.identity, 0.07f);
            yield return Frames(3);
            Check(right.TrackingValid && right.ValidJointCount == 26, "All 26 valid joints establish hand tracking");
            Check(right.IndexExtended && !right.IsPinching && right.indexTip.GetComponent<Collider>().enabled,
                "A straight open index finger enables the physical tip");
            int pinches = right.PinchCount;
            PoseHand(right, parking, Quaternion.identity, 0.02f);
            yield return Frames(3);
            Check(right.IsPinching && right.PinchCount == pinches + 1 && !right.IndexExtended,
                "Closing thumb/index to 20 mm starts one pinch and suppresses pointing");
            PoseHand(right, parking, Quaternion.identity, 0.035f);
            yield return Frames(3);
            Check(right.IsPinching && right.PinchCount == pinches + 1,
                "35 mm hysteresis keeps the same pinch without another activation");
            PoseHand(right, parking, Quaternion.identity, 0.055f);
            yield return Frames(3);
            Check(!right.IsPinching, "Opening to 55 mm releases the pinch");
            Lost(right);
            yield return Frames(3);
            Check(!right.TrackingValid && !right.IsPinching, "Tracking loss clears pinch and tracked state");
            PoseHand(right, parking, Quaternion.identity, 0.02f);
            yield return Frames(3);
            Check(right.TrackingValid && !right.IsPinching, "Tracking recovery with already closed fingers requires an open gesture first");
            PoseHand(right, parking, Quaternion.identity, 0.07f, false, 10);
            yield return Frames(3);
            Check(!right.TrackingValid && !right.direct.enabled, "An invalid required index-tip joint rejects the hand");
            PoseHand(right, parking, Quaternion.identity, 0.07f);
            yield return Frames(2);
            PoseHand(right, parking, Quaternion.identity, 0.02f);
            yield return Frames(2);
            Check(right.IsPinching, "A valid open-then-close sequence rearms pinch after tracking recovery");
            ParkBoth();
            yield return Frames(3);
        }

        IEnumerator VerifyControls()
        {
            button.ResetControl(); toggle.ResetControl(); slider.ResetControl();
            Lost(left); Lost(right);
            yield return Frames(5);
            Check(button.ActivationCount == 0 && toggle.ActivationCount == 0 && slider.ActivationCount == 0,
                "Controls remain idle without tracked hands");
            PointAt(right, button, new Vector3(0f, 0f, .025f), true);
            yield return Frames(5);
            Check(!right.IndexExtended && button.ActivationCount == 0, "A curled index/fist does not operate the button");
            ParkBoth();
            yield return Frames(3);
            button.ResetControl();
            PoseHand(right, parking, Quaternion.identity, .07f);
            yield return Frames(2);
            PoseHand(right, button.transform.TransformPoint(new Vector3(0f, 0f, .025f)), button.transform.rotation, .02f);
            yield return Frames(4);
            Check(right.IsPinching && button.ActivationCount == 0, "A pinching hand cannot click the physical button");
            ParkBoth();
            yield return Frames(3);
            Vector3 buttonRest = button.movingPart ? button.movingPart.localPosition : Vector3.zero;
            PointAt(right, button, new Vector3(0f, 0f, -.07f));
            yield return Frames(3);
            PointAt(right, button, new Vector3(0f, 0f, .005f));
            yield return Frames(4);
            Check(button.ActivationCount == 0, "Contact before the 15 mm press threshold does not activate");
            PointAt(right, button, new Vector3(0f, 0f, .025f));
            yield return Frames(5);
            Check(button.ActivationCount == 1 && button.ContactCount == 1,
                "A real index-tip trigger contact past 15 mm produces one button activation");
            Capture("02-button-pressed.png", button.transform.position + Vector3.up * .05f,
                button.transform.rotation * Quaternion.Euler(6f, -18f, 0f), 1.05f);
            PointAt(right, button, new Vector3(0f, 0f, .005f));
            yield return Frames(2);
            PointAt(right, button, new Vector3(0f, 0f, .025f));
            yield return Frames(3);
            Check(button.ActivationCount == 1, "Depth jitter inside the trigger cannot retrigger the button");
            PointAt(left, button, new Vector3(.055f, 0f, .025f));
            yield return Frames(4);
            Check(button.ActivationCount == 1 && button.ContactCount == 2, "A second hand contact does not double-activate a latched button");
            PointAt(right, button, new Vector3(0f, 0f, -.12f));
            yield return Frames(3);
            PointAt(right, button, new Vector3(0f, 0f, .025f));
            yield return Frames(3);
            Check(button.ActivationCount == 1, "One remaining hand keeps the common button latch armed");
            ParkBoth();
            yield return Frames(4);
            PointAt(right, button, new Vector3(0f, 0f, .025f));
            yield return Frames(4);
            Check(button.ActivationCount == 2, "Full withdrawal permits the next independent button press");
            button.ResetControl();
            yield return Frames(4);
            Check(button.ActivationCount == 0 && button.ContactCount == 0, "Reset during contact does not synthesize another click");
            ParkBoth();
            yield return Frames(10);
            Check(!button.movingPart || Vector3.Distance(button.movingPart.localPosition, buttonRest) < .001f,
                "The button returns to its spring resting position after withdrawal");

            PointAt(right, toggle, new Vector3(0f, 0f, .025f));
            yield return Frames(4);
            Check(toggle.ToggleValue && toggle.ActivationCount == 1 &&
                  (!toggle.indicator || toggle.indicator.sharedMaterial == toggle.activeMaterial),
                "A physical toggle press latches its value and active indicator");
            yield return Frames(5);
            Check(toggle.ToggleValue && toggle.ActivationCount == 1, "Holding the toggle finger inside cannot flip the latch again");
            ParkBoth();
            yield return Frames(3);
            PointAt(left, toggle, new Vector3(0f, 0f, .025f));
            yield return Frames(4);
            Check(!toggle.ToggleValue && toggle.ActivationCount == 2, "The other hand can switch the toggle off after complete withdrawal");
            ParkBoth();
            yield return Frames(3);

            Check(Mathf.Abs(slider.SliderValue - .5f) < .001f, "The physical slider starts at its 50 percent midpoint");
            Vector3 sliderRest = slider.movingPart ? slider.movingPart.localPosition : Vector3.zero;
            PointAt(right, slider, new Vector3(0f, 0f, .01f));
            yield return Frames(3);
            yield return Slide(right, 0f, -.5f * slider.sliderWidth);
            Check(slider.SliderValue < .02f, "Dragging the tracked index to the left endpoint produces zero");
            yield return Slide(right, -.5f * slider.sliderWidth, .5f * slider.sliderWidth);
            Check(slider.SliderValue > .98f, "Dragging the same contact to the right endpoint produces one");
            Check(slider.movingPart && slider.valueLabel && slider.valueLabel.text.Contains("100") &&
                  Mathf.Abs(slider.movingPart.localPosition.x - sliderRest.x - .5f * slider.sliderWidth) < .002f,
                "The slider handle and numeric label reflect the endpoint");
            PointAt(left, slider, new Vector3(-.4f * slider.sliderWidth, 0f, .01f));
            yield return Frames(5);
            Check(slider.SliderValue > .98f && slider.ActivationCount == 1, "The second hand cannot steal an active slider contact");
            PointAt(right, slider, new Vector3(.5f * slider.sliderWidth, 0f, -.12f));
            yield return Frames(5);
            Check(Mathf.Abs(slider.SliderValue - .1f) < .03f && slider.ActivationCount == 2,
                "The other hand gains slider ownership only after the first exits");
            float stopped = slider.SliderValue;
            Lost(left);
            yield return Frames(4);
            Check(Mathf.Abs(slider.SliderValue - stopped) < .001f, "Tracking loss cannot change the slider value");
            ParkBoth();
            yield return Frames(3);
            PointAt(right, slider, new Vector3(.5f * slider.sliderWidth, 0f, .01f));
            yield return Frames(4);
            Capture("03-slider-endpoint.png", slider.transform.position + Vector3.up * .05f,
                slider.transform.rotation * Quaternion.Euler(6f, -18f, 0f), 1.05f);
            ParkBoth();
            yield return Frames(3);
            CaptureOverview("01-physical-controls.png");
            Check(buttonEvents >= 2 && toggleEvents == 2 && sliderEvents >= 4,
                "Changed events originate from accepted button/toggle contacts and continuous slider movement");
        }

        IEnumerator VerifyRam()
        {
            Check(!ram.IsHeld && !ram.IsSocketed, "The training RAM begins free of hand and socket ownership");
            yield return GrabRam(right);
            Check(right.direct.hasHover, "The ordinary direct interactor detects a nearby RAM collider");
            Check(ram.IsHeld && right.direct.hasSelection && ram.GrabCount > 0,
                "Closing tracked fingertips near RAM selects it through XRI: " + SelectionDetails());
            if (!ram.IsHeld) yield break;
            // First clear the tabletop and the console housings with ordinary XRI
            // motion. Measuring an unobstructed follow must not demand penetration.
            Vector3 pickup = right.direct.transform.position;
            Quaternion pickupRotation = right.direct.transform.rotation;
            Vector3 raised = new Vector3(pickup.x, Mathf.Max(1.90f, pickup.y + .45f), pickup.z);
            yield return MoveHand(right, pickup, raised, pickupRotation, .02f, 30);
            yield return MoveHand(right, raised, new Vector3(0f, raised.y, -.15f), pickupRotation, .02f, 35);
            yield return Frames(10);
            Vector3 startHand = right.direct.transform.position;
            Vector3 startRam = ram.transform.position;
            Quaternion rotation = right.direct.transform.rotation;
            Vector3 offset = startRam - startHand;
            yield return MoveHand(right, startHand, startHand + Vector3.up * .35f + Vector3.right * .18f, rotation, .02f, 30);
            yield return Frames(8);
            float followingError = Vector3.Distance(ram.transform.position, right.direct.transform.position + offset);
            Check(ram.IsHeld && Vector3.Distance(startRam, ram.transform.position) > .2f && followingError < .12f,
                "Pinched RAM follows hand displacement in free space; error=" + followingError.ToString("F4") +
                " m; start=" + startRam.ToString("F3") + "; end=" + ram.transform.position.ToString("F3") +
                "; hand=" + right.direct.transform.position.ToString("F3") + "; " + SelectionDetails());
            Capture("04-pinched-ram.png", ram.transform.position + Vector3.up * .04f, Quaternion.Euler(22f, -20f, 0f), 1.25f);
            PoseHand(right, right.direct.transform.position, rotation, .02f, false, 8);
            yield return Frames(5);
            Check(!right.TrackingValid && !ram.IsHeld && !right.direct.hasSelection,
                "Losing a required joint releases an already held RAM through XRI cancellation");
            yield return GrabRam(right);
            Check(ram.IsHeld && right.IsPinching, "Valid open-then-pinch reacquires RAM after joint loss: " + SelectionDetails());
            if (!ram.IsHeld) yield break;
            yield return CarryToSocket(right);
            Check(ram.IsHeld && !socket.IsOccupied, "The socket waits while the tracked hand still pinches RAM");
            PoseHand(right, right.direct.transform.position, right.direct.transform.rotation, .07f);
            yield return Frames(18);
            Check(!ram.IsHeld && ram.IsSocketed && socket.IsOccupied,
                "Opening fingertips at the attachment pose installs RAM through ordinary socket selection: " + SelectionDetails());
            Check(socket.IsOccupied && socket.indicator && socket.indicator.sharedMaterial == socket.successMaterial,
                "A successful installation changes the socket indicator to its success material");
            float socketError = Vector3.Distance(ram.transform.position, socket.attachTransform.position);
            Check(socket.IsOccupied && socketError < .08f,
                "Installed RAM settles at the socket attachment; centre error=" + socketError.ToString("F4") +
                " m; RAM=" + ram.transform.position.ToString("F3") + "; slotTarget=" + socket.attachTransform.position.ToString("F3") +
                "; hand=" + right.direct.transform.position.ToString("F3") + "; handTarget=" + socketHandTarget.ToString("F3") +
                "; beforeReleaseRAM=" + socketRamBeforeRelease.ToString("F3") +
                "; beforeReleaseHand=" + socketHandBeforeRelease.ToString("F3"));
            ParkBoth();
            yield return Frames(4);
            if (!socket.IsOccupied) yield break;
            yield return GrabRam(left);
            Check(ram.IsHeld && left.direct.hasSelection && !socket.IsOccupied,
                "The left tracked pinch retrieves the installed RAM from the socket: " + SelectionDetails());
            if (!ram.IsHeld) yield break;
            yield return MoveHand(left, left.direct.transform.position, left.direct.transform.position + Vector3.up * .25f,
                left.direct.transform.rotation, .02f, 20);
            yield return CarryToSocket(left);
            PoseHand(left, left.direct.transform.position, left.direct.transform.rotation, .07f);
            yield return Frames(18);
            Check(ram.IsSocketed && socket.IsOccupied && !ram.IsHeld,
                "A second real pinch/release cycle reinstalls RAM successfully: " + SelectionDetails());
            ParkBoth();
            yield return Frames(3);
            // Complete the exercise after the reset/debounce and toggle-off regression
            // checks, using the same real finger contacts as an ordinary participant.
            PointAt(right, button, new Vector3(0f, 0f, .025f));
            yield return Frames(5);
            ParkBoth();
            yield return Frames(4);
            if (!toggle.ToggleValue)
            {
                PointAt(left, toggle, new Vector3(0f, 0f, .025f));
                yield return Frames(5);
                ParkBoth();
                yield return Frames(4);
            }
            PoseHand(left, new Vector3(-.9f, 1.15f, .18f), Quaternion.Euler(-20f, 18f, 0f), .07f);
            PoseHand(right, new Vector3(.7f, 1.15f, .18f), Quaternion.Euler(-20f, -18f, 0f), .07f);
            yield return Frames(12);
            Check(progress && progress.Completed && button.ActivationCount > 0 && toggle.ToggleValue &&
                  progress.SliderMoved && progress.InstallCount >= 2 && progress.RemoveCount >= 1 && socket.IsOccupied,
                "Real final finger contacts complete the exercise: button, isolated power, slider, install/remove/reinstall");
            CaptureOverview("05-installed-ram.png");
        }

        IEnumerator GrabRam(Lab4HandDriver hand)
        {
            // Arm the gesture clear of the part. An extended physical fingertip
            // starting inside a dynamic RAM collider would push it into the table.
            // Close first, then let the normal State-triggered direct interactor
            // acquire the part on approach; stop immediately on actual selection.
            Quaternion rotation = ram.transform.rotation;
            for (int i = 0; i < 3; i++)
            {
                PoseHand(hand, ram.transform.position + Vector3.up * .22f, rotation, .07f);
                yield return Frames(1);
            }
            PoseHand(hand, ram.transform.position + Vector3.up * .22f, rotation, .02f);
            yield return Frames(2);
            for (int i = 1; i <= 20 && !hand.direct.hasSelection; i++)
            {
                float height = Mathf.Lerp(.22f, .055f, i / 20f);
                PoseHand(hand, ram.transform.position + Vector3.up * height, rotation, .02f);
                yield return Frames(1);
            }
            yield return Frames(10);
        }

        IEnumerator CarryToSocket(Lab4HandDriver hand)
        {
            // Preserve the actual XRI dynamic attachment offset instead of writing to the RAM.
            var direct = hand.direct.transform;
            Quaternion localRotation = Quaternion.Inverse(direct.rotation) * ram.transform.rotation;
            Vector3 localPosition = direct.InverseTransformPoint(ram.transform.position);
            Quaternion targetRotation = socket.attachTransform.rotation * Quaternion.Inverse(localRotation);
            Vector3 targetPosition = socket.attachTransform.position - targetRotation * localPosition;
            Vector3 start = direct.position;
            Quaternion startRotation = direct.rotation;
            socketHandTarget = targetPosition;
            // A diagonal carry from the front workspace intersects the console
            // housings. Lift, rotate in clear air, cross above the slot, then lower
            // vertically; all motion still belongs to the normal XRI-held body.
            float clearance = Mathf.Max(2.10f, start.y, targetPosition.y + .70f);
            Vector3 raised = new Vector3(start.x, clearance, start.z);
            yield return MoveHand(hand, start, raised, startRotation, .02f, 25);
            for (int i = 1; i <= 25; i++)
            {
                PoseHand(hand, raised, Quaternion.Slerp(startRotation, targetRotation, i / 25f), .02f);
                yield return Frames(1);
            }
            yield return Frames(4);
            Vector3 aboveSlot = new Vector3(targetPosition.x, clearance, targetPosition.z);
            yield return MoveHand(hand, raised, aboveSlot, targetRotation, .02f, 40);
            yield return MoveHand(hand, aboveSlot, targetPosition, targetRotation, .02f, 40);
            yield return Frames(12);
            socketHandBeforeRelease = direct.position;
            socketRamBeforeRelease = ram.transform.position;
        }

        IEnumerator Slide(Lab4HandDriver hand, float from, float to)
        {
            for (int i = 1; i <= 15; i++)
            {
                PointAt(hand, slider, new Vector3(Mathf.Lerp(from, to, i / 15f), 0f, .01f));
                yield return Frames(1);
            }
        }

        IEnumerator MoveHand(Lab4HandDriver hand, Vector3 from, Vector3 to, Quaternion rotation, float pinchDistance, int count)
        {
            for (int i = 1; i <= count; i++)
            {
                PoseHand(hand, Vector3.Lerp(from, to, i / (float)count), rotation, pinchDistance);
                yield return Frames(1);
            }
        }

        void PointAt(Lab4HandDriver hand, Lab4PhysicalControl control, Vector3 tipLocal, bool curled = false)
        {
            Quaternion rotation = control.transform.rotation;
            Vector3 tip = control.transform.TransformPoint(tipLocal);
            PoseHand(hand, tip - rotation * Vector3.right * .035f, rotation, .07f, curled);
        }

        void ParkBoth()
        {
            PoseHand(left, parking + Vector3.left * .3f, Quaternion.identity, .07f);
            PoseHand(right, parking + Vector3.right * .3f, Quaternion.identity, .07f);
        }

        static void Lost(Lab4HandDriver hand)
        {
            hand.SetFixturePose(new Pose[26], new bool[26]);
        }

        static void PoseHand(Lab4HandDriver hand, Vector3 pinchCentre, Quaternion rotation, float distance, bool curled = false, int invalidJoint = -1)
        {
            var poses = new Pose[26];
            var valid = new bool[26];
            Vector3 tip = pinchCentre + rotation * Vector3.right * (distance * .5f);
            Vector3 thumb = pinchCentre - rotation * Vector3.right * (distance * .5f);
            Vector3 forward = rotation * Vector3.forward;
            Vector3 across = rotation * Vector3.right * (hand.leftHand ? -1f : 1f);
            Vector3 wrist = tip - forward * .18f;
            for (int i = 0; i < 26; i++) { poses[i] = new Pose(wrist, rotation); valid[i] = i != invalidJoint; }
            poses[0].position = wrist;
            poses[1].position = wrist + forward * .06f;
            for (int i = 2; i <= 5; i++) poses[i].position = Vector3.Lerp(wrist + forward * .03f, thumb, (i - 1) / 4f);
            for (int i = 6; i <= 10; i++) poses[i].position = tip - forward * ((10 - i) * .03f);
            if (curled)
            {
                poses[7].position = tip - forward * .02f;
                poses[8].position = tip + forward * .03f;
                poses[9].position = tip + forward * .015f;
            }
            for (int finger = 0; finger < 3; finger++)
                for (int joint = 0; joint < 5; joint++)
                    poses[11 + finger * 5 + joint].position = wrist + across * (.025f * (finger + 1)) + forward * (.045f + joint * .025f);
            hand.SetFixturePose(poses, valid);
        }

        static IEnumerator Frames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                yield return null;
                yield return new WaitForFixedUpdate();
            }
        }

        string SelectionDetails()
        {
            var names = new List<string>();
            foreach (var interactor in ram.Grab.interactorsSelecting) names.Add(interactor.transform.name);
            return "held=" + ram.IsHeld + ", socketed=" + ram.IsSocketed + ", selectors=[" + string.Join(",", names) +
                "], leftHover=" + left.direct.hasHover + ", rightHover=" + right.direct.hasHover +
                ", leftPinch=" + left.IsPinching + ", rightPinch=" + right.IsPinching;
        }

        void CaptureOverview(string fileName)
        {
            // Include the full rear status board, all controls, both hands and the
            // installed RAM. The frontal view also keeps the instructional text level.
            Capture(fileName, new Vector3(0f, 1.70f, .80f), Quaternion.identity, 3.15f);
        }

        void Capture(string fileName, Vector3 focus, Quaternion rotation, float distance)
        {
            if (string.IsNullOrEmpty(captureDirectory)) return;
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                captureSkippedReason = "No graphics device in this run; no visual evidence generated.";
                return;
            }
            if (!captureCamera)
            {
                captureCamera = new GameObject("Lab4 fixture capture camera").AddComponent<Camera>();
                if (Camera.main) captureCamera.CopyFrom(Camera.main);
                captureCamera.enabled = false;
                captureCamera.stereoTargetEye = StereoTargetEyeMask.None;
                captureCamera.fieldOfView = 44f;
                captureCamera.nearClipPlane = .02f;
            }
            captureCamera.transform.SetPositionAndRotation(focus - rotation * Vector3.forward * distance, rotation);
            string path = Path.Combine(captureDirectory, fileName);
            var target = new RenderTexture(1440, 900, 24, RenderTextureFormat.ARGB32);
            Texture2D image = null;
            var previous = RenderTexture.active;
            try
            {
                target.Create();
                if (GraphicsSettings.currentRenderPipeline != null)
                {
                    var request = new RenderPipeline.StandardRequest { destination = target };
                    if (!RenderPipeline.SupportsRenderRequest(captureCamera, request))
                        throw new InvalidOperationException("The render pipeline does not support fixture camera capture.");
                    RenderPipeline.SubmitRenderRequest(captureCamera, request);
                }
                else { captureCamera.targetTexture = target; captureCamera.Render(); }
                RenderTexture.active = target;
                image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
                screenshots.Add(path);
            }
            finally
            {
                captureCamera.targetTexture = null;
                RenderTexture.active = previous;
                if (image) Destroy(image);
                target.Release(); Destroy(target);
            }
        }

        void OnButton(Lab4PhysicalControl control) { ++buttonEvents; }
        void OnToggle(Lab4PhysicalControl control) { ++toggleEvents; }
        void OnSlider(Lab4PhysicalControl control) { ++sliderEvents; }
        void Check(bool condition, string label)
        {
            if (condition) { checks.Add(label); Debug.Log("LAB4 CHECK PASS: " + label); }
            else { errors.Add(label); Debug.LogError(FailurePrefix + label); }
        }
        void OnLog(string message, string stack, LogType type)
        {
            if (!finished && errors.Count < 100 && (type == LogType.Exception ||
                (type == LogType.Error && !message.StartsWith(FailurePrefix, StringComparison.Ordinal))))
                errors.Add(message + "\n" + stack);
        }
        void Finish()
        {
            if (finished) return;
            finished = true;
            Application.logMessageReceived -= OnLog;
            if (button) button.Changed -= OnButton;
            if (toggle) toggle.Changed -= OnToggle;
            if (slider) slider.Changed -= OnSlider;
            QualitySettings.vSyncCount = oldVSync;
            Application.targetFrameRate = oldFrameRate;
            Time.timeScale = oldTimeScale;
            bool passed = errors.Count == 0 && checks.Count > 0;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(resultPath));
                File.WriteAllText(resultPath, JsonUtility.ToJson(new Result {
                    passed = passed, scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path,
                    leftPinches = left ? left.PinchCount : 0, rightPinches = right ? right.PinchCount : 0,
                    buttonEvents = buttonEvents, toggleEvents = toggleEvents, sliderEvents = sliderEvents,
                    exerciseCompleted = progress && progress.Completed,
                    ramGrabs = ram ? ram.GrabCount : 0, captureSkippedReason = captureSkippedReason,
                    checks = checks.ToArray(), errors = errors.ToArray(), screenshots = screenshots.ToArray()
                }, true));
            }
            catch (Exception exception) { passed = false; Debug.LogError("Cannot write Lab 4 results: " + exception); }
            Debug.Log("LAB4 VERIFICATION: " + (passed ? "PASS" : "FAIL") + "; " + checks.Count + " checks, " + errors.Count + " errors. Programmatic joints; no Meta/hardware validation.");
            if (captureCamera) Destroy(captureCamera.gameObject);
            ExitProcess(passed ? 0 : 1);
        }
        static void ExitProcess(int code)
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit(code);
#endif
        }
    }
}
