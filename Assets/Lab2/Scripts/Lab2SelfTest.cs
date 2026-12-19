using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;

namespace VRLabs
{
    // Observes real collision callbacks; it never changes the tested body's motion.
    public sealed class Lab2ContactProbe : MonoBehaviour
    {
        public Collider target;
        public bool touched;

        private void OnCollisionEnter(Collision collision) { Observe(collision); }
        private void OnCollisionStay(Collision collision) { Observe(collision); }
        private void Observe(Collision collision)
        {
            if (collision.collider == target) touched = true;
        }
    }

    // Opt-in, destructive runtime fixture. It exits the process after writing its report;
    // no scene, asset, project setting or normal-play input is saved by this component.
    public sealed class Lab2SelfTest : MonoBehaviour
    {
        [Serializable]
        private sealed class Result
        {
            public bool passed;
            public bool hardwareValidated = false;
            public string runtimeValidation = "XRI logic with programmatic interactors; Meta/OpenXR device path not validated";
            public string[] checks;
            public string[] errors;
        }

        private readonly List<string> checks = new List<string>();
        private readonly List<string> errors = new List<string>();
        private XRInteractionManager manager;
        private XRDirectInteractor left;
        private XRDirectInteractor right;
        private XROrigin origin;
        private Lab2Progress progress;
        private Lab2RamSocket socket;
        private Collider floor;
        private string resultPath;
        private bool finished;
        private float startedAt;
        private int oldVSync;
        private int oldFrameRate;
        private float oldTimeScale;
        private const string FailurePrefix = "LAB2 CHECK FAIL: ";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--lab2-self-test") >= 0)
                new GameObject("Lab 2 automated XRI verification").AddComponent<Lab2SelfTest>();
        }

        private IEnumerator Start()
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "--lab2-results");
            if (index < 0 || index + 1 >= args.Length || !Path.IsPathRooted(args[index + 1]))
            {
                Debug.LogError("--lab2-self-test requires --lab2-results followed by an absolute output path.");
                ExitProcess(2);
                yield break;
            }

            resultPath = Path.GetFullPath(args[index + 1]);
            startedAt = Time.realtimeSinceStartup;
            oldVSync = QualitySettings.vSyncCount;
            oldFrameRate = Application.targetFrameRate;
            oldTimeScale = Time.timeScale;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            Time.timeScale = 1f;
            Application.logMessageReceived += OnLog;

            // Flatten nested iterators so exceptions also produce a JSON result and exit code.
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

        private void Update()
        {
            if (!finished && resultPath != null && Time.realtimeSinceStartup - startedAt > 120f)
            {
                errors.Add("Verification exceeded the 120-second watchdog deadline.");
                Finish();
            }
        }

        private IEnumerator Run()
        {
            yield return null;
            yield return new WaitForFixedUpdate();
            manager = FindAnyObjectByType<XRInteractionManager>();
            origin = FindAnyObjectByType<XROrigin>();
            progress = FindAnyObjectByType<Lab2Progress>();
            socket = FindAnyObjectByType<Lab2RamSocket>();
            var hands = FindObjectsByType<XRDirectInteractor>(FindObjectsSortMode.None);
            left = Array.Find(hands, hand => hand.handedness == InteractorHandedness.Left);
            right = Array.Find(hands, hand => hand.handedness == InteractorHandedness.Right);
            var parts = FindObjectsByType<Lab2Part>(FindObjectsSortMode.None);
            var rams = Array.FindAll(parts, part => part.isRam);
            var sphere = Array.Find(parts, part => !part.isRam && part.GetComponent<SphereCollider>());
            var cube = Array.Find(parts, part => !part.isRam && part.GetComponent<BoxCollider>());
            var floorObject = GameObject.Find("Floor");
            floor = floorObject ? floorObject.GetComponent<Collider>() : null;

            Check(manager && origin && origin.Camera && progress && socket && left && right,
                "Scene has an XR Origin/camera, manager, progress, RAM socket and two handed direct interactors");
            Check(rams.Length >= 2 && sphere && cube && floor,
                "Scene has at least two RAM modules, a sphere, a cube and a physical floor");
            if (!manager || !origin || !origin.Camera || !progress || !socket || !left || !right ||
                rams.Length < 2 || !sphere || !cube || !floor) yield break;

            Check(UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null, "URP pipeline is active");
            Check(FindObjectsByType<LabPlayer>(FindObjectsSortMode.None).Length == 0 &&
                FindObjectsByType<LabPart>(FindObjectsSortMode.None).Length == 0,
                "Lab 2 scene contains no competing Lab 1 player or part physics scripts");
            Check(left.interactionManager == manager && right.interactionManager == manager &&
                socket.interactionManager == manager, "Hands and socket use the scene interaction manager");
            Check(left.keepSelectedTargetValid && right.keepSelectedTargetValid,
                "Both direct interactors retain held objects outside their initial trigger volume");
            Check(Array.Exists(socket.GetComponents<Collider>(), collider => collider.enabled && collider.isTrigger),
                "RAM socket has an enabled physical trigger");
            Check(!socket.hoverSocketSnapping, "Socket hover snapping is disabled while an object is held");

            VerifyTrackingBindings(origin.Camera.GetComponent<TrackedPoseDriver>(), "XRHMD", "Head");
            VerifyTrackingBindings(left.GetComponentInParent<TrackedPoseDriver>(), "{LeftHand}", "Left hand");
            VerifyTrackingBindings(right.GetComponentInParent<TrackedPoseDriver>(), "{RightHand}", "Right hand");
            Check(HasBinding(ButtonAction(left.selectInput), "{LeftHand}", "grip") &&
                HasBinding(ButtonAction(right.selectInput), "{RightHand}", "grip"),
                "Left and right grab actions have handed XR grip bindings");
            var rays = FindObjectsByType<XRRayInteractor>(FindObjectsSortMode.None);
            var areas = FindObjectsByType<BaseTeleportationInteractable>(FindObjectsSortMode.None);
            Check(rays.Length > 0 && areas.Length > 0,
                "Scene contains a real XR ray interactor and teleportation area or anchor");
            var aimDriver = rays.Length > 0 ? rays[0].GetComponent<TrackedPoseDriver>() : null;
            Check(aimDriver && HasBinding(aimDriver.positionInput.action, "{RightHand}", "pointerPosition") &&
                HasBinding(aimDriver.rotationInput.action, "{RightHand}", "pointerRotation"),
                "Teleport ray follows the controller aim pose independently of the hand grip pose");
            bool teleportLayerMatches = false;
            foreach (var ray in rays)
                foreach (var area in areas)
                    teleportLayerMatches |= (ray.interactionLayers.value & area.interactionLayers.value) != 0;
            Check(teleportLayerMatches, "Teleport ray and destinations share an interaction layer");

            foreach (var part in parts)
            {
                var body = part.GetComponent<Rigidbody>();
                Check(part.Grab && body && !body.isKinematic && body.useGravity &&
                    part.GetComponent<Collider>() &&
                    (body.collisionDetectionMode == CollisionDetectionMode.ContinuousDynamic ||
                        body.collisionDetectionMode == CollisionDetectionMode.ContinuousSpeculative) &&
                    part.Grab.movementType == XRBaseInteractable.MovementType.VelocityTracking &&
                    part.Grab.throwOnDetach && part.Grab.selectMode == InteractableSelectMode.Single,
                    part.displayName + ": dynamic gravity, collider, CCD, Velocity Tracking, throw and single selection configured");
            }
            if (Array.Exists(parts, part => !part.Grab || !part.GetComponent<Rigidbody>())) yield break;

            // Inspect the shipped bindings before isolating this logic fixture from real devices.
            foreach (var driver in FindObjectsByType<TrackedPoseDriver>(FindObjectsSortMode.None)) driver.enabled = false;
            foreach (var ray in rays) ray.selectInput = ManualReader();
            ConfigureHand(left);
            ConfigureHand(right);
            SetHandPose(left, new Vector3(-1.8f, 1.5f, -3f), Quaternion.identity);
            SetHandPose(right, new Vector3(1.8f, 1.5f, -3f), Quaternion.identity);
            for (int i = 0; i < parts.Length; i++) Park(parts[i], i);
            yield return new WaitForFixedUpdate();
            yield return null;

            yield return VerifyGravity(sphere);
            yield return VerifyHold(left, rams[0]);
            yield return VerifyHold(right, sphere);
            yield return VerifyHold(left, cube);
            yield return VerifyThrow(right, sphere);
            yield return VerifyHeldWallCollision(left, cube);
            yield return VerifySocket(rams[0], rams[1], sphere);
            yield return VerifyTeleportation(cube);
            Check(progress.grabCount > 0 && progress.throwCount > 0 && progress.collisionCount > 0,
                "Real select/release/collision events update the runtime progress counters");
        }

        private IEnumerator VerifyGravity(Lab2Part part)
        {
            var body = part.GetComponent<Rigidbody>();
            var probe = part.gameObject.AddComponent<Lab2ContactProbe>();
            probe.target = floor;
            int collisionsBefore = progress.collisionCount;
            Place(part, new Vector3(0f, 2.7f, -2.1f), Quaternion.identity);
            float initialY = body.position.y;
            yield return new WaitForSeconds(.25f);
            Check(body.position.y < initialY - .12f && body.linearVelocity.y < -.5f,
                "Unselected sphere accelerates downward under gravity");
            yield return new WaitForSeconds(1.1f);
            Check(probe.touched && part.GetComponent<Collider>().bounds.min.y >= floor.bounds.max.y - .025f,
                "Actual scene floor stops the falling sphere through collision callbacks");
            Check(progress.collisionCount > collisionsBefore, "Falling sphere increments the collision counter");
            Park(part, 4);
        }

        private IEnumerator VerifyHold(XRDirectInteractor hand, Lab2Part part)
        {
            string label = hand.handedness + " / " + part.displayName;
            var body = part.GetComponent<Rigidbody>();
            Vector3 start = new Vector3(-.6f, 1.7f, -3f);
            Place(part, start, Quaternion.identity);
            SetHandPose(hand, start, Quaternion.identity);
            int grabsBefore = progress.grabCount;
            Select(hand, part);
            yield return new WaitForSeconds(.25f);
            Check(Owns(hand, part) && part.IsHeld && !body.isKinematic && !body.useGravity,
                label + ": manager SelectEnter creates a dynamic held object");
            Check(progress.grabCount == grabsBefore + 1, label + ": selection is counted once");
            Vector3 before = body.position;
            Vector3 target = start + new Vector3(.65f, .2f, .25f);
            Quaternion targetRotation = Quaternion.Euler(-15f, 40f, 10f);
            yield return MoveHand(hand, target, targetRotation, .55f);
            yield return new WaitForSeconds(.3f);
            Transform objectAttach = part.Grab.GetAttachTransform(hand);
            Transform handAttach = hand.GetAttachTransform(part.Grab);
            float positionError = Vector3.Distance(objectAttach.position, handAttach.position);
            float rotationError = Quaternion.Angle(objectAttach.rotation, handAttach.rotation);
            Check(Owns(hand, part) && Vector3.Distance(before, body.position) > .45f &&
                positionError < .05f && rotationError < 3f,
                label + ": moving and rotating the real hand moves its attachment (position error " +
                positionError.ToString("F4") + " m, angle " + rotationError.ToString("F2") + " deg)");
            Check(part.Grab.interactorsSelecting.Count == 1,
                label + ": exactly one interactor owns the held object");
            float releaseY = body.position.y;
            Release(hand, part);
            yield return null; // XRI applies detach velocity during LateUpdate.
            Check(!part.Grab.isSelected && !part.IsHeld && !body.isKinematic && body.useGravity,
                label + ": manager SelectExit restores dynamic gravity");
            Check(new Vector2(body.linearVelocity.x, body.linearVelocity.z).magnitude < .35f,
                label + ": releasing a stationary hand does not create a horizontal throw");
            yield return new WaitForSeconds(.2f);
            Check(body.position.y < releaseY - .08f, label + ": released item falls from its moved position");
            Park(part, 3);
        }

        private IEnumerator VerifyThrow(XRDirectInteractor hand, Lab2Part part)
        {
            var body = part.GetComponent<Rigidbody>();
            Vector3 start = new Vector3(-1f, 1.9f, -3f);
            Place(part, start, Quaternion.identity);
            SetHandPose(hand, start, Quaternion.identity);
            Select(hand, part);
            yield return new WaitForSeconds(.3f);
            int throwsBefore = progress.throwCount;
            yield return MoveHand(hand, start + new Vector3(.7f, .12f, 0f), Quaternion.Euler(0f, 65f, 0f), .45f);
            Release(hand, part);
            yield return null;
            Vector3 velocity = body.linearVelocity;
            Check(!Owns(hand, part) && !part.Grab.isSelected && body.useGravity && !body.isKinematic,
                "Moving right hand releases the sphere through manager SelectExit");
            Check(velocity.x > .5f && Mathf.Abs(velocity.z) < Mathf.Abs(velocity.x) * .3f &&
                body.angularVelocity.magnitude > .2f,
                "XRI supplies linear and angular throw velocity from hand motion (" + velocity.ToString("F2") + ")");
            yield return new WaitForSeconds(.15f);
            Check(progress.throwCount > throwsBefore, "Throw event updates the progress counter");
            Park(part, 4);
        }

        private IEnumerator VerifyHeldWallCollision(XRDirectInteractor hand, Lab2Part part)
        {
            var wallObject = GameObject.Find("Front safety wall");
            var wall = wallObject ? wallObject.GetComponent<Collider>() : null;
            Check(wall && wall.enabled && !wall.isTrigger, "Room has a solid wall for the held-object collision regression");
            if (!wall) yield break;
            var body = part.GetComponent<Rigidbody>();
            var probe = part.GetComponent<Lab2ContactProbe>() ?? part.gameObject.AddComponent<Lab2ContactProbe>();
            probe.target = wall;
            probe.touched = false;
            Vector3 start = new Vector3(0f, 1.4f, -4.3f);
            Place(part, start, Quaternion.identity);
            SetHandPose(hand, start, Quaternion.identity);
            Select(hand, part);
            yield return new WaitForSeconds(.2f);
            yield return MoveHand(hand, new Vector3(0f, start.y, wall.bounds.min.z - .15f), Quaternion.identity, .55f);
            yield return new WaitForSeconds(.25f);
            float depth = Penetration(part.GetComponent<Collider>(), wall);
            Check(Owns(hand, part) && !body.isKinematic && probe.touched,
                "Velocity-tracked held cube makes physical contact with the actual room wall");
            Check(body.position.z >= wall.bounds.max.z && depth < .025f,
                "Wall blocks the held cube when the controller moves behind it (penetration " + depth.ToString("F4") + " m)");
            yield return MoveHand(hand, start, Quaternion.identity, .35f);
            yield return new WaitForSeconds(.25f);
            Release(hand, part);
            yield return null;
            Park(part, 3);
        }

        private IEnumerator VerifySocket(Lab2Part ram, Lab2Part secondRam, Lab2Part sphere)
        {
            Vector3 target = socket.GetAttachTransform(ram.Grab).position;
            Quaternion rotation = socket.GetAttachTransform(ram.Grab).rotation;
            Place(sphere, target + Vector3.up * .04f, rotation);
            Check(!manager.IsSelectPossible(socket, sphere.Grab), "Socket selection filter rejects the sphere");
            yield return new WaitForSeconds(.25f);
            Check(!socket.IsOccupied && !sphere.IsSocketed,
                "Sphere physically entering the real socket trigger is not installed");
            Park(sphere, 4);

            Vector3 approach = target + new Vector3(0f, .08f, -.45f);
            Place(ram, approach, rotation);
            SetHandPose(left, approach, rotation);
            Select(left, ram);
            yield return new WaitForSeconds(.2f);
            yield return MoveHand(left, target + Vector3.up * .025f, rotation, .5f);
            yield return new WaitForSeconds(.3f);
            var validTargets = new List<IXRInteractable>();
            socket.GetValidTargets(validTargets);
            Check(validTargets.Contains(ram.Grab), "Held RAM actually enters the socket's XRI trigger target list");
            Check(Owns(left, ram) && ram.IsHeld && !ram.IsSocketed && !socket.IsOccupied &&
                !manager.IsSelectPossible(socket, ram.Grab),
                "Socket never steals RAM from a hand inside its trigger");
            int installedBefore = progress.socketCount;
            Release(left, ram);
            yield return new WaitForSeconds(.45f);
            Check(socket.IsOccupied && socket.IsSelecting(ram.Grab) && ram.IsSocketed && !ram.IsHeld &&
                ram.GetComponent<Rigidbody>().isKinematic,
                "Released compatible RAM is automatically selected and fixed by the actual socket");
            Transform installedAttach = ram.Grab.GetAttachTransform(socket);
            Transform socketAttach = socket.GetAttachTransform(ram.Grab);
            float positionError = Vector3.Distance(installedAttach.position, socketAttach.position);
            float rotationError = Quaternion.Angle(installedAttach.rotation, socketAttach.rotation);
            Check(positionError < .015f && rotationError < 1f,
                "Installed RAM exactly aligns its attachment with the socket (" + positionError.ToString("F4") +
                " m, " + rotationError.ToString("F2") + " deg)");
            Check(progress.socketCount == installedBefore + 1,
                "Automatic installation increments the socket counter exactly once");
            Check(socket.indicator && socket.successMaterial && socket.indicator.sharedMaterial == socket.successMaterial,
                "Successful installation changes the actual socket indicator material");

            Place(secondRam, target + Vector3.up * .08f, rotation);
            Check(!manager.IsSelectPossible(socket, secondRam.Grab), "Occupied socket rejects a second compatible RAM");
            yield return new WaitForSeconds(.35f);
            Check(socket.IsSelecting(ram.Grab) && !secondRam.IsSocketed && socket.interactablesSelected.Count == 1 &&
                progress.socketCount == installedBefore + 1,
                "Second RAM entering the occupied trigger cannot replace or duplicate the installed module");
            Park(secondRam, 2);
        }

        private IEnumerator VerifyTeleportation(Lab2Part part)
        {
            TeleportationProvider provider = progress.teleportationProvider;
            Check(provider && provider.isActiveAndEnabled && provider.mediator && provider.mediator.bodyTransformer &&
                provider.mediator.bodyTransformer.xrOrigin == origin,
                "Teleportation provider is connected through mediator/body transformer to the actual XR Origin");
            if (!provider || !provider.mediator || !provider.mediator.bodyTransformer) yield break;
            Vector3 destination = new Vector3(1.4f, floor.bounds.max.y, -3.5f);
            Vector3 before = origin.Origin.transform.position;
            float height = origin.CameraInOriginSpaceHeight;
            int countBefore = progress.teleportCount;
            Check(provider.QueueTeleportRequest(new TeleportRequest
            {
                destinationPosition = destination,
                destinationRotation = Quaternion.identity,
                matchOrientation = MatchOrientation.None,
                requestTime = Time.time,
            }), "Real TeleportationProvider accepts QueueTeleportRequest");
            yield return new WaitForSeconds(Mathf.Max(.3f, provider.delayTime + .15f));
            Check(Vector3.Distance(origin.Origin.transform.position, before) > .8f &&
                Vector3.Distance(CameraGroundPosition(), destination) < .04f,
                "Queued teleport actually moves XR Origin and puts the camera's ground projection at its destination");
            Check(Mathf.Abs(origin.CameraInOriginSpaceHeight - height) < .015f,
                "Teleportation preserves the tracked head height in Origin space");
            Check(progress.teleportCount == countBefore + 1, "Completed teleport updates the progress counter once");

            Vector3 holdPosition = origin.Camera.transform.position + new Vector3(0f, -.2f, .6f);
            Place(part, holdPosition, Quaternion.identity);
            SetHandPose(right, holdPosition, Quaternion.identity);
            Select(right, part);
            yield return new WaitForSeconds(.3f);
            destination = new Vector3(-1.4f, floor.bounds.max.y, -3.5f);
            var heldBody = part.GetComponent<Rigidbody>();
            float distanceToTravel = Vector3.Distance(CameraGroundPosition(), destination);
            float speedLimit = Mathf.Min(heldBody.maxLinearVelocity,
                part.Grab.limitLinearVelocity ? part.Grab.maxLinearVelocityDelta : float.PositiveInfinity);
            float travelTime = speedLimit > 0f ? distanceToTravel / speedLimit : 0f;
            // XRI's teleport monitor compensates throw history, not the held Rigidbody pose.
            // Velocity Tracking must physically cover 2.8 m at the configured 8 m/s limit.
            // Include provider delay and fixed/render update latency before measuring convergence.
            float settleTime = provider.delayTime + travelTime + 4f * Time.fixedDeltaTime +
                2f * Mathf.Max(Time.deltaTime, 1f / 60f);
            float previousFixtureWait = Mathf.Max(.4f, provider.delayTime + .25f);
            bool ownedBefore = Owns(right, part);
            float attachmentErrorBefore = Vector3.Distance(part.Grab.GetAttachTransform(right).position,
                right.GetAttachTransform(part.Grab).position);
            float requestedAt = Time.time;
            bool accepted = provider.QueueTeleportRequest(new TeleportRequest
            {
                destinationPosition = destination,
                destinationRotation = Quaternion.identity,
                matchOrientation = MatchOrientation.None,
                requestTime = Time.time,
            });
            yield return new WaitForSeconds(previousFixtureWait);
            float earlyAttachmentError = Vector3.Distance(part.Grab.GetAttachTransform(right).position,
                right.GetAttachTransform(part.Grab).position);
            float remaining = settleTime - (Time.time - requestedAt);
            if (remaining > 0f) yield return new WaitForSeconds(remaining);
            Vector3 groundPosition = CameraGroundPosition();
            Vector3 objectAttachment = part.Grab.GetAttachTransform(right).position;
            Vector3 handAttachment = right.GetAttachTransform(part.Grab).position;
            float groundError = Vector3.Distance(groundPosition, destination);
            float attachmentError = Vector3.Distance(objectAttachment, handAttachment);
            bool ownsAfter = Owns(right, part);
            Check(accepted && groundError < .04f && ownsAfter && attachmentError < .07f,
                "Teleporting while holding a cube preserves XRI ownership and its hand attachment" +
                " (accepted=" + accepted + ", ownedBefore=" + ownedBefore + ", ownedAfter=" + ownsAfter +
                ", initialAttachError=" + attachmentErrorBefore.ToString("F4") +
                ", errorAtOldDeadline=" + earlyAttachmentError.ToString("F4") +
                ", finalAttachError=" + attachmentError.ToString("F4") +
                ", originError=" + groundError.ToString("F4") +
                ", distance=" + distanceToTravel.ToString("F3") + ", speedLimit=" + speedLimit.ToString("F3") +
                ", elapsed=" + (Time.time - requestedAt).ToString("F3") + ", settleBudget=" + settleTime.ToString("F3") +
                ", body=" + heldBody.position.ToString("F3") + ", bodyVelocity=" + heldBody.linearVelocity.ToString("F3") +
                ", objectAttach=" + objectAttachment.ToString("F3") + ", handAttach=" + handAttachment.ToString("F3") + ")");
            Release(right, part);
            yield return null;
            Vector3 releaseVelocity = part.GetComponent<Rigidbody>().linearVelocity;
            Check(IsFinite(releaseVelocity) && new Vector2(releaseVelocity.x, releaseVelocity.z).magnitude < .5f,
                "Releasing after a stationary teleport does not produce an artificial horizontal launch (velocity " +
                releaseVelocity.ToString("F3") + ")");
        }

        private Vector3 CameraGroundPosition()
        {
            Transform root = origin.Origin.transform;
            Vector3 cameraPosition = origin.Camera.transform.position;
            return cameraPosition - root.up * Vector3.Dot(cameraPosition - root.position, root.up);
        }

        private void VerifyTrackingBindings(TrackedPoseDriver driver, string device, string label)
        {
            Check(driver && driver.enabled && HasBinding(driver.positionInput.action, device, "position") &&
                HasBinding(driver.rotationInput.action, device, "rotation"),
                label + ": enabled pose driver has the required XR position and rotation bindings");
            Check(driver && (driver.ignoreTrackingState || HasBinding(driver.trackingStateInput.action, device, "trackingstate")),
                label + ": pose driver tracking-state requirement is satisfied");
        }

        private static bool HasBinding(InputAction action, string device, string control)
        {
            if (action == null) return false;
            foreach (var binding in action.bindings)
            {
                string path = binding.effectivePath ?? binding.path ?? "";
                if (path.IndexOf(device, StringComparison.OrdinalIgnoreCase) >= 0 &&
                    path.IndexOf(control, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private static InputAction ButtonAction(XRInputButtonReader reader)
        {
            if (reader == null) return null;
            return reader.inputSourceMode == XRInputButtonReader.InputSourceMode.InputAction
                ? reader.inputActionPerformed : reader.inputActionReferencePerformed?.action;
        }

        private static XRInputButtonReader ManualReader()
        {
            return new XRInputButtonReader("Lab2 verification", inputSourceMode: XRInputButtonReader.InputSourceMode.ManualValue);
        }

        private static void ConfigureHand(XRDirectInteractor hand)
        {
            hand.selectInput = ManualReader();
            hand.selectActionTrigger = XRBaseInputInteractor.InputTriggerType.State;
        }

        private void Select(XRDirectInteractor hand, Lab2Part part)
        {
            hand.selectInput.manualPerformed = true;
            hand.selectInput.manualValue = 1f;
            hand.selectInput.manualFramePerformed = Time.frameCount;
            manager.SelectEnter((IXRSelectInteractor)hand, (IXRSelectInteractable)part.Grab);
        }

        private void Release(XRDirectInteractor hand, Lab2Part part)
        {
            hand.selectInput.manualPerformed = false;
            hand.selectInput.manualValue = 0f;
            hand.selectInput.manualFrameCompleted = Time.frameCount;
            if (hand.IsSelecting(part.Grab))
                manager.SelectExit((IXRSelectInteractor)hand, (IXRSelectInteractable)part.Grab);
        }

        private static bool Owns(XRDirectInteractor hand, Lab2Part part)
        {
            return hand.IsSelecting(part.Grab) && part.Grab.interactorsSelecting.Contains(hand);
        }

        private static void SetHandPose(XRDirectInteractor hand, Vector3 position, Quaternion rotation)
        {
            Transform attach = hand.attachTransform ? hand.attachTransform : hand.transform;
            hand.transform.rotation = rotation * Quaternion.Inverse(attach.rotation) * hand.transform.rotation;
            hand.transform.position += position - attach.position;
            Physics.SyncTransforms(); // Only the controller was moved, never the held body.
        }

        private static IEnumerator MoveHand(XRDirectInteractor hand, Vector3 position, Quaternion rotation, float duration)
        {
            Transform attach = hand.attachTransform ? hand.attachTransform : hand.transform;
            Vector3 fromPosition = attach.position;
            Quaternion fromRotation = attach.rotation;
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                SetHandPose(hand, Vector3.Lerp(fromPosition, position, t), Quaternion.Slerp(fromRotation, rotation, t));
                yield return null;
            }
        }

        private static void Place(Lab2Part part, Vector3 position, Quaternion rotation)
        {
            var body = part.GetComponent<Rigidbody>();
            body.position = position;
            body.rotation = rotation;
            part.transform.SetPositionAndRotation(position, rotation);
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                body.WakeUp();
            }
            Physics.SyncTransforms();
        }

        private static void Park(Lab2Part part, int index)
        {
            // Clear floor away from the test hand path and the real installation trigger.
            Place(part, new Vector3(-2.5f + .75f * index, .35f, -4.5f), Quaternion.identity);
        }

        private static float Penetration(Collider first, Collider second)
        {
            return Physics.ComputePenetration(first, first.transform.position, first.transform.rotation,
                second, second.transform.position, second.transform.rotation, out _, out float depth) ? depth : 0f;
        }

        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsNaN(value.y) && !float.IsNaN(value.z) &&
                !float.IsInfinity(value.x) && !float.IsInfinity(value.y) && !float.IsInfinity(value.z);
        }

        private void Check(bool condition, string label)
        {
            if (condition) { checks.Add(label); Debug.Log("LAB2 CHECK PASS: " + label); }
            else { errors.Add(label); Debug.LogError(FailurePrefix + label); }
        }

        private void OnLog(string message, string stack, LogType type)
        {
            if (!finished && errors.Count < 100 &&
                (type == LogType.Exception || (type == LogType.Error && !message.StartsWith(FailurePrefix))))
                errors.Add(message + "\n" + stack);
        }

        private void Finish()
        {
            if (finished) return;
            finished = true;
            Application.logMessageReceived -= OnLog;
            QualitySettings.vSyncCount = oldVSync;
            Application.targetFrameRate = oldFrameRate;
            Time.timeScale = oldTimeScale;
            bool passed = errors.Count == 0 && checks.Count > 0;
            try
            {
                string directory = Path.GetDirectoryName(resultPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(resultPath, JsonUtility.ToJson(new Result
                {
                    passed = passed,
                    checks = checks.ToArray(),
                    errors = errors.ToArray(),
                }, true));
            }
            catch (Exception exception)
            {
                passed = false;
                Debug.LogError("Cannot write Lab 2 verification result: " + exception);
            }
            Debug.Log("LAB2 VERIFICATION: " + (passed ? "PASS" : "FAIL") + "; " + checks.Count +
                " successful checks; " + errors.Count + " errors. Meta/OpenXR device path NOT validated.");
            ExitProcess(passed ? 0 : 1);
        }

        private static void ExitProcess(int code)
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(code);
#else
            Application.Quit(code);
#endif
        }
    }
}
