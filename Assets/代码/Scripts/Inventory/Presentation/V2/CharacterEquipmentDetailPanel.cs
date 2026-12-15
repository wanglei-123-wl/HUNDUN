using Game.Items;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Inventory.Presentation.V2
{
    [DisallowMultipleComponent]
    public sealed class CharacterEquipmentDetailPanel : MonoBehaviour
    {
        [SerializeField] private RectTransform background;
        [SerializeField] private TMP_Text equipmentName;
        [SerializeField] private TMP_Text equipmentInfo;
        [SerializeField] private ScrollRect infoScroll;
        [SerializeField] private Button closeButton;

        private readonly Vector3[] corners = new Vector3[4];
        private RectTransform slotAnchor;
        private Canvas slotCanvas;
        private Canvas detailCanvas;
        private string selectedIdentity;

        private void Awake()
        {
            if (background != null)
                detailCanvas = background.GetComponentInParent<Canvas>(true);
            Close();
        }

        private void OnEnable()
        {
            if (closeButton != null)
                closeButton.onClick.AddListener(Close);
        }

        private void OnDisable()
        {
            if (closeButton != null)
                closeButton.onClick.RemoveListener(Close);
            Close();
        }

        internal void Open(Transform slot, ItemDetailData detail)
        {
            if (!isActiveAndEnabled || background == null || equipmentName == null
                || equipmentInfo == null || detail?.IsValid != true
                || !(slot is RectTransform slotRect) || !slotRect.gameObject.activeInHierarchy)
                return;

            slotAnchor = slotRect;
            slotCanvas = slotRect.GetComponentInParent<Canvas>();
            selectedIdentity = detail.Identity;
            background.gameObject.SetActive(true);
            ApplyDetail(detail, resetScroll: true);
            AlignWithSlot();
        }

        internal bool IsShowing(Transform slot, string identity) =>
            slotAnchor != null && slotAnchor == slot && selectedIdentity == identity;

        internal void Refresh(ItemDetailData detail)
        {
            if (selectedIdentity == null) return;
            if (detail?.IsValid != true || detail.Identity != selectedIdentity)
            {
                Close();
                return;
            }

            ApplyDetail(detail, resetScroll: false);
        }

        internal void Close()
        {
            selectedIdentity = null;
            slotAnchor = null;
            slotCanvas = null;
            if (background != null)
                background.gameObject.SetActive(false);
        }

        private void ApplyDetail(ItemDetailData detail, bool resetScroll)
        {
            string description = detail.Description?.Trim();
            string attributes = detail.DetailText?.Trim();
            string text = string.IsNullOrEmpty(description) ? attributes
                : string.IsNullOrEmpty(attributes) ? description : description + "\n\n" + attributes;
            text = string.IsNullOrEmpty(text) ? "暂无装备信息" : text;
            equipmentName.text = detail.DisplayName;
            if (!resetScroll && equipmentInfo.text == text) return;

            float scrollPosition = infoScroll == null ? 1f : infoScroll.verticalNormalizedPosition;
            equipmentInfo.text = text;
            Canvas.ForceUpdateCanvases();
            InventorySelectedItemDetailPanel.FitScroll(infoScroll, equipmentInfo);
            if (!resetScroll && infoScroll != null)
                infoScroll.verticalNormalizedPosition = Mathf.Clamp01(scrollPosition);
        }

        private void LateUpdate()
        {
            if (selectedIdentity == null) return;
            if (slotAnchor == null || !slotAnchor.gameObject.activeInHierarchy)
                Close();
            else if (background != null && background.gameObject.activeInHierarchy)
                AlignWithSlot();
        }

        private void AlignWithSlot()
        {
            if (!(background.parent is RectTransform parent)) return;
            slotAnchor.GetWorldCorners(corners);
            Vector2 lowerRight = RectTransformUtility.WorldToScreenPoint(EventCamera(slotCanvas), corners[3]);
            if (!RectTransformUtility.ScreenPointToWorldPointInRectangle(
                parent, lowerRight, EventCamera(detailCanvas), out Vector3 target))
                return;

            background.GetWorldCorners(corners);
            background.position += target - corners[0];
        }

        private static Camera EventCamera(Canvas canvas)
        {
            Canvas root = canvas != null ? canvas.rootCanvas : null;
            return root == null || root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
        }
    }
}
