using System.Collections;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace VRLabs
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody), typeof(XRGrabInteractable))]
    public sealed class Lab2Part : MonoBehaviour
    {
        public string displayName = "Workshop part";
        public bool isRam;

        XRGrabInteractable grab;
        Rigidbody body;

        public XRGrabInteractable Grab => grab != null ? grab : GetComponent<XRGrabInteractable>();
        public int GrabCount { get; private set; }
        public int ReleaseCount { get; private set; }
        public float LastReleaseSpeed { get; private set; }

        public bool IsHeld
        {
            get
            {
                var selection = Grab.interactorsSelecting;
                for (var i = 0; i < selection.Count; ++i)
                    if (!(selection[i] is XRSocketInteractor))
                        return true;
                return false;
            }
        }

        public bool IsSocketed
        {
            get
            {
                var selection = Grab.interactorsSelecting;
                for (var i = 0; i < selection.Count; ++i)
                    if (selection[i] is XRSocketInteractor)
                        return true;
                return false;
            }
        }

        void Awake()
        {
            grab = GetComponent<XRGrabInteractable>();
            body = GetComponent<Rigidbody>();
            // XRI owns all held-object motion, gravity, and detach velocity.
            // CCD protects the ordinary dynamic body after a throw as well.
            if (body.collisionDetectionMode == CollisionDetectionMode.Discrete)
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        }

        void OnEnable()
        {
            Grab.selectEntered.AddListener(OnGrabbed);
            Grab.selectExited.AddListener(OnReleased);
        }

        void OnDisable()
        {
            if (grab != null)
            {
                grab.selectEntered.RemoveListener(OnGrabbed);
                grab.selectExited.RemoveListener(OnReleased);
            }
            StopAllCoroutines();
        }

        void OnGrabbed(SelectEnterEventArgs args)
        {
            if (args.interactorObject is XRSocketInteractor)
                return;
            ++GrabCount;
            Lab2Progress.Instance?.RecordGrab(this);
        }

        void OnReleased(SelectExitEventArgs args)
        {
            if (args.isCanceled || args.interactorObject is XRSocketInteractor)
                return;
            ++ReleaseCount;
            StartCoroutine(RecordDetach());
        }

        IEnumerator RecordDetach()
        {
            // XRGrabInteractable applies its sampled throw velocity in LateUpdate.
            yield return null;
            if (body == null || IsHeld || IsSocketed)
                yield break;
            LastReleaseSpeed = body.linearVelocity.magnitude;
            Lab2Progress.Instance?.RecordRelease(this, LastReleaseSpeed);
        }

        void OnCollisionEnter(Collision collision)
        {
            Lab2Progress.Instance?.RecordCollision(this, collision.gameObject.name);
        }
    }
}
