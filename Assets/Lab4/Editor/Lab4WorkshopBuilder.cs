using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.Hands.OpenXR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.OpenXR;
using Object = UnityEngine.Object;

namespace VRLabs.Editor
{
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class Lab4WorkshopBuilder
    {
        public const string ScenePath = "Assets/Lab4/Scenes/Lab4_HandWorkshop.unity";
        [MenuItem("VR Labs/Lab 4/Open Hand Workshop")]
        public static void OpenScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath);
        }
        public static void StartSimulatorCheck()
        {
            OpenScene();
            if (EditorSceneManager.GetActiveScene().path == ScenePath) EditorApplication.delayCall += EditorApplication.EnterPlaymode;
        }
        public static void BuildAll() { BuildScene(); BuildWindows(); }

        [MenuItem("VR Labs/Lab 4/Build Hand Workshop")]
        public static void BuildScene()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Directory.CreateDirectory("Assets/Lab4/Scenes"); Directory.CreateDirectory("Assets/Lab4/Input");
            AssetDatabase.Refresh();
            FeatureHelpers.RefreshFeatures(BuildTargetGroup.Standalone);
            var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
            var handFeature = settings.GetFeature<HandTracking>();
            if (handFeature == null) throw new InvalidOperationException("XR Hands / Hand Tracking Subsystem feature unavailable.");
            handFeature.enabled = true; EditorUtility.SetDirty(handFeature); EditorUtility.SetDirty(settings);
            var scene = EditorSceneManager.OpenScene(Lab2WorkshopBuilder.ScenePath);
            EditorSceneManager.SaveScene(scene, ScenePath);
            var rig = Object.FindFirstObjectByType<XROrigin>();
            rig.name = "XR Origin - Lab 4 Hands"; rig.transform.position = new Vector3(0, 0, -.5f);
            Object.DestroyImmediate(rig.GetComponent<Lab2XRBootstrap>());
            foreach (var diag in Object.FindObjectsByType<Lab2XRDiagnostics>(FindObjectsSortMode.None)) Object.DestroyImmediate(diag);
            foreach (var interactor in Object.FindObjectsByType<XRDirectInteractor>(FindObjectsSortMode.None)) Object.DestroyImmediate(interactor.gameObject);
            foreach (var ray in Object.FindObjectsByType<XRRayInteractor>(FindObjectsSortMode.None)) Object.DestroyImmediate(ray.gameObject);
            foreach (var go in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None).Where(t => t.name.StartsWith("Teleport ")).ToArray())
                if (go) Object.DestroyImmediate(go.gameObject);
            var bootstrap = rig.gameObject.AddComponent<Lab4XRBootstrap>();
            var trackingSpace = rig.CameraFloorOffsetObject.transform;
            var headActions = HeadActions();
            rig.GetComponent<InputActionManager>().actionAssets = new List<InputActionAsset> { headActions };
            var head = rig.Camera.GetComponent<TrackedPoseDriver>();
            head.positionInput = new InputActionProperty(Ref(headActions, "Head/Position"));
            head.rotationInput = new InputActionProperty(Ref(headActions, "Head/Rotation"));
            head.trackingStateInput = new InputActionProperty(Ref(headActions, "Head/TrackingState"));
            var manager = Object.FindFirstObjectByType<XRInteractionManager>();
            var left = MakeHand(true, trackingSpace, manager);
            var right = MakeHand(false, trackingSpace, manager);

            var originalProgress = Object.FindFirstObjectByType<Lab2Progress>();
            if (originalProgress.statusText) Object.DestroyImmediate(originalProgress.statusText.gameObject);
            originalProgress.statusText = null;
            var progress = new GameObject("Lab 4 Hand Training Progress").AddComponent<Lab4Progress>();
            progress.left = left; progress.right = right; progress.bootstrap = bootstrap;
            progress.button = MakeControl("Finger Button", new Vector3(-1.27f, 1.42f, .61f), Lab4PhysicalControl.ControlKind.Button, "01 / КНОПКА");
            progress.toggle = MakeControl("Finger Toggle", new Vector3(-.79f, 1.42f, .61f), Lab4PhysicalControl.ControlKind.Toggle, "02 / ЖИВЛЕННЯ");
            progress.slider = MakeControl("Finger Slider", new Vector3(-.22f, 1.42f, .61f), Lab4PhysicalControl.ControlKind.Slider, "03 / ПОВЗУНОК");

            var modules = Object.FindObjectsByType<Lab2Part>(FindObjectsSortMode.None).Where(p => p.isRam).OrderBy(p => p.name).ToArray();
            if (modules.Length == 0) throw new InvalidOperationException("RAM module is missing.");
            for (int i = 1; i < modules.Length; i++) Object.DestroyImmediate(modules[i].gameObject);
            progress.ram = modules[0]; progress.ram.name = "Hand Training RAM";
            progress.ram.transform.position = new Vector3(-.45f, 1.23f, 1.02f);
            progress.ram.transform.rotation = Quaternion.Euler(90, 0, 0);
            GameObject.Find("Motherboard Assembly").transform.position += new Vector3(.50f, 0, -.38f);
            progress.socket = Object.FindFirstObjectByType<Lab2RamSocket>();
            progress.socket.socketActive = true;
            progress.socket.recycleDelayTime = .5f;
            Box("Hand status backing", new Vector3(0, 2.17f, 1.80f), new Vector3(3.05f, .73f, .045f), Mat("Dark"));
            progress.statusText = Label("Hand tracking status", "ЛР4 / ВЗАЄМОДІЯ РУКАМИ", new Vector3(0, 2.17f, 1.771f), .032f, 2.9f);
            Label("Hand gesture instructions", "1 — РОЗКРИТИ   2 — ВКАЗАТИ   3 — ЩИПОК", new Vector3(0, 1.04f, 1.20f), .008f, 1.5f);
            var labIndex = GameObject.Find("Lab index")?.GetComponent<TextMesh>(); if (labIndex) labIndex.text = "LAB 04";
            var controlsText = GameObject.Find("Controls instructions")?.GetComponent<TextMesh>();
            if (controlsText) controlsText.text = "HAND TRACKING\nPINCH TO GRAB\nPOINT TO TOUCH\nRELEASE IN SOCKET";
            var notes = GameObject.Find("Lab notes")?.GetComponent<TextMesh>(); if (notes) notes.text = "OPENXR HAND JOINTS\nPINCH / POKE\nASSEMBLE / REMOVE";
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene, ScenePath);
            var scenes = EditorBuildSettings.scenes.ToList();
            if (!scenes.Any(s => s.path == ScenePath)) scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets(); Debug.Log("LAB4_SCENE_READY: " + ScenePath);
        }
        static Lab4HandDriver MakeHand(bool left, Transform space, XRInteractionManager manager)
        {
            var root = new GameObject(left ? "Left Tracked Hand" : "Right Tracked Hand");
            root.transform.SetParent(space, false);
            var driver = root.AddComponent<Lab4HandDriver>(); driver.leftHand = left; driver.trackingSpace = space;
            driver.handMaterial = Mat(left ? "Cyan" : "Orange");
            var grip = new GameObject("Joint Pinch Interactor"); grip.transform.SetParent(root.transform, false);
            var area = grip.AddComponent<SphereCollider>(); area.radius = .075f; area.isTrigger = true;
            var body = grip.AddComponent<Rigidbody>(); body.isKinematic = true; body.useGravity = false;
            var direct = grip.AddComponent<XRDirectInteractor>(); direct.interactionManager = manager;
            direct.handedness = left ? InteractorHandedness.Left : InteractorHandedness.Right;
            direct.interactionLayers = (1 << 1) | (1 << 2);
            direct.selectInput = new XRInputButtonReader { inputSourceMode = XRInputButtonReader.InputSourceMode.ObjectReference };
            direct.selectInput.SetObjectReference(driver);
            direct.activateInput = new XRInputButtonReader { inputSourceMode = XRInputButtonReader.InputSourceMode.Unused };
            direct.selectActionTrigger = XRBaseInputInteractor.InputTriggerType.State;
            driver.direct = direct;
            var tip = new GameObject("Index fingertip contact"); tip.transform.SetParent(root.transform, false);
            var ball = tip.AddComponent<SphereCollider>(); ball.radius = .012f; ball.isTrigger = true;
            var rb = tip.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            tip.AddComponent<Lab4Finger>().hand = driver; driver.indexTip = tip.transform;
            return driver;
        }
        static Lab4PhysicalControl MakeControl(string name, Vector3 position, Lab4PhysicalControl.ControlKind kind, string title)
        {
            var root = new GameObject(name); root.transform.position = position;
            var trigger = root.AddComponent<BoxCollider>(); trigger.isTrigger = true;
            float width = kind == Lab4PhysicalControl.ControlKind.Slider ? .46f : .32f;
            trigger.size = new Vector3(width, .24f, .12f); trigger.center = new Vector3(0, 0, .02f);
            var control = root.AddComponent<Lab4PhysicalControl>(); control.kind = kind;
            control.idleMaterial = Mat("Orange"); control.activeMaterial = Mat("Success");
            Box(name + " housing", position + Vector3.forward * .10f, new Vector3(width + .04f, .29f, .08f), Mat("Dark"), root.transform);
            var moving = Box(name + " actuator", position + Vector3.forward * .02f, kind == Lab4PhysicalControl.ControlKind.Slider ? new Vector3(.075f, .12f, .04f) : new Vector3(.20f, .16f, .07f), Mat("Orange"), root.transform, false);
            control.movingPart = moving.transform; control.indicator = moving.GetComponent<Renderer>();
            if (kind == Lab4PhysicalControl.ControlKind.Slider)
                Box("Slider rail", position + Vector3.forward * .055f, new Vector3(.38f, .025f, .025f), Mat("Metal"), root.transform, false);
            string widestValue = kind == Lab4PhysicalControl.ControlKind.Toggle ? "НЕ ПІДТВЕРДЖЕНО" : kind == Lab4PhysicalControl.ControlKind.Button ? "НАТИСКАНЬ: 999" : "100 %";
            control.valueLabel = Label(name + " value", widestValue, position + new Vector3(0, -.105f, -.055f), .019f, width, root.transform);
            Label(name + " title", title, position + new Vector3(0, .22f, -.02f), .022f, width + .05f, root.transform);
            return control;
        }
        static Material Mat(string name) => AssetDatabase.LoadAssetAtPath<Material>("Assets/Workshop/Materials/" + name + ".mat");
        static GameObject Box(string name, Vector3 position, Vector3 scale, Material mat, Transform parent = null, bool collider = true)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = name;
            go.transform.SetParent(parent, true); go.transform.position = position; go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }
        static TextMesh Label(string name, string text, Vector3 position, float size, float width, Transform parent = null)
        {
            var go = new GameObject(name); go.transform.SetParent(parent, true); go.transform.position = position;
            var t = go.AddComponent<TextMesh>(); t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.GetComponent<Renderer>().sharedMaterial = t.font.material; t.fontSize = 48; t.characterSize = size;
            t.anchor = TextAnchor.MiddleCenter; t.alignment = TextAlignment.Center; t.color = Color.white; t.text = text;
            var extent = t.GetComponent<Renderer>().bounds.size.x;
            if (extent > width) go.transform.localScale = Vector3.one * width / extent;
            return t;
        }
        static InputActionAsset HeadActions()
        {
            var asset = ScriptableObject.CreateInstance<InputActionAsset>(); var head = asset.AddActionMap("Head");
            head.AddAction("Position", InputActionType.Value, "<XRHMD>/centerEyePosition", expectedControlLayout: "Vector3");
            head.AddAction("Rotation", InputActionType.Value, "<XRHMD>/centerEyeRotation", expectedControlLayout: "Quaternion");
            head.AddAction("TrackingState", InputActionType.Value, "<XRHMD>/trackingState", expectedControlLayout: "Integer");
            string path = "Assets/Lab4/Input/Lab4_Head.inputactions";
            File.WriteAllText(path, asset.ToJson()); Object.DestroyImmediate(asset);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<InputActionAsset>(path);
        }
        static InputActionReference Ref(InputActionAsset a, string n) => AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(a)).OfType<InputActionReference>().First(r => r.action.id == a.FindAction(n, true).id);
        [MenuItem("VR Labs/Lab 4/Build Windows Player")]
        public static void BuildWindows()
        {
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Windows_Lab4/VR_AR_Lab4.exe"));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            PlayerSettings.companyName = "VR Labs"; PlayerSettings.productName = "PC Assembly Workshop - Lab 4 Hands";
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.defaultScreenWidth = 1440; PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed; PlayerSettings.runInBackground = true;
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = new[] { ScenePath }, locationPathName = path, target = BuildTarget.StandaloneWindows64, options = BuildOptions.None });
            if (report.summary.result != BuildResult.Succeeded) throw new Exception("Lab4 build failed: " + report.summary.result);
            Debug.Log("LAB4_BUILD_READY: " + path);
        }
    }
}
