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
        private static readonly Vector3 HeldCameraOffset = new Vector3(0.28f, -0.22f, 1.55f);

        private sealed class HeldPoseMeasurements
        {
            public float positionError;
            public float rotationError;
            public float movementDistance;
        }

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
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 30;
            yield return null;
            var state = FindAnyObjectByType<LabState>();
            var player = FindAnyObjectByType<LabPlayer>();
            var socket = FindAnyObjectByType<LabSocket>();
            var parts = FindObjectsByType<LabPart>();
            Check(state && player && socket && parts.Length >= 3, "Scene contains player, state, socket and at least three RAM parts");
            Check(UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null, "URP pipeline is active");
            if (!state || !player || !socket || parts.Length == 0) { Finish(); yield break; }
            // Awake has created the hold point. Keep OS focus and keyboard input out of the regression.
            player.enabled = false;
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

            yield return VerifyHeldMovement(player, part);
            var sphere = Array.Find(parts, item => item.displayName == "Test sphere");
            var cube = Array.Find(parts, item => item.displayName == "Test cube");
            Check(sphere != null && cube != null, "Scene contains both sphere and cube for held movement regression");
            if (sphere != null) yield return VerifyHeldMovement(player, sphere);
            if (cube != null) yield return VerifyHeldMovement(player, cube);
            yield return VerifyHeldObstacles(player);
            yield return VerifyRamRotationAtBarriers(player, part);
            ResetPlayerPose(player);

            part.transform.position = player.viewCamera.transform.position + player.viewCamera.transform.forward;
            Physics.SyncTransforms();
            Check(player.TryGrab(part), "Player can pick up a RAM module");
            yield return null;
            Check(part.IsHeld && !rb.isKinematic && !rb.useGravity && player.HeldPart == part, "Held RAM remains dynamic with gravity suspended");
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
            PlaceInReach(player, part);
            Check(player.TryGrab(part), "Thrown module can be picked up again");
            // Move the holder into the mounting zone; never teleport the held item away from its hand.
            PositionHeldPoint(player, socket.snapPoint.position + Vector3.up * 0.08f, socket.snapPoint.rotation);
            Physics.SyncTransforms();
            yield return new WaitForSeconds(0.8f);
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

        private static void ResetPlayerPose(LabPlayer player, Vector3? position = null)
        {
            var controller = player.GetComponent<CharacterController>();
            controller.enabled = false;
            player.transform.SetPositionAndRotation(position ?? new Vector3(0f, 1.6f, -2.4f), Quaternion.identity);
            player.viewCamera.transform.localRotation = Quaternion.Euler(6f, 0f, 0f);
            controller.enabled = true;
            Physics.SyncTransforms();
        }

        private static void PlaceInReach(LabPlayer player, LabPart part)
        {
            var body = part.GetComponent<Rigidbody>();
            Vector3 position = player.viewCamera.transform.position + player.viewCamera.transform.forward;
            part.transform.SetPositionAndRotation(position, Quaternion.identity);
            body.position = position;
            body.rotation = Quaternion.identity;
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            Physics.SyncTransforms();
        }

        private static void MeasureHeldPose(LabPlayer player, LabPart part, HeldPoseMeasurements measurements)
        {
            Transform camera = player.viewCamera.transform;
            measurements.positionError = Mathf.Max(measurements.positionError,
                Vector3.Distance(camera.InverseTransformPoint(part.transform.position), HeldCameraOffset));
            measurements.rotationError = Mathf.Max(measurements.rotationError,
                Quaternion.Angle(camera.rotation, part.transform.rotation));
        }

        private IEnumerator VerifyHeldMovement(LabPlayer player, LabPart part)
        {
            string label = part.displayName;
            var body = part.GetComponent<Rigidbody>();
            var controller = player.GetComponent<CharacterController>();
            RigidbodyInterpolation originalInterpolation = body.interpolation;
            Vector3 originalPosition = body.position;
            Quaternion originalRotation = body.rotation;
            // Free tracking is measured above the workshop, without the intentional lag of obstacles.
            ResetPlayerPose(player, new Vector3(0f, 8f, 0f));
            player.viewCamera.transform.localRotation = Quaternion.identity;
            PlaceInReach(player, part);
            bool grabbed = player.TryGrab(part);
            Check(grabbed, label + " can be grabbed for moving-holder regression");
            if (!grabbed) yield break;
            yield return new WaitForSeconds(0.4f);

            var measurements = new HeldPoseMeasurements();
            var accelerationMeasurements = new HeldPoseMeasurements();
            // Smooth 3 m/s movement and a 60 degree/s turn exercise the real servo at human input rates.
            // Do not call SyncTransforms while moving: the production interaction must synchronize itself.
            float elapsed = 0f;
            while (elapsed < 3.2f)
            {
                float dt = Mathf.Min(Time.deltaTime, 0.05f);
                Vector3 beforeMove = player.transform.position;
                Vector3 movement = new Vector3(Mathf.Cos(elapsed * 0.7f), 0f, Mathf.Sin(elapsed * 0.7f)) * (3f * dt);
                controller.Move(movement);
                measurements.movementDistance += Vector3.Distance(beforeMove, player.transform.position);
                elapsed += dt;
                player.transform.rotation = Quaternion.Euler(0f, elapsed * 60f, 0f);
                player.viewCamera.transform.localRotation = Quaternion.Euler(20f * Mathf.Sin(elapsed * 2f), 0f, 0f);
                // Match normal play: LabPlayer updates the camera before the frame is
                // displayed. Comparing next-frame physics against this frame's stale
                // camera would incorrectly count physical prediction as tracking error.
                // Instantaneous combined walking/turning starts the hand at ~4.8 m/s.
                // Bounded physical force needs a short acceleration interval; keep
                // that transient separate from sustained following performance.
                MeasureHeldPose(player, part, elapsed < 0.2f ? accelerationMeasurements : measurements);
                yield return null;
            }
            Check(measurements.movementDistance > 8f,
                label + " regression moves the CharacterController along both horizontal axes");
            Check(accelerationMeasurements.positionError < 0.4f,
                label + " limits lag during the first 0.2 seconds of abrupt combined movement (max error " + accelerationMeasurements.positionError.ToString("F4") + " m)");
            Check(measurements.positionError < 0.2f,
                label + " follows the current camera after the initial acceleration interval (max error " + measurements.positionError.ToString("F4") + " m)");
            Check(measurements.rotationError < 15f,
                label + " follows camera yaw and pitch across movement and physics frames (max error " + measurements.rotationError.ToString("F3") + " deg)");

            yield return new WaitForSeconds(0.25f);
            Check(Vector3.Distance(player.viewCamera.transform.InverseTransformPoint(part.transform.position), HeldCameraOffset) < 0.06f,
                label + " settles at the hand after the player stops moving");

            Vector3 releasedPosition = part.transform.position;
            Quaternion releasedRotation = part.transform.rotation;
            Vector3 releasedPhysicsPosition = body.position;
            Quaternion releasedPhysicsRotation = body.rotation;
            player.DropHeld();
            bool releasePosePreserved = Vector3.Distance(part.transform.position, releasedPosition) < 0.005f
                && Vector3.Distance(body.position, releasedPhysicsPosition) < 0.005f
                && Quaternion.Angle(part.transform.rotation, releasedRotation) < 0.5f
                && Quaternion.Angle(body.rotation, releasedPhysicsRotation) < 0.5f;
            Check(releasePosePreserved, label + " drop preserves the held world pose immediately");
            Check(body.interpolation == originalInterpolation,
                label + " drop restores its original Rigidbody interpolation");
            yield return new WaitForFixedUpdate();
            yield return null;
            Check(Vector3.Distance(part.transform.position, releasedPosition) < 0.2f
                && Vector3.Distance(body.position, releasedPhysicsPosition) < 0.2f,
                label + " drop does not jump back to an earlier position on the following frame");

            PlaceInReach(player, part);
            bool regrabbed = player.TryGrab(part);
            Check(regrabbed, label + " can be grabbed again after a moving drop");
            if (regrabbed)
            {
                yield return new WaitForSeconds(0.4f);
                float throwMovementTime = 0f;
                while (throwMovementTime < 0.6f)
                {
                    float dt = Mathf.Min(Time.deltaTime, 0.05f);
                    controller.Move(new Vector3(-1.8f, 0f, 2.4f) * dt);
                    player.transform.Rotate(0f, -60f * dt, 0f);
                    throwMovementTime += dt;
                    yield return null;
                }
                Vector3 expectedVelocity = player.viewCamera.transform.forward * player.throwSpeed;
                Vector3 throwPosition = part.transform.position;
                Vector3 throwPhysicsPosition = body.position;
                player.DropHeld(true);
                Check(!part.IsHeld && !body.isKinematic
                    && Vector3.Distance(body.linearVelocity, expectedVelocity) < 0.001f,
                    label + " throw uses the current camera direction and configured speed after movement");
                Check(Vector3.Distance(body.position, throwPhysicsPosition) < 0.005f
                    && Vector3.Distance(part.transform.position, throwPosition) < 0.005f
                    && body.interpolation == originalInterpolation,
                    label + " throw preserves the release position and restores interpolation");
            }

            // Return physical fixtures to their prior location so later cases use a clear walking path.
            part.transform.SetPositionAndRotation(originalPosition, originalRotation);
            body.position = originalPosition;
            body.rotation = originalRotation;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
        }

        private IEnumerator VerifyHeldObstacles(LabPlayer player)
        {
            for (int scenario = 0; scenario < 3; scenario++)
            {
                bool table = scenario == 1;
                bool push = scenario == 2;
                string label = table ? "Tabletop" : push ? "Second object against wall" : "Wall";
                var fixtureRoot = new GameObject("Verification " + label);
                var barrier = GameObject.CreatePrimitive(PrimitiveType.Cube);
                barrier.name = "Verification " + label + " barrier";
                barrier.transform.SetParent(fixtureRoot.transform);
                barrier.transform.position = table ? new Vector3(0f, 7f, 0f) : new Vector3(0f, 8f, 2f);
                barrier.transform.localScale = table ? new Vector3(3f, 0.2f, 1f) : new Vector3(4f, 3f, 0.2f);
                var barrierCollider = barrier.GetComponent<Collider>();

                var heldObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
                heldObject.name = "Verification physical held cube";
                heldObject.transform.localScale = Vector3.one * 0.3f;
                var heldBody = heldObject.AddComponent<Rigidbody>();
                heldBody.mass = 0.5f;
                heldBody.interpolation = RigidbodyInterpolation.Interpolate;
                heldBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                // Axis-aligned contact fixtures isolate passage through surfaces from rotation around corners.
                heldBody.constraints = RigidbodyConstraints.FreezeRotation;
                var heldPart = heldObject.AddComponent<LabPart>();
                heldPart.displayName = "Collision regression probe";
                var heldCollider = heldObject.GetComponent<Collider>();

                GameObject pushedObject = null;
                Collider pushedCollider = null;
                Rigidbody pushedBody = null;
                if (push)
                {
                    pushedObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    pushedObject.name = "Verification freely movable second cube";
                    pushedObject.transform.SetParent(fixtureRoot.transform);
                    pushedObject.transform.position = new Vector3(0f, 8f, 1.2f);
                    pushedObject.transform.localScale = Vector3.one * 0.35f;
                    pushedBody = pushedObject.AddComponent<Rigidbody>();
                    pushedBody.mass = 0.5f;
                    // Gravity is disabled only for this horizontal contact fixture; translation remains free.
                    pushedBody.useGravity = false;
                    pushedBody.interpolation = RigidbodyInterpolation.Interpolate;
                    pushedBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                    pushedBody.constraints = RigidbodyConstraints.FreezeRotation;
                    pushedCollider = pushedObject.GetComponent<Collider>();
                }

                ResetPlayerPose(player, new Vector3(0f, 8f, -2f));
                Vector3 initialTarget = table ? new Vector3(0f, 8.4f, 0f) : new Vector3(0f, 8f, 0f);
                PositionHeldPoint(player, initialTarget, Quaternion.identity);
                PlaceInReach(player, heldPart);
                bool grabbed = player.TryGrab(heldPart);
                Check(grabbed && !heldBody.isKinematic && !heldBody.useGravity,
                    label + " collision probe uses dynamic physical holding");
                if (!grabbed)
                {
                    Destroy(heldObject);
                    Destroy(fixtureRoot);
                    yield return null;
                    continue;
                }
                yield return new WaitForSeconds(0.4f);
                Vector3 initialPushedPosition = pushedBody != null ? pushedBody.position : Vector3.zero;
                float maximumBarrierPenetration = float.NegativeInfinity;
                float maximumPushedPenetration = float.NegativeInfinity;
                float maximumOverlapWithPushed = float.NegativeInfinity;
                float duration = table ? 1f : 1.2f;
                Vector3 velocity = table ? Vector3.down * 2.3f : Vector3.forward * 2.5f;
                float elapsed = 0f;
                while (elapsed < duration + 0.6f)
                {
                    float dt = Mathf.Min(Time.deltaTime, 0.05f);
                    if (elapsed < duration) player.GetComponent<CharacterController>().Move(velocity * dt);
                    elapsed += dt;
                    yield return null;
                    Bounds barrierBounds = barrierCollider.bounds;
                    Bounds heldBounds = heldCollider.bounds;
                    float penetration = table ? barrierBounds.max.y - heldBounds.min.y : heldBounds.max.z - barrierBounds.min.z;
                    maximumBarrierPenetration = Mathf.Max(maximumBarrierPenetration, penetration);
                    if (push)
                    {
                        maximumPushedPenetration = Mathf.Max(maximumPushedPenetration, pushedCollider.bounds.max.z - barrierBounds.min.z);
                        maximumOverlapWithPushed = Mathf.Max(maximumOverlapWithPushed, heldBounds.max.z - pushedCollider.bounds.min.z);
                    }
                }
                Vector3 finalTarget = player.viewCamera.transform.TransformPoint(HeldCameraOffset);
                bool targetBeyond = table ? finalTarget.y < barrierCollider.bounds.min.y - 0.2f
                    : finalTarget.z > barrierCollider.bounds.max.z + 0.2f;
                Check(targetBeyond, label + " scenario moves the hand target beyond the blocking surface");
                Check(maximumBarrierPenetration < 0.035f,
                    label + " prevents the held object crossing its surface (max penetration " + maximumBarrierPenetration.ToString("F4") + " m)");
                if (push)
                {
                    Check(pushedBody.position.z > initialPushedPosition.z + 0.25f,
                        label + " transfers motion to the second dynamic object");
                    Check(maximumPushedPenetration < 0.035f,
                        label + " prevents the second object crossing the wall (max penetration " + maximumPushedPenetration.ToString("F4") + " m)");
                    Check(maximumOverlapWithPushed < 0.04f,
                        label + " prevents the held object crossing through the second object (max penetration " + maximumOverlapWithPushed.ToString("F4") + " m)");
                    Check(pushedCollider.bounds.max.z > barrierCollider.bounds.min.z - 0.06f,
                        label + " reaches a physical contact against the wall");
                }
                else
                {
                    float gap = table ? heldCollider.bounds.min.y - barrierCollider.bounds.max.y
                        : barrierCollider.bounds.min.z - heldCollider.bounds.max.z;
                    Check(gap < 0.06f, label + " reaches physical contact instead of stopping in empty space");
                }
                player.DropHeld();
                Destroy(heldObject);
                Destroy(fixtureRoot);
                yield return null;
                yield return new WaitForFixedUpdate();
            }
        }

        private IEnumerator VerifyRamRotationAtBarriers(LabPlayer player, LabPart ram)
        {
            var body = ram.GetComponent<Rigidbody>();
            var collider = ram.GetComponent<Collider>();
            var controller = player.GetComponent<CharacterController>();
            Vector3 originalPosition = body.position;
            Quaternion originalRotation = body.rotation;
            for (int scenario = 0; scenario < 2; scenario++)
            {
                bool table = scenario == 1;
                string label = table ? "Thin RAM rotating at tabletop" : "Thin RAM rotating at wall";
                var barrier = GameObject.CreatePrimitive(PrimitiveType.Cube);
                barrier.name = "Verification " + label;
                barrier.transform.position = table ? new Vector3(0f, 7f, 0f) : new Vector3(0f, 8f, 2f);
                barrier.transform.localScale = table ? new Vector3(3f, 0.2f, 1f) : new Vector3(4f, 3f, 0.2f);
                var barrierCollider = barrier.GetComponent<Collider>();
                ResetPlayerPose(player, new Vector3(0f, 8f, -2f));
                // This fixture rotates the hand around a fixed point. Disable the player capsule so
                // compensating the camera pivot cannot add character-controller contact impulses.
                controller.enabled = false;
                Vector3 initialTarget = table ? new Vector3(0f, 8.4f, 0f) : new Vector3(0f, 8f, 0f);
                // Keep the desired centre on the free side. The initial orientation has clearance,
                // while rotating the RAM's long axis makes its desired corners enter the barrier.
                // Wall clearance is 0.20 m from the centre; tabletop clearance is 0.25 m.
                Vector3 contactTarget = table ? new Vector3(0f, 7.35f, 0f) : new Vector3(0f, 8f, 1.7f);
                PositionHeldPoint(player, initialTarget, Quaternion.identity);
                PlaceInReach(player, ram);
                bool grabbed = player.TryGrab(ram);
                Check(grabbed && !body.isKinematic && !body.useGravity,
                    label + " uses the actual RAM collider and dynamic holding");
                if (!grabbed)
                {
                    controller.enabled = true;
                    Destroy(barrier);
                    yield return null;
                    continue;
                }
                yield return new WaitForSeconds(0.4f);
                float maximumPenetration = float.NegativeInfinity;
                float maximumDesiredPenetration = 0f;
                float maximumRotation = 0f;
                Quaternion startRotation = body.rotation;
                float elapsed = 0f;
                while (elapsed < 3f)
                {
                    float dt = Mathf.Min(Time.deltaTime, 0.05f);
                    elapsed += dt;
                    Vector3 target = Vector3.Lerp(initialTarget, contactTarget, Mathf.Clamp01(elapsed));
                    float angle = Mathf.Max(0f, elapsed - 1f) * 60f;
                    // Z roll lowers the long X edge toward the tabletop; yaw sweeps it into the wall.
                    Quaternion rotation = table ? Quaternion.Euler(0f, 0f, angle) : Quaternion.Euler(0f, angle, 0f);
                    PositionHeldPoint(player, target, rotation);
                    if (Physics.ComputePenetration(collider, target, rotation,
                        barrierCollider, barrier.transform.position, barrier.transform.rotation,
                        out Vector3 separationDirection, out float desiredPenetration))
                    {
                        maximumDesiredPenetration = Mathf.Max(maximumDesiredPenetration, desiredPenetration);
                    }
                    yield return null;
                    float penetration = table ? barrierCollider.bounds.max.y - collider.bounds.min.y
                        : collider.bounds.max.z - barrierCollider.bounds.min.z;
                    maximumPenetration = Mathf.Max(maximumPenetration, penetration);
                    maximumRotation = Mathf.Max(maximumRotation, Quaternion.Angle(startRotation, body.rotation));
                }
                Check(maximumDesiredPenetration > 0.02f,
                    label + " commands a collider pose that intersects the barrier during rotation (desired penetration " + maximumDesiredPenetration.ToString("F4") + " m)");
                Check(maximumRotation > 15f,
                    label + " exercises real Rigidbody rotation during contact");
                Check(maximumPenetration < 0.025f,
                    label + " does not rotate its thin collider through the surface (max penetration " + maximumPenetration.ToString("F4") + " m)");
                float gap = table ? collider.bounds.min.y - barrierCollider.bounds.max.y
                    : barrierCollider.bounds.min.z - collider.bounds.max.z;
                Check(gap < 0.06f, label + " remains in physical contact with the barrier");
                player.DropHeld();
                controller.enabled = true;
                Destroy(barrier);
                ram.transform.SetPositionAndRotation(originalPosition, originalRotation);
                body.position = originalPosition;
                body.rotation = originalRotation;
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                Physics.SyncTransforms();
                yield return null;
                yield return new WaitForFixedUpdate();
            }
        }

        private static void PositionHeldPoint(LabPlayer player, Vector3 worldPosition, Quaternion worldRotation)
        {
            var controller = player.GetComponent<CharacterController>();
            bool wasEnabled = controller.enabled;
            controller.enabled = false;
            player.transform.rotation = Quaternion.Euler(0f, worldRotation.eulerAngles.y, 0f);
            player.viewCamera.transform.rotation = worldRotation;
            player.transform.position += worldPosition - player.viewCamera.transform.TransformPoint(HeldCameraOffset);
            controller.enabled = wasEnabled;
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
