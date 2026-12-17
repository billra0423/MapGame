using UnityEngine;
using UnityEngine.EventSystems;

namespace MapGame.Notebook
{
    // Receives input only on the paper, never on the book's navigation or tools.
    public sealed class NotebookPageInput : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        IInitializePotentialDragHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        [SerializeField] private NotebookController controller;
        public void OnInitializePotentialDrag(PointerEventData pointer) { pointer.useDragThreshold = false; }
        public void OnPointerDown(PointerEventData pointer) { if (controller != null) controller.BeginStroke(pointer); }
        public void OnBeginDrag(PointerEventData pointer) { if (controller != null) controller.ContinueStroke(pointer); }
        public void OnDrag(PointerEventData pointer) { if (controller != null) controller.ContinueStroke(pointer); }
        public void OnPointerUp(PointerEventData pointer) { if (controller != null) controller.EndStroke(pointer); }
        public void OnEndDrag(PointerEventData pointer) { if (controller != null) controller.EndStroke(pointer); }
    }
}
