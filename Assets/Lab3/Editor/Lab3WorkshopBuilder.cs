using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.UI;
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
    public static class Lab3WorkshopBuilder
    {
        public const string ScenePath = "Assets/Lab3/Scenes/Lab3_SpatialUI.unity";
        const string Root = "Assets/Lab3";
        [MenuItem("VR Labs/Lab 3/Open Spatial UI")]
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

        [MenuItem("VR Labs/Lab 3/Build Spatial UI Scene")]
        public static void BuildScene()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Directory.CreateDirectory(Root + "/Scenes"); Directory.CreateDirectory(Root + "/Input");
            AssetDatabase.Refresh();
            var scene = EditorSceneManager.OpenScene(Lab2WorkshopBuilder.ScenePath);
            EditorSceneManager.SaveScene(scene, ScenePath);
            var camera = Camera.main;
            var bootstrap = Object.FindFirstObjectByType<Lab2XRBootstrap>();
            var rig = bootstrap.gameObject;
            Object.DestroyImmediate(bootstrap);
            rig.AddComponent<Lab3XRBootstrap>(); rig.name = "XR Origin - Lab 3";
            foreach (var diag in Object.FindObjectsByType<Lab2XRDiagnostics>(FindObjectsSortMode.None)) Object.DestroyImmediate(diag);
            var manager = Object.FindFirstObjectByType<XRInteractionManager>();
            var actions = CreateActions();
            rig.GetComponent<InputActionManager>().actionAssets.Add(actions);
            var offset = camera.transform.parent;
            var panel = new GameObject("Spatial Training Tablet").AddComponent<Lab3Panel>();
            panel.userCamera = camera;
            var coordinator = new GameObject("Lab 3 UI Coordinator").AddComponent<Lab3UiCoordinator>();
            coordinator.Panel = panel; coordinator.UserCamera = camera;
            coordinator.TeleportRay = GameObject.Find("Right Teleport Ray").GetComponent<XRRayInteractor>();
            coordinator.TeleportRay.enableUIInteraction = false;
            coordinator.MenuAction = Ref(actions, "Menu/Toggle");
            var rays = new List<XRRayInteractor>(); var pokes = new List<XRPokeInteractor>();
            foreach (string side in new[] { "Left", "Right" })
            {
                var rayObject = new GameObject(side + " UI Ray");
                rayObject.transform.SetParent(offset, false);
                Track(rayObject, actions, side + "Aim");
                var ray = rayObject.AddComponent<XRRayInteractor>();
                ray.interactionManager = manager;
                ray.handedness = side == "Left" ? InteractorHandedness.Left : InteractorHandedness.Right;
                ray.interactionLayers = (1 << 1) | (1 << 2);
                ray.enableUIInteraction = true;
                ray.blockUIOnInteractableSelection = false;
                ray.selectInput = new XRInputButtonReader { inputSourceMode = XRInputButtonReader.InputSourceMode.Unused };
                ray.uiPressInput = new XRInputButtonReader { inputSourceMode = XRInputButtonReader.InputSourceMode.InputActionReference, inputActionReferencePerformed = Ref(actions, side + "Aim/Press") };
                ray.lineType = XRRayInteractor.LineType.StraightLine;
                ray.maxRaycastDistance = 5f;
                ray.raycastMask = ~0; ray.raycastTriggerInteraction = QueryTriggerInteraction.Ignore;
                ray.hitClosestOnly = true;
                rayObject.AddComponent<LineRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Workshop/Materials/" + (side == "Left" ? "Cyan" : "Orange") + ".mat");
                var line = rayObject.AddComponent<XRInteractorLineVisual>();
                line.lineWidth = 0.004f; line.lineLength = 3; line.overrideInteractorLineLength = true;
                line.stopLineAtFirstRaycastHit = true; line.smoothMovement = true;
                rays.Add(ray);
                var hand = GameObject.Find(side + " Controller");
                var tip = new GameObject(side + " Poke"); tip.transform.SetParent(hand.transform, false);
                tip.transform.localPosition = new Vector3(0, 0, 0.12f);
                var poke = tip.AddComponent<XRPokeInteractor>();
                poke.interactionManager = manager; poke.handedness = ray.handedness;
                poke.interactionLayers = 0; poke.enableUIInteraction = true;
                poke.pokeDepth = 0.08f; poke.pokeWidth = 0.02f; poke.physicsLayerMask = ~0;
                poke.attachTransform = tip.transform;
                var visual = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                visual.name = side + " Poke Tip"; Object.DestroyImmediate(visual.GetComponent<Collider>());
                visual.transform.SetParent(tip.transform, false); visual.transform.localScale = Vector3.one * 0.018f;
                visual.GetComponent<Renderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Workshop/Materials/" + (side == "Left" ? "Cyan" : "Orange") + ".mat");
                pokes.Add(poke);
            }
            coordinator.UiRays = rays.ToArray(); coordinator.Pokes = pokes.ToArray();
            foreach (var ev in Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None)) Object.DestroyImmediate(ev.gameObject);
            var events = new GameObject("XR UI EventSystem", typeof(EventSystem));
            var module = events.AddComponent<XRUIInputModule>();
            module.enableXRInput = true; module.enableMouseInput = true;
            module.activeInputMode = XRUIInputModule.ActiveInputMode.InputSystemActions;
            module.uiCamera = camera;
            coordinator.OpenPlaque = MakeOpenPlaque(coordinator, camera);
            var cards = new GameObject("Component Information Cards").AddComponent<Lab3InfoCards>();
            cards.userCamera = camera;
            foreach (var part in Object.FindObjectsByType<Lab2Part>(FindObjectsSortMode.None)) part.gameObject.AddComponent<Lab3PartInfo>().cards = cards;
            var diagnostics = coordinator.gameObject.AddComponent<Lab3UiDiagnostics>();
            diagnostics.panel = panel; diagnostics.coordinator = coordinator; diagnostics.cards = cards;
            var progress = Object.FindFirstObjectByType<Lab2Progress>();
            if (progress.statusText != null)
                progress.statusText.text = "ЛР3 / ПРОСТОРОВИЙ ІНТЕРФЕЙС\nМеню / A або F1 — відкрити планшет\nTrigger — натиснути • кінчик контролера — дотик\nНаведіть промінь на деталь, щоб побачити картку";
            progress.statusText = null;
            var index = GameObject.Find("Lab index")?.GetComponent<TextMesh>(); if (index != null) index.text = "LAB 03";
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] {
                new EditorBuildSettingsScene("Assets/Workshop/Scenes/Lab1_Workshop.unity", true),
                new EditorBuildSettingsScene(Lab2WorkshopBuilder.ScenePath, true), new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets(); Debug.Log("LAB3_SCENE_READY: " + ScenePath);
        }

        static GameObject MakeOpenPlaque(Lab3UiCoordinator coordinator, Camera camera)
        {
            var go = new GameObject("Open Tablet Plaque", typeof(RectTransform), typeof(Canvas), typeof(TrackedDeviceGraphicRaycaster));
            var rect = go.GetComponent<RectTransform>(); rect.sizeDelta = new Vector2(560, 170);
            rect.localScale = Vector3.one * 0.0012f;
            rect.position = new Vector3(0, 1.55f, -2.05f);
            var canvas = go.GetComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace; canvas.worldCamera = camera;
            var bg = go.AddComponent<Image>(); bg.color = new Color(0.035f, 0.13f, 0.19f);
            var button = go.AddComponent<Button>(); button.targetGraphic = bg;
            var colors = button.colors; colors.highlightedColor = new Color(0.4f, 0.9f, 1); colors.pressedColor = new Color(0.3f, 0.7f, 0.9f); button.colors = colors;
            UnityEventTools.AddPersistentListener(button.onClick, coordinator.OpenPanel);
            var label = new GameObject("Open Tablet Label", typeof(RectTransform), typeof(Text)); label.transform.SetParent(go.transform, false);
            var textRect = label.GetComponent<RectTransform>(); textRect.anchorMin = Vector2.zero; textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(16, 12); textRect.offsetMax = new Vector2(-16, -12);
            var text = label.GetComponent<Text>(); text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 30; text.alignment = TextAnchor.MiddleCenter; text.raycastTarget = false;
            text.text = "ВІДКРИТИ ПЛАНШЕТ\nTrigger або дотик\nМеню / A / F1";
            return go;
        }

        static InputActionAsset CreateActions()
        {
            var asset = ScriptableObject.CreateInstance<InputActionAsset>();
            var menu = asset.AddActionMap("Menu");
            var toggle = menu.AddAction("Toggle", InputActionType.Button, expectedControlLayout: "Button");
            toggle.AddBinding("<XRController>{LeftHand}/menuButton");
            toggle.AddBinding("<XRController>{RightHand}/primaryButton"); toggle.AddBinding("<Keyboard>/f1");
            foreach (string side in new[] { "Left", "Right" })
            {
                var map = asset.AddActionMap(side + "Aim"); string device = "<XRController>{" + side + "Hand}";
                map.AddAction("Position", InputActionType.Value, device + "/pointerPosition", expectedControlLayout: "Vector3");
                map.AddAction("Rotation", InputActionType.Value, device + "/pointerRotation", expectedControlLayout: "Quaternion");
                map.AddAction("TrackingState", InputActionType.Value, device + "/trackingState", expectedControlLayout: "Integer");
                map.AddAction("Press", InputActionType.Button, device + "/triggerPressed", expectedControlLayout: "Button");
            }
            string path = Root + "/Input/Lab3_UI.inputactions";
            File.WriteAllText(path, asset.ToJson()); Object.DestroyImmediate(asset);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<InputActionAsset>(path);
        }
        static InputActionReference Ref(InputActionAsset a, string name) => AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(a)).OfType<InputActionReference>().First(x => x.action.id == a.FindAction(name, true).id);
        static void Track(GameObject go, InputActionAsset a, string map)
        {
            var driver = go.AddComponent<TrackedPoseDriver>();
            driver.positionInput = new InputActionProperty(Ref(a, map + "/Position"));
            driver.rotationInput = new InputActionProperty(Ref(a, map + "/Rotation"));
            driver.trackingStateInput = new InputActionProperty(Ref(a, map + "/TrackingState"));
        }
        [MenuItem("VR Labs/Lab 3/Build Windows Player")]
        public static void BuildWindows()
        {
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Windows_Lab3/VR_AR_Lab3.exe"));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            PlayerSettings.companyName = "VR Labs"; PlayerSettings.productName = "PC Assembly Workshop - Lab 3 Spatial UI";
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.defaultScreenWidth = 1440; PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed; PlayerSettings.runInBackground = true;
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = new[] { ScenePath }, locationPathName = path, target = BuildTarget.StandaloneWindows64, options = BuildOptions.None });
            if (report.summary.result != BuildResult.Succeeded) throw new Exception("Lab 3 build failed: " + report.summary.result);
            Debug.Log("LAB3_BUILD_READY: " + path);
        }
    }
}
