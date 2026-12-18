using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace VRLabs.Editor
{
    /// <summary>Rebuilds the authored, self-contained Lab 1 workshop from Unity primitives.</summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class WorkshopBuilder
    {
        private const string Root = "Assets/Workshop";
        private const string ScenePath = Root + "/Scenes/Lab1_Workshop.unity";
        private static readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>();

        public static void BuildAll()
        {
            BuildScene();
            BuildWindows();
            RenderPreview();
        }

        [MenuItem("VR Labs/Build Workshop")]
        public static void BuildScene()
        {
            Directory.CreateDirectory(Root + "/Materials");
            Directory.CreateDirectory(Root + "/Prefabs");
            Directory.CreateDirectory(Root + "/Scenes");
            AssetDatabase.Refresh();
            EditorSettings.serializationMode = SerializationMode.ForceText;
            Materials.Clear();
            CreateMaterials();

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            scene.name = "Lab1_Workshop";
            var pipeline = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            if (pipeline != null)
            {
                GraphicsSettings.defaultRenderPipeline = pipeline;
                QualitySettings.renderPipeline = pipeline;
            }
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.30f, 0.39f, 0.50f);
            RenderSettings.ambientEquatorColor = new Color(0.18f, 0.23f, 0.29f);
            RenderSettings.ambientGroundColor = new Color(0.09f, 0.12f, 0.17f);
            RenderSettings.fog = false;
            QualitySettings.shadows = UnityEngine.ShadowQuality.All;
            QualitySettings.shadowDistance = 24f;

            BuildRoom();
            BuildWorkbench();
            BuildMotherboardAndSocket();
            BuildRamPrefabAndInstances();
            BuildPhysicsStation();
            BuildDisplayStand();
            BuildWallGraphics();
            BuildLighting();
            BuildPlayer();
            new GameObject("Lab State").AddComponent<LabState>();

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Could not save the Lab 1 workshop scene.");
            if (SceneView.lastActiveSceneView != null)
            {
                SceneView.lastActiveSceneView.pivot = new Vector3(0, 1.35f, 1.0f);
                SceneView.lastActiveSceneView.rotation = Quaternion.Euler(12f, 0, 0);
                SceneView.lastActiveSceneView.size = 5.4f;
                SceneView.lastActiveSceneView.Repaint();
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            Selection.activeObject = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
            Debug.Log("WORKSHOP_SCENE_READY: " + Path.GetFullPath(ScenePath));
        }

        [MenuItem("VR Labs/Build Windows Player")]
        public static void BuildWindows()
        {
            if (!File.Exists(ScenePath))
                throw new FileNotFoundException("Build the workshop scene first.", ScenePath);
            if (EditorSceneManager.GetActiveScene().path == ScenePath)
                EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
            string executable = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Windows/VR_AR_Lab1.exe"));
            Directory.CreateDirectory(Path.GetDirectoryName(executable));
            PlayerSettings.companyName = "VR Labs";
            PlayerSettings.productName = "PC Assembly Workshop - Lab 1";
            PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.resizableWindow = true;
            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = executable,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("Windows build failed: " + report.summary.result + ", " + report.summary.totalErrors + " errors.");
            Debug.Log("WORKSHOP_BUILD_READY: " + executable);
        }

        [MenuItem("VR Labs/Render Preview")]
        public static void RenderPreview()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var holder = new GameObject("Preview Camera");
            var camera = holder.AddComponent<Camera>();
            camera.transform.position = new Vector3(3.55f, 3.15f, -4.65f);
            camera.transform.LookAt(new Vector3(-0.25f, 1.25f, 1.15f));
            camera.fieldOfView = 55f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.045f, 0.065f, 0.095f);
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 30f;
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            var target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            RenderTexture previous = RenderTexture.active;
            bool previousAsyncCompilation = ShaderUtil.allowAsyncCompilation;
            try
            {
                // Batch capture must wait for the real URP variants instead of capturing
                // the Editor's gray temporary shader while asynchronous compilation runs.
                ShaderUtil.allowAsyncCompilation = false;
                foreach (string materialGuid in AssetDatabase.FindAssets("t:Material", new[] { Root + "/Materials" }))
                {
                    Material material = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(materialGuid));
                    for (int pass = 0; pass < material.passCount; pass++)
                        ShaderUtil.CompilePass(material, pass, true);
                }
                camera.targetTexture = target;
                target.Create();
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                image.Apply();
                string path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Workshop_Preview.png"));
                File.WriteAllBytes(path, image.EncodeToPNG());
                Debug.Log("WORKSHOP_PREVIEW_READY: " + path);
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = previousAsyncCompilation;
                RenderTexture.active = previous;
                camera.targetTexture = null;
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(image);
                Object.DestroyImmediate(holder);
            }
        }

        private static void CreateMaterials()
        {
            Mat("Floor", "#18232E", 0.15f, 0.22f);
            Mat("Wall", "#263646", 0.1f, 0.24f);
            Mat("Panel", "#344958", 0.3f, 0.30f);
            Mat("Dark", "#101922", 0.25f, 0.36f);
            Mat("Metal", "#758B98", 0.72f, 0.55f);
            Mat("Desk", "#B28B66", 0.05f, 0.35f);
            Mat("Mat", "#1B3944", 0.02f, 0.18f);
            Mat("PCB", "#17715D", 0.15f, 0.32f);
            Mat("Chip", "#101820", 0.18f, 0.35f);
            Mat("Gold", "#D2A94B", 0.75f, 0.48f);
            Mat("Cyan", "#58DAE8", 0.15f, 0.45f, 1.25f);
            Mat("Orange", "#F4A352", 0.1f, 0.35f, 0.35f);
            Mat("White", "#D7E6E7", 0.12f, 0.42f);
            Mat("Success", "#74EE9B", 0.05f, 0.4f, 1.5f);
        }

        private static void Mat(string name, string hex, float metallic, float smoothness, float emission = 0)
        {
            ColorUtility.TryParseHtmlString(hex, out Color color);
            string path = Root + "/Materials/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(material, path);
            }
            material.SetColor("_BaseColor", color);
            material.SetColor("_Color", color);
            material.SetFloat("_Metallic", metallic);
            material.SetFloat("_Smoothness", smoothness);
            if (emission > 0)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color * emission);
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
            }
            else
            {
                material.DisableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", Color.black);
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }
            MaterialEditor.FixupEmissiveFlag(material);
            EditorUtility.SetDirty(material);
            Materials[name] = material;
        }

        private static GameObject Group(string name) => new GameObject(name);

        private static GameObject Shape(PrimitiveType type, string name, Vector3 position, Vector3 scale, string material, Transform parent = null, bool collision = true)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = Materials[material];
            if (!collision) Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        private static GameObject Box(string name, Vector3 position, Vector3 size, string material, Transform parent = null, bool collision = true)
            => Shape(PrimitiveType.Cube, name, position, size, material, parent, collision);

        private static void Label(string name, string message, Vector3 position, float size, Color color, Transform parent = null, TextAnchor anchor = TextAnchor.MiddleCenter, float maxWidth = float.PositiveInfinity, float maxHeight = float.PositiveInfinity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            var text = go.AddComponent<TextMesh>();
            text.text = message;
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 80;
            // TextMesh multiplies characterSize by fontSize; 80px fonts need a small
            // world-space scale. Keep every label within its physical backing plate.
            text.characterSize = size * .25f;
            text.anchor = anchor;
            text.alignment = anchor == TextAnchor.MiddleLeft ? TextAlignment.Left : TextAlignment.Center;
            text.color = color;
            var renderer = text.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = text.font.material;
            Vector3 extent = renderer.bounds.size;
            float fit = Mathf.Min(1f, maxWidth / Mathf.Max(.0001f, extent.x), maxHeight / Mathf.Max(.0001f, extent.y));
            if (fit < 1f) go.transform.localScale = Vector3.one * fit;
        }

        private static void BuildRoom()
        {
            Transform room = Group("Architecture").transform;
            Box("Floor", new Vector3(0, -.1f, -.7f), new Vector3(9.4f, .2f, 9.4f), "Floor", room);
            Box("Rear wall", new Vector3(0, 2, 3.6f), new Vector3(9.4f, 4, .2f), "Wall", room);
            Box("Left wall", new Vector3(-4.6f, 2, -.7f), new Vector3(.2f, 4, 8.8f), "Wall", room);
            Box("Right wall", new Vector3(4.6f, 2, -.7f), new Vector3(.2f, 4, 8.8f), "Wall", room);
            Box("Front safety wall", new Vector3(0, 2, -5.2f), new Vector3(9.4f, 4, .2f), "Wall", room);
            Box("Rear skirting", new Vector3(0, .14f, 3.45f), new Vector3(9.2f, .28f, .08f), "Dark", room);
            for (int i = -4; i <= 4; i++)
                Box("Floor joint X " + i, new Vector3(i, .004f, -.7f), new Vector3(.012f, .006f, 8.9f), "Panel", room, false);
            for (int i = -4; i <= 3; i++)
                Box("Floor joint Z " + i, new Vector3(0, .005f, i), new Vector3(9.1f, .006f, .012f), "Panel", room, false);
            Box("Assembly zone left line", new Vector3(-2.1f, .01f, .7f), new Vector3(.045f, .01f, 3.8f), "Cyan", room, false);
            Box("Assembly zone right line", new Vector3(2.1f, .01f, .7f), new Vector3(.045f, .01f, 3.8f), "Cyan", room, false);
            Box("Assembly zone front line", new Vector3(0, .01f, -1.2f), new Vector3(4.24f, .01f, .045f), "Cyan", room, false);
            for (int i = -3; i <= 3; i++)
            {
                Box("Wall rib " + i, new Vector3(i * 1.22f, 2, 3.44f), new Vector3(.04f, 3.5f, .05f), "Panel", room, false);
                Box("Wall upper light " + i, new Vector3(i * 1.22f, 3.62f, 3.4f), new Vector3(.75f, .025f, .035f), "Cyan", room, false);
            }
        }

        private static void BuildWorkbench()
        {
            Transform table = Group("Assembly Workbench").transform;
            Box("Solid oak tabletop", new Vector3(0, 1, 1.25f), new Vector3(3.65f, .16f, 1.6f), "Desk", table);
            Box("Antistatic work mat", new Vector3(0, 1.087f, 1.25f), new Vector3(3.4f, .014f, 1.35f), "Mat", table);
            foreach (float x in new[] { -1.55f, 1.55f })
            {
                Box("Steel table leg", new Vector3(x, .46f, .66f), new Vector3(.10f, .92f, .10f), "Metal", table);
                Box("Steel table leg", new Vector3(x, .46f, 1.84f), new Vector3(.10f, .92f, .10f), "Metal", table);
                Box("Steel foot", new Vector3(x, .06f, 1.25f), new Vector3(.19f, .12f, 1.38f), "Dark", table);
            }
            Box("Table brace", new Vector3(0, .38f, 1.84f), new Vector3(3.1f, .09f, .10f), "Metal", table);
            Box("Low storage shelf", new Vector3(0, .30f, 1.27f), new Vector3(2.95f, .06f, .72f), "Dark", table);
            Box("Spare component box", new Vector3(.85f, .50f, 1.27f), new Vector3(.68f, .34f, .50f), "Panel", table);
            Box("Spare box label", new Vector3(.85f, .52f, 1.012f), new Vector3(.34f, .13f, .008f), "Orange", table, false);
            Box("Front cyan trim", new Vector3(0, .96f, .438f), new Vector3(3.45f, .018f, .02f), "Cyan", table, false);
            Box("Workbench number plate", new Vector3(-1.29f, .85f, .426f), new Vector3(.75f, .20f, .025f), "Dark", table, false);
            Label("Bench ID", "BENCH 01", new Vector3(-1.29f, .85f, .404f), .037f, new Color(.73f, .89f, .92f), table, maxWidth: .65f, maxHeight: .15f);
            // Desk dividers and tools use simple colliders; every solid item supports physical interaction.
            Box("Left parts tray", new Vector3(-1.13f, 1.105f, 1.12f), new Vector3(.91f, .035f, 1.07f), "Dark", table);
            Box("Tray rear rail", new Vector3(-1.13f, 1.16f, 1.65f), new Vector3(.91f, .10f, .035f), "Metal", table);
            Box("Screwdriver handle", new Vector3(1.32f, 1.135f, .9f), new Vector3(.25f, .065f, .085f), "Orange", table);
            Box("Screwdriver shaft", new Vector3(1.10f, 1.135f, .9f), new Vector3(.25f, .025f, .025f), "Metal", table);
        }

        private static void BuildMotherboardAndSocket()
        {
            Transform board = Group("Motherboard Assembly").transform;
            Box("Motherboard PCB", new Vector3(.43f, 1.125f, 1.32f), new Vector3(1.33f, .055f, 1.05f), "PCB", board);
            Box("CPU socket", new Vector3(.65f, 1.17f, 1.58f), new Vector3(.36f, .035f, .32f), "Chip", board);
            Box("CPU heat spreader", new Vector3(.65f, 1.199f, 1.58f), new Vector3(.25f, .024f, .24f), "Metal", board);
            for (int i = 0; i < 8; i++)
                Box("Trace " + i, new Vector3(.43f, 1.154f, .89f + i * .05f), new Vector3(.93f, .003f, .007f), "Gold", board, false);
            for (int i = 0; i < 5; i++)
            {
                Shape(PrimitiveType.Cylinder, "Capacitor " + i, new Vector3(.92f, 1.19f, 1.22f + i * .1f), new Vector3(.045f, .04f, .045f), "Metal", board);
                Box("VRM chip " + i, new Vector3(-.12f + i * .17f, 1.18f, 1.72f), new Vector3(.10f, .05f, .09f), "Chip", board);
            }
            Box("Rear IO shroud", new Vector3(1.04f, 1.20f, 1.57f), new Vector3(.10f, .10f, .43f), "Metal", board);
            Box("RAM slot base", new Vector3(.25f, 1.173f, 1.33f), new Vector3(.82f, .04f, .10f), "Chip", board);
            Box("Socket left latch", new Vector3(-.18f, 1.19f, 1.33f), new Vector3(.055f, .08f, .12f), "White", board);
            Box("Socket right latch", new Vector3(.68f, 1.19f, 1.33f), new Vector3(.055f, .08f, .12f), "White", board);
            var indicator = Box("Socket status LED", new Vector3(.25f, 1.202f, 1.237f), new Vector3(.72f, .012f, .018f), "Orange", board, false);
            var socketObject = new GameObject("RAM installation trigger");
            socketObject.transform.SetParent(board, false);
            socketObject.transform.position = new Vector3(.25f, 1.33f, 1.33f);
            var trigger = socketObject.AddComponent<BoxCollider>();
            trigger.size = new Vector3(.95f, .44f, .37f);
            trigger.isTrigger = true;
            var socket = socketObject.AddComponent<LabSocket>();
            var snap = new GameObject("RAM snap point").transform;
            snap.SetParent(socketObject.transform, false);
            snap.position = new Vector3(.25f, 1.31f, 1.33f);
            snap.rotation = Quaternion.identity;
            socket.snapPoint = snap;
            socket.indicator = indicator.GetComponent<Renderer>();
            socket.successMaterial = Materials["Success"];
            socket.acceptedPartName = "RAM module";
            Box("Instruction plinth", new Vector3(.42f, 1.29f, 2.12f), new Vector3(1.45f, .36f, .12f), "Dark", board);
            Label("Socket label", "01  /  INSTALL A RAM MODULE", new Vector3(.42f, 1.35f, 2.048f), .037f, new Color(.35f, .86f, .91f), board, maxWidth: 1.30f, maxHeight: .10f);
            Label("Socket instruction", "Release the module over the orange slot", new Vector3(.42f, 1.23f, 2.047f), .028f, new Color(.83f, .90f, .93f), board, maxWidth: 1.30f, maxHeight: .09f);
        }

        private static void BuildRamPrefabAndInstances()
        {
            var ram = new GameObject("RAM_Module");
            Box("Green PCB", Vector3.zero, new Vector3(.72f, .25f, .045f), "PCB", ram.transform, false);
            for (int i = 0; i < 4; i++)
            {
                Box("Memory IC front " + i, new Vector3(-.255f + i * .17f, .025f, -.033f), new Vector3(.125f, .115f, .022f), "Chip", ram.transform, false);
                Box("Memory IC rear " + i, new Vector3(-.255f + i * .17f, .025f, .033f), new Vector3(.125f, .115f, .022f), "Chip", ram.transform, false);
            }
            for (int i = 0; i < 25; i++)
            {
                if (i == 13) continue;
                Box("Gold contact " + i, new Vector3(-.325f + i * .027f, -.103f, -.026f), new Vector3(.017f, .043f, .007f), "Gold", ram.transform, false);
            }
            Box("Manufacturer label", new Vector3(.025f, .085f, -.049f), new Vector3(.34f, .045f, .007f), "White", ram.transform, false);
            var collider = ram.AddComponent<BoxCollider>();
            collider.size = new Vector3(.72f, .25f, .09f);
            var body = ram.AddComponent<Rigidbody>();
            body.mass = .16f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            ram.AddComponent<LabPart>().displayName = "RAM module";
            var prefab = PrefabUtility.SaveAsPrefabAsset(ram, Root + "/Prefabs/RAM_Module.prefab");
            Object.DestroyImmediate(ram);
            Transform tray = Group("RAM Modules - Prefab Instances").transform;
            for (int i = 0; i < 3; i++)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                instance.name = "RAM Module " + (i + 1);
                instance.transform.SetParent(tray, false);
                instance.transform.position = new Vector3(-1.13f, 1.18f, .80f + i * .32f);
                instance.transform.rotation = Quaternion.Euler(90f, 0, 0);
            }
        }

        private static void BuildPhysicsStation()
        {
            Transform station = Group("Physics Test Station").transform;
            Box("Physics platform", new Vector3(-3.05f, .54f, .80f), new Vector3(1.25f, .16f, 1.45f), "Panel", station);
            Box("Physics base", new Vector3(-3.05f, .23f, .80f), new Vector3(.83f, .46f, .93f), "Dark", station);
            Box("Obstacle left", new Vector3(-3.59f, .76f, .80f), new Vector3(.12f, .30f, 1.42f), "Orange", station);
            Box("Obstacle rear", new Vector3(-3.05f, .76f, 1.44f), new Vector3(1.25f, .30f, .12f), "Orange", station);
            var ramp = Box("Collision ramp", new Vector3(-3.05f, .75f, .95f), new Vector3(.76f, .08f, .64f), "Metal", station);
            ramp.transform.localRotation = Quaternion.Euler(-18, 0, 0);
            var sphere = Shape(PrimitiveType.Sphere, "Physics test sphere", new Vector3(-3.10f, 1.06f, 1.13f), Vector3.one * .27f, "Cyan", station);
            var sphereBody = sphere.AddComponent<Rigidbody>();
            sphereBody.mass = .5f;
            sphereBody.interpolation = RigidbodyInterpolation.Interpolate;
            sphereBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            sphere.AddComponent<LabPart>().displayName = "Test sphere";
            var cube = Box("Physics test cube", new Vector3(-2.86f, .78f, .40f), Vector3.one * .27f, "Orange", station);
            cube.AddComponent<Rigidbody>().mass = .5f;
            cube.AddComponent<LabPart>().displayName = "Test cube";
            Box("Physics sign", new Vector3(-3.05f, 1.25f, 1.66f), new Vector3(1.43f, .36f, .08f), "Dark", station);
            Label("Physics header", "02 / PHYSICS TEST", new Vector3(-3.05f, 1.32f, 1.608f), .041f, new Color(.96f, .65f, .34f), station, maxWidth: 1.28f, maxHeight: .12f);
            Label("Physics caption", "GRAVITY  +  COLLISION", new Vector3(-3.05f, 1.19f, 1.608f), .028f, new Color(.83f, .90f, .93f), station, maxWidth: 1.28f, maxHeight: .10f);
            Box("Walkway obstacle", new Vector3(-2.85f, .16f, -1.65f), new Vector3(1.2f, .32f, .45f), "Dark", station);
            for (int i = 0; i < 6; i++)
                Box("Hazard dash " + i, new Vector3(-3.32f + i * .19f, .325f, -1.65f), new Vector3(.09f, .008f, .44f), "Orange", station, false);
        }

        private static void BuildDisplayStand()
        {
            Transform stand = Group("PC Demonstration Stand").transform;
            Box("Display pedestal", new Vector3(2.95f, .51f, 1.85f), new Vector3(1.10f, 1.02f, 1.08f), "Dark", stand);
            Box("Pedestal trim", new Vector3(2.95f, .99f, 1.85f), new Vector3(1.12f, .025f, 1.1f), "Cyan", stand, false);
            Box("PC case", new Vector3(2.95f, 1.62f, 1.88f), new Vector3(.69f, 1.17f, .82f), "Panel", stand);
            Box("PC front fascia", new Vector3(2.95f, 1.62f, 1.457f), new Vector3(.63f, 1.08f, .035f), "Dark", stand);
            for (int i = 0; i < 3; i++)
            {
                var fan = Shape(PrimitiveType.Cylinder, "Front fan ring " + i, new Vector3(2.95f, 1.27f + i * .32f, 1.426f), new Vector3(.25f, .012f, .25f), "Cyan", stand, false);
                fan.transform.localRotation = Quaternion.Euler(90, 0, 0);
                var hub = Shape(PrimitiveType.Cylinder, "Front fan hub " + i, new Vector3(2.95f, 1.27f + i * .32f, 1.408f), new Vector3(.18f, .015f, .18f), "Dark", stand, false);
                hub.transform.localRotation = Quaternion.Euler(90, 0, 0);
                for (int j = 0; j < 4; j++)
                {
                    var blade = Box("Fan blade", new Vector3(2.95f, 1.27f + i * .32f, 1.389f), new Vector3(.015f, .15f, .008f), "Metal", stand, false);
                    blade.transform.localRotation = Quaternion.Euler(0, 0, j * 45);
                }
            }
            Box("PC power button", new Vector3(3.16f, 2.125f, 1.431f), new Vector3(.04f, .025f, .015f), "Orange", stand, false);
            Label("Stand title", "SYSTEM / 01", new Vector3(2.95f, .77f, 1.298f), .048f, new Color(.35f, .86f, .91f), stand, maxWidth: .95f, maxHeight: .13f);
            Label("Stand detail", "PC ASSEMBLY TRAINER", new Vector3(2.95f, .61f, 1.297f), .026f, new Color(.83f, .90f, .93f), stand, maxWidth: .95f, maxHeight: .10f);
        }

        private static void BuildWallGraphics()
        {
            Transform signs = Group("Workshop Signage").transform;
            Box("Main identity panel", new Vector3(0, 2.68f, 3.405f), new Vector3(4.85f, 1.01f, .10f), "Dark", signs, false);
            Box("Identity cyan bar", new Vector3(-2.27f, 2.68f, 3.343f), new Vector3(.028f, .70f, .02f), "Cyan", signs, false);
            Label("Main title", "ASSEMBLY WORKSHOP", new Vector3(0, 2.83f, 3.335f), .13f, new Color(.87f, .95f, .97f), signs, maxWidth: 4.20f, maxHeight: .36f);
            Label("Main subtitle", "PC SYSTEMS  /  INTERACTIVE TRAINING LAB", new Vector3(0, 2.49f, 3.333f), .048f, new Color(.35f, .86f, .91f), signs, maxWidth: 4.20f, maxHeight: .15f);
            Box("Controls board", new Vector3(-3.28f, 2.25f, 3.40f), new Vector3(1.30f, 1.48f, .10f), "Dark", signs, false);
            Label("Controls title", "CONTROLS", new Vector3(-3.28f, 2.79f, 3.334f), .064f, new Color(.96f, .65f, .34f), signs, maxWidth: 1.08f, maxHeight: .20f);
            Label("Controls instructions", "WASD   MOVE\nRMB    LOOK\nE      PICK / PLACE\nQ      THROW\nR      RESET\nESC    CURSOR", new Vector3(-3.80f, 2.23f, 3.333f), .035f, new Color(.83f, .90f, .93f), signs, TextAnchor.MiddleLeft, maxWidth: 1.05f, maxHeight: .85f);
            Box("Lab info board", new Vector3(3.3f, 2.76f, 3.40f), new Vector3(1.37f, .99f, .10f), "Dark", signs, false);
            Label("Lab index", "LAB 01", new Vector3(3.3f, 2.96f, 3.332f), .10f, new Color(.35f, .86f, .91f), signs, maxWidth: 1.18f, maxHeight: .26f);
            Label("Lab notes", "UNITY / URP\nINPUT + PHYSICS\nDESKTOP SIMULATION", new Vector3(3.3f, 2.60f, 3.332f), .032f, new Color(.83f, .90f, .93f), signs, maxWidth: 1.18f, maxHeight: .32f);
        }

        private static void BuildLighting()
        {
            Transform lights = Group("Lighting").transform;
            var key = new GameObject("Soft daylight");
            key.transform.SetParent(lights);
            key.transform.rotation = Quaternion.Euler(48f, -32f, 0);
            var directional = key.AddComponent<Light>();
            directional.type = LightType.Directional;
            directional.color = new Color(.87f, .94f, 1f);
            directional.intensity = 1.7f;
            directional.shadows = LightShadows.Soft;
            directional.shadowStrength = .65f;
            directional.shadowBias = .05f;
            Point("Workbench warm light", new Vector3(-1.2f, 3.1f, .55f), new Color(1f, .77f, .52f), 6f, 6f, lights);
            Point("Workbench cool light", new Vector3(1.6f, 2.7f, 1.1f), new Color(.40f, .80f, 1f), 4f, 4f, lights);
            Point("Rear fill", new Vector3(0, 3.0f, 2.4f), new Color(.58f, .88f, 1f), 3f, 5f, lights);
            for (int i = -1; i <= 1; i++)
            {
                Box("Overhead fixture " + i, new Vector3(i * 2.6f, 3.73f, .6f), new Vector3(1.6f, .08f, .34f), "Dark", lights, false);
                Box("Overhead diffuser " + i, new Vector3(i * 2.6f, 3.681f, .6f), new Vector3(1.48f, .012f, .26f), "White", lights, false);
            }
        }

        private static void Point(string name, Vector3 position, Color color, float intensity, float range, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent);
            go.transform.position = position;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.intensity = intensity;
            light.range = range;
            light.shadows = LightShadows.None;
        }

        private static void BuildPlayer()
        {
            var player = new GameObject("Player");
            player.transform.position = new Vector3(0, 1.6f, -3f);
            var controller = player.AddComponent<CharacterController>();
            controller.height = 1.8f;
            controller.radius = .28f;
            controller.center = new Vector3(0, -.70f, 0);
            controller.stepOffset = .24f;
            controller.skinWidth = .025f;
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.transform.SetParent(player.transform, false);
            cameraObject.transform.localRotation = Quaternion.Euler(6f, 0, 0);
            var camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 65f;
            camera.nearClipPlane = .03f;
            camera.farClipPlane = 40f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.06f, .09f, .13f);
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            cameraObject.AddComponent<AudioListener>();
            player.AddComponent<LabPlayer>().viewCamera = camera;
        }
    }
}
