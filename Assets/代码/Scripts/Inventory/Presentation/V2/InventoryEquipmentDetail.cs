using Game.Cultivation.Protocol;
using Game.Cultivation.Runtime;
using Game.Inventory.Model.V2;
using Game.Items;

namespace Game.Inventory.Presentation.V2
{
    internal static class InventoryEquipmentDetail
    {
        internal static ItemDetailData Create(InventoryEquipmentState equipment,
            ItemDefinition localDefinition)
        {
            var directory = CultivationSessionRuntime.Instance;
            CultivationItemDefinitionDto serverItem = null;
            directory?.TryGetItemByEquipmentId(equipment.EquipmentId, out serverItem);
            return new ItemDetailData
            {
                Identity = equipment.Identity,
                DisplayName = string.IsNullOrWhiteSpace(localDefinition?.DisplayName)
                    ? equipment.EquipmentId : localDefinition.DisplayName,
                Icon = localDefinition?.Icon,
                Description = localDefinition?.Description ?? string.Empty,
                Category = ItemDetailCategory.Equipment,
                CategoryLabel = ItemDetailCategoryResolver.GetLabel(ItemDetailCategory.Equipment),
                DetailText = serverItem != null
                    ? InventoryItemAttributeText.FormatEquipmentDetail(serverItem)
                    : directory?.IsItemCatalogReady == true ? "暂无装备属性" : "装备属性加载中"
            };
        }
    }
}
