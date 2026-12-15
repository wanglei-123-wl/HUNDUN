using System.Globalization;
using Game.InputSettings;
using Game.Inventory.Model.V2;
using Game.Inventory.Presentation.V2;
using Game.Items;
using Game.UI.Notice;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Game.Inventory
{
    [DisallowMultipleComponent]
    public sealed class WarehousePanelView : MonoBehaviour, IDropHandler
    {
        [SerializeField] private RectTransform background;
        [SerializeField] private InventoryGridView grid;
        [SerializeField] private ScrollRect scroll;
        [SerializeField] private InventoryModuleRuntime inventory;
        [SerializeField] private RectTransform inventoryPanel;
        [SerializeField] private GameSession gameSession;
        [SerializeField] private TMP_Text capacityText;
        [SerializeField] private GameObject quantityDialog;
        [SerializeField] private TMP_Text quantityPrompt;
        [SerializeField] private TMP_InputField quantityInput;
        [SerializeField] private Button confirmQuantity;
        [SerializeField] private Button cancelQuantity;

        private const float ScreenInset = 8f;
        private const float PanelGap = 12f;
        private readonly Vector3[] corners = new Vector3[4];
        private Vector2 authoredPosition;
        private Vector3 authoredScale;
        private Vector2 previousInventoryPosition;
        private Vector2 alignedInventoryPosition;
        private bool positionedInventory;
        private WarehouseSnapshotSession session;
        private WarehouseSnapshotRead snapshot;
        private GridLayoutGroup layout;
        private RectTransform gridRect;
        private int renderedStart = -1;
        private MoveDraft draft;

        private sealed class MoveDraft
        {
            internal long EntryId;
            internal string ItemInstanceId;
            internal bool Withdraw;
            internal bool NewStack;
            internal int MaxCount;
            internal long InventoryRevision;
            internal long WarehouseRevision;
        }

        private void Awake()
        {
            authoredPosition = background.anchoredPosition;
            authoredScale = background.localScale;
            background.gameObject.SetActive(false);
            layout = grid.GetComponent<GridLayoutGroup>();
            gridRect = (RectTransform)grid.transform;
            session = new WarehouseSnapshotSession(gameSession, inventory, ShowSnapshot, Close);
        }

        private void OnEnable()
        {
            scroll.onValueChanged.AddListener(OnScroll);
            confirmQuantity.onClick.AddListener(ConfirmQuantity);
            cancelQuantity.onClick.AddListener(CancelQuantity);
        }

        private void Update() => session.Update();

        public void Open()
        {
            if (isActiveAndEnabled) session.Open();
        }

        internal bool CanStartMove()
        {
            if (draft != null) return false;
            if (session.CanMove) return true;
            GameNoticeService.Show("正在同步仓库或背包，请稍后再试");
            return false;
        }

        public void OnDrop(PointerEventData eventData)
        {
            if (eventData == null || eventData.pointerDrag == null || !background.gameObject.activeInHierarchy
                || !GamePointerInput.MatchesUi(GameInputAction.DragItem, eventData)) return;
            GameObject hit = eventData.pointerCurrentRaycast.gameObject;
            if (hit == null || !hit.transform.IsChildOf(scroll.viewport)) return;
            var source = eventData.pointerDrag.GetComponent<InventoryBagDragSlot>();
            if (source == null || !source.TryConsumeExternalDrop(eventData.pointerId, out string identity) || !CanStartMove()) return;

            var bag = inventory.CurrentSnapshot;
            foreach (var item in bag.Stacks)
            {
                if (item.Identity != identity) continue;
                ChooseQuantity(new MoveDraft { EntryId = item.StackId, MaxCount = item.Count });
                return;
            }
            foreach (var item in bag.Equipment)
            {
                if (item.Identity != identity || item.SlotCode != 0) continue;
                ChooseQuantity(new MoveDraft { ItemInstanceId = item.ItemInstanceId, MaxCount = 1 });
                return;
            }
            GameNoticeService.Show("背包物品已变化，请重新选择");
        }

        internal void TryWithdraw(long entryId, GameObject hit)
        {
            if (hit == null || !inventoryPanel.gameObject.activeInHierarchy || !hit.transform.IsChildOf(inventoryPanel)
                || !background.gameObject.activeInHierarchy || !CanStartMove()) return;
            foreach (WarehouseEntry entry in snapshot.Entries)
            {
                if (entry.entryId != entryId) continue;
                ChooseQuantity(new MoveDraft
                {
                    Withdraw = true,
                    EntryId = entryId,
                    MaxCount = entry.count,
                    NewStack = string.IsNullOrEmpty(entry.itemInstanceId)
                });
                return;
            }
            GameNoticeService.Show("仓库物品已变化，请重新选择");
        }

        private void ChooseQuantity(MoveDraft move)
        {
            if (move.MaxCount < 1) return;
            move.InventoryRevision = inventory.CurrentSnapshot.InventoryRevision;
            move.WarehouseRevision = snapshot.Revision;
            if (move.MaxCount == 1)
            {
                Submit(move, 1);
                return;
            }

            draft = move;
            string direction = move.Withdraw ? "取出" : "存入";
            quantityPrompt.text = $"{direction}数量（1–{move.MaxCount}）";
            quantityInput.SetTextWithoutNotify(move.MaxCount.ToString(CultureInfo.InvariantCulture));
            quantityDialog.SetActive(true);
            GameplayUiInputGuard.RegisterModal(quantityDialog);
            quantityInput.ActivateInputField();
        }

        private void ConfirmQuantity()
        {
            MoveDraft move = draft;
            if (move == null) return;
            if (!int.TryParse(quantityInput.text, NumberStyles.None, CultureInfo.InvariantCulture, out int count)
                || count < 1 || count > move.MaxCount)
            {
                GameNoticeService.Show($"请输入 1 到 {move.MaxCount} 的数量");
                quantityInput.ActivateInputField();
                return;
            }

            CancelQuantity();
            Submit(move, count);
        }

        private void Submit(MoveDraft move, int count)
        {
            WarehouseMoveRequest request;
            if (move.ItemInstanceId != null)
                request = new WarehouseDepositEquipmentRequest(move.ItemInstanceId, move.InventoryRevision, move.WarehouseRevision);
            else if (move.NewStack)
                request = new WarehouseWithdrawStackRequest(move.EntryId, count, move.InventoryRevision, move.WarehouseRevision);
            else
                request = new WarehouseMoveRequest(move.Withdraw, move.EntryId, count, move.InventoryRevision, move.WarehouseRevision);
            session.Move(request);
        }

        private void CancelQuantity()
        {
            draft = null;
            if (quantityDialog == null || !quantityDialog.activeSelf) return;
            quantityInput.DeactivateInputField();
            GameplayUiInputGuard.UnregisterModal(quantityDialog);
            quantityDialog.SetActive(false);
        }

        private void ShowSnapshot(WarehouseSnapshotRead result)
        {
            bool opening = !background.gameObject.activeSelf;
            if (opening)
            {
                FitBackgroundToScreen();
                background.gameObject.SetActive(true);
                if (!inventory.IsOpen) inventory.Open();
                if (inventoryPanel.gameObject.activeInHierarchy) AlignInventory();
            }

            if (draft != null && draft.WarehouseRevision != result.Revision) CancelQuantity();
            snapshot = result;
            renderedStart = -1;
            capacityText.SetText("{0} / {1}", result.UsedSlots, result.Capacity);
            int rows = (result.Capacity + layout.constraintCount - 1) / layout.constraintCount;
            float height = layout.padding.vertical + rows * layout.cellSize.y + (rows - 1) * layout.spacing.y;
            Vector2 offset = scroll.content.anchoredPosition;
            offset.y = opening ? 0f : Mathf.Clamp(offset.y, 0f, Mathf.Max(0f, height - scroll.viewport.rect.height));
            scroll.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
            scroll.content.anchoredPosition = offset;
            scroll.StopMovement();
            RenderVisibleSlots();
        }

        private void OnScroll(Vector2 _) => RenderVisibleSlots();

        private void RenderVisibleSlots()
        {
            if (snapshot == null || !background.gameObject.activeInHierarchy) return;

            int columns = layout.constraintCount;
            float stride = layout.cellSize.y + layout.spacing.y;
            int firstRow = Mathf.Max(0, Mathf.FloorToInt((scroll.content.anchoredPosition.y - layout.padding.top) / stride) - 1);
            int start = Mathf.Min(firstRow * columns, (snapshot.Capacity - 1) / columns * columns);
            int rowsInView = Mathf.CeilToInt(scroll.viewport.rect.height / stride) + 3;
            int visibleSlots = Mathf.Min(snapshot.Capacity - start, rowsInView * columns);
            if (renderedStart == start && grid.ActiveCapacity == visibleSlots) return;

            renderedStart = start;
            gridRect.anchoredPosition = new Vector2(0f, -(start / columns) * stride);
            grid.EnsureCapacity(visibleSlots);
            for (int i = 0; i < visibleSlots; i++)
            {
                InventorySlotView slot = grid.GetSlot(i);
                int index = start + i;
                WarehouseEntry entry = index < snapshot.Entries.Count ? snapshot.Entries[index] : null;
                if (!slot.TryGetComponent(out WarehouseSlotDrag drag)) drag = slot.gameObject.AddComponent<WarehouseSlotDrag>();
                drag.Bind(this, slot, entry?.entryId ?? 0);
                if (entry != null) BindEntry(slot, entry);
                else slot.Clear();
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(gridRect);
        }

        private void BindEntry(InventorySlotView slot, WarehouseEntry entry)
        {
            var items = inventory.ItemDefinitions;
            ItemDefinition definition = items?.GetOrDefault(entry.itemId);
            ItemDetailData detail;
            if (string.IsNullOrEmpty(entry.itemInstanceId))
                detail = ItemDetailDataResolver.FromItem(definition) ?? new ItemDetailData { DisplayName = entry.itemId };
            else
            {
                if (definition == null) items?.TryGetByEquipmentId(entry.equipmentId, out definition);
                var item = new InventoryEquipmentState(entry.itemInstanceId, entry.equipmentId, entry.isBound, 0);
                detail = InventoryEquipmentDetail.Create(item, definition);
                detail.Entries.Add(new ItemDetailEntry { Label = "强化等级", Value = entry.enhanceLevel.ToString() });
                detail.Entries.Add(new ItemDetailEntry { Label = "耐久", Value = entry.durability.ToString() });
            }

            if (entry.isBound) detail.Entries.Add(new ItemDetailEntry { Label = "绑定", Value = "已绑定" });
            if (entry.remainingUses.HasValue)
                detail.Entries.Add(new ItemDetailEntry { Label = "剩余使用次数", Value = entry.remainingUses.Value.ToString() });
            string identity = "warehouse:" + entry.entryId.ToString(CultureInfo.InvariantCulture);
            detail.Identity = identity;
            slot.BindWarehouseEntry(identity, detail, entry.count, entry.remainingUses);
        }

        public void Close()
        {
            CancelQuantity();
            session?.Close();
            snapshot = null;
            if (background != null) background.gameObject.SetActive(false);
            if (positionedInventory && inventoryPanel != null && inventoryPanel.anchoredPosition == alignedInventoryPosition)
                inventoryPanel.anchoredPosition = previousInventoryPosition;
            positionedInventory = false;
        }

        private void OnDisable()
        {
            if (scroll != null) scroll.onValueChanged.RemoveListener(OnScroll);
            if (confirmQuantity != null) confirmQuantity.onClick.RemoveListener(ConfirmQuantity);
            if (cancelQuantity != null) cancelQuantity.onClick.RemoveListener(CancelQuantity);
            Close();
        }

        private void FitBackgroundToScreen()
        {
            Rect bounds = ((RectTransform)transform).rect;
            Vector2 size = Vector2.Scale(background.rect.size, authoredScale);
            Vector2 available = bounds.size - Vector2.one * (ScreenInset * 2f);
            float scale = Mathf.Clamp01(Mathf.Min(available.x / size.x, available.y / size.y));
            background.localScale = authoredScale * scale;

            Vector2 margin = size * (scale * 0.5f) + Vector2.one * ScreenInset;
            Vector2 edge = bounds.size * 0.5f - margin;
            background.anchoredPosition = new Vector2(
                Mathf.Clamp(authoredPosition.x, -edge.x, edge.x),
                Mathf.Clamp(authoredPosition.y, -edge.y, edge.y));
        }

        private void AlignInventory()
        {
            // The warehouse and inventory live on independently scaled canvases.
            background.GetWorldCorners(corners);
            Vector3 warehouseLeft = (corners[0] + corners[1]) * 0.5f;
            warehouseLeft -= background.TransformVector(Vector3.right * PanelGap);
            inventoryPanel.GetWorldCorners(corners);
            Vector3 inventoryRight = (corners[2] + corners[3]) * 0.5f;
            Vector3 delta = inventoryPanel.parent.InverseTransformVector(warehouseLeft - inventoryRight);
            previousInventoryPosition = inventoryPanel.anchoredPosition;
            alignedInventoryPosition = previousInventoryPosition + (Vector2)delta;
            inventoryPanel.anchoredPosition = alignedInventoryPosition;
            positionedInventory = true;
        }
    }
}
