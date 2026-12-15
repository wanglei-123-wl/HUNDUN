using Game.InputSettings;
using Game.UI.Notice;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Minimap
{
    [DisallowMultipleComponent]
    public sealed class WorldMapPresenter : MonoBehaviour, ICanvasRaycastFilter
    {
        private const float MovingAlpha = 150f / 255f;

        [SerializeField] private GameSession session;
        [SerializeField] private MinimapMapCatalog catalog;
        [SerializeField] private GameObject content;
        [SerializeField] private RawImage mapImage;
        [SerializeField] private AspectRatioFitter mapFit;
        [SerializeField] private RectTransform playerArrow;
        [SerializeField] private TMP_Text mapName;

        private MinimapMapCatalog.Map currentMap;
        private Canvas mapCanvas;
        private CanvasGroup contentGroup;
        private RectTransform contentRect;
        private RectTransform titleBar;
        private Vector2 maxContentSize;

        private static bool CameraOwnsPointer => Cursor.lockState == CursorLockMode.Locked;

        private void Awake()
        {
            mapCanvas = GetComponent<Canvas>();
            contentRect = (RectTransform)content.transform;
            titleBar = (RectTransform)mapName.transform.parent;
            maxContentSize = contentRect.rect.size;
            if (!content.TryGetComponent(out contentGroup)) contentGroup = content.AddComponent<CanvasGroup>();
        }

        // During world look Unity moves the hidden cursor to the center of the screen.
        public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera) => !CameraOwnsPointer;

        internal bool TryGetCoordinatesAtScreenPoint(Vector2 screenPoint, Camera eventCamera, out Vector2 positionXZ)
        {
            positionXZ = default;
            return isActiveAndEnabled && content.activeInHierarchy
                && MapCoordinateProjection.TryGetWorldPosition(currentMap, mapImage, screenPoint, eventCamera, out positionXZ);
        }

        private void OnDisable()
        {
            if (content != null) content.SetActive(false);
        }

        private void LateUpdate()
        {
            bool toggle = GameKeyboardInput.WasPressed(GameInputAction.OpenWorldMap)
                && !GameplayUiInputGuard.BlocksWindowShortcuts;
            bool visible = content.activeSelf;
            if (!visible && !toggle) return;
            if (visible && toggle)
            {
                content.SetActive(false);
                return;
            }

            if (!session.TryGetMinimapPose(out string sceneId, out string mapId,
                    out Vector2 positionXZ, out float yaw, allowPendingTransfer: false)
                || (visible && (currentMap == null || currentMap.sceneId != sceneId || currentMap.mapId != mapId)))
            {
                content.SetActive(false);
                return;
            }

            if (!visible)
            {
                currentMap = catalog.Find(sceneId, mapId);
                if (currentMap == null)
                {
                    GameNoticeService.Show("当前地图暂无底图");
                    return;
                }

                mapImage.texture = currentMap.texture;
                mapName.text = currentMap.displayName;
                Vector2 mapSize = currentMap.maxXZ - currentMap.minXZ;
                FitWindow(mapSize.x / mapSize.y);
            }

            UpdatePlayerArrow(positionXZ, yaw);
            if (!visible) content.SetActive(true);
            UpdateOpacity(Input.mousePosition);
        }

        private void FitWindow(float aspectRatio)
        {
            // The frame and its controls follow the fitted image, so empty margins stay outside the UI.
            float width = Mathf.Min(maxContentSize.x, maxContentSize.y * aspectRatio);
            contentRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            contentRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, width / aspectRatio);
            mapFit.aspectRatio = aspectRatio;
        }

        private void UpdateOpacity(Vector2 pointerPosition)
        {
            float alpha = session.IsLocalPlayerMovingHorizontally && !ContainsPointer(pointerPosition) ? MovingAlpha : 1f;
            if (contentGroup.alpha != alpha) contentGroup.alpha = alpha;
        }

        private bool ContainsPointer(Vector2 pointerPosition)
        {
            if (CameraOwnsPointer) return false;
            Camera uiCamera = mapCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : mapCanvas.worldCamera;
            return RectTransformUtility.RectangleContainsScreenPoint(contentRect, pointerPosition, uiCamera)
                || RectTransformUtility.RectangleContainsScreenPoint(titleBar, pointerPosition, uiCamera);
        }

        private void UpdatePlayerArrow(Vector2 positionXZ, float yaw)
        {
            Vector2 anchor = MapCoordinateProjection.WorldToMapUv(currentMap, positionXZ);
            bool onMap = anchor.x >= 0f && anchor.x <= 1f && anchor.y >= 0f && anchor.y <= 1f;
            if (playerArrow.gameObject.activeSelf != onMap) playerArrow.gameObject.SetActive(onMap);
            if (!onMap) return;

            if (playerArrow.anchorMin != anchor)
            {
                playerArrow.anchorMin = anchor;
                playerArrow.anchorMax = anchor;
                playerArrow.anchoredPosition = Vector2.zero;
            }
            playerArrow.localRotation = Quaternion.Euler(0f, 0f, -yaw);
        }
    }
}
