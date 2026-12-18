using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace VRLabs
{
    public sealed class LabContactProbe : MonoBehaviour
    {
        public bool touchedFloor;
        private void OnCollisionEnter(Collision collision)
        {
            if (collision.collider.name == "Floor") touchedFloor = true;
        }
    }

    // Runs only when explicitly launched with --lab-self-test. Normal play is unaffected.
    public sealed class LabSelfTest : MonoBehaviour
    {
        [Serializable] private sealed class Result { public bool passed; public string[] checks; public string[] errors; }
        private readonly List<string> checks = new List<string>();
        private readonly List<string> errors = new List<string>();
        private string resultPath;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--lab-self-test") >= 0)
                new GameObject("Automated lab verification").AddComponent<LabSelfTest>();
        }

        private void Check(bool condition, string label)
        {
            if (condition) { checks.Add(label); Debug.Log("LAB CHECK PASS: " + label); }
            else { errors.Add(label); Debug.LogError("LAB CHECK FAIL: " + label); }
        }

        private void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Exception || (type == LogType.Error && !message.StartsWith("LAB CHECK FAIL:"))) errors.Add(message + "\n" + stack);
        }

        private IEnumerator Start()
        {
            var args = Environment.GetCommandLineArgs();
            int resultIndex = Array.IndexOf(args, "--lab-results");
            resultPath = resultIndex >= 0 && resultIndex + 1 < args.Length ? args[resultIndex + 1] : Path.Combine(Application.persistentDataPath, "lab-results.json");
            Application.logMessageReceived += OnLog;
            yield return null;
            var state = FindAnyObjectByType<LabState>();
            var player = FindAnyObjectByType<LabPlayer>();
            var socket = FindAnyObjectByType<LabSocket>();
            var parts = FindObjectsByType<LabPart>();
            Check(state && player && socket && parts.Length >= 3, "Scene contains player, state, socket and at least three RAM parts");
            Check(UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null, "URP pipeline is active");
            if (!state || !player || !socket || parts.Length == 0) { Finish(); yield break; }
            Check(Array.FindAll(parts, item => item.displayName == socket.acceptedPartName).Length >= 3, "At least three compatible RAM prefab instances exist");
            Check(player.GetComponent<CharacterController>() && player.viewCamera, "Player has controller and camera");
            var part = Array.Find(parts, item => item.displayName == socket.acceptedPartName);
            Check(part != null, "Scene contains a RAM module compatible with the socket");
            if (part == null) { Finish(); yield break; }
            var rb = part.GetComponent<Rigidbody>();
            var probe = part.gameObject.AddComponent<LabContactProbe>();
            part.transform.position = new Vector3(0f, 3f, -1.5f);
            part.Release(Vector3.zero);
            Physics.SyncTransforms();
            float initialY = part.transform.position.y;
            yield return new WaitForSeconds(0.3f);
            Check(part.transform.position.y < initialY - 0.1f, "Released RAM falls under gravity");
            yield return new WaitForSeconds(1.6f);
            Check(probe.touchedFloor && part.transform.position.y > -0.1f && part.transform.position.y < 0.3f, "Floor collider stops the falling RAM");
            Check(state.collisionCount > 0, "OnCollisionEnter produces recorded events");

            part.transform.position = player.viewCamera.transform.position + player.viewCamera.transform.forward;
            Physics.SyncTransforms();
            Check(player.TryGrab(part), "Player can pick up a RAM module");
            yield return null;
            Check(part.IsHeld && rb.isKinematic && player.HeldPart == part, "Held RAM is attached and gravity is suspended");
            Check(Physics.GetIgnoreCollision(part.GetComponent<Collider>(), player.GetComponent<CharacterController>()), "Held RAM ignores player collisions");
            Check(!socket.TryInstall(part), "Socket rejects a module still held by the player");
            player.DropHeld(true);
            Check(!part.IsHeld && !rb.isKinematic && player.HeldPart == null && rb.linearVelocity.magnitude > 0.5f, "Throw releases the module with physical velocity");
            Check(rb.useGravity && !Physics.GetIgnoreCollision(part.GetComponent<Collider>(), player.GetComponent<CharacterController>()), "Release restores gravity and player collisions");

            var wrong = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wrong.name = "Verification wrong part";
            wrong.transform.position = new Vector3(-3, 2, -2);
            wrong.AddComponent<Rigidbody>();
            var wrongPart = wrong.AddComponent<LabPart>();
            wrongPart.displayName = "Wrong component";
            Check(!socket.TryInstall(wrongPart), "Socket rejects an incompatible component");
            Destroy(wrong);

            int triggersBefore = state.triggerCount;
            part.transform.position = player.viewCamera.transform.position + player.viewCamera.transform.forward;
            Check(player.TryGrab(part), "Thrown module can be picked up again");
            part.transform.position = socket.snapPoint.position + Vector3.up * 0.08f;
            part.transform.rotation = socket.snapPoint.rotation;
            Physics.SyncTransforms();
            yield return new WaitForSeconds(0.15f);
            Check(state.triggerCount > triggersBefore && part.IsHeld && !part.IsInstalled, "Held RAM enters trigger without being installed");
            player.DropHeld();
            yield return new WaitForSeconds(0.4f);
            Check(state.triggerCount > triggersBefore, "OnTriggerEnter records entry into the mounting zone");
            Check(socket.IsOccupied && part.IsInstalled && rb.isKinematic, "Released compatible RAM snaps into the socket");
            Check(Vector3.Distance(part.transform.position, socket.snapPoint.position) < 0.02f, "Installed RAM aligns with the socket");
            Check(state.installedCount == 1, "Installation counted once");
            Check(socket.indicator.sharedMaterial == socket.successMaterial, "Installation changes the indicator to green");
            Check(!player.TryGrab(part), "Installed RAM cannot be picked up again");
            yield return new WaitForSeconds(0.25f);
            Check(state.installedCount == 1, "Repeated trigger stays do not duplicate installation");
            int imageIndex = Array.IndexOf(args, "--lab-screenshot");
            if (imageIndex >= 0 && imageIndex + 1 < args.Length)
            {
                ScreenCapture.CaptureScreenshot(args[imageIndex + 1]);
                yield return new WaitForSeconds(1f);
            }
            Finish();
        }

        private void Finish()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(resultPath)));
            File.WriteAllText(resultPath, JsonUtility.ToJson(new Result { passed = errors.Count == 0, checks = checks.ToArray(), errors = errors.ToArray() }, true));
            Application.logMessageReceived -= OnLog;
            Application.Quit(errors.Count == 0 ? 0 : 1);
        }
    }
}

