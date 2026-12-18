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

        private Rigidbody body;
        private bool originalUseGravity;
        private CollisionDetectionMode releaseCollisionMode;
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
            releaseCollisionMode = body.collisionDetectionMode;
        }

        public void Grab(Transform holdPoint)
        {
            if (holdPoint == null || IsInstalled || IsHeld) return;
            IsHeld = true;
            IgnorePlayerCollisions(holdPoint.GetComponentInParent<LabPlayer>());
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.useGravity = false;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.isKinematic = true;
            transform.SetParent(holdPoint, false);
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;
        }

        public void Release(Vector3 velocity)
        {
            if (IsInstalled) return;
            if (IsHeld) transform.SetParent(null, true);
            IsHeld = false;
            body.isKinematic = false;
            body.collisionDetectionMode = releaseCollisionMode;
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
            body.useGravity = false;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.isKinematic = true;
            transform.SetParent(socket, false);
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;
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
                    // Preserve any collision filters that were already applied by the scene.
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
