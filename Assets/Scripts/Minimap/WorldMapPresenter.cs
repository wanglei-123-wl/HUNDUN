using Game.InputSettings;
using Game.UI.Notice;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Minimap
{
    [DisallowMultipleComponent]
    public sealed class WorldMapPresenter : MonoBehaviour
    {
        [SerializeField] private GameSession session;
        [SerializeField] private MinimapMapCatalog catalog;
        [SerializeField] private GameObject content;
        [SerializeField] private RawImage mapImage;
        [SerializeField] private AspectRatioFitter mapFit;
        [SerializeField] private RectTransform playerArrow;
        [SerializeField] private TMP_Text mapName;

        private MinimapMapCatalog.Map currentMap;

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
                mapFit.aspectRatio = mapSize.x / mapSize.y;
            }

            UpdatePlayerArrow(positionXZ, yaw);
            if (!visible) content.SetActive(true);
        }

        private void UpdatePlayerArrow(Vector2 positionXZ, float yaw)
        {
            Vector2 mapSize = currentMap.maxXZ - currentMap.minXZ;
            Vector2 offset = positionXZ - currentMap.minXZ;
            Vector2 anchor = new Vector2(offset.x / mapSize.x, offset.y / mapSize.y);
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
