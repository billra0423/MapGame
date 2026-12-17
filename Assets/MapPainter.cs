using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using MapGame.TextRpg;
using MapGame.Drawing;
using MapGame.MapStamps;

public sealed class MapPainter : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler
{
    private const int RowCount = RpgEventMap.Rows;
    private const int ColumnCount = RpgEventMap.Columns;
    private const int CanvasHeight = MapDrawingCanvas.Height;
    private const int CanvasWidth = MapDrawingCanvas.Width;

    private readonly Dictionary<string, MapPoint> mapPoints = new Dictionary<string, MapPoint>();
    private MapDrawingCanvas canvas;
    // Unity keeps this native reference through hot reload even though the managed owner is rebuilt.
    private Texture2D ownedTexture;
    private bool erasing;
    private bool dragging;
    private bool strokeUsesMouse;
    private int strokePointerId;
    private bool panning;
    private bool moveClickCancelled;
    private float zoom = 1f;
    private Vector2 pan;
    [Header("Scene UI references")]
    [SerializeField] private RectTransform mapViewport;
    [SerializeField] private RectTransform mapBoard;
    [SerializeField] private RawImage drawingImage;
    [SerializeField] private GameObject gridOverlay;
    [SerializeField] private RectTransform markerTemplate;
    [SerializeField] private MapStampController stampController;
    [Header("Player navigation (scene objects)")]
    [SerializeField] private RpgEventController rpgController;
    [SerializeField] private RectTransform playerMarker;
    [SerializeField] private Text playerCoordinate;
    [SerializeField] private RectTransform[] neighbourHighlights;
    [SerializeField] private bool movementMode = true;
    [SerializeField] private bool followPlayer = true;
    [SerializeField, Range(1f, 20f)] private float playerZoom = 3f;
    private Camera eventCamera;
    private Vector2 lastPanPosition;
    [SerializeField] private Text toolStatus;
    [SerializeField] private Image selectedColorPreview;
    [Header("Brush")]
    [SerializeField] private Color penColor = new Color32(38, 53, 72, 255);
    private bool showGrid = true;
    [SerializeField, Range(2, 40)] private int penSize = 8;
    private bool savePending;
    private float saveAt;
    private string savePath;
    private bool inputBlocked;
    private bool eventPopupBlocked;
    private bool stampMode;

    public bool InputBlocked => inputBlocked || eventPopupBlocked;
    public bool SelectedStampMode => stampMode;

    public void SetEventPopupBlocked(bool blocked)
    {
        if (blocked) FlushDrawing();
        eventPopupBlocked = blocked;
    }

    public void SetInputBlocked(bool blocked)
    {
        if (blocked) FlushDrawing();
        inputBlocked = blocked;
    }

    private struct MapPoint
    {
        public RectTransform view;
    }

    // The upper-left corner is (0, 0); A1's center is (0.5, 0.5).
    public bool SetMapPoint(string id, Vector2 coordinate, Color color)
    {
        if (string.IsNullOrEmpty(id) || float.IsNaN(coordinate.x) || float.IsNaN(coordinate.y) ||
            float.IsInfinity(coordinate.x) || float.IsInfinity(coordinate.y) ||
            coordinate.x < 0f || coordinate.x >= ColumnCount || coordinate.y < 0f || coordinate.y >= RowCount)
            return false;
        if (mapBoard == null || markerTemplate == null) return false;
        if (!mapPoints.TryGetValue(id, out MapPoint point) || point.view == null)
        {
            // Only data markers clone the inspector-authored template. The drawing UI is saved in the scene.
            point.view = Instantiate(markerTemplate, mapBoard);
            point.view.name = "Map Point " + id;
            point.view.gameObject.SetActive(true);
        }
        point.view.anchorMin = point.view.anchorMax = new Vector2(coordinate.x / ColumnCount, 1f - coordinate.y / RowCount);
        point.view.anchoredPosition = Vector2.zero;
        Image image = point.view.GetComponent<Image>();
        if (image != null) image.color = color;
        Text label = point.view.GetComponentInChildren<Text>();
        if (label != null) label.text = ((char)('A' + (int)coordinate.x)).ToString() + ((int)coordinate.y + 1);
        mapPoints[id] = point;
        return true;
    }

    public bool SetMapPoint(string id, char column, int row, Color color)
    {
        char upper = char.ToUpperInvariant(column);
        if (upper < 'A' || upper >= 'A' + ColumnCount || row < 1 || row > RowCount) return false;
        return SetMapPoint(id, new Vector2(upper - 'A' + 0.5f, row - 0.5f), color);
    }

    public bool RemoveMapPoint(string id)
    {
        if (string.IsNullOrEmpty(id) || !mapPoints.TryGetValue(id, out MapPoint point)) return false;
        if (point.view != null) Destroy(point.view.gameObject);
        return mapPoints.Remove(id);
    }

    private void Awake()
    {
        RefreshTools();
        savePath = Path.Combine(Application.persistentDataPath, "player_map.png");
        EnsureDrawing();
    }

    private void OnEnable() { EnsureDrawing(); }

    private void EnsureDrawing()
    {
        // Domain reload discards this managed owner, so recreate it from the saved PNG.
        if (canvas == null || canvas.Texture == null)
        {
            if (ownedTexture != null && ownedTexture.width == CanvasWidth && ownedTexture.height == CanvasHeight)
                canvas = new MapDrawingCanvas(ownedTexture);
            else
            {
                canvas?.Dispose();
                ReleaseOwnedTexture();
                if (string.IsNullOrEmpty(savePath)) savePath = Path.Combine(Application.persistentDataPath, "player_map.png");
                canvas = new MapDrawingCanvas();
                ownedTexture = canvas.Texture;
                if (canvas.TryLoad(savePath, out bool migrated, out string error) && migrated) QueueSave();
                if (error != null) Debug.LogWarning("Could not load player map: " + error, this);
            }
        }
        if (drawingImage != null) drawingImage.texture = canvas.Texture;
    }

    private void Start()
    {
        if (mapViewport == null || mapBoard == null || drawingImage == null)
        {
            Debug.LogError("Connect the map viewport, board and drawing RawImage in the Inspector.", this);
            enabled = false;
            return;
        }
        drawingImage.texture = canvas.Texture;
        Canvas.ForceUpdateCanvases();
        if (followPlayer) zoom = playerZoom;
        UpdateBoardLayout();
    }

    private void LateUpdate() { UpdateBoardLayout(); }

    private void Update()
    {
        if (savePending && !dragging && Time.unscaledTime >= saveAt) SaveDrawing();
        if (InputBlocked) return;
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && (keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed) && keyboard.zKey.wasPressedThisFrame) Undo();
        if (strokeUsesMouse && Mouse.current != null && !Mouse.current.leftButton.isPressed && dragging) FinishStroke();
        if (Mouse.current != null && !Mouse.current.middleButton.isPressed) panning = false;
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused) FlushDrawing();
    }

    private void OnApplicationFocus(bool focused)
    {
        if (!focused) FlushDrawing();
    }

    private void OnDestroy()
    {
        FlushDrawing();
        if (canvas != null && ownedTexture == canvas.Texture) ownedTexture = null;
        canvas?.Dispose();
        canvas = null;
        ReleaseOwnedTexture();
    }

    private void ReleaseOwnedTexture()
    {
        if (ownedTexture != null)
        {
            if (Application.isPlaying) Destroy(ownedTexture);
            else DestroyImmediate(ownedTexture);
        }
        ownedTexture = null;
    }

    public void SelectMove() { FinishStroke(); stampMode = false; movementMode = true; RefreshTools(); }
    public void SelectDraw() { FinishStroke(); stampMode = false; movementMode = false; erasing = false; RefreshTools(); }
    public void SelectErase() { FinishStroke(); stampMode = false; movementMode = false; erasing = true; RefreshTools(); }
    public void SelectStampMode() { FinishStroke(); stampMode = true; movementMode = false; RefreshTools(); }
    public void IncreasePenSize() { penSize = Mathf.Min(40, penSize + 2); RefreshTools(); }
    public void DecreasePenSize() { penSize = Mathf.Max(2, penSize - 2); RefreshTools(); }
    public void ZoomIn() { SetZoom(zoom * 1.25f); }
    public void ZoomOut() { SetZoom(zoom / 1.25f); }
    public void ToggleGrid() { showGrid = !showGrid; RefreshTools(); }
    public void CenterMap() { followPlayer = false; pan = Vector2.zero; UpdateBoardLayout(); }
    public void CenterOnPlayer() { followPlayer = true; UpdateBoardLayout(); }
    public void SelectColor(string hex)
    {
        if (!ColorUtility.TryParseHtmlString(hex, out Color color)) return;
        FinishStroke();
        color.a = 1f;
        penColor = color;
        stampMode = false;
        movementMode = false;
        erasing = false;
        RefreshTools();
    }
    private void RefreshTools()
    {
        if (gridOverlay != null) gridOverlay.SetActive(showGrid);
        if (selectedColorPreview != null) selectedColorPreview.color = penColor;
        if (toolStatus != null) toolStatus.text = stampMode && stampController != null
            ? "도장 · " + (stampController.RemoveMode ? "지우기" : MapStampController.Label(stampController.SelectedKind)) + " | 칸을 눌러 기록"
            : (movementMode ? "Move" : erasing ? "Erase" : "Draw") + " | Size " + penSize + " | Grid " + (showGrid ? "On" : "Off");
    }

    private void SetZoom(float value) { zoom = Mathf.Clamp(value, 1f, 20f); UpdateBoardLayout(); }
    public void FitMap() { followPlayer = false; zoom = 1f; pan = Vector2.zero; UpdateBoardLayout(); }

    private void UpdateBoardLayout()
    {
        if (mapViewport == null || mapBoard == null) return;
        Vector2 available = mapViewport.rect.size;
        Vector2 boardSize = mapBoard.rect.size;
        if (boardSize.x <= 0f || boardSize.y <= 0f) return;
        float fit = Mathf.Max(0.001f, Mathf.Min(Mathf.Max(1f, available.x - 64f) / boardSize.x,
            Mathf.Max(1f, available.y - 64f) / boardSize.y));
        float scale = fit * zoom;
        mapBoard.localScale = new Vector3(scale, scale, 1f);
        Vector2 limit = Vector2.Max(Vector2.zero, (boardSize * scale - available) * 0.5f);
        if (followPlayer && rpgController != null)
        {
            Vector2 local = new Vector2(mapBoard.rect.xMin + (rpgController.Column + 0.5f) / ColumnCount * boardSize.x,
                mapBoard.rect.yMax - (rpgController.Row - 0.5f) / RowCount * boardSize.y);
            // Permit blank margin at map edges so the player still stays exactly in the center.
            pan = -local * scale;
        }
        else
        {
            pan.x = Mathf.Clamp(pan.x, -limit.x, limit.x);
            pan.y = Mathf.Clamp(pan.y, -limit.y, limit.y);
        }
        mapBoard.anchoredPosition = pan;
        UpdatePlayerView(scale);
    }

    private void UpdatePlayerView(float boardScale)
    {
        if (rpgController == null) return;
        int column = rpgController.Column, row = rpgController.Row;
        if (playerMarker != null)
        {
            playerMarker.anchorMin = playerMarker.anchorMax = new Vector2((column + 0.5f) / ColumnCount, 1f - (row - 0.5f) / RowCount);
            playerMarker.anchoredPosition = Vector2.zero;
            playerMarker.localScale = Vector3.one / boardScale;
        }
        if (playerCoordinate != null) playerCoordinate.text = $"현재 위치 {(char)('A' + column)}{row}";
        if (neighbourHighlights == null) return;
        int index = 0;
        bool canMove = movementMode && rpgController.Player.IsAlive && !rpgController.Session.HasPendingChoice;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                if (index >= neighbourHighlights.Length) return;
                RectTransform highlight = neighbourHighlights[index++];
                if (highlight == null) continue;
                int c = column + dx, r = row + dy;
                bool visible = canMove && rpgController.IsNeighbour(c, r);
                highlight.gameObject.SetActive(visible);
                if (!visible) continue;
                highlight.anchorMin = new Vector2(c / (float)ColumnCount, 1f - r / (float)RowCount);
                highlight.anchorMax = new Vector2((c + 1f) / ColumnCount, 1f - (r - 1f) / RowCount);
                highlight.anchoredPosition = Vector2.zero;
                highlight.sizeDelta = new Vector2(-3f, -3f);
            }
    }

    private bool GetPixelPosition(PointerEventData e, out Vector2 pixel)
    {
        pixel = default;
        if (mapBoard == null || mapViewport == null || !RectTransformUtility.RectangleContainsScreenPoint(mapViewport, e.position, e.pressEventCamera)) return false;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(mapBoard, e.position, e.pressEventCamera, out Vector2 local) || !mapBoard.rect.Contains(local)) return false;
        Rect rect = mapBoard.rect;
        pixel = new Vector2((local.x - rect.xMin) / rect.width * CanvasWidth,
            (local.y - rect.yMin) / rect.height * CanvasHeight);
        return true;
    }

    public void OnPointerDown(PointerEventData e)
    {
        if (InputBlocked) return;
        moveClickCancelled = false;
        eventCamera = e.pressEventCamera;
        if (e.button == PointerEventData.InputButton.Middle)
        {
            followPlayer = false;
            panning = RectTransformUtility.ScreenPointToLocalPointInRectangle(mapViewport, e.position, eventCamera, out lastPanPosition);
            return;
        }
        if (e.button != PointerEventData.InputButton.Left || !GetPixelPosition(e, out Vector2 pixel)) return;
        if (movementMode || stampMode || canvas == null) return; // Move/stamp commit on a click, never on a drag.
        FinishStroke();
        canvas.BeginStroke();
        dragging = true;
        strokePointerId = e.pointerId;
        strokeUsesMouse = e is UnityEngine.InputSystem.UI.ExtendedPointerEventData input
            ? input.device is Mouse : e.pointerId < 0;
        canvas.PaintAt(pixel, penColor, penSize, erasing);
    }

    public void OnBeginDrag(PointerEventData e) { if (!InputBlocked) moveClickCancelled = true; }
    public void OnPointerClick(PointerEventData e)
    {
        if (InputBlocked || moveClickCancelled || e.button != PointerEventData.InputButton.Left) return;
        if (!GetPixelPosition(e, out Vector2 pixel)) return;
        if (!RpgMapTravel.TryGetCell(pixel.x / CanvasWidth, 1f - pixel.y / CanvasHeight, out int column, out int row)) return;
        if (stampMode)
        {
            if (stampController == null) return;
            if (stampController.RemoveMode) stampController.TryRemoveAtCell(column, row);
            else stampController.TryPlaceAtCell(column, row);
            return;
        }
        if (!movementMode || rpgController == null) return;
        if (rpgController.MoveToCell(column, row))
        {
            followPlayer = true;
            UpdateBoardLayout();
        }
    }
    public void OnDrag(PointerEventData e)
    {
        if (InputBlocked) return;
        if (e.button == PointerEventData.InputButton.Middle && panning)
        {
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(mapViewport, e.position, eventCamera, out Vector2 local))
            {
                pan += local - lastPanPosition;
                lastPanPosition = local;
                UpdateBoardLayout();
            }
        }
        else if (e.button == PointerEventData.InputButton.Left && dragging && e.pointerId == strokePointerId)
        {
            if (GetPixelPosition(e, out Vector2 pixel)) canvas.PaintAt(pixel, penColor, penSize, erasing);
            else canvas.BreakStroke();
        }
    }
    public void OnPointerUp(PointerEventData e)
    {
        if (e.button == PointerEventData.InputButton.Left && e.pointerId == strokePointerId) FinishStroke();
        if (e.button == PointerEventData.InputButton.Middle) panning = false;
    }
    public void OnEndDrag(PointerEventData e) { OnPointerUp(e); }
    public void OnScroll(PointerEventData e)
    {
        if (!InputBlocked && e.scrollDelta.y != 0f) SetZoom(zoom * (e.scrollDelta.y > 0 ? 1.1f : 0.9f));
    }
    private void OnDisable() { FlushDrawing(); }
    private void FinishStroke()
    {
        if (!dragging) return;
        dragging = false;
        if (canvas != null && canvas.EndStroke()) QueueSave();
    }

    private void FlushDrawing()
    {
        FinishStroke();
        panning = false;
        if (savePending) SaveDrawing();
    }

    public void Undo()
    {
        if (stampMode) { if (stampController != null) stampController.TryUndo(); return; }
        if (canvas == null || !canvas.Undo()) return;
        dragging = false;
        QueueSave();
    }

    private void QueueSave()
    {
        savePending = true;
        saveAt = Time.unscaledTime + 0.5f;
    }

    public void SaveDrawing()
    {
        if (canvas == null) return;
        if (canvas.TrySave(savePath, out string error)) savePending = false;
        else
        {
            // A persistent storage error must not retry PNG encoding every frame.
            savePending = true;
            saveAt = Time.unscaledTime + 5f;
            Debug.LogWarning("Could not save player map: " + error, this);
        }
    }
}
