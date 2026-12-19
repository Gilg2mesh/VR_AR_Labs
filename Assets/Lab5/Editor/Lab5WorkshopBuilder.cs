using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VRLabs.Editor
{
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class Lab5WorkshopBuilder
    {
        public const string ScenePath = "Assets/Lab5/Scenes/Lab5_NetworkWorkshop.unity";
        [MenuItem("VR Labs/Lab 5/Open Network Workshop")]
        public static void OpenScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            // The exercise uses an HTTP mock service bound to loopback.
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
            EditorSceneManager.OpenScene(ScenePath);
        }
        public static void StartSimulatorCheck()
        {
            OpenScene();
            if (EditorSceneManager.GetActiveScene().path == ScenePath) EditorApplication.delayCall += EditorApplication.EnterPlaymode;
        }
        public static void BuildAll() { BuildScene(); BuildWindows(); }
        [MenuItem("VR Labs/Lab 5/Build Network Scene")]
        public static void BuildScene()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Directory.CreateDirectory("Assets/Lab5/Scenes"); AssetDatabase.Refresh();
            var scene = EditorSceneManager.OpenScene(Lab3WorkshopBuilder.ScenePath);
            EditorSceneManager.SaveScene(scene, ScenePath);
            var old = Object.FindFirstObjectByType<Lab3XRBootstrap>();
            var rig = old.gameObject; Object.DestroyImmediate(old); rig.AddComponent<Lab5XRBootstrap>(); rig.name = "XR Origin - Lab 5";
            var panel = Object.FindFirstObjectByType<Lab3Panel>();
            panel.State = panel.GetComponent<Lab3TrainingState>() ?? panel.gameObject.AddComponent<Lab3TrainingState>();
            var network = new GameObject("Lab 5 HTTP client").AddComponent<Lab5NetworkClient>(); network.trainingState = panel.State;
            var dashboard = new GameObject("Lab 5 Network Dashboard").AddComponent<Lab5Dashboard>(); dashboard.panel = panel; dashboard.client = network;
            var board = GameObject.Find("Lab index")?.GetComponent<TextMesh>(); if (board != null) board.text = "LAB 05";
            foreach (var text in Object.FindObjectsByType<TextMesh>(FindObjectsSortMode.None))
                if (text.text != null && text.text.StartsWith("ЛР3 /")) text.text = "ЛР5 / МЕРЕЖЕВА МАЙСТЕРНЯ\nДатчики • навчання • звіт на сервер\nМеню / A / F1 — відкрити планшет";
            PlayerSettings.companyName = "VR Labs"; PlayerSettings.productName = "PC Assembly Workshop - Lab 5 Network";
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
            var list = EditorBuildSettings.scenes.ToList();
            if (!list.Any(s => s.path == ScenePath)) list.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets(); Debug.Log("LAB5_SCENE_READY: " + ScenePath);
        }
        [MenuItem("VR Labs/Lab 5/Build Windows Player")]
        public static void BuildWindows()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Windows_Lab5/VR_AR_Lab5.exe"));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
            PlayerSettings.defaultScreenWidth = 1440; PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed; PlayerSettings.runInBackground = true;
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = new[] { ScenePath }, locationPathName = path, target = BuildTarget.StandaloneWindows64 });
            if (report.summary.result != BuildResult.Succeeded) throw new Exception("Lab 5 build failed: " + report.summary.result);
            Debug.Log("LAB5_BUILD_READY: " + path);
        }
    }
}
