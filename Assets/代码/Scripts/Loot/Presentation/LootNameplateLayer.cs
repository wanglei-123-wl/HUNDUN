using System.Collections.Generic;
using TMPro;
using UnityEngine;

[DefaultExecutionOrder(100)]
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public sealed class LootNameplateLayer : MonoBehaviour
{
    private const float LabelGap = 4f;
    private const float MaxLabelWidth = 240f;
    private const float MaxStackOffset = 72f;

    private static readonly HashSet<LootNameplateFollow> Sources = new HashSet<LootNameplateFollow>();

    [SerializeField] private Camera worldCamera;
    [SerializeField, Min(1f)] private float fontSize = 18f;
    [SerializeField, Min(1f)] private float displayDistance = 32f;

    private readonly List<LabelPlacement> candidates = new List<LabelPlacement>();
    private readonly List<Rect> visibleRects = new List<Rect>();
    private RectTransform layerRect;

    private readonly struct LabelPlacement
    {
        public readonly LootNameplateFollow Source;
        public readonly Vector2 Position;
        public readonly float DistanceSquared;

        public LabelPlacement(LootNameplateFollow source, Vector2 position, float distanceSquared)
        {
            Source = source;
            Position = position;
            DistanceSquared = distanceSquared;
        }
    }

    internal static void Register(LootNameplateFollow source) => Sources.Add(source);
    internal static void Unregister(LootNameplateFollow source) => Sources.Remove(source);

    private void OnEnable()
    {
        layerRect = (RectTransform)transform;
        Canvas canvas = GetComponentInParent<Canvas>();
        if (canvas != null)
            canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1;
    }

    private void OnDisable()
    {
        foreach (LootNameplateFollow source in Sources)
            source.HideScreenLabel();
    }

    private void LateUpdate()
    {
        if (worldCamera == null || !worldCamera.isActiveAndEnabled)
            worldCamera = Camera.main;

        candidates.Clear();
        foreach (LootNameplateFollow source in Sources)
        {
            if (TryProject(source, out Vector2 position, out float distanceSquared))
                candidates.Add(new LabelPlacement(source, position, distanceSquared));
            else
                source.HideScreenLabel();
        }

        candidates.Sort(CompareDistance);
        visibleRects.Clear();
        foreach (LabelPlacement candidate in candidates)
            PlaceLabel(candidate);
    }

    private bool TryProject(LootNameplateFollow source, out Vector2 position, out float distanceSquared)
    {
        position = default;
        distanceSquared = 0f;
        if (worldCamera == null || !source.TryGetAnchor(worldCamera.transform.up, out Vector3 anchor))
            return false;

        distanceSquared = (anchor - worldCamera.transform.position).sqrMagnitude;
        if (distanceSquared > displayDistance * displayDistance)
            return false;

        Vector3 screen = worldCamera.WorldToScreenPoint(anchor);
        return screen.z > worldCamera.nearClipPlane && screen.z <= worldCamera.farClipPlane
            && worldCamera.pixelRect.Contains((Vector2)screen)
            && RectTransformUtility.ScreenPointToLocalPointInRectangle(layerRect, screen, null, out position);
    }

    private static int CompareDistance(LabelPlacement left, LabelPlacement right)
    {
        int order = left.DistanceSquared.CompareTo(right.DistanceSquared);
        return order != 0 ? order : left.Source.GetInstanceID().CompareTo(right.Source.GetInstanceID());
    }

    private void PlaceLabel(LabelPlacement candidate)
    {
        TextMeshProUGUI text = candidate.Source.GetScreenLabel(layerRect, fontSize);
        RectTransform rect = text.rectTransform;
        if (rect.sizeDelta == Vector2.zero)
        {
            Vector2 preferred = text.GetPreferredValues(text.text);
            rect.sizeDelta = new Vector2(
                Mathf.Min(MaxLabelWidth, Mathf.Ceil(preferred.x) + 8f),
                Mathf.Ceil(preferred.y) + 2f);
        }

        Rect viewport = layerRect.rect;
        Vector2 size = rect.sizeDelta;
        float x = Mathf.Clamp(candidate.Position.x - size.x * 0.5f, viewport.xMin, viewport.xMax - size.x);
        float startY = candidate.Position.y + LabelGap;
        var bounds = new Rect(new Vector2(x, startY), size);
        if (size.x > viewport.width || !TryStack(ref bounds, Mathf.Min(startY + MaxStackOffset, viewport.yMax - size.y)))
        {
            candidate.Source.HideScreenLabel();
            return;
        }

        rect.anchoredPosition = new Vector2(bounds.center.x, bounds.yMin);
        if (!text.gameObject.activeSelf)
            text.gameObject.SetActive(true);
        visibleRects.Add(bounds);
    }

    private bool TryStack(ref Rect bounds, float maxY)
    {
        // Keep the nearer labels in place and lift an overlapping label just enough to clear them.
        for (int index = 0; index < visibleRects.Count && bounds.y <= maxY;)
        {
            Rect other = visibleRects[index];
            if (bounds.Overlaps(other))
            {
                bounds.y = other.yMax + LabelGap;
                index = 0;
            }
            else
            {
                index++;
            }
        }
        return bounds.y <= maxY;
    }
}
