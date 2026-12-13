using System;
using System.Collections.Generic;

namespace Game.Inventory
{
    [Serializable]
    internal class WarehouseSnapshotRequest : MovementReferencedRequest
    {
        internal const string MessageId = "warehouse_snapshot";
        internal const string ResultMessageId = "warehouse_snapshot_result";

        public string requestId;
        public long afterEntryId;

        internal WarehouseSnapshotRequest(Guid id, long cursor)
        {
            msgId = MessageId;
            requestId = id.ToString("D");
            afterEntryId = cursor;
        }
    }

    [Serializable]
    internal sealed class WarehouseSnapshotPageRequest : WarehouseSnapshotRequest
    {
        public long warehouseRevision;

        internal WarehouseSnapshotPageRequest(Guid id, long cursor, long revision) : base(id, cursor)
        {
            warehouseRevision = revision;
        }
    }

    [Serializable]
    internal class WarehouseMoveRequest : MovementReferencedRequest
    {
        internal const string MessageId = "warehouse_move";
        internal const string ResultMessageId = "warehouse_move_result";

        public string requestId;
        public string direction;
        public long entryId;
        public int count;
        public long inventoryRevision;
        public long warehouseRevision;

        internal WarehouseMoveRequest(bool withdraw, long entryId, int count, long inventoryRevision, long warehouseRevision)
        {
            msgId = MessageId;
            requestId = Guid.NewGuid().ToString("D");
            direction = withdraw ? "withdraw" : "deposit";
            this.entryId = entryId;
            this.count = count;
            this.inventoryRevision = inventoryRevision;
            this.warehouseRevision = warehouseRevision;
        }
    }

    [Serializable]
    internal sealed class WarehouseDepositEquipmentRequest : WarehouseMoveRequest
    {
        public string itemInstanceId;

        internal WarehouseDepositEquipmentRequest(string instance, long inventoryRevision, long warehouseRevision)
            : base(false, 0, 1, inventoryRevision, warehouseRevision)
        {
            itemInstanceId = instance;
        }
    }

    [Serializable]
    internal sealed class WarehouseWithdrawStackRequest : WarehouseMoveRequest
    {
        public string stackPlacement = "new_stack";

        internal WarehouseWithdrawStackRequest(long entryId, int count, long inventoryRevision, long warehouseRevision)
            : base(true, entryId, count, inventoryRevision, warehouseRevision) { }
    }

    internal sealed class WarehouseMoveResult
    {
        public string requestId { get; set; }
        public string sceneSessionId { get; set; }
        public bool success { get; set; }
        public string errorCode { get; set; }
        public long inventoryRevision { get; set; }
        public long warehouseRevision { get; set; }
    }

    internal sealed class WarehouseSnapshotPage
    {
        public Guid requestId { get; set; }
        public string sceneSessionId { get; set; }
        public bool success { get; set; }
        public string errorCode { get; set; }
        public int capacity { get; set; }
        public int usedSlots { get; set; }
        public long warehouseRevision { get; set; }
        public long inventoryRevision { get; set; }
        public long? nextAfterEntryId { get; set; }
        public WarehouseEntry[] entries { get; set; }
    }

    internal sealed class WarehouseEntry
    {
        public long entryId { get; set; }
        public string itemId { get; set; }
        public int count { get; set; }
        public bool isBound { get; set; }
        public int? remainingUses { get; set; }
        public string itemInstanceId { get; set; }
        public string equipmentId { get; set; }
        public int enhanceLevel { get; set; }
        public int durability { get; set; }
        public int? definitionVersion { get; set; }
    }

    internal sealed class WarehouseSnapshotRead
    {
        private const int MaxCapacity = 10000;
        private readonly List<WarehouseEntry> entries = new List<WarehouseEntry>();

        internal IReadOnlyList<WarehouseEntry> Entries => entries;
        internal int Capacity { get; private set; }
        internal int UsedSlots { get; private set; }
        internal long Revision { get; private set; }
        internal long InventoryRevision { get; private set; }
        internal long? NextAfterEntryId { get; private set; }

        internal bool TryAppend(WarehouseSnapshotPage page)
        {
            if (page.capacity <= 0 || page.capacity > MaxCapacity || page.usedSlots < 0 || page.usedSlots > page.capacity
                || page.warehouseRevision < 0 || page.inventoryRevision < 0 || page.entries == null
                || page.entries.Length > page.usedSlots - entries.Count)
                return false;

            if (Capacity != 0 && (!NextAfterEntryId.HasValue || page.warehouseRevision != Revision
                || page.capacity != Capacity || page.usedSlots != UsedSlots))
                return false;

            long last = NextAfterEntryId ?? 0;
            foreach (WarehouseEntry entry in page.entries)
            {
                if (entry == null || entry.entryId <= last || string.IsNullOrWhiteSpace(entry.itemId) || entry.count < 1
                    || entry.remainingUses < 0 || (!string.IsNullOrEmpty(entry.itemInstanceId)
                        && (entry.count != 1 || string.IsNullOrWhiteSpace(entry.equipmentId))))
                    return false;
                last = entry.entryId;
            }

            int loaded = entries.Count + page.entries.Length;
            if (page.nextAfterEntryId.HasValue
                ? page.entries.Length == 0 || page.nextAfterEntryId != last || loaded >= page.usedSlots
                : loaded != page.usedSlots)
                return false;

            Capacity = page.capacity;
            UsedSlots = page.usedSlots;
            Revision = page.warehouseRevision;
            InventoryRevision = page.inventoryRevision;
            NextAfterEntryId = page.nextAfterEntryId;
            entries.AddRange(page.entries);
            return true;
        }
    }
}
