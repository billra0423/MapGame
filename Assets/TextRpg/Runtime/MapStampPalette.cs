using MapGame.MapStamps;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace MapGame.TextRpg
{
    // Only toggles scene-authored palette objects; stamp records belong to their own controller.
    public sealed class MapStampPalette : MonoBehaviour
    {
        [SerializeField] private GameObject palette;
        [SerializeField] private MapStampController stamps;
        [SerializeField] private MapPainter mapPainter;
        [SerializeField] private Button openButton;

        private void Update()
        {
            bool blocked = mapPainter != null && mapPainter.InputBlocked;
            if (openButton != null) openButton.interactable = !blocked;
            if (blocked || (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)) Close();
        }

        public void Toggle()
        {
            if (mapPainter != null && mapPainter.InputBlocked) return;
            if (palette != null) palette.SetActive(!palette.activeSelf);
        }

        public void Close() { if (palette != null) palette.SetActive(false); }

        public void Choose(int kind)
        {
            if (stamps != null) stamps.SelectStamp(kind);
            Close();
        }

        public void Remove()
        {
            if (stamps != null) stamps.SelectRemove();
            Close();
        }

        public void Undo()
        {
            if (stamps != null) stamps.UndoStamp();
        }

        public void Save() { if (stamps != null) stamps.SaveStamps(); }
    }
}
