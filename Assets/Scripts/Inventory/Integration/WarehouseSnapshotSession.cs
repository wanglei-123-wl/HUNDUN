using System;
using System.Collections.Generic;
using Game.UI.Notice;
using Newtonsoft.Json;
using UnityEngine;

namespace Game.Inventory
{
    internal sealed class WarehouseSnapshotSession
    {
        private const string VillageSceneId = "world_002";
        private const string VillageMapId = "map_001";
        private const string RevisionConflict = "warehouse_revision_conflict";
        private const float QueryTimeout = 6f;
        private const float RangeCheckInterval = 0.75f;
        private const float RangeCheckDisplacementSquared = 0.0025f;
        private const int MaxReloads = 2;
        private static readonly Dictionary<(string Endpoint, long Character), WarehouseMoveRequest> UnconfirmedMoves =
            new Dictionary<(string, long), WarehouseMoveRequest>();

        private readonly GameSession game;
        private readonly InventoryModuleRuntime inventory;
        private readonly Action<WarehouseSnapshotRead> present;
        private readonly Action closeWindow;

        private NetMessageDispatcher dispatcher;
        private NetworkManager network;
        private long epoch;
        private long character;
        private string sceneSession;
        private Guid requestId;
        private float deadline;
        private float nextRangeCheck;
        private Vector3 lastQueryPosition;
        private WarehouseSnapshotRead loading;
        private WarehouseSnapshotRead displayed;
        private int reloads;
        private (string Endpoint, long Character) actor;
        private WarehouseMoveRequest pendingMove;
        private long inventoryRequiredRevision;
        private float nextInventoryCheck;

        internal WarehouseSnapshotSession(GameSession game, InventoryModuleRuntime inventory,
            Action<WarehouseSnapshotRead> present, Action closeWindow)
        {
            this.game = game;
            this.inventory = inventory;
            this.present = present;
            this.closeWindow = closeWindow;
        }

        internal long Character => character;
        internal bool CanMove => IsCurrent() && pendingMove == null && requestId == Guid.Empty
            && loading == null && displayed != null && InventoryReady;

        private bool InventoryReady
        {
            get
            {
                var bag = inventory.CurrentSnapshot;
                return bag != null && bag.CharacterDbId == character && bag.InventoryRevision >= inventoryRequiredRevision;
            }
        }

        internal void Open()
        {
            if (network != null) return;
            if (!game.IsWorldReady)
            {
                GameNoticeService.Show("进入游戏后才能打开仓库");
                return;
            }
            if (!game.IsCurrentMap(VillageSceneId, VillageMapId))
            {
                GameNoticeService.Show("请到长风村仓库附近打开仓库");
                return;
            }

            network = NetworkManager.Instance;
            dispatcher = NetMessageDispatcher.Instance;
            epoch = network?.ConnectionEpoch ?? 0;
            sceneSession = network?.SceneSessionId;
            character = game.LocalCharacterDbId;
            if (!IsCurrent())
            {
                Fail(game.IsLocalPlayerDead ? "倒地时不能打开仓库" : "当前无法打开仓库，请稍后重试");
                return;
            }

            dispatcher.Register(WarehouseSnapshotRequest.ResultMessageId, HandlePage);
            dispatcher.Register(WarehouseMoveRequest.ResultMessageId, HandleMoveResult);
            dispatcher.Register("error", HandleError);
            actor = (network.EndpointIdentity ?? $"{network.ServerHost}:{network.ServerPort}", character);
            if (UnconfirmedMoves.TryGetValue(actor, out pendingMove)) SendPendingMove();
            else StartRead();
        }

        internal void Close()
        {
            if (dispatcher != null)
            {
                dispatcher.Unregister(WarehouseSnapshotRequest.ResultMessageId, HandlePage);
                dispatcher.Unregister(WarehouseMoveRequest.ResultMessageId, HandleMoveResult);
                dispatcher.Unregister("error", HandleError);
            }

            dispatcher = null;
            network = null;
            requestId = Guid.Empty;
            loading = null;
            displayed = null;
            reloads = 0;
            pendingMove = null;
            inventoryRequiredRevision = 0;
            nextInventoryCheck = 0f;
        }

        internal void Update()
        {
            if (network == null) return;
            if (!IsCurrent())
            {
                closeWindow();
                return;
            }

            float now = Time.unscaledTime;
            if (pendingMove != null)
            {
                if (now >= deadline) Fail("仓库存取结果待确认，请重新打开仓库");
                return;
            }

            if (displayed != null && !InventoryReady && now >= nextInventoryCheck)
            {
                nextInventoryCheck = now + 1f;
                inventory.RequestSnapshot();
            }

            if (requestId != Guid.Empty)
            {
                if (now >= deadline) Fail("仓库查询超时，请重新打开");
                return;
            }

            // Gate owns the NPC position and range. Recheck on movement with the displayed revision.
            if (displayed != null && now >= nextRangeCheck && game.TryGetLocalPlayerWorldPosition(out Vector3 position)
                && (position - lastQueryPosition).sqrMagnitude > RangeCheckDisplacementSquared)
                SendPage(0, displayed.Revision);
        }

        private bool IsCurrent() => dispatcher != null && dispatcher == NetMessageDispatcher.Instance
            && network != null && network == NetworkManager.Instance && network.IsConnected
            && network.ConnectionEpoch == epoch && !network.SceneOperationsPaused
            && !network.AreLocalPlayerActionsBlocked && !game.IsLocalPlayerDead
            && character > 0 && game.LocalCharacterDbId == character && game.IsCurrentMap(VillageSceneId, VillageMapId)
            && !string.IsNullOrEmpty(sceneSession) && sceneSession == game.SceneSessionId && sceneSession == network.SceneSessionId;

        internal void Move(WarehouseMoveRequest move)
        {
            if (!CanMove)
            {
                GameNoticeService.Show("正在同步仓库或背包，请稍后再试");
                return;
            }
            if (move.warehouseRevision != displayed.Revision || move.inventoryRevision != inventory.CurrentSnapshot.InventoryRevision)
            {
                GameNoticeService.Show("物品状态已变化，请重新选择");
                return;
            }

            pendingMove = move;
            UnconfirmedMoves[actor] = move;
            SendPendingMove();
        }

        private void SendPendingMove()
        {
            deadline = Time.unscaledTime + QueryTimeout;
            // A write error can happen after the message was sent. Keep the original request until Gate resolves it.
            if (!network.Send(pendingMove)) Fail("仓库存取结果待确认，请重新打开仓库");
        }

        private void StartRead()
        {
            loading = new WarehouseSnapshotRead();
            SendPage(0, null);
        }

        private void SendPage(long cursor, long? revision)
        {
            if (!game.TryGetLocalPlayerWorldPosition(out lastQueryPosition))
            {
                Fail("当前位置暂未同步，请稍后重试");
                return;
            }

            requestId = Guid.NewGuid();
            deadline = Time.unscaledTime + QueryTimeout;
            bool sent = revision.HasValue
                ? network.Send(new WarehouseSnapshotPageRequest(requestId, cursor, revision.Value))
                : network.Send(new WarehouseSnapshotRequest(requestId, cursor));
            if (!sent) Fail("仓库查询发送失败，请重新打开");
        }

        private void HandlePage(string json)
        {
            if (requestId == Guid.Empty || !IsCurrent()) return;
            WarehouseSnapshotPage page;
            try { page = JsonConvert.DeserializeObject<WarehouseSnapshotPage>(json); }
            catch (JsonException) { return; }
            if (page == null || page.requestId != requestId || page.sceneSessionId != sceneSession) return;

            requestId = Guid.Empty;
            if (!page.success)
            {
                if (page.errorCode == RevisionConflict && reloads < MaxReloads)
                {
                    reloads++;
                    StartRead();
                }
                else Fail(ErrorMessage(page.errorCode));
                return;
            }

            nextRangeCheck = Time.unscaledTime + RangeCheckInterval;
            if (loading == null)
            {
                if (page.warehouseRevision != displayed.Revision || page.capacity != displayed.Capacity
                    || page.usedSlots != displayed.UsedSlots)
                    Fail("仓库数据异常，请重新打开");
                return;
            }

            if (!loading.TryAppend(page))
            {
                Fail("仓库数据异常，请重新打开");
                return;
            }
            if (loading.NextAfterEntryId.HasValue)
            {
                SendPage(loading.NextAfterEntryId.Value, loading.Revision);
                return;
            }

            displayed = loading;
            loading = null;
            reloads = 0;
            inventoryRequiredRevision = Math.Max(inventoryRequiredRevision, displayed.InventoryRevision);
            present(displayed);
        }

        private void HandleMoveResult(string json)
        {
            if (pendingMove == null || !IsCurrent()) return;
            WarehouseMoveResult result;
            try { result = JsonConvert.DeserializeObject<WarehouseMoveResult>(json); }
            catch (JsonException) { return; }
            if (result == null || result.requestId != pendingMove.requestId || result.sceneSessionId != sceneSession) return;

            if (!result.success)
            {
                RejectMove(result.errorCode);
                return;
            }
            if (result.inventoryRevision <= pendingMove.inventoryRevision || result.warehouseRevision <= pendingMove.warehouseRevision)
                return;

            ClearPendingMove();
            inventoryRequiredRevision = Math.Max(inventoryRequiredRevision, result.inventoryRevision);
            nextInventoryCheck = 0f;
            StartRead();
        }

        private void RejectMove(string code)
        {
            switch (code)
            {
                case "inventory_full":
                case "warehouse_full":
                case "inventory_revision_conflict":
                case RevisionConflict:
                case "warehouse_item_unavailable":
                case "invalid_quantity":
                case "invalid_request":
                case "request_id_conflict":
                    ClearPendingMove();
                    GameNoticeService.Show(ErrorMessage(code));
                    inventory.RequestSnapshot();
                    StartRead();
                    break;
                default:
                    Fail(ErrorMessage(code));
                    break;
            }
        }

        private void ClearPendingMove()
        {
            UnconfirmedMoves.Remove(actor);
            pendingMove = null;
        }

        private void HandleError(string json)
        {
            if ((requestId == Guid.Empty && pendingMove == null) || !IsCurrent()) return;
            ServerErrorMessage error = JsonUtility.FromJson<ServerErrorMessage>(json);
            if (requestId != Guid.Empty && error?.requestMsgId == WarehouseSnapshotRequest.MessageId)
                Fail(ErrorMessage(error.errorCode));
            if (pendingMove != null && error?.requestMsgId == WarehouseMoveRequest.MessageId)
                RejectMove(error.errorCode);
        }

        private void Fail(string message)
        {
            closeWindow();
            GameNoticeService.Show(message);
        }

        private static string ErrorMessage(string code)
        {
            switch (code)
            {
                case "warehouse_out_of_range": return "请靠近仓库 NPC 后打开仓库";
                case "warehouse_player_dead":
                case "player_death_settlement_pending": return "倒地时不能使用仓库";
                case "movement_control_required":
                case "movement_reference_mismatch": return "当前位置暂未同步，请稍后重试";
                case "inventory_full": return "背包空间不足";
                case "warehouse_full": return "仓库空间不足";
                case "inventory_revision_conflict":
                case "warehouse_item_unavailable": return "物品状态已变化，请重新选择";
                case "invalid_quantity": return "存取数量无效，请重新选择";
                case "invalid_request":
                case "request_id_conflict": return "仓库请求已失效，请重新选择";
                case RevisionConflict: return "仓库内容发生变化，请重新打开";
                default: return "仓库暂不可用，请稍后重试";
            }
        }
    }
}
