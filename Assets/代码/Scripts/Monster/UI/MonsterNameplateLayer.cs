using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(Canvas))]
public sealed class MonsterNameplateLayer : MonoBehaviour
{
    [SerializeField] private Camera worldCamera;
    [SerializeField, Min(1f)] private float nameplateWidth = 128f;
    [SerializeField, Min(1f)] private float displayDistance = 100f;

    private RectTransform layerRect;

    internal static MonsterNameplateLayer Active { get; private set; }

    private void OnEnable()
    {
        layerRect = (RectTransform)transform;
        if (GetComponent<Canvas>().renderMode == RenderMode.ScreenSpaceOverlay)
            Active = this;
    }

    private void OnDisable()
    {
        if (Active == this)
            Active = null;
    }

    internal bool TryProject(Vector3 anchor, out Vector2 position)
    {
        position = default;
        if (worldCamera == null || !worldCamera.isActiveAndEnabled)
            worldCamera = Camera.main;
        if (worldCamera == null || (anchor - worldCamera.transform.position).sqrMagnitude > displayDistance * displayDistance)
            return false;

        Vector3 screen = worldCamera.WorldToScreenPoint(anchor);
        return screen.z > worldCamera.nearClipPlane && screen.z <= worldCamera.farClipPlane
            && worldCamera.pixelRect.Contains((Vector2)screen)
            && RectTransformUtility.ScreenPointToLocalPointInRectangle(layerRect, screen, null, out position);
    }

    internal MonsterOverheadUiReferences CreateNameplate(MonsterOverheadUiReferences source)
    {
        RectTransform sourceRect = (RectTransform)source.transform;
        var view = new GameObject(source.name, typeof(RectTransform), typeof(MonsterOverheadUiReferences));
        view.SetActive(false);
        view.layer = layerRect.gameObject.layer;
        RectTransform rect = (RectTransform)view.transform;
        rect.SetParent(layerRect, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = sourceRect.pivot;
        rect.sizeDelta = sourceRect.rect.size;
        rect.localScale = Vector3.one * (nameplateWidth / Mathf.Max(0.001f, sourceRect.rect.width));

        // Draw the copied graphics directly on the screen Canvas.
        MonsterOverheadUiReferences copy = Instantiate(source);
        copy.Root.SetActive(false);
        while (copy.transform.childCount > 0)
            copy.transform.GetChild(0).SetParent(rect, false);

        MonsterOverheadUiReferences nameplate = view.GetComponent<MonsterOverheadUiReferences>();
        nameplate.CopyReferencesFrom(copy);
        Destroy(copy.Root);
        return nameplate;
    }
}
