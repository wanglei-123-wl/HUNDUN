using System;
using Game.Inventory.Model.V2;
using Game.Inventory.Protocol.V2;
using Game.Items;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Inventory.Presentation.V2
{
    public sealed class InventoryEquipmentPanelView : IDisposable
    {
        private static readonly string[] SlotLabels =
        {
            null, "武器", "头盔", "护甲", "项链",
            "戒指", "戒指", "手镯", "手镯",
            "鞋子", "盾牌", "法宝", "法阵"
        };

        private readonly InventoryEquipmentSlotView[] slots =
            new InventoryEquipmentSlotView[InventoryV2Protocol.EquipmentSlotCount + 1];
        private readonly ItemDefinitionTable catalog;
        private readonly CharacterEquipmentDetailPanel details;

        public event Action<string, int> EquipRequested;
        public event Action<int, int, string> MoveRequested;
        public event Action<int, string> UnequipRequested;

        private InventoryEquipmentPanelView(ItemDefinitionTable catalog,
            CharacterEquipmentDetailPanel details)
        {
            this.catalog = catalog;
            this.details = details;
        }

        public static bool TryCreate(Transform explicitRoot,
            ItemDefinitionTable catalog,
            out InventoryEquipmentPanelView view, out string error)
        {
            view = null;
            Transform root = explicitRoot;
            if (root == null)
            {
                foreach (RectTransform candidate in
                    UnityEngine.Object.FindObjectsOfType<RectTransform>(true))
                {
                    if (candidate.name != "装备栏" || !candidate.gameObject.scene.IsValid())
                        continue;
                    if (root != null)
                    {
                        error = "Multiple equipment roots named 装备栏 were found.";
                        return false;
                    }
                    root = candidate;
                }
            }
            if (root == null)
            {
                error = "Equipment root 装备栏 was not found.";
                return false;
            }

            CharacterEquipmentDetailPanel details = root.GetComponentInParent<CharacterEquipmentDetailPanel>(true);
            var result = new InventoryEquipmentPanelView(catalog, details);
            Action<Transform, ItemDetailData> openDetail = details != null ? details.Open : null;
            for (int code = 1; code <= InventoryV2Protocol.EquipmentSlotCount; code++)
            {
                Transform child = root.Find("装备框按钮" + code);
                if (child == null) child = root.Find(SlotLabels[code] + code);
                if (child == null && code > 8) continue;
                if (child == null || child.GetComponent<Button>() == null)
                {
                    error = "Equipment button binding is missing for slot " + code;
                    result.Dispose();
                    return false;
                }
                Image icon = null;
                foreach (Image image in child.GetComponentsInChildren<Image>(true))
                {
                    if (image.name != "装备图标显示板"
                        && !image.name.StartsWith("装备图标显示板 (", StringComparison.Ordinal))
                        continue;
                    if (icon != null)
                    {
                        error = "Equipment icon binding is ambiguous for slot " + code;
                        result.Dispose();
                        return false;
                    }
                    icon = image;
                }
                if (icon == null)
                {
                    error = "Equipment icon binding is missing for slot " + code;
                    result.Dispose();
                    return false;
                }
                Transform label = null;
                foreach (Transform candidate in child)
                {
                    if (candidate == icon.transform || candidate.name == "未知装备占位图")
                        continue;
                    if (label != null)
                    {
                        error = "Equipment empty label binding is ambiguous for slot " + code;
                        result.Dispose();
                        return false;
                    }
                    label = candidate;
                }
                InventoryEquipmentSlotView slot =
                    child.GetComponent<InventoryEquipmentSlotView>();
                if (slot == null) slot = child.gameObject.AddComponent<InventoryEquipmentSlotView>();
                slot.Configure(code, icon, label != null ? label.gameObject : null, openDetail);
                slot.EquipRequested += result.ForwardEquip;
                slot.MoveRequested += result.ForwardMove;
                slot.UnequipRequested += result.ForwardUnequip;
                result.slots[code] = slot;
            }
            error = string.Empty;
            view = result;
            return true;
        }

        public void Render(InventoryOwnershipSnapshot snapshot)
        {
            ClearSlots();
            if (snapshot == null)
            {
                details?.Close();
                return;
            }
            ItemDetailData selected = null;
            foreach (InventoryEquipmentState item in snapshot.Equipment)
            {
                if (item.SlotCode == 0) continue;
                if (item.SlotCode > InventoryV2Protocol.EquipmentSlotCount
                    || slots[item.SlotCode] == null) continue;
                ItemDetailData detail = CreateDetail(item);
                slots[item.SlotCode].SetEquipped(item.Identity, detail.Icon, detail);
                if (details?.IsShowing(slots[item.SlotCode].transform, detail.Identity) == true)
                    selected = detail;
            }
            details?.Refresh(selected);
        }

        internal void RefreshCatalog(InventoryOwnershipSnapshot snapshot)
        {
            if (snapshot == null) return;
            ItemDetailData selected = null;
            foreach (InventoryEquipmentState item in snapshot.Equipment)
            {
                if (!HasSlot(item.SlotCode)) continue;
                ItemDetailData detail = CreateDetail(item);
                slots[item.SlotCode].RefreshDetail(item.Identity, detail);
                if (details?.IsShowing(slots[item.SlotCode].transform, detail.Identity) == true)
                    selected = detail;
            }
            details?.Refresh(selected);
        }

        private ItemDetailData CreateDetail(InventoryEquipmentState item)
        {
            ItemDefinition definition = null;
            catalog?.TryGetByEquipmentId(item.EquipmentId, out definition);
            return InventoryEquipmentDetail.Create(item, definition);
        }

        internal bool HasSlot(int code) => code > 0 && code < slots.Length && slots[code] != null;

        public void SetPending(bool value)
        {
            for (int code = 1; code <= InventoryV2Protocol.EquipmentSlotCount; code++)
                if (slots[code] != null) slots[code].SetPending(value);
        }

        public void Clear()
        {
            details?.Close();
            ClearSlots();
        }

        private void ClearSlots()
        {
            for (int code = 1; code <= InventoryV2Protocol.EquipmentSlotCount; code++)
                if (slots[code] != null) slots[code].Clear();
        }

        public void Dispose()
        {
            details?.Close();
            for (int code = 1; code <= InventoryV2Protocol.EquipmentSlotCount; code++)
            {
                InventoryEquipmentSlotView slot = slots[code];
                if (slot == null) continue;
                slot.EquipRequested -= ForwardEquip;
                slot.MoveRequested -= ForwardMove;
                slot.UnequipRequested -= ForwardUnequip;
                slot.Clear();
                slots[code] = null;
            }
        }

        private void ForwardEquip(string identity, int code)
        {
            EquipRequested?.Invoke(identity, code);
        }

        private void ForwardMove(int source, int target, string identity)
        {
            MoveRequested?.Invoke(source, target, identity);
        }

        private void ForwardUnequip(int source, string identity)
        {
            UnequipRequested?.Invoke(source, identity);
        }
    }
}
