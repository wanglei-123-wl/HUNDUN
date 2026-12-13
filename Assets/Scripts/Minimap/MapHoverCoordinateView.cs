using System;
using System.Collections.Generic;
using Game.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Game.Minimap
{
    [DefaultExecutionOrder(1000)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CanvasGroup))]
    public sealed class MapHoverCoordinateView : MonoBehaviour
    {
        [SerializeField] private TMP_Text coordinateText;
        [SerializeField] private WindowDragHandle mapDragHandle;

        private delegate bool ProjectCoordinates(Vector2 screenPoint, Camera eventCamera, out Vector2 positionXZ);

        private readonly List<RaycastResult> hits = new List<RaycastResult>();
        private RectTransform tooltipRect;
        private Canvas rootCanvas;
        private RectTransform canvasRect;
        private CanvasGroup visibility;
        private ProjectCoordinates projectCoordinates;
        private EventSystem pointerSystem;
        private PointerEventData pointer;
        private Vector2Int? displayedCoordinates;

        private void Awake()
        {
            tooltipRect = (RectTransform)transform;
            rootCanvas = GetComponentInParent<Canvas>().rootCanvas;
            canvasRect = (RectTransform)rootCanvas.transform;
            visibility = GetComponent<CanvasGroup>();

            var minimap = GetComponentInParent<MinimapPresenter>();
            if (minimap != null)
                projectCoordinates = minimap.TryGetCoordinatesAtScreenPoint;
            else if (GetComponentInParent<WorldMapPresenter>() is WorldMapPresenter worldMap)
                projectCoordinates = worldMap.TryGetCoordinatesAtScreenPoint;
        }

        private void OnDisable()
        {
            if (visibility != null) visibility.alpha = 0f;
        }

        private void LateUpdate() => UpdateHover(Input.mousePosition);

        private void UpdateHover(Vector2 screenPoint)
        {
            Camera eventCamera = rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : rootCanvas.worldCamera;
            if (!Cursor.visible || Cursor.lockState == CursorLockMode.Locked
                || (mapDragHandle != null && mapDragHandle.IsDragging)
                || projectCoordinates == null || !projectCoordinates(screenPoint, eventCamera, out Vector2 positionXZ)
                || !HitsMap(screenPoint)
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPoint, eventCamera, out Vector2 cursor))
            {
                visibility.alpha = 0f;
                return;
            }

            var coordinates = new Vector2Int(RoundCoordinate(positionXZ.x), RoundCoordinate(positionXZ.y));
            if (displayedCoordinates != coordinates)
            {
                coordinateText.SetText("X（{0}）Z（{1}）", coordinates.x, coordinates.y);
                displayedCoordinates = coordinates;
            }

            PositionTooltip(cursor);
            visibility.alpha = 1f;
        }

        private static int RoundCoordinate(float coordinate)
        {
            // Remove UI projection noise before rounding points exactly between two displayed coordinates.
            return (int)Math.Round(Math.Round(coordinate, 3), MidpointRounding.AwayFromZero);
        }

        private bool HitsMap(Vector2 screenPoint)
        {
            EventSystem events = EventSystem.current;
            if (events == null) return false;
            if (pointerSystem != events)
            {
                pointerSystem = events;
                pointer = new PointerEventData(events);
            }

            pointer.Reset();
            pointer.position = screenPoint;
            hits.Clear();
            events.RaycastAll(pointer, hits);
            foreach (RaycastResult hit in hits)
                if (hit.module is GraphicRaycaster && hit.gameObject != null)
                    return hit.gameObject.transform.IsChildOf(transform.parent);
            return false;
        }

        private void PositionTooltip(Vector2 cursor)
        {
            const float gap = 12f;
            Rect bounds = canvasRect.rect;
            Vector2 scale = canvasRect.InverseTransformVector(tooltipRect.TransformVector(Vector3.one));
            Vector2 size = Vector2.Scale(tooltipRect.rect.size, scale);
            float left = cursor.x + gap;
            float top = cursor.y - gap;
            if (left + size.x > bounds.xMax) left = cursor.x - gap - size.x;
            if (top - size.y < bounds.yMin) top = cursor.y + gap + size.y;
            left = Mathf.Clamp(left, bounds.xMin, Mathf.Max(bounds.xMin, bounds.xMax - size.x));
            top = Mathf.Clamp(top, Mathf.Min(bounds.yMax, bounds.yMin + size.y), bounds.yMax);
            tooltipRect.position = canvasRect.TransformPoint(new Vector3(left, top, 0f));
        }
    }
}
