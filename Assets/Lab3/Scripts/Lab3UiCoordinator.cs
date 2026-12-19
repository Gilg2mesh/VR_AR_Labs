using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace VRLabs
{
    // The menu stays where it was opened. Locomotion is suspended while editing it.
    [DefaultExecutionOrder(100)]
    public sealed class Lab3UiCoordinator : MonoBehaviour
    {
        public Lab3Panel Panel;
        public Camera UserCamera;
        public XRRayInteractor[] UiRays;
        public XRPokeInteractor[] Pokes;
        public XRRayInteractor TeleportRay;
        public InputActionReference MenuAction;
        public GameObject OpenPlaque;
        public int menuOpenCount;
        private bool wasOpen;
        private bool waitingForTriggerRelease;

        void Start()
        {
            Panel.userCamera = UserCamera;
            Panel.EnsureBuilt();
            MenuAction?.action.Enable();
            Sync();
        }

        void Update()
        {
            if (MenuAction != null && MenuAction.action.WasPressedThisFrame()) Panel.TogglePanel();
            Sync();
        }

        void Sync()
        {
            bool open = Panel != null && Panel.IsOpen;
            if (open && !wasOpen) ++menuOpenCount;
            if (TeleportRay != null)
            {
                if (open && TeleportRay.isActiveAndEnabled)
                {
                    TeleportRay.interactionManager.CancelInteractorSelection((IXRSelectInteractor)TeleportRay);
                    TeleportRay.enabled = false;
                    waitingForTriggerRelease = true;
                }
                bool triggerHeld = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.RightHand)
                    .TryGetFeatureValue(UnityEngine.XR.CommonUsages.triggerButton, out bool held) && held;
                if (!open && waitingForTriggerRelease && !triggerHeld) waitingForTriggerRelease = false;
                TeleportRay.gameObject.SetActive(!open);
                if (!open && !waitingForTriggerRelease) TeleportRay.enabled = true;
            }
            if (OpenPlaque != null) OpenPlaque.SetActive(!open);
            wasOpen = open;
        }

        public void OpenPanel() { Panel.SetOpen(true); Sync(); }
        public void ClosePanel() { Panel.SetOpen(false); Sync(); }
    }
}
