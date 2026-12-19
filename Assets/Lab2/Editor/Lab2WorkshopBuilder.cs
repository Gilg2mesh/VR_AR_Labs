using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;
using Unity.XR.CoreUtils;
using Object = UnityEngine.Object;

namespace VRLabs.Editor
{
    /// <summary>Build a separate XRI workshop using the authored Lab 1 geometry.</summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class Lab2WorkshopBuilder
    {
        public const string ScenePath = "Assets/Lab2/Scenes/Lab2_VRWorkshop.unity";
        private const string Lab1Path = "Assets/Workshop/Scenes/Lab1_Workshop.unity";
        private const string Root = "Assets/Lab2";
        private const int RamLayer = 1 << 1;
        private const int PropsLayer = 1 << 2;
        private const int TeleportLayer = 1 << 3;

        [MenuItem("VR Labs/Lab 2/Open VR Workshop")]
        public static void OpenVRScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        // Optional CLI entry point for checking the real simulator in Editor Play Mode.
        public static void StartSimulatorCheck()
        {
            OpenVRScene();
            if (EditorSceneManager.GetActiveScene().path == ScenePath)
                EditorApplication.delayCall += EditorApplication.EnterPlaymode;
        }

        public static void BuildAll()
        {
            BuildScene();
            BuildWindows();
        }

        [MenuItem("VR Labs/Lab 2/Configure XR")]
        public static void ConfigureXR()
        {
            Directory.CreateDirectory("Assets/XR/Settings");
            AssetDatabase.Refresh();
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out XRGeneralSettingsPerBuildTarget all))
            {
                all = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(all, "Assets/XR/Settings/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, all, true);
            }
            if (!all.HasManagerSettingsForBuildTarget(BuildTargetGroup.Standalone))
                all.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Standalone);
            var general = all.SettingsForBuildTarget(BuildTargetGroup.Standalone);
            general.InitManagerOnStart = false;
            general.Manager.automaticLoading = false;
            general.Manager.automaticRunning = false;
            if (!XRPackageMetadataStore.AssignLoader(general.Manager, "UnityEngine.XR.OpenXR.OpenXRLoader", BuildTargetGroup.Standalone))
                throw new InvalidOperationException("Could not assign the OpenXR loader.");
            FeatureHelpers.RefreshFeatures(BuildTargetGroup.Standalone);
            var xr = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
            if (xr == null) throw new InvalidOperationException("OpenXR settings were not created.");
            var touch = xr.GetFeature<OculusTouchControllerProfile>();
            if (touch == null) throw new InvalidOperationException("Oculus Touch interaction profile is unavailable.");
            touch.enabled = true;
            EditorUtility.SetDirty(touch);
            EditorUtility.SetDirty(xr);
            EditorUtility.SetDirty(general);
            EditorUtility.SetDirty(general.Manager);
            EditorUtility.SetDirty(all);
            var player = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            player.FindProperty("activeInputHandler").intValue = 2;
            player.ApplyModifiedPropertiesWithoutUndo();
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
            AssetDatabase.SaveAssets();
        }

        [MenuItem("VR Labs/Lab 2/Build VR Workshop")]
        public static void BuildScene()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            foreach (var folder in new[] { "Scenes", "Input", "Prefabs", "Materials" }) Directory.CreateDirectory(Root + "/" + folder);
            AssetDatabase.Refresh();
            ConfigureXR();
            var scene = EditorSceneManager.OpenScene(Lab1Path, OpenSceneMode.Single);
            if (!EditorSceneManager.SaveScene(scene, ScenePath)) throw new IOException("Could not create the Lab 2 scene copy.");
            foreach (var player in Object.FindObjectsByType<LabPlayer>(FindObjectsSortMode.None)) Object.DestroyImmediate(player.gameObject);
            foreach (var state in Object.FindObjectsByType<LabState>(FindObjectsSortMode.None)) Object.DestroyImmediate(state.gameObject);
            var oldSocket = Object.FindFirstObjectByType<LabSocket>();
            if (oldSocket == null) throw new InvalidOperationException("Lab 1 RAM socket is missing.");
            GameObject socketObject = oldSocket.gameObject;
            Transform snap = oldSocket.snapPoint;
            Renderer indicator = oldSocket.indicator;
            Material success = oldSocket.successMaterial;
            Object.DestroyImmediate(oldSocket);
            var interactionManager = new GameObject("XR Interaction Manager").AddComponent<XRInteractionManager>();
            var progress = new GameObject("Lab 2 Progress").AddComponent<Lab2Progress>();
            foreach (var part in Object.FindObjectsByType<LabPart>(FindObjectsSortMode.None))
            {
                if (PrefabUtility.IsPartOfPrefabInstance(part.gameObject))
                    PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(part.gameObject), PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                GameObject item = part.gameObject;
                string displayName = part.displayName;
                bool ram = displayName.IndexOf("RAM", StringComparison.OrdinalIgnoreCase) >= 0;
                Object.DestroyImmediate(part);
                var body = item.GetComponent<Rigidbody>();
                body.isKinematic = false;
                body.useGravity = true;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.solverIterations = 12;
                body.solverVelocityIterations = 4;
                var grab = item.AddComponent<XRGrabInteractable>();
                grab.interactionManager = interactionManager;
                grab.interactionLayers = ram ? RamLayer : PropsLayer;
                grab.movementType = XRBaseInteractable.MovementType.VelocityTracking;
                grab.selectMode = InteractableSelectMode.Single;
                grab.useDynamicAttach = true;
                grab.matchAttachPosition = true;
                grab.matchAttachRotation = true;
                grab.attachEaseInTime = 0.08f;
                grab.throwOnDetach = true;
                grab.throwVelocityScale = 1f;
                grab.throwAngularVelocityScale = 1f;
                grab.forceGravityOnDetach = true;
                grab.limitLinearVelocity = true;
                grab.maxLinearVelocityDelta = 8f;
                grab.limitAngularVelocity = true;
                grab.maxAngularVelocityDelta = 6f;
                var marker = item.AddComponent<Lab2Part>();
                marker.displayName = displayName;
                marker.isRam = ram;
            }
            var socket = socketObject.AddComponent<Lab2RamSocket>();
            socket.interactionManager = interactionManager;
            socket.interactionLayers = RamLayer;
            socket.attachTransform = snap;
            socket.indicator = indicator;
            socket.successMaterial = success;
            socket.showInteractableHoverMeshes = false;
            socket.hoverSocketSnapping = false;
            var actions = CreateActions();
            var origin = BuildRig(actions, interactionManager);
            var transformer = origin.gameObject.AddComponent<XRBodyTransformer>();
            transformer.xrOrigin = origin;
            var mediator = origin.gameObject.AddComponent<LocomotionMediator>();
            mediator.xrOrigin = origin;
            var teleport = origin.gameObject.AddComponent<TeleportationProvider>();
            teleport.mediator = mediator;
            teleport.delayTime = 0.08f;
            progress.teleportationProvider = teleport;
            BuildTeleportPad("Teleport Start", new Vector3(0, 0.02f, -3), 0f, teleport, interactionManager);
            BuildTeleportPad("Teleport Assembly", new Vector3(0.25f, 0.02f, 0.15f), 0f, teleport, interactionManager);
            BuildTeleportPad("Teleport Physics", new Vector3(-2.15f, 0.02f, -0.6f), -20f, teleport, interactionManager);
            BuildTeleportPad("Teleport Overview", new Vector3(2.55f, 0.02f, -1.5f), -35f, teleport, interactionManager);
            RewriteText("Main title", "", null);
            RewriteText("Main subtitle", "", null);
            progress.statusText = MakeText("VR Progress Board", new Vector3(0.1f, 3.10f, 3.325f), "ЛАБОРАТОРНА №2\nМайстерня складання ПК", 0.035f);
            RewriteText("Controls instructions", "GRIP — GRAB / RELEASE\nTRIGGER — TELEPORT\nAIM AT CYAN PADS\nRELEASE RAM IN SLOT", null);
            RewriteText("Lab index", "LAB 02", null);
            RewriteText("Lab notes", "OPENXR / XRI\nHEAD + CONTROLLERS\nTELEPORT / GRAB / SOCKET", null);
            foreach (var text in Object.FindObjectsByType<TextMesh>(FindObjectsSortMode.None))
                if (text.text == "PC ASSEMBLY WORKSHOP") text.text = "VR ASSEMBLY WORKSHOP";
            var ramObject = Object.FindObjectsByType<Lab2Part>(FindObjectsSortMode.None).First(x => x.isRam).gameObject;
            PrefabUtility.SaveAsPrefabAsset(ramObject, Root + "/Prefabs/XR_RAM_Module.prefab");
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(Lab1Path, true), new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("LAB2_SCENE_READY: " + Path.GetFullPath(ScenePath));
        }

        private static InputActionAsset CreateActions()
        {
            var asset = ScriptableObject.CreateInstance<InputActionAsset>();
            var head = asset.AddActionMap("Head");
            Add(head, "Position", InputActionType.Value, "Vector3", "<XRHMD>/centerEyePosition");
            Add(head, "Rotation", InputActionType.Value, "Quaternion", "<XRHMD>/centerEyeRotation");
            Add(head, "TrackingState", InputActionType.Value, "Integer", "<XRHMD>/trackingState");
            foreach (var side in new[] { "Left", "Right" })
            {
                var map = asset.AddActionMap(side);
                string device = "<XRController>{" + side + "Hand}";
                Add(map, "Position", InputActionType.Value, "Vector3", device + "/devicePosition");
                Add(map, "Rotation", InputActionType.Value, "Quaternion", device + "/deviceRotation");
                Add(map, "TrackingState", InputActionType.Value, "Integer", device + "/trackingState");
                Add(map, "Grip", InputActionType.Button, "Button", device + "/gripPressed");
                Add(map, "Trigger", InputActionType.Button, "Button", device + "/triggerPressed");
            }
            var aim = asset.AddActionMap("RightAim");
            Add(aim, "Position", InputActionType.Value, "Vector3", "<XRController>{RightHand}/pointerPosition");
            Add(aim, "Rotation", InputActionType.Value, "Quaternion", "<XRController>{RightHand}/pointerRotation");
            Add(aim, "TrackingState", InputActionType.Value, "Integer", "<XRController>{RightHand}/trackingState");
            string path = Root + "/Input/Lab2_XR.inputactions";
            File.WriteAllText(path, asset.ToJson());
            Object.DestroyImmediate(asset);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<InputActionAsset>(path);
        }

        private static void Add(InputActionMap map, string name, InputActionType type, string control, string binding)
        {
            var action = map.AddAction(name, type, expectedControlLayout: control);
            action.AddBinding(binding);
        }

        private static InputActionReference Reference(InputActionAsset asset, string name)
        {
            return AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(asset)).OfType<InputActionReference>()
                .First(x => x.action.id == asset.FindAction(name, true).id);
        }

        private static XROrigin BuildRig(InputActionAsset actions, XRInteractionManager manager)
        {
            var rig = new GameObject("XR Origin - Lab 2");
            rig.transform.position = new Vector3(0, 0, -3);
            var offset = new GameObject("Camera Offset");
            offset.transform.SetParent(rig.transform, false);
            var cameraObject = new GameObject("XR Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.transform.SetParent(offset.transform, false);
            cameraObject.transform.localPosition = new Vector3(0, 1.65f, 0);
            var camera = cameraObject.AddComponent<Camera>();
            camera.nearClipPlane = 0.03f;
            camera.farClipPlane = 50;
            cameraObject.AddComponent<AudioListener>();
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            Track(cameraObject, actions, "Head");
            var origin = rig.AddComponent<XROrigin>();
            origin.Origin = rig;
            origin.Camera = camera;
            origin.CameraFloorOffsetObject = offset;
            origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
            origin.CameraYOffset = 1.65f;
            rig.AddComponent<InputActionManager>().actionAssets = new List<InputActionAsset> { actions };
            rig.AddComponent<Lab2XRBootstrap>();
            foreach (var side in new[] { "Left", "Right" })
            {
                var hand = new GameObject(side + " Controller");
                hand.transform.SetParent(offset.transform, false);
                hand.transform.localPosition = new Vector3(side == "Left" ? -0.25f : 0.25f, 1.25f, 0.45f);
                Track(hand, actions, side);
                var detector = hand.AddComponent<SphereCollider>();
                detector.radius = 0.13f;
                detector.isTrigger = true;
                var body = hand.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.useGravity = false;
                var direct = hand.AddComponent<XRDirectInteractor>();
                direct.interactionManager = manager;
                direct.handedness = side == "Left" ? InteractorHandedness.Left : InteractorHandedness.Right;
                direct.interactionLayers = RamLayer | PropsLayer;
                direct.selectInput = Button(actions, side + "/Grip");
                direct.activateInput = Button(actions, side + "/Trigger");
                direct.selectActionTrigger = XRBaseInputInteractor.InputTriggerType.State;
                var model = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                model.name = side + " Controller Visual";
                Object.DestroyImmediate(model.GetComponent<Collider>());
                model.transform.SetParent(hand.transform, false);
                model.transform.localRotation = Quaternion.Euler(60, 0, 0);
                model.transform.localScale = new Vector3(0.055f, 0.065f, 0.055f);
                model.GetComponent<Renderer>().sharedMaterial = Mat(side == "Left" ? "Cyan" : "Orange");
                if (side == "Right")
                {
                    var pointer = new GameObject("Right Teleport Ray");
                    pointer.transform.SetParent(offset.transform, false);
                    Track(pointer, actions, "RightAim");
                    var ray = pointer.AddComponent<XRRayInteractor>();
                    ray.interactionManager = manager;
                    ray.handedness = InteractorHandedness.Right;
                    ray.interactionLayers = TeleportLayer;
                    ray.selectInput = Button(actions, "Right/Trigger");
                    ray.selectActionTrigger = XRBaseInputInteractor.InputTriggerType.State;
                    ray.lineType = XRRayInteractor.LineType.ProjectileCurve;
                    ray.velocity = 6f;
                    ray.acceleration = 9.81f;
                    ray.hitClosestOnly = true;
                    ray.raycastMask = ~0;
                    ray.raycastTriggerInteraction = QueryTriggerInteraction.Ignore;
                    var line = pointer.AddComponent<LineRenderer>();
                    line.sharedMaterial = Mat("Cyan");
                    var visual = pointer.AddComponent<XRInteractorLineVisual>();
                    visual.lineWidth = 0.012f;
                    visual.stopLineAtFirstRaycastHit = true;
                    visual.smoothMovement = true;
                }
            }
            return origin;
        }

        private static XRInputButtonReader Button(InputActionAsset actions, string name) => new XRInputButtonReader
        {
            inputSourceMode = XRInputButtonReader.InputSourceMode.InputActionReference,
            inputActionReferencePerformed = Reference(actions, name),
            inputActionReferenceValue = Reference(actions, name)
        };

        private static void Track(GameObject go, InputActionAsset actions, string map)
        {
            var tracker = go.AddComponent<TrackedPoseDriver>();
            tracker.positionInput = new InputActionProperty(Reference(actions, map + "/Position"));
            tracker.rotationInput = new InputActionProperty(Reference(actions, map + "/Rotation"));
            tracker.trackingStateInput = new InputActionProperty(Reference(actions, map + "/TrackingState"));
            tracker.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
        }

        private static void BuildTeleportPad(string name, Vector3 position, float yaw, TeleportationProvider provider, XRInteractionManager manager)
        {
            var pad = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pad.name = name;
            pad.transform.position = position;
            pad.transform.localScale = new Vector3(0.85f, 0.012f, 0.85f);
            pad.GetComponent<Renderer>().sharedMaterial = Mat("Cyan");
            var destination = new GameObject(name + " Destination");
            destination.transform.position = new Vector3(position.x, 0, position.z);
            destination.transform.rotation = Quaternion.Euler(0, yaw, 0);
            var anchor = pad.AddComponent<TeleportationAnchor>();
            anchor.interactionManager = manager;
            anchor.interactionLayers = TeleportLayer;
            anchor.teleportAnchorTransform = destination.transform;
            anchor.teleportationProvider = provider;
            anchor.teleportTrigger = BaseTeleportationInteractable.TeleportTrigger.OnSelectExited;
            anchor.matchOrientation = MatchOrientation.TargetUpAndForward;
        }

        private static Material Mat(string name) => AssetDatabase.LoadAssetAtPath<Material>("Assets/Workshop/Materials/" + name + ".mat");

        private static TextMesh MakeText(string name, Vector3 position, string content, float scale)
        {
            var go = new GameObject(name);
            go.transform.position = position;
            var text = go.AddComponent<TextMesh>();
            text.text = content;
            text.fontSize = 48;
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.GetComponent<Renderer>().sharedMaterial = text.font.material;
            text.characterSize = scale;
            text.anchor = TextAnchor.UpperCenter;
            text.alignment = TextAlignment.Center;
            text.color = new Color(0.84f, 0.94f, 1);
            return text;
        }

        private static void RewriteText(string name, string value, float? size)
        {
            var go = GameObject.Find(name);
            if (go == null) return;
            var text = go.GetComponent<TextMesh>();
            if (text == null) return;
            text.text = value;
            if (size.HasValue) text.characterSize = size.Value;
            Vector3 extent = text.GetComponent<Renderer>().bounds.size;
            float width = name == "Controls instructions" ? 1.05f : 1.18f;
            float height = name == "Controls instructions" ? 0.85f : 0.32f;
            if (name != "Lab index" && extent.x > 0 && extent.y > 0)
                text.transform.localScale *= Mathf.Min(1f, width / extent.x, height / extent.y);
        }

        [MenuItem("VR Labs/Lab 2/Build Windows Player")]
        public static void BuildWindows()
        {
            string executable = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Windows_Lab2/VR_AR_Lab2.exe"));
            Directory.CreateDirectory(Path.GetDirectoryName(executable));
            PlayerSettings.companyName = "VR Labs";
            PlayerSettings.productName = "PC Assembly Workshop - Lab 2 VR";
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.runInBackground = true;
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath }, locationPathName = executable,
                target = BuildTarget.StandaloneWindows64, options = BuildOptions.None
            });
            if (report.summary.result != BuildResult.Succeeded) throw new Exception("Lab 2 Windows build failed: " + report.summary.result);
            Debug.Log("LAB2_BUILD_READY: " + executable);
        }
    }
}
