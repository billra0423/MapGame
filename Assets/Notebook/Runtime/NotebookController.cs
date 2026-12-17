using System.IO;
using MapGame.Drawing;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace MapGame.Notebook
{
    // The scene supplies the book UI. Only the current page owns a drawing texture.
    public sealed class NotebookController : MonoBehaviour
    {
        public const int PageWidth = 1024, PageHeight = 1408;
        [Header("Scene notebook UI")]
        [SerializeField] private GameObject root;
        [SerializeField] private RectTransform writingSurface;
        [SerializeField] private RawImage pageImage;
        [SerializeField] private Text pageLabel;
        [SerializeField] private Text toolLabel;
        [SerializeField] private Text statusLabel;
        [SerializeField] private Button previousButton;
        [SerializeField] private Button nextButton;
        [SerializeField] private Button openButton;
        [SerializeField] private MapPainter mapPainter;
        [Header("Pen")]
        [SerializeField] private Color penColor = new Color32(38, 53, 72, 255);
        [SerializeField, Range(2, 40)] private int penSize = 4;
        private NotebookDocument document;
        private MapDrawingCanvas canvas;
        private Texture2D ownedTexture;
        private string storageDirectory;
        private bool erasing;
        private bool dragging;
        private int pointerId;
        private bool mouseStroke;
        private bool savePending;
        private float saveAt;
        private bool mapWasBlocked;
        private bool ownsMapBlock;

        public bool IsOpen => root != null && root.activeSelf;
        public int PageIndex => document == null ? 0 : document.PageIndex;
        public int PageCount => document == null ? 1 : document.PageCount;

        private void Awake()
        {
            if (root != null) root.SetActive(false);
        }

        private void OnEnable()
        {
            if (!IsOpen) return;
            BlockMap();
            EnsurePage();
            RefreshTools();
        }

        private void Update()
        {
            if (savePending && !dragging && Time.unscaledTime >= saveAt) SavePage();
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.nKey.wasPressedThisFrame) Toggle();
                else if (IsOpen && keyboard.escapeKey.wasPressedThisFrame) Close();
                else if (IsOpen && (keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed) && keyboard.zKey.wasPressedThisFrame) Undo();
            }
            if (dragging && mouseStroke && Mouse.current != null && !Mouse.current.leftButton.isPressed) FinishStroke();
        }

        public void Toggle() { if (IsOpen) Close(); else Open(); }

        public void Open()
        {
            if (!isActiveAndEnabled) return;
            if (root == null || writingSurface == null || pageImage == null)
            {
                Debug.LogError("Connect the notebook root, writing surface and page image in the Inspector.", this);
                return;
            }
            root.SetActive(true);
            root.transform.SetAsLastSibling();
            BlockMap();
            EnsurePage();
            RefreshTools();
        }

        public void Close()
        {
            FinishStroke();
            // Keep the book open on failure so the player can retry without losing ink.
            if (savePending && !SavePage()) return;
            if (root != null) root.SetActive(false);
            UnblockMap();
        }

        private bool EnsurePage()
        {
            if (document == null)
            {
                if (string.IsNullOrEmpty(storageDirectory)) storageDirectory = Path.Combine(Application.persistentDataPath, "notebook");
                var opened = new NotebookDocument(storageDirectory);
                if (!opened.TryOpen(out string error)) { ShowError("공책을 열 수 없습니다: " + error); return false; }
                document = opened;
            }
            if (canvas == null || canvas.Texture == null)
            {
                if (ownedTexture != null && ownedTexture.width == PageWidth && ownedTexture.height == PageHeight)
                {
                    // Preserve pending ink when a failed save is followed by a script reload.
                    canvas = new MapDrawingCanvas(ownedTexture);
                    if (pageImage != null) pageImage.texture = ownedTexture;
                }
                else
                {
                    ReleaseCanvas();
                    if (!TryLoadPage(document.CurrentPagePath, out MapDrawingCanvas loaded)) return false;
                    SetCanvas(loaded);
                }
            }
            RefreshTools();
            return true;
        }

        private bool TryLoadPage(string path, out MapDrawingCanvas loaded)
        {
            loaded = new MapDrawingCanvas(PageWidth, PageHeight);
            if (File.Exists(path) && !loaded.TryLoad(path, out _, out string error))
            {
                loaded.Dispose();
                loaded = null;
                ShowError("이 페이지를 읽을 수 없습니다: " + error);
                return false;
            }
            return true;
        }

        public void NextPage() { MoveToPage(PageIndex + 1); }
        public void PreviousPage() { if (PageIndex > 0) MoveToPage(PageIndex - 1); }

        private void MoveToPage(int index)
        {
            if (!IsOpen || !EnsurePage()) return;
            if (index < 0 || index >= NotebookDocument.MaximumPages) return;
            FinishStroke();
            if (savePending && !SavePage()) return;
            // Prepare the next drawing before committing the document's page position.
            if (!TryLoadPage(document.GetPagePath(index), out MapDrawingCanvas next)) return;
            if (!document.TryMoveTo(index, out string error))
            {
                next.Dispose();
                ShowError("페이지를 넘길 수 없습니다: " + error);
                return;
            }
            ReleaseCanvas();
            SetCanvas(next);
            SetStatus("페이지의 빈 곳에 자유롭게 기록하세요.");
            RefreshTools();
        }

        private void SetCanvas(MapDrawingCanvas value)
        {
            canvas = value;
            ownedTexture = value.Texture;
            if (pageImage != null) pageImage.texture = ownedTexture;
            savePending = false;
        }

        public void SelectPen() { FinishStroke(); erasing = false; RefreshTools(); }
        public void SelectEraser() { FinishStroke(); erasing = true; RefreshTools(); }
        public void IncreasePenSize() { FinishStroke(); penSize = Mathf.Min(40, penSize + 2); RefreshTools(); }
        public void DecreasePenSize() { FinishStroke(); penSize = Mathf.Max(2, penSize - 2); RefreshTools(); }

        public void SelectColor(string hex)
        {
            if (!ColorUtility.TryParseHtmlString(hex, out Color color)) return;
            FinishStroke();
            color.a = 1f;
            penColor = color;
            erasing = false;
            RefreshTools();
        }

        public void Undo()
        {
            if (!IsOpen || canvas == null || !canvas.Undo()) return;
            dragging = false;
            QueueSave();
        }

        public void BeginStroke(PointerEventData pointer)
        {
            if (!IsOpen || canvas == null || pointer.button != PointerEventData.InputButton.Left || !TryGetPixel(pointer, out Vector2 pixel)) return;
            FinishStroke();
            canvas.BeginStroke();
            dragging = true;
            pointerId = pointer.pointerId;
            mouseStroke = pointer is UnityEngine.InputSystem.UI.ExtendedPointerEventData input ? input.device is Mouse : pointer.pointerId < 0;
            canvas.PaintAt(pixel, penColor, penSize, erasing);
        }

        public void ContinueStroke(PointerEventData pointer)
        {
            if (!dragging || pointer.pointerId != pointerId) return;
            if (TryGetPixel(pointer, out Vector2 pixel)) canvas.PaintAt(pixel, penColor, penSize, erasing);
            else canvas.BreakStroke();
        }

        public void EndStroke(PointerEventData pointer)
        {
            if (pointer.pointerId == pointerId && pointer.button == PointerEventData.InputButton.Left) FinishStroke();
        }

        private bool TryGetPixel(PointerEventData pointer, out Vector2 pixel)
        {
            pixel = default;
            if (writingSurface == null || !RectTransformUtility.RectangleContainsScreenPoint(writingSurface, pointer.position, pointer.pressEventCamera)) return false;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(writingSurface, pointer.position, pointer.pressEventCamera, out Vector2 local)) return false;
            Rect rect = writingSurface.rect;
            if (rect.width <= 0 || rect.height <= 0 || !rect.Contains(local)) return false;
            pixel = new Vector2((local.x - rect.xMin) / rect.width * PageWidth, (local.y - rect.yMin) / rect.height * PageHeight);
            return true;
        }

        private void FinishStroke()
        {
            if (!dragging) return;
            dragging = false;
            if (canvas != null && canvas.EndStroke()) QueueSave();
        }

        private void QueueSave()
        {
            savePending = true;
            saveAt = Time.unscaledTime + 0.5f;
            SetStatus("기록 중…");
        }

        private bool SavePage()
        {
            if (canvas == null || document == null)
            {
                if (!savePending) return true;
                // Retry even while the book is closed after a script reload.
                saveAt = Time.unscaledTime + 5f;
                if (!EnsurePage()) return false;
            }
            if (!canvas.TrySave(document.CurrentPagePath, out string error))
            {
                saveAt = Time.unscaledTime + 5f;
                ShowError("저장하지 못했습니다. 다시 시도합니다: " + error);
                return false;
            }
            savePending = false;
            SetStatus("저장됨");
            return true;
        }

        private void RefreshTools()
        {
            if (pageLabel != null) pageLabel.text = $"{PageIndex + 1} / {PageCount} 쪽";
            if (toolLabel != null) toolLabel.text = $"{(erasing ? "지우개" : "펜")} · 굵기 {penSize} · #{ColorUtility.ToHtmlStringRGB(penColor)}";
            bool ready = document != null && canvas != null;
            if (previousButton != null) previousButton.interactable = ready && PageIndex > 0;
            if (nextButton != null) nextButton.interactable = ready && PageIndex < NotebookDocument.MaximumPages - 1;
            if (openButton != null) openButton.interactable = !IsOpen;
        }

        private void SetStatus(string text) { if (statusLabel != null) statusLabel.text = text; }
        private void ShowError(string error) { SetStatus(error); Debug.LogWarning(error, this); }

        private void BlockMap()
        {
            if (ownsMapBlock || mapPainter == null) return;
            mapWasBlocked = mapPainter.InputBlocked;
            mapPainter.SetInputBlocked(true);
            ownsMapBlock = true;
        }

        private void UnblockMap()
        {
            if (ownsMapBlock && mapPainter != null) mapPainter.SetInputBlocked(mapWasBlocked);
            ownsMapBlock = false;
            if (openButton != null) openButton.interactable = true;
        }

        private void Flush()
        {
            FinishStroke();
            if (savePending) SavePage();
        }

        private void OnApplicationPause(bool paused) { if (paused) Flush(); }
        private void OnApplicationFocus(bool focused) { if (!focused) Flush(); }
        private void OnDisable()
        {
            Flush();
            if (root != null) root.SetActive(false);
            UnblockMap();
        }

        private void OnDestroy()
        {
            Flush();
            UnblockMap();
            ReleaseCanvas();
        }

        private void ReleaseCanvas()
        {
            if (pageImage != null) pageImage.texture = null;
            if (canvas != null && ownedTexture == canvas.Texture) ownedTexture = null;
            canvas?.Dispose();
            canvas = null;
            if (ownedTexture != null)
            {
                if (Application.isPlaying) Destroy(ownedTexture);
                else DestroyImmediate(ownedTexture);
            }
            ownedTexture = null;
        }
    }
}
