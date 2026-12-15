using TMPro;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(Canvas))]
public sealed class LootNameplateFollow : MonoBehaviour
{
    [SerializeField] private Transform orbCenter;
    [SerializeField] private TextMeshProUGUI label;
    [SerializeField, Min(0f)] private float offset = 0.21f;

    private TextMeshProUGUI screenLabel;

    private void OnEnable()
    {
        if (orbCenter == null || label == null)
            return;

        GetComponent<Canvas>().enabled = false;
        LootNameplateLayer.Register(this);
    }

    private void OnDisable()
    {
        LootNameplateLayer.Unregister(this);
        HideScreenLabel();
    }

    private void OnDestroy()
    {
        if (screenLabel != null)
            Destroy(screenLabel.gameObject);
    }

    internal bool TryGetAnchor(Vector3 cameraUp, out Vector3 anchor)
    {
        anchor = default;
        if (orbCenter == null || label == null || string.IsNullOrWhiteSpace(label.text))
            return false;

        anchor = orbCenter.position + cameraUp * offset;
        return true;
    }

    internal TextMeshProUGUI GetScreenLabel(RectTransform parent, float fontSize)
    {
        if (screenLabel == null)
        {
            screenLabel = Instantiate(label, parent, false);
            screenLabel.gameObject.SetActive(false);
            screenLabel.raycastTarget = false;
            screenLabel.enableAutoSizing = false;
            screenLabel.enableWordWrapping = false;
            screenLabel.overflowMode = TextOverflowModes.Ellipsis;
            screenLabel.fontSize = fontSize;

            RectTransform rect = screenLabel.rectTransform;
            rect.anchorMin = rect.anchorMax = parent.pivot;
            rect.pivot = new Vector2(0.5f, 0f);
            rect.localRotation = Quaternion.identity;
            rect.localScale = Vector3.one;
            rect.sizeDelta = Vector2.zero;
        }

        RectTransform view = screenLabel.rectTransform;
        if (view.parent != parent)
        {
            view.SetParent(parent, false);
            view.anchorMin = view.anchorMax = parent.pivot;
        }
        if (screenLabel.text != label.text)
        {
            screenLabel.text = label.text;
            view.sizeDelta = Vector2.zero;
        }
        if (!Mathf.Approximately(screenLabel.fontSize, fontSize))
        {
            screenLabel.fontSize = fontSize;
            view.sizeDelta = Vector2.zero;
        }
        return screenLabel;
    }

    internal void HideScreenLabel()
    {
        if (screenLabel != null && screenLabel.gameObject.activeSelf)
            screenLabel.gameObject.SetActive(false);
    }
}
