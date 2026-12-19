using UnityEngine;
using UnityEngine.EventSystems;
namespace VRLabs
{
    public sealed class Lab3UiEventProbe : MonoBehaviour, IPointerClickHandler, IEndDragHandler
    {
        public Lab3UiDiagnostics observer;
        public void OnPointerClick(PointerEventData e) { observer?.Click(e, gameObject.name); }
        public void OnEndDrag(PointerEventData e) { if (observer != null) ++observer.drags; }
    }
}
