using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRLabs
{
    /// <summary>A trigger accepts the matching released component and records physical entry.</summary>
    [RequireComponent(typeof(Collider))]
    public sealed class LabSocket : MonoBehaviour
    {
        public Transform snapPoint;
        public Renderer indicator;
        public Material successMaterial;
        public string acceptedPartName = "RAM";

        public bool IsOccupied { get; private set; }

        private readonly HashSet<Collider> overlappingColliders = new HashSet<Collider>();

        private void Awake()
        {
            GetComponent<Collider>().isTrigger = true;
            if (snapPoint == null) snapPoint = transform;
        }

        public bool TryInstall(LabPart part)
        {
            if (IsOccupied || part == null || part.IsHeld || part.IsInstalled || !Matches(part)) return false;
            part.Install(snapPoint);
            if (!part.IsInstalled) return false;
            IsOccupied = true;
            if (indicator != null && successMaterial != null) indicator.sharedMaterial = successMaterial;
            if (LabState.Instance != null) LabState.Instance.RecordInstalled(part.displayName + " у слот RAM");
            return true;
        }

        private bool Matches(LabPart part)
        {
            return string.Equals(part.displayName.Trim(), acceptedPartName.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!overlappingColliders.Add(other)) return;
            LabPart part = other.GetComponentInParent<LabPart>();
            if (part != null)
            {
                string details = Matches(part)
                    ? part.displayName + (part.IsHeld ? ": відпустіть E для встановлення" : ": сумісна деталь")
                    : part.displayName + ": не підходить до слота RAM";
                if (LabState.Instance != null) LabState.Instance.RecordTrigger(details);
                TryInstall(part);
            }
            else if (other.GetComponentInParent<LabPlayer>() == null && LabState.Instance != null)
            {
                LabState.Instance.RecordTrigger(other.name + ": не є модулем RAM");
            }
        }

        private void OnTriggerStay(Collider other)
        {
            // A kinematic held item may enter first and only be released on a later frame.
            if (!IsOccupied) TryInstall(other.GetComponentInParent<LabPart>());
        }

        private void OnTriggerExit(Collider other)
        {
            overlappingColliders.Remove(other);
        }

        private void OnDisable()
        {
            overlappingColliders.Clear();
        }
    }
}
