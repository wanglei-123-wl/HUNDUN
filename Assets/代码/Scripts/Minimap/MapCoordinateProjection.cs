using UnityEngine;
using UnityEngine.UI;

namespace Game.Minimap
{
    internal static class MapCoordinateProjection
    {
        internal static Vector2 WorldToMapUv(MinimapMapCatalog.Map map, Vector2 positionXZ)
        {
            Vector2 size = map.maxXZ - map.minXZ;
            Vector2 offset = positionXZ - map.minXZ;
            return new Vector2(offset.x / size.x, offset.y / size.y);
        }

        internal static bool TryGetWorldPosition(MinimapMapCatalog.Map map, RawImage image,
            Vector2 screenPoint, Camera eventCamera, out Vector2 positionXZ)
        {
            positionXZ = default;
            if (map == null || image == null || !image.isActiveAndEnabled || image.texture != map.texture
                || !TryGetRectUv(image.rectTransform, screenPoint, eventCamera, out Vector2 uv))
                return false;

            positionXZ = map.minXZ + Vector2.Scale(map.maxXZ - map.minXZ, uv);
            return true;
        }

        internal static bool TryGetRectUv(RectTransform rectTransform, Vector2 screenPoint,
            Camera eventCamera, out Vector2 uv)
        {
            uv = default;
            Rect rect = rectTransform.rect;
            if (rect.width <= 0f || rect.height <= 0f
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screenPoint,
                    eventCamera, out Vector2 localPoint) || !rect.Contains(localPoint))
                return false;

            uv = new Vector2((localPoint.x - rect.xMin) / rect.width, (localPoint.y - rect.yMin) / rect.height);
            return true;
        }
    }
}
