using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace VRLabs
{
    [DisallowMultipleComponent]
    public sealed class Lab2RamSocket : XRSocketInteractor
    {
        public Renderer indicator;
        public Material successMaterial;

        Material emptyMaterial;

        public bool IsOccupied => hasSelection;

        protected override void OnEnable()
        {
            if (indicator != null && emptyMaterial == null)
                emptyMaterial = indicator.sharedMaterial;
            // Hover may highlight a held module, but must not move it out of the hand.
            hoverSocketSnapping = false;
            base.OnEnable();
            UpdateIndicator();
        }

        public override bool CanHover(IXRHoverInteractable interactable)
        {
            var part = interactable.transform.GetComponent<Lab2Part>();
            return part != null && part.isRam && base.CanHover(interactable);
        }

        public override bool CanSelect(IXRSelectInteractable interactable)
        {
            var part = interactable.transform.GetComponent<Lab2Part>();
            if (part == null || !part.isRam)
                return false;
            // A socket waits for the hand's release; it never takes its selection.
            foreach (var selectingInteractor in interactable.interactorsSelecting)
                if (!ReferenceEquals(selectingInteractor, this))
                    return false;
            return base.CanSelect(interactable);
        }

        protected override void OnSelectEntered(SelectEnterEventArgs args)
        {
            base.OnSelectEntered(args);
            UpdateIndicator();
            var part = args.interactableObject.transform.GetComponent<Lab2Part>();
            if (part != null)
                Lab2Progress.Instance?.RecordSocket(part, true);
        }

        protected override void OnSelectExited(SelectExitEventArgs args)
        {
            base.OnSelectExited(args);
            UpdateIndicator();
            var part = args.interactableObject.transform.GetComponent<Lab2Part>();
            if (part != null)
                Lab2Progress.Instance?.RecordSocket(part, false);
        }

        void UpdateIndicator()
        {
            if (indicator == null)
                return;
            if (emptyMaterial == null)
                emptyMaterial = indicator.sharedMaterial;
            if (hasSelection && successMaterial != null)
                indicator.sharedMaterial = successMaterial;
            else if (emptyMaterial != null)
                indicator.sharedMaterial = emptyMaterial;
        }
    }
}
