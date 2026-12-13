using Game.InputSettings;
using Game.Inventory.Presentation.V2;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Game.Inventory
{
    [DisallowMultipleComponent]
    internal sealed class WarehouseSlotDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        private WarehousePanelView panel;
        private InventorySlotView slot;
        private long boundEntryId;
        private long draggedEntryId;
        private int pointerId;
        private RectTransform preview;
        private Canvas overlay;

        internal void Bind(WarehousePanelView owner, InventorySlotView view, long entryId)
        {
            if (boundEntryId != entryId) EndDrag();
            panel = owner;
            slot = view;
            boundEntryId = entryId;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData == null || boundEntryId <= 0 || draggedEntryId != 0
                || !GamePointerInput.MatchesUi(GameInputAction.DragItem, eventData)
                || !panel.CanStartMove() || !InventoryDragPreview.TryCreate(this, "仓库拖拽图标", out preview, out overlay))
                return;

            var image = preview.GetComponent<Image>();
            image.sprite = slot.ItemIcon != null && slot.ItemIcon.sprite != null ? slot.ItemIcon.sprite : GetComponent<Image>()?.sprite;
            image.color = new Color(1f, 1f, 1f, 0.8f);
            preview.sizeDelta = ((RectTransform)transform).rect.size;
            draggedEntryId = boundEntryId;
            pointerId = eventData.pointerId;
            OnDrag(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData != null && draggedEntryId != 0 && eventData.pointerId == pointerId)
                InventoryDragPreview.Move(preview, overlay, eventData);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (eventData == null || eventData.pointerId != pointerId) return;
            long entryId = draggedEntryId;
            EndDrag();
            if (entryId > 0) panel.TryWithdraw(entryId, eventData.pointerCurrentRaycast.gameObject);
        }

        private void OnDisable() => EndDrag();

        private void EndDrag()
        {
            if (preview != null) Destroy(preview.gameObject);
            preview = null;
            overlay = null;
            draggedEntryId = 0;
        }
    }
}
