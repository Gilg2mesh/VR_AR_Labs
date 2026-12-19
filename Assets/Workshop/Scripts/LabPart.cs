using System.Collections.Generic;
using UnityEngine;

namespace VRLabs
{
    /// <summary>A physical item that can be held, released, thrown, and fitted to a socket.</summary>
    [RequireComponent(typeof(Rigidbody))]
    public sealed class LabPart : MonoBehaviour
    {
        public string displayName = "RAM";

        public bool IsHeld { get; private set; }
        public bool IsInstalled { get; private set; }

        private const float FollowGain = 24f;
        private const float MaxHoldSpeed = 8f;
        private const float MaxHoldAcceleration = 60f;
        private const float MaxHoldDistance = 4f;
        private Rigidbody body;
        private Transform holdTarget;
        private Vector3 previousTargetPosition;
        private Vector3 targetVelocity;
        private bool originalUseGravity;
        private RigidbodyInterpolation releaseInterpolation;
        private CollisionDetectionMode releaseCollisionMode;
        private int releaseSolverIterations;
        private int releaseSolverVelocityIterations;
        private readonly List<CollisionPair> ignoredPairs = new List<CollisionPair>();

        private struct CollisionPair
        {
            public Collider item;
            public Collider player;
        }

        private void Awake()
        {
            body = GetComponent<Rigidbody>();
            originalUseGravity = body.useGravity;
            releaseInterpolation = body.interpolation;
            // Both moving bodies need CCD, including the initially discrete test cube.
            if (!body.isKinematic && body.collisionDetectionMode == CollisionDetectionMode.Discrete)
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            releaseCollisionMode = body.collisionDetectionMode;
            releaseSolverIterations = body.solverIterations;
            releaseSolverVelocityIterations = body.solverVelocityIterations;
        }

        public void Grab(Transform holdPoint)
        {
            if (holdPoint == null || IsInstalled || IsHeld) return;
            IsHeld = true;
            holdTarget = holdPoint;
            previousTargetPosition = holdPoint.position;
            targetVelocity = Vector3.zero;
            IgnorePlayerCollisions(holdPoint.GetComponentInParent<LabPlayer>());
            // Keep the item dynamic and in world space. Parenting/teleporting a
            // kinematic body bypasses walls and can push other objects through them.
            transform.SetParent(null, true);
            body.isKinematic = false;
            body.useGravity = false;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.solverIterations = Mathf.Max(releaseSolverIterations, 12);
            body.solverVelocityIterations = Mathf.Max(releaseSolverVelocityIterations, 4);
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.WakeUp();
        }

        private void LateUpdate()
        {
            if (!IsHeld || holdTarget == null) return;
            // The camera moves once per rendered frame. Sampling it in FixedUpdate
            // alternates between zero and a velocity spike when two physics ticks
            // occur in one frame, making the item lag and jerk during movement.
            if (Time.deltaTime > 0f)
                targetVelocity = Vector3.ClampMagnitude(
                    (holdTarget.position - previousTargetPosition) / Time.deltaTime, MaxHoldSpeed);
            previousTargetPosition = holdTarget.position;
        }

        private void FixedUpdate()
        {
            if (!IsHeld) return;
            if (holdTarget == null || Vector3.Distance(body.position, holdTarget.position) > MaxHoldDistance)
            {
                Release(Vector3.zero);
                return;
            }

            float dt = Time.fixedDeltaTime;
            // Compensate for the one-tick visual delay of Rigidbody interpolation.
            // Prediction is bounded by the hold speed and never bypasses collisions.
            Vector3 targetPosition = holdTarget.position + targetVelocity * dt;
            Vector3 offset = targetPosition - body.position;
            float brakingSpeed = Mathf.Sqrt(2f * MaxHoldAcceleration * offset.magnitude);
            Vector3 correctionVelocity = Vector3.ClampMagnitude(offset * FollowGain, brakingSpeed);
            Vector3 desiredVelocity = Vector3.ClampMagnitude(
                targetVelocity + correctionVelocity, MaxHoldSpeed);
            Vector3 velocityChange = Vector3.ClampMagnitude(
                desiredVelocity - body.linearVelocity, MaxHoldAcceleration * dt);
            body.AddForce(velocityChange, ForceMode.VelocityChange);

            Quaternion difference = holdTarget.rotation * Quaternion.Inverse(body.rotation);
            difference.ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180f) angle -= 360f;
            Vector3 desiredAngularVelocity = Mathf.Abs(angle) < 0.01f
                ? Vector3.zero
                : Vector3.ClampMagnitude(axis * (angle * Mathf.Deg2Rad * FollowGain), 4f);
            body.AddTorque(Vector3.ClampMagnitude(desiredAngularVelocity - body.angularVelocity, 40f * dt),
                ForceMode.VelocityChange);
        }

        public void Release(Vector3 velocity)
        {
            if (IsInstalled) return;
            IsHeld = false;
            holdTarget = null;
            body.isKinematic = false;
            body.collisionDetectionMode = releaseCollisionMode;
            body.interpolation = releaseInterpolation;
            body.solverIterations = releaseSolverIterations;
            body.solverVelocityIterations = releaseSolverVelocityIterations;
            body.useGravity = originalUseGravity;
            body.linearVelocity = velocity;
            body.angularVelocity = Vector3.zero;
            RestorePlayerCollisions();
            body.WakeUp();
        }

        public void Install(Transform socket)
        {
            if (socket == null || IsHeld || IsInstalled) return;
            IsInstalled = true;
            RestorePlayerCollisions();
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.interpolation = RigidbodyInterpolation.None;
            body.useGravity = false;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.isKinematic = true;
            transform.SetParent(socket, false);
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;
            Physics.SyncTransforms();
        }

        private void IgnorePlayerCollisions(LabPlayer player)
        {
            RestorePlayerCollisions();
            if (player == null) return;
            Collider[] itemColliders = GetComponentsInChildren<Collider>();
            Collider[] playerColliders = player.GetComponentsInChildren<Collider>();
            foreach (Collider item in itemColliders)
            {
                foreach (Collider playerCollider in playerColliders)
                {
                    if (playerCollider.transform.IsChildOf(transform)) continue;
                    if (Physics.GetIgnoreCollision(item, playerCollider)) continue;
                    Physics.IgnoreCollision(item, playerCollider, true);
                    ignoredPairs.Add(new CollisionPair { item = item, player = playerCollider });
                }
            }
        }

        private void RestorePlayerCollisions()
        {
            foreach (CollisionPair pair in ignoredPairs)
            {
                if (pair.item != null && pair.player != null) Physics.IgnoreCollision(pair.item, pair.player, false);
            }
            ignoredPairs.Clear();
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (IsHeld || IsInstalled || LabState.Instance == null) return;
            LabPart otherPart = collision.collider.GetComponentInParent<LabPart>();
            string otherName = otherPart != null ? otherPart.displayName : collision.collider.name;
            LabState.Instance.RecordCollision(displayName + " → " + otherName);
        }

        private void OnDestroy()
        {
            RestorePlayerCollisions();
        }
    }
}
