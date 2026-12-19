using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;
using UnityEngine.XR.Interaction.Toolkit.UI;
using Object = UnityEngine.Object;

namespace VRLabs.Editor
{
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class Lab6WorkshopBuilder
    {
        public const string ScenePath = "Assets/Lab6/Scenes/Lab6_MixedReality.unity";

        [MenuItem("VR Labs/Lab 6/Open Mixed Reality")]
        public static void OpenScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath);
        }
        public static void StartSimulatorCheck()
        {
            OpenScene();
            if (EditorSceneManager.GetActiveScene().path != ScenePath) return;
            var args = Environment.GetCommandLineArgs();
            bool saved = args.Contains("--lab6-exit-after-save"), restored = args.Contains("--lab6-exit-after-restore");
            if (saved || restored)
            {
                double completed = -1;
                void CheckCompletion()
                {
                    if (!EditorApplication.isPlaying) return;
                    var store = Object.FindAnyObjectByType<Lab6AnchorStore>();
                    var experience = Object.FindAnyObjectByType<Lab6Experience>();
                    bool done = experience != null && experience.ObjectPlaced && experience.room.Ready &&
                        store != null && store.Anchor != null && store.Anchor.IsTracked && !store.Busy &&
                        ((saved && store.State == "Saved" && store.Saves > 0) || (restored && store.State == "Restored" && store.Loads > 0));
                    if (!done) { completed = -1; return; }
                    if (completed < 0) completed = EditorApplication.timeSinceStartup;
                    if (EditorApplication.timeSinceStartup - completed < 10) return;
                    EditorApplication.update -= CheckCompletion;
                    Debug.Log("LAB6_VERIFICATION_SESSION_FINISHED: " + store.State + " " + store.SavedUuid);
                    EditorApplication.Exit(0);
                }
                EditorApplication.update += CheckCompletion;
            }
            EditorApplication.delayCall += EditorApplication.EnterPlaymode;
        }
        public static void BuildAll() { BuildScene(); BuildWindows(); }

        [MenuItem("VR Labs/Lab 6/Build Mixed Reality Scene")]
        public static void BuildScene()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Lab2WorkshopBuilder.ConfigureXR();
            // Persist the selected feature set, so Meta's editor initializer does not
            // reapply its defaults (including optional proximity) on the next launch.
            foreach (var target in new[] { BuildTargetGroup.Standalone, BuildTargetGroup.Android })
            {
                var set = OpenXRFeatureSetManager.GetFeatureSetWithId(target, "com.meta.openxr.featureset.metaxr");
                if (set == null) throw new InvalidOperationException("Meta XR feature set missing for " + target);
                set.isEnabled = true;
                OpenXRFeatureSetManager.SetFeaturesFromEnabledFeatureSets(target);
            }
            PlayerSettings.companyName = "VR Labs";
            PlayerSettings.productName = "PC Assembly Workshop - Lab 6 Mixed Reality";
            var xr = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
            var feature = xr.GetFeature<Meta.XR.MetaXRFeature>();
            if (feature == null) throw new InvalidOperationException("Meta XR OpenXR Feature missing.");
            feature.enabled = true; EditorUtility.SetDirty(feature); EditorUtility.SetDirty(xr);
            // Simulator 207.1 does not implement the optional proximity paths. Keep ordinary Touch input.
            var proximity = xr.GetFeature<Meta.XR.OculusTouchControllerProximityProfile>();
            if (proximity != null) { proximity.enabled = false; EditorUtility.SetDirty(proximity); }
            var config = OVRProjectConfig.CachedProjectConfig;
            config.insightPassthroughSupport = OVRProjectConfig.FeatureSupport.Supported;
            config.sceneSupport = OVRProjectConfig.FeatureSupport.Supported;
            config.anchorSupport = OVRProjectConfig.AnchorSupport.Enabled;
            OVRProjectConfig.CommitProjectConfig(config);
            PlayerSettings.preserveFramebufferAlpha = true;
            Directory.CreateDirectory("Assets/Lab6/Scenes");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject("Lab6 OpenXR Bootstrap").AddComponent<Lab6Bootstrap>();
            var runtime = new GameObject("Meta XR Runtime");
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.meta.xr.sdk.core/Prefabs/OVRCameraRig.prefab");
            if (prefab == null) throw new InvalidOperationException("OVRCameraRig prefab missing.");
            var rigObject = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            rigObject.transform.SetParent(runtime.transform, false);
            var rig = rigObject.GetComponent<OVRCameraRig>();
            rig.usePerEyeCameras = false;
            foreach (var emulator in rigObject.GetComponentsInChildren<OVRHeadsetEmulator>(true)) emulator.enabled = false;
            var manager = rigObject.GetComponent<OVRManager>();
            if (manager == null) manager = rigObject.AddComponent<OVRManager>();
            manager.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel;
            manager.isInsightPassthroughEnabled = true;
            var passthrough = rigObject.AddComponent<OVRPassthroughLayer>();
            passthrough.hidden = false; passthrough.textureOpacity = 1;
            var camera = rig.centerEyeAnchor.GetComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.clear;
            camera.allowHDR = false; camera.nearClipPlane = .05f; camera.farClipPlane = 30;
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            foreach (var other in rigObject.GetComponentsInChildren<Camera>(true)) if (other != camera) other.enabled = false;
            if (camera.GetComponent<AudioListener>() == null) camera.gameObject.AddComponent<AudioListener>();

            var interaction = runtime.AddComponent<XRInteractionManager>();
            var actions = AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/Lab3/Input/Lab3_UI.inputactions");
            runtime.AddComponent<InputActionManager>().actionAssets = new System.Collections.Generic.List<InputActionAsset> { actions };
            foreach (var side in new[] { "Left", "Right" })
            {
                var go = new GameObject(side + " MR UI ray"); go.transform.SetParent(rig.trackingSpace, false);
                var driver = go.AddComponent<TrackedPoseDriver>();
                driver.positionInput = new InputActionProperty(Ref(actions, side + "Aim/Position"));
                driver.rotationInput = new InputActionProperty(Ref(actions, side + "Aim/Rotation"));
                driver.trackingStateInput = new InputActionProperty(Ref(actions, side + "Aim/TrackingState"));
                var ray = go.AddComponent<XRRayInteractor>(); ray.interactionManager = interaction;
                ray.handedness = side == "Left" ? InteractorHandedness.Left : InteractorHandedness.Right;
                ray.interactionLayers = 0; ray.enableUIInteraction = true;
                ray.selectInput = new XRInputButtonReader { inputSourceMode = XRInputButtonReader.InputSourceMode.Unused };
                ray.uiPressInput = new XRInputButtonReader { inputSourceMode = XRInputButtonReader.InputSourceMode.InputActionReference, inputActionReferencePerformed = Ref(actions, side + "Aim/Press") };
                ray.lineType = XRRayInteractor.LineType.StraightLine; ray.maxRaycastDistance = 8;
                ray.raycastTriggerInteraction = QueryTriggerInteraction.Ignore;
                go.AddComponent<LineRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Workshop/Materials/" + (side == "Left" ? "Cyan" : "Orange") + ".mat");
                var line = go.AddComponent<XRInteractorLineVisual>(); line.lineWidth = .003f; line.lineLength = 4; line.overrideInteractorLineLength = true; line.stopLineAtFirstRaycastHit = true;
                var hand = GameObject.CreatePrimitive(PrimitiveType.Sphere); hand.name = side + " tracked hand";
                hand.transform.SetParent(go.transform, false); hand.transform.localScale = Vector3.one * .035f;
                Object.DestroyImmediate(hand.GetComponent<Collider>());
                hand.GetComponent<Renderer>().sharedMaterial = go.GetComponent<LineRenderer>().sharedMaterial;
            }
            var events = new GameObject("XR UI EventSystem", typeof(EventSystem)); events.transform.SetParent(runtime.transform, false);
            var module = events.AddComponent<XRUIInputModule>(); module.enableXRInput = true; module.enableMouseInput = true;
            module.activeInputMode = XRUIInputModule.ActiveInputMode.InputSystemActions; module.uiCamera = camera;
            var experienceObject = new GameObject("Lab6 Mixed Reality Experience");
            var locator = experienceObject.AddComponent<Lab6RoomLocator>();
            var store = experienceObject.AddComponent<Lab6AnchorStore>();
            var experience = experienceObject.AddComponent<Lab6Experience>();
            experience.userCamera = camera; experience.bootstrap = root; experience.room = locator; experience.anchors = store;
            experience.modulePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Workshop/Prefabs/RAM_Module.prefab");
            experience.menuAction = Ref(actions, "Menu/Toggle");
            root.runtimeRoot = runtime; root.experience = experience;
            runtime.SetActive(false);
            var light = new GameObject("Digital object light").AddComponent<Light>();
            light.type = LightType.Directional; light.intensity = 1.2f; light.transform.rotation = Quaternion.Euler(45, -35, 0);
            RenderSettings.skybox = null; RenderSettings.ambientMode = AmbientMode.Flat; RenderSettings.ambientLight = new Color(.6f, .65f, .7f);
            EditorSceneManager.SaveScene(scene, ScenePath);
            var scenes = EditorBuildSettings.scenes.Where(x => x.path != ScenePath).ToList(); scenes.Add(new EditorBuildSettingsScene(ScenePath, true)); EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets(); Debug.Log("LAB6_SCENE_READY: " + ScenePath);
        }

        static InputActionReference Ref(InputActionAsset actions, string name) => AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(actions)).OfType<InputActionReference>().First(x => x.action.id == actions.FindAction(name, true).id);

        [MenuItem("VR Labs/Lab 6/Build Windows Player")]
        public static void BuildWindows()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Windows_Lab6/VR_AR_Lab6.exe"));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            PlayerSettings.companyName = "VR Labs"; PlayerSettings.productName = "PC Assembly Workshop - Lab 6 Mixed Reality";
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.defaultScreenWidth = 1440; PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed; PlayerSettings.runInBackground = true;
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = new[] { ScenePath }, locationPathName = path, target = BuildTarget.StandaloneWindows64, options = BuildOptions.None });
            if (report.summary.result != BuildResult.Succeeded) throw new Exception("Lab 6 build failed: " + report.summary.result);
            Debug.Log("LAB6_BUILD_READY: " + path);
        }
    }

    // Core SDK 210 injects editor connection credentials into this optional
    // Resources asset at build callback order 1, even when its agent is disabled.
    // Lab players do not use that agent; keep machine credentials out of builds.
    public sealed class Lab6BuildCredentialCleanup : IPreprocessBuildWithReport
    {
        public int callbackOrder => 10000;
        public void OnPreprocessBuild(BuildReport report)
        {
            var asset = AssetDatabase.LoadMainAssetAtPath("Assets/Resources/DevAgentSettings.asset");
            if (asset == null) return;
            var settings = new SerializedObject(asset);
            foreach (var name in new[] { "accessToken", "witClientAccessToken", "serverAddress" })
            {
                var property = settings.FindProperty(name);
                if (property == null) throw new BuildFailedException("Unknown Meta developer settings schema: " + name);
                property.stringValue = string.Empty;
            }
            var enabled = settings.FindProperty("enabled");
            if (enabled == null) throw new BuildFailedException("Unknown Meta developer settings schema: enabled");
            enabled.boolValue = false;
            settings.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            settings.Update();
            if (settings.FindProperty("enabled").boolValue ||
                new[] { "accessToken", "witClientAccessToken", "serverAddress" }.Any(name => !string.IsNullOrEmpty(settings.FindProperty(name).stringValue)))
                throw new BuildFailedException("Optional Meta developer settings were not cleared.");
            Debug.Log("LAB6_BUILD_PRIVATE_AGENT_SETTINGS_CLEARED: enabled=false; accessTokenEmpty=true; witClientAccessTokenEmpty=true; serverAddressEmpty=true");
        }
    }
}
