using UnityEngine;
using UnityEngine.EventSystems;

namespace MapGame.TextRpg
{
    // A raycastable Image alone does not stop ExecuteHierarchy reaching MapPainter.
    // Consume gestures outside the nested ScrollRect so the map never draws/pans/zooms behind a popup.
    public sealed class EventPopupInput : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler
    {
        [SerializeField] private MapPainter mapPainter;
        private void OnEnable() { if (mapPainter != null) mapPainter.SetEventPopupBlocked(true); }
        private void OnDisable() { if (mapPainter != null) mapPainter.SetEventPopupBlocked(false); }
        public void OnPointerDown(PointerEventData e) { }
        public void OnPointerUp(PointerEventData e) { }
        public void OnPointerClick(PointerEventData e) { }
        public void OnBeginDrag(PointerEventData e) { }
        public void OnDrag(PointerEventData e) { }
        public void OnEndDrag(PointerEventData e) { }
        public void OnScroll(PointerEventData e) { }
    }
}
