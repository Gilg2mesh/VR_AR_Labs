using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace VRLabs
{
    [RequireComponent(typeof(Lab2Part))]
    public sealed class Lab3PartInfo : MonoBehaviour
    {
        public Lab3InfoCards cards;
        private XRGrabInteractable grab;
        private Lab2Part part;
        private readonly HashSet<object> sources = new HashSet<object>();
        void Awake() { grab = GetComponent<XRGrabInteractable>(); part = GetComponent<Lab2Part>(); }
        void OnEnable()
        {
            grab.hoverEntered.AddListener(HoverEnter); grab.hoverExited.AddListener(HoverExit);
            grab.selectEntered.AddListener(SelectEnter); grab.selectExited.AddListener(SelectExit);
        }
        void OnDisable()
        {
            grab.hoverEntered.RemoveListener(HoverEnter); grab.hoverExited.RemoveListener(HoverExit);
            grab.selectEntered.RemoveListener(SelectEnter); grab.selectExited.RemoveListener(SelectExit);
            sources.Clear(); cards?.Exit(part);
        }
        void HoverEnter(HoverEnterEventArgs e) { if (!(e.interactorObject is XRSocketInteractor)) { sources.Add(e.interactorObject); cards?.Enter(part); } }
        void HoverExit(HoverExitEventArgs e) { sources.Remove(e.interactorObject); if (sources.Count == 0 && !part.IsHeld) cards?.Exit(part); }
        void SelectEnter(SelectEnterEventArgs e) { if (!(e.interactorObject is XRSocketInteractor)) cards?.Enter(part); }
        void SelectExit(SelectExitEventArgs e) { if (sources.Count == 0) cards?.Exit(part); }
    }
}
