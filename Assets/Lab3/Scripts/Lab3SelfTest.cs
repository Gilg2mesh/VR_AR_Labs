using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace VRLabs
{
    // An opt-in process fixture. It drives the scene's real XR UI interactors and exits;
    // it never saves the scene or writes the ordinary user's form/result directory.
    public sealed class Lab3SelfTest : MonoBehaviour
    {
        [Serializable]
        sealed class Result
        {
            public bool passed;
            public bool hardwareValidated = false;
            public bool metaRuntimeValidated = false;
            public string runtimeValidation = "Real XRUIInputModule ray/poke events with programmatic poses and button readers; Meta input and physical hardware NOT validated";
            public string scene;
            public string testStorageDirectory;
            public int rayClickEvents;
            public int pokeClickEvents;
            public int rayDragEvents;
            public string visualCaptureScope = "Automatic visual fixture of the actual running scene and UI state; not Meta/manual evidence";
            public string captureSkippedReason;
            public string[] screenshots;
            public string[] checks;
            public string[] errors;
        }

        const string FailurePrefix = "LAB3 CHECK FAIL: ";
        readonly List<string> checks = new List<string>();
        readonly List<string> errors = new List<string>();
        readonly List<string> screenshots = new List<string>();
        Lab3Panel panel;
        Lab3TrainingState state;
        Lab3UiCoordinator coordinator;
        XRUIInputModule inputModule;
        XRRayInteractor ray;
        XRPokeInteractor poke;
        XRInputButtonReader press;
        string resultPath;
        string testStorage;
        string sentinelPath;
        string completedResultJson;
        string completedResultId;
        string captureDirectory;
        string captureSkippedReason;
        int rayClickEvents;
        int pokeClickEvents;
        int rayDragEvents;
        GameObject lastClickTarget;
        IUIInteractor lastClickInteractor;
        float startedAt;
        bool finished;
        int oldVSync;
        int oldFrameRate;
        float oldTimeScale;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--lab3-self-test") >= 0)
                new GameObject("Lab 3 automated XR UI verification").AddComponent<Lab3SelfTest>();
        }

        IEnumerator Start()
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "--lab3-results");
            if (index < 0 || index + 1 >= args.Length || !Path.IsPathFullyQualified(args[index + 1]))
            {
                Debug.LogError("--lab3-self-test requires --lab3-results followed by an absolute JSON path.");
                ExitProcess(2);
                yield break;
            }

            resultPath = Path.GetFullPath(args[index + 1]);
            int captureIndex = Array.IndexOf(args, "--lab3-capture-dir");
            if (captureIndex >= 0)
            {
                if (captureIndex + 1 >= args.Length || !Path.IsPathFullyQualified(args[captureIndex + 1]))
                {
                    Debug.LogError("--lab3-capture-dir requires an absolute output directory.");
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

            // Flatten nested iterators so exceptions in a sub-check still write the report.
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
                if (failure != null)
                {
                    errors.Add(failure.ToString());
                    break;
                }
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
            panel = FindAnyObjectByType<Lab3Panel>();
            coordinator = FindAnyObjectByType<Lab3UiCoordinator>();
            inputModule = FindAnyObjectByType<XRUIInputModule>();
            Check(panel && coordinator && inputModule, "Scene contains the spatial panel, coordinator and XR UI Input Module");
            if (!panel || !coordinator || !inputModule) yield break;
            panel.EnsureBuilt();
            state = panel.State;
            ray = Array.Find(coordinator.UiRays ?? Array.Empty<XRRayInteractor>(), item => item && item.handedness == InteractorHandedness.Right);
            poke = Array.Find(coordinator.Pokes ?? Array.Empty<XRPokeInteractor>(), item => item && item.handedness == InteractorHandedness.Right);
            Check(state && panel.Canvas && coordinator.UserCamera && ray && poke && coordinator.TeleportRay,
                "Panel model, camera, right UI ray, right poke and teleport ray are assigned");
            if (!state || !panel.Canvas || !coordinator.UserCamera || !ray || !poke || !coordinator.TeleportRay) yield break;

            Check(!panel.IsOpen, "The instructional panel is initially closed");
            Check(panel.Canvas.renderMode == RenderMode.WorldSpace && panel.Canvas.worldCamera == coordinator.UserCamera,
                "Panel uses World Space Canvas and the XR user camera");
            Check(panel.Canvas.GetComponent<TrackedDeviceGraphicRaycaster>() != null,
                "The actual Canvas has a Tracked Device Graphic Raycaster");
            Check(FindObjectsByType<EventSystem>(FindObjectsSortMode.None).Length == 1 &&
                FindObjectsByType<XRUIInputModule>(FindObjectsSortMode.None).Length == 1 && inputModule.enableXRInput,
                "Exactly one active EventSystem and XR UI Input Module process XR input");
            Check(ray.enableUIInteraction && poke.enableUIInteraction,
                "Both the ray and direct poke are configured for UI interaction");
            Check(coordinator.MenuAction && coordinator.MenuAction.action != null && HasLeftMenuBinding(coordinator.MenuAction.action),
                "Controller menu action has the left-hand OpenXR menu button binding");

            testStorage = Path.Combine(Path.GetDirectoryName(resultPath), "Lab3Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(testStorage);
            sentinelPath = Path.Combine(testStorage, "unrelated-file.txt");
            File.WriteAllText(sentinelPath, "keep this unrelated file");
            if (!string.IsNullOrEmpty(captureDirectory))
            {
                Directory.CreateDirectory(captureDirectory);
                File.WriteAllText(Path.Combine(captureDirectory, "README.txt"),
                    "Automatic visual fixture of the actual Lab 3 scene and UI state.\n" +
                    "The test drives real XR UI ray/poke events with programmatic poses.\n" +
                    "These screenshots are NOT evidence of manual Meta XR Simulator input or physical hardware.\n");
            }
            state.SetStorageDirectoryForTests(testStorage);
            state.ResetForm();
            Check(Path.GetDirectoryName(state.FormPath) == testStorage && Path.GetDirectoryName(state.ResultPath) == testStorage,
                "Form and result writes are isolated from the user's persistent data");

            // Only the explicit fixture owns poses and button states. Do not replace any UI handlers.
            foreach (var driver in FindObjectsByType<TrackedPoseDriver>(FindObjectsSortMode.None)) driver.enabled = false;
            inputModule.enableMouseInput = false;
            inputModule.enableTouchInput = false;
            inputModule.enableGamepadInput = false;
            inputModule.enableJoystickInput = false;
            inputModule.pointerClick += OnPointerClick;
            inputModule.endDrag += OnEndDrag;
            press = new XRInputButtonReader("Lab3 verification UI press", inputSourceMode: XRInputButtonReader.InputSourceMode.ManualValue);
            ray.uiPressInput = press;
            foreach (var other in coordinator.UiRays)
                if (other) Park(other.transform);
            foreach (var other in coordinator.Pokes)
                if (other) Park(other.transform);

            yield return VerifyInformationCards();
            foreach (var hand in FindObjectsByType<XRDirectInteractor>(FindObjectsSortMode.None)) hand.enabled = false;
            panel.SetOpen(true);
            yield return Frames(3);
            Canvas.ForceUpdateCanvases();
            Check(panel.IsOpen && panel.Canvas.gameObject.activeInHierarchy,
                "Opening the panel makes the actual world-space UI visible");
            Check(!coordinator.TeleportRay.isActiveAndEnabled,
                "Teleportation interactor is disabled while the panel is open");
            Check(EventSystem.current && EventSystem.current.currentInputModule == inputModule,
                "The scene EventSystem uses the actual XR UI Input Module during the test");

            int teleportsBefore = Lab2Progress.Instance ? Lab2Progress.Instance.teleportCount : 0;
            int validationBefore = state.ValidationErrors;
            yield return RayClick(panel.NextButton, "Invalid preparation Next");
            Check(state.Stage == Lab3Stage.Preparation && state.ValidationErrors > validationBefore && !File.Exists(state.ResultPath),
                "Next rejects incomplete preparation and does not create a result");

            yield return RayClick(panel.NameInput, "Name input focus");
            yield return RayClick(panel.GetKeyboardButton("V"), "Keyboard V");
            yield return RayClick(panel.GetKeyboardButton("I"), "Keyboard I");
            yield return RayClick(panel.GetKeyboardButton("K"), "Keyboard K");
            Check(state.ParticipantName == "VIK" && panel.NameInput.text == "VIK" && state.Counters.keyboardPresses >= 3,
                "XR ray clicks on the in-world keyboard fill the visible name input and model");
            yield return RayClick(panel.EsdToggle, "ESD toggle");
            yield return RayClick(panel.PowerOffToggle, "Power off toggle");
            Check(state.EsdConfirmed && state.PowerOffConfirmed && panel.EsdToggle.isOn && panel.PowerOffToggle.isOn,
                "XR ray clicks set both preparation toggles and update the model");
            yield return Capture("02-preparation-filled");

            yield return PokeClick(panel.SaveButton);
            Check(File.Exists(state.FormPath), "Direct poke on Save writes the form through its real UI handler");
            yield return RayClick(panel.NextButton, "Preparation Next");
            Check(state.Stage == Lab3Stage.Configuration, "Valid preparation advances to configuration");
            yield return DragRamSlider();
            Check(state.RamIndex >= 2 && Mathf.RoundToInt(panel.RamSlider.value) == state.RamIndex,
                "XR ray drag changes both the visible RAM slider and selected capacity");
            yield return Capture("03-configuration-slider");
            yield return RayClick(panel.SaveButton, "Save configured form");
            yield return VerifyFreshLoad();

            yield return RayClick(panel.NextButton, "Configuration Next");
            Check(state.Stage == Lab3Stage.Quiz, "Configuration advances to the quiz");
            yield return RayClick(panel.BackButton, "Quiz Back");
            Check(state.Stage == Lab3Stage.Configuration && state.RamIndex >= 2,
                "Back returns to configuration without losing the chosen RAM capacity");
            yield return RayClick(panel.NextButton, "Return to quiz");
            validationBefore = state.ValidationErrors;
            yield return RayClick(panel.NextButton, "Unanswered quiz Next");
            Check(state.Stage == Lab3Stage.Quiz && state.ValidationErrors > validationBefore && !File.Exists(state.ResultPath),
                "Unanswered quiz cannot complete or write a success result");
            yield return RayClick(panel.GetAnswerButton(0, 0), "Incorrect answer to question 1");
            yield return RayClick(panel.GetAnswerButton(1, 2), "Correct answer to question 2");
            validationBefore = state.ValidationErrors;
            yield return RayClick(panel.NextButton, "Incorrect quiz Next");
            Check(state.Stage == Lab3Stage.Quiz && state.ValidationErrors > validationBefore && !File.Exists(state.ResultPath),
                "Incorrect answers remain on the quiz with validation feedback and no result file");
            yield return RayClick(panel.GetAnswerButton(0, 1), "Correct answer to question 1");
            yield return Capture("04-quiz-answers");
            yield return RayClick(panel.NextButton, "Complete valid quiz");
            Check(state.Stage == Lab3Stage.Result && state.LastResult != null && File.Exists(state.ResultPath),
                "Correct answers reach the result page and persist the completed result");
            if (state.LastResult != null && File.Exists(state.ResultPath))
            {
                completedResultJson = File.ReadAllText(state.ResultPath);
                var persisted = JsonUtility.FromJson<Lab3Result>(completedResultJson);
                completedResultId = persisted.id;
                Check(persisted.passed && persisted.participantName == "VIK" && persisted.ramCapacityGb == state.RamCapacityGb &&
                    persisted.quizAnswers != null && persisted.quizAnswers.Length == 2 && persisted.quizAnswers[0] == 1 && persisted.quizAnswers[1] == 2,
                    "Persisted JSON contains the submitted identity, capacity and actual correct answers");
                Check(Guid.TryParse(persisted.id, out _) && DateTime.TryParse(persisted.startedUtc, out _) &&
                    DateTime.TryParse(persisted.completedUtc, out _) && persisted.durationSeconds >= 0 && persisted.errors >= 3,
                    "Result records an ID, UTC timestamps, elapsed duration and the real failed attempts");
            }
            yield return Capture("05-completed-result");

            yield return RayClick(panel.RestartButton, "Restart completed wizard");
            Check(state.Stage == Lab3Stage.Preparation && state.ParticipantName == "VIK" && state.EsdConfirmed && state.PowerOffConfirmed &&
                state.QuizAnswers[0] == -1 && state.QuizAnswers[1] == -1 && state.ValidationErrors == 0,
                "Restart returns to preparation, retains form values and clears the old quiz/session errors");
            Check(PersistedResultUnchanged(), "Restart preserves the already completed result on disk");
            yield return VerifyFreshLoad();
            yield return RayClick(panel.ResetButton, "Reset form");
            Check(state.Stage == Lab3Stage.Preparation && state.ParticipantName == "" && !state.EsdConfirmed && !state.PowerOffConfirmed &&
                state.RamIndex == 1 && !File.Exists(state.FormPath),
                "Reset clears visible form data, wizard state and the saved draft");
            Check(panel.NameInput.text == "" && !panel.EsdToggle.isOn && !panel.PowerOffToggle.isOn,
                "Reset updates the displayed input field and toggle states");
            Check(PersistedResultUnchanged() && File.ReadAllText(sentinelPath) == "keep this unrelated file",
                "Reset preserves both the completed result and unrelated files");
            Check(!coordinator.TeleportRay.isActiveAndEnabled &&
                (!Lab2Progress.Instance || Lab2Progress.Instance.teleportCount == teleportsBefore),
                "UI ray presses and poke never trigger teleportation while editing the panel");

            yield return RayClick(panel.CloseButton, "Close panel");
            yield return Frames(3);
            Check(!panel.IsOpen && coordinator.TeleportRay.isActiveAndEnabled,
                "Close hides the panel and restores teleportation after the trigger is released");
            Check(rayClickEvents >= 15 && pokeClickEvents >= 1 && rayDragEvents >= 1,
                "Observed real XR UI callbacks include ray clicks, direct poke clicks and a slider drag");
        }

        IEnumerator VerifyInformationCards()
        {
            var cards = FindAnyObjectByType<Lab3InfoCards>();
            var ram = Array.Find(FindObjectsByType<Lab2Part>(FindObjectsSortMode.None), item => item.isRam);
            var hand = FindAnyObjectByType<XRDirectInteractor>();
            Check(cards && ram && hand && ram.GetComponent<Lab3PartInfo>(),
                "Scene RAM has the information-card listener and a physical direct interactor");
            if (!cards || !ram || !hand || !ram.GetComponent<Lab3PartInfo>()) yield break;
            cards.Hide();
            var body = ram.GetComponent<Rigidbody>();
            body.isKinematic = true;
            body.position = coordinator.UserCamera.transform.position + coordinator.UserCamera.transform.forward * 1.2f - Vector3.up * .25f;
            ram.transform.position = body.position;
            SetAttachPose(hand, body.position, Quaternion.identity);
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            yield return Frames(3);
            Check(hand.IsHovering(ram.Grab) && cards.IsVisible && cards.CurrentTitle.Contains("RAM"),
                "Physical hand hover over the actual RAM displays its component card");
            if (cards.IsVisible) yield return Capture("01-component-card");
            hand.selectInput = new XRInputButtonReader("Lab3 card selection", inputSourceMode: XRInputButtonReader.InputSourceMode.ManualValue);
            hand.selectInput.QueueManualState(true, 1f);
            hand.interactionManager.SelectEnter((IXRSelectInteractor)hand, (IXRSelectInteractable)ram.Grab);
            yield return Frames(2);
            Check(hand.IsSelecting(ram.Grab) && cards.IsVisible, "Selecting RAM keeps its information card visible");
            SetAttachPose(hand, body.position + Vector3.right * .4f, Quaternion.identity);
            yield return Frames(2);
            hand.selectInput.QueueManualState(false, 0f);
            hand.interactionManager.SelectExit((IXRSelectInteractor)hand, (IXRSelectInteractable)ram.Grab);
            Park(hand.transform);
            yield return new WaitForFixedUpdate();
            yield return Frames(3);
            Check(!cards.IsVisible, "Leaving and releasing the component hides its information card");
            cards.Hide();
            // Keep this tested prop clear of the subsequent Canvas ray paths.
            body.position = new Vector3(-3f, .5f, -4f);
            ram.transform.position = body.position;
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            Physics.SyncTransforms();
        }

        IEnumerator VerifyFreshLoad()
        {
            var freshObject = new GameObject("Lab 3 fresh persistence reader");
            var fresh = freshObject.AddComponent<Lab3TrainingState>();
            fresh.SetStorageDirectoryForTests(testStorage);
            bool loaded = fresh.LoadForm();
            Check(loaded && fresh.ParticipantName == state.ParticipantName && fresh.EsdConfirmed == state.EsdConfirmed &&
                fresh.PowerOffConfirmed == state.PowerOffConfirmed && fresh.RamIndex == state.RamIndex,
                "A newly created model reloads the saved form from disk with all submitted values");
            Check(fresh.Stage == Lab3Stage.Preparation && fresh.QuizAnswers[0] == -1 && fresh.QuizAnswers[1] == -1,
                "Reloading a draft starts preparation and does not reuse old quiz answers");
            Destroy(freshObject);
            yield return null;
        }

        IEnumerator RayClick(Selectable control, string label)
        {
            if (!control || !control.gameObject.activeInHierarchy || !control.IsInteractable())
            {
                Check(false, label + ": actual UI control is active and interactable");
                yield break;
            }
            Canvas.ForceUpdateCanvases();
            Park(poke.transform);
            AimRay(Center(control.transform as RectTransform));
            press.QueueManualState(false, 0f);
            yield return Frames(3);
            bool hit = ray.TryGetCurrentUIRaycastResult(out var result) && IsWithin(result.gameObject, control.transform);
            Check(hit, label + ": XR ray hits the intended UI control" + (hit ? "" : " (hit " + (result.gameObject ? result.gameObject.name : "none") + ")"));
            int before = rayClickEvents;
            press.QueueManualState(true, 1f);
            yield return Frames(2);
            press.QueueManualState(false, 0f);
            yield return Frames(3);
            Check(rayClickEvents == before + 1 && ReferenceEquals(lastClickInteractor, ray) && IsWithin(lastClickTarget, control.transform),
                label + ": XRUIInputModule delivers exactly one ray pointer click");
        }

        IEnumerator PokeClick(Button button)
        {
            Check(button && button.gameObject.activeInHierarchy && button.IsInteractable(), "Poke Save button is active and interactable");
            if (!button || !button.gameObject.activeInHierarchy || !button.IsInteractable()) yield break;
            Canvas.ForceUpdateCanvases();
            Park(ray.transform);
            press.QueueManualState(false, 0f);
            var center = Center(button.transform as RectTransform);
            var normal = panel.Canvas.transform.forward;
            var rotation = Quaternion.LookRotation(normal, panel.Canvas.transform.up);
            float depth = poke.pokeDepth;
            int before = pokeClickEvents;
            SetAttachPose(poke, center - normal * (depth + .04f), rotation);
            yield return Frames(3);
            for (int frame = 0; frame <= 12; ++frame)
            {
                float distance = Mathf.Lerp(depth + .04f, .0005f, frame / 12f);
                SetAttachPose(poke, center - normal * distance, rotation);
                yield return null;
            }
            yield return Frames(3);
            Check(TrackedDeviceGraphicRaycaster.IsPokeSelectingWithUI(poke),
                "The actual Canvas raycaster recognizes controller-tip penetration as a UI poke press");
            for (int frame = 0; frame <= 12; ++frame)
            {
                float distance = Mathf.Lerp(.0005f, depth + .04f, frame / 12f);
                SetAttachPose(poke, center - normal * distance, rotation);
                yield return null;
            }
            yield return Frames(3);
            Check(pokeClickEvents == before + 1 && ReferenceEquals(lastClickInteractor, poke) && IsWithin(lastClickTarget, button.transform),
                "XRUIInputModule sends exactly one direct-poke click to the real Save button");
            Park(poke.transform);
        }

        IEnumerator DragRamSlider()
        {
            var slider = panel.RamSlider;
            Check(slider && slider.gameObject.activeInHierarchy && slider.IsInteractable(), "RAM slider is active on the configuration page");
            if (!slider || !slider.gameObject.activeInHierarchy || !slider.IsInteractable()) yield break;
            Canvas.ForceUpdateCanvases();
            RectTransform area = slider.handleRect ? slider.handleRect.parent as RectTransform : slider.transform as RectTransform;
            if (!area) area = slider.transform as RectTransform;
            var local = area.rect;
            Vector3 from = area.TransformPoint(new Vector3(Mathf.Lerp(local.xMin, local.xMax, .08f), local.center.y, 0));
            Vector3 to = area.TransformPoint(new Vector3(Mathf.Lerp(local.xMin, local.xMax, .88f), local.center.y, 0));
            Park(poke.transform);
            AimRay(from);
            press.QueueManualState(false, 0f);
            yield return Frames(3);
            int before = rayDragEvents;
            press.QueueManualState(true, 1f);
            yield return Frames(2);
            for (int frame = 1; frame <= 12; ++frame)
            {
                AimRay(Vector3.Lerp(from, to, frame / 12f));
                yield return null;
            }
            press.QueueManualState(false, 0f);
            yield return Frames(3);
            Check(rayDragEvents == before + 1, "XRUIInputModule delivers a completed ray drag to the RAM slider");
            Check(FitsParentRect(slider.fillRect, true), "RAM slider fill stays within its track after dragging");
            Check(FitsParentRect(slider.handleRect, false), "RAM slider handle stays within the track's vertical bounds");
        }

        static bool FitsParentRect(RectTransform child, bool checkHorizontal)
        {
            if (!child || !(child.parent is RectTransform parent)) return false;
            var corners = new Vector3[4];
            child.GetWorldCorners(corners);
            const float tolerance = .1f;
            foreach (var corner in corners)
            {
                Vector3 local = parent.InverseTransformPoint(corner);
                if (local.y < parent.rect.yMin - tolerance || local.y > parent.rect.yMax + tolerance ||
                    (checkHorizontal && (local.x < parent.rect.xMin - tolerance || local.x > parent.rect.xMax + tolerance)))
                    return false;
            }
            return true;
        }

        void AimRay(Vector3 target)
        {
            Vector3 normal = panel.Canvas.transform.forward;
            ray.transform.SetPositionAndRotation(target - normal * .45f, Quaternion.LookRotation(normal, panel.Canvas.transform.up));
            Physics.SyncTransforms();
        }

        static void SetAttachPose(XRBaseInteractor interactor, Vector3 position, Quaternion rotation)
        {
            Transform attach = interactor.GetAttachTransform(null);
            interactor.transform.rotation = rotation * Quaternion.Inverse(attach.rotation) * interactor.transform.rotation;
            interactor.transform.position += position - attach.position;
            Physics.SyncTransforms();
        }

        static Vector3 Center(RectTransform rect) => rect.TransformPoint(rect.rect.center);
        static bool IsWithin(GameObject target, Transform control) => target && (target.transform == control || target.transform.IsChildOf(control));
        static void Park(Transform target) => target.SetPositionAndRotation(new Vector3(0, -25f, -25f), Quaternion.identity);
        static IEnumerator Frames(int count) { for (int i = 0; i < count; ++i) yield return null; }

        static bool HasLeftMenuBinding(UnityEngine.InputSystem.InputAction action)
        {
            foreach (var binding in action.bindings)
            {
                string path = binding.effectivePath ?? binding.path ?? "";
                if (path.IndexOf("LeftHand", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    path.IndexOf("menu", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        bool PersistedResultUnchanged() => !string.IsNullOrEmpty(completedResultId) && File.Exists(state.ResultPath) &&
            File.ReadAllText(state.ResultPath) == completedResultJson;

        IEnumerator Capture(string name)
        {
            if (string.IsNullOrEmpty(captureDirectory)) yield break;
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                captureSkippedReason = "No graphics device (-nographics); runtime checks continue without screenshots.";
                yield break;
            }
            Canvas.ForceUpdateCanvases();
            yield return Frames(2);
            string path = Path.Combine(captureDirectory, name + ".png");
            if (Application.isBatchMode)
            {
                // WaitForEndOfFrame is not dispatched in batch mode. Render the real camera
                // through the active pipeline instead, without moving it or changing the UI.
                CaptureCamera(path);
            }
            else
            {
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(path);
                for (int frame = 0; frame < 60 && !File.Exists(path); ++frame) yield return null;
            }
            if (File.Exists(path) && new FileInfo(path).Length > 0)
            {
                screenshots.Add(path);
                Debug.Log("LAB3 AUTO VISUAL FIXTURE: " + path + " (not Meta/manual evidence)");
            }
            else
                Check(false, "Requested automatic visual fixture was written: " + name);
        }

        void CaptureCamera(string path)
        {
            var camera = coordinator.UserCamera;
            var target = new RenderTexture(1440, 900, 24, RenderTextureFormat.ARGB32);
            Texture2D image = null;
            var previousActive = RenderTexture.active;
            var previousTarget = camera.targetTexture;
            try
            {
                target.Create();
                if (GraphicsSettings.currentRenderPipeline != null)
                {
                    var request = new RenderPipeline.StandardRequest { destination = target };
                    if (!RenderPipeline.SupportsRenderRequest(camera, request))
                        throw new InvalidOperationException("The active pipeline does not support camera screenshot render requests.");
                    RenderPipeline.SubmitRenderRequest(camera, request);
                }
                else
                {
                    camera.targetTexture = target;
                    camera.Render();
                }
                RenderTexture.active = target;
                image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                if (image) Destroy(image);
                target.Release();
                Destroy(target);
            }
        }

        void OnPointerClick(GameObject target, PointerEventData eventData)
        {
            if (!(eventData is TrackedDeviceEventData tracked)) return;
            var interactor = tracked.interactor;
            if (ReferenceEquals(interactor, ray)) ++rayClickEvents;
            if (ReferenceEquals(interactor, poke)) ++pokeClickEvents;
            lastClickTarget = target;
            lastClickInteractor = interactor;
        }

        void OnEndDrag(GameObject target, PointerEventData eventData)
        {
            if (eventData is TrackedDeviceEventData tracked && ReferenceEquals(tracked.interactor, ray) &&
                panel.RamSlider && IsWithin(target, panel.RamSlider.transform)) ++rayDragEvents;
        }

        void Check(bool condition, string label)
        {
            if (condition) { checks.Add(label); Debug.Log("LAB3 CHECK PASS: " + label); }
            else { errors.Add(label); Debug.LogError(FailurePrefix + label); }
        }

        void OnLog(string message, string stack, LogType type)
        {
            if (!finished && errors.Count < 100 &&
                (type == LogType.Exception || (type == LogType.Error && !message.StartsWith(FailurePrefix, StringComparison.Ordinal))))
                errors.Add(message + "\n" + stack);
        }

        void Finish()
        {
            if (finished) return;
            finished = true;
            Application.logMessageReceived -= OnLog;
            if (inputModule)
            {
                inputModule.pointerClick -= OnPointerClick;
                inputModule.endDrag -= OnEndDrag;
            }
            QualitySettings.vSyncCount = oldVSync;
            Application.targetFrameRate = oldFrameRate;
            Time.timeScale = oldTimeScale;
            bool passed = errors.Count == 0 && checks.Count > 0;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(resultPath));
                File.WriteAllText(resultPath, JsonUtility.ToJson(new Result
                {
                    passed = passed, scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path,
                    testStorageDirectory = testStorage, rayClickEvents = rayClickEvents,
                    pokeClickEvents = pokeClickEvents, rayDragEvents = rayDragEvents,
                    captureSkippedReason = captureSkippedReason, screenshots = screenshots.ToArray(),
                    checks = checks.ToArray(), errors = errors.ToArray()
                }, true));
            }
            catch (Exception exception)
            {
                passed = false;
                Debug.LogError("Cannot write Lab 3 verification result: " + exception);
            }
            Debug.Log("LAB3 VERIFICATION: " + (passed ? "PASS" : "FAIL") + "; " + checks.Count +
                " successful checks; " + errors.Count + " errors. Meta/OpenXR input and physical hardware NOT validated.");
            ExitProcess(passed ? 0 : 1);
        }

        static void ExitProcess(int code)
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(code);
#else
            Application.Quit(code);
#endif
        }
    }
}
