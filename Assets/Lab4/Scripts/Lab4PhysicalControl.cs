using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRLabs
{
    /// <summary>
    /// A spatial control operated exclusively by a tracked index-finger collider.
    /// The root's local origin is the front surface; a user approaches from -Z.
    /// </summary>
    public sealed class Lab4PhysicalControl : MonoBehaviour
    {
        public enum ControlKind { Button, Toggle, Slider }

        public ControlKind kind;
        public Transform movingPart;
        public Renderer indicator;
        public Material idleMaterial;
        public Material activeMaterial;
        public TextMesh valueLabel;
        [Min(0.01f)] public float sliderWidth = 0.34f;

        public bool ToggleValue { get; private set; }
        public float SliderValue { get; private set; } = 0.5f;
        public int ActivationCount { get; private set; }
        public int ContactCount { get; private set; }
        public event Action<Lab4PhysicalControl> Changed;

        const float PressDepth = 0.015f;
        const float MaximumTravel = 0.025f;
        const float TravelSpeed = 0.30f;
        const float SliderEpsilon = 0.0001f;

        sealed class Contact
        {
            public Lab4Finger finger;
            public bool counted;
        }

        readonly Dictionary<Collider, Contact> contacts = new Dictionary<Collider, Contact>();
        readonly List<Collider> staleContacts = new List<Collider>();
        Collider sliderOwner;
        BoxCollider contactVolume;
        Transform capturedMovingPart;
        Vector3 restingPosition;
        float visibleTravel;
        float desiredTravel;
        bool pressLatched;
        bool waitForClear;
        bool physicallyPressed;
        string displayedText;

        void Awake()
        {
            CaptureReferences();
            RefreshVisuals(0f);
        }

        void Update()
        {
            CaptureReferences();
            RemoveStaleContacts();
            EvaluateContacts();
            RefreshVisuals(Time.deltaTime);
        }

        void OnTriggerEnter(Collider other)
        {
            if (!isActiveAndEnabled)
                return;
            RememberContact(other);
            EvaluateContacts();
        }

        void OnTriggerStay(Collider other)
        {
            if (!isActiveAndEnabled)
                return;
            // Also recovers an overlap after the component or collider was enabled.
            RememberContact(other);
            EvaluateContacts();
        }

        void OnTriggerExit(Collider other)
        {
            ForgetContact(other);
            EvaluateContacts();
        }

        void OnDisable()
        {
            // Re-enabling inside an existing overlap must not generate another press.
            waitForClear = contacts.Count > 0;
            pressLatched = waitForClear;
            sliderOwner = null;
            physicallyPressed = false;
            desiredTravel = 0f;
            visibleTravel = 0f;
            RefreshVisuals(0f);
        }

        void CaptureReferences()
        {
            if (contactVolume == null)
                contactVolume = GetComponent<BoxCollider>();
            if (movingPart != null && movingPart != capturedMovingPart)
            {
                capturedMovingPart = movingPart;
                restingPosition = movingPart.localPosition;
                visibleTravel = 0f;
            }
        }

        void RememberContact(Collider other)
        {
            if (other == null || !(other is SphereCollider) || contacts.ContainsKey(other))
                return;
            var finger = other.GetComponent<Lab4Finger>();
            if (finger == null || other.attachedRigidbody == null || !other.attachedRigidbody.isKinematic)
                return;
            contacts.Add(other, new Contact { finger = finger });
        }

        void ForgetContact(Collider other)
        {
            if (ReferenceEquals(other, null))
                return;
            contacts.Remove(other);
            if (sliderOwner == other)
                sliderOwner = null;
            if (contacts.Count == 0)
            {
                pressLatched = false;
                waitForClear = false;
            }
        }

        void RemoveStaleContacts()
        {
            staleContacts.Clear();
            foreach (var pair in contacts)
            {
                var collider = pair.Key;
                if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy ||
                    pair.Value.finger == null || !InsideContactBounds(collider))
                    staleContacts.Add(collider);
            }
            foreach (var collider in staleContacts)
                ForgetContact(collider);
        }

        bool InsideContactBounds(Collider other)
        {
            // Trigger callbacks are authoritative; this rejects stale overlaps after
            // a tracked pose jumps outside the volume before the next physics tick.
            return contactVolume != null && contactVolume.enabled && contactVolume.isTrigger &&
                   other != null && contactVolume.bounds.Intersects(other.bounds);
        }

        bool CanOperate(Collider collider, Contact contact)
        {
            var hand = contact.finger != null ? contact.finger.hand : null;
            return hand != null && hand.TrackingValid && hand.IndexExtended && !hand.IsPinching &&
                   collider != null && collider.enabled && collider.gameObject.activeInHierarchy &&
                   InsideContactBounds(collider);
        }

        Vector3 LocalFingerPosition(Collider collider)
        {
            var sphere = (SphereCollider)collider;
            return transform.InverseTransformPoint(sphere.transform.TransformPoint(sphere.center));
        }

        void EvaluateContacts()
        {
            CaptureReferences();
            desiredTravel = 0f;
            physicallyPressed = false;
            if (!isActiveAndEnabled || waitForClear)
                return;

            // Keep a single slider owner for the complete physical overlap, even if
            // its tracking/gesture becomes invalid. The other hand cannot steal it.
            Collider sliderCandidate = null;
            float deepest = 0f;
            foreach (var pair in contacts)
            {
                if (!CanOperate(pair.Key, pair.Value))
                    continue;
                if (!pair.Value.counted)
                {
                    pair.Value.counted = true;
                    ContactCount++;
                }
                var localPosition = LocalFingerPosition(pair.Key);
                deepest = Mathf.Max(deepest, localPosition.z);
                if (sliderCandidate == null)
                    sliderCandidate = pair.Key;
            }

            if (kind == ControlKind.Slider)
            {
                bool began = false;
                if (sliderOwner == null && sliderCandidate != null)
                {
                    sliderOwner = sliderCandidate;
                    ActivationCount++;
                    began = true;
                }
                if (sliderOwner != null && contacts.TryGetValue(sliderOwner, out var ownerContact) &&
                    CanOperate(sliderOwner, ownerContact))
                {
                    physicallyPressed = true;
                    float next = Mathf.Clamp01(LocalFingerPosition(sliderOwner).x /
                                               Mathf.Max(0.01f, sliderWidth) + 0.5f);
                    bool changed = Mathf.Abs(next - SliderValue) > SliderEpsilon;
                    SliderValue = next;
                    if (began || changed)
                        Changed?.Invoke(this);
                }
                return;
            }

            desiredTravel = Mathf.Clamp(deepest, 0f, MaximumTravel);
            physicallyPressed = deepest >= PressDepth;
            if (physicallyPressed && !pressLatched)
            {
                // One shared latch blocks both jitter and a second hand. Crossing
                // back over the threshold alone does not re-arm the control.
                pressLatched = true;
                ActivationCount++;
                if (kind == ControlKind.Toggle)
                    ToggleValue = !ToggleValue;
                Changed?.Invoke(this);
            }
        }

        void RefreshVisuals(float deltaTime)
        {
            if (movingPart != null && movingPart != transform && movingPart == capturedMovingPart)
            {
                var position = restingPosition;
                if (kind == ControlKind.Slider)
                    position.x += (SliderValue - 0.5f) * sliderWidth;
                else
                {
                    visibleTravel = Mathf.MoveTowards(visibleTravel, desiredTravel, TravelSpeed * deltaTime);
                    position.z += visibleTravel;
                }
                movingPart.localPosition = position;
            }

            bool active = kind == ControlKind.Toggle ? ToggleValue : physicallyPressed;
            var material = active ? activeMaterial : idleMaterial;
            if (indicator != null && material != null && indicator.sharedMaterial != material)
                indicator.sharedMaterial = material;

            string nextText;
            if (kind == ControlKind.Slider)
                nextText = Mathf.RoundToInt(SliderValue * 100f) + " %";
            else if (kind == ControlKind.Toggle)
                nextText = ToggleValue ? "ЗНЕСТРУМЛЕНО" : "НЕ ПІДТВЕРДЖЕНО";
            else
                nextText = "НАТИСКАНЬ: " + ActivationCount;
            if (valueLabel != null && (displayedText != nextText || valueLabel.text != nextText))
            {
                valueLabel.text = nextText;
                displayedText = nextText;
            }
        }

        /// <summary>
        /// Resets this control without generating a physical activation event.
        /// Existing fingers must leave the volume before another operation starts.
        /// </summary>
        public void ResetControl()
        {
            CaptureReferences();
            RemoveStaleContacts();
            ToggleValue = false;
            SliderValue = 0.5f;
            ActivationCount = 0;
            ContactCount = 0;
            sliderOwner = null;
            waitForClear = contacts.Count > 0;
            pressLatched = waitForClear;
            foreach (var contact in contacts.Values)
                contact.counted = true;
            physicallyPressed = false;
            desiredTravel = 0f;
            visibleTravel = 0f;
            RefreshVisuals(0f);
        }
    }
}
