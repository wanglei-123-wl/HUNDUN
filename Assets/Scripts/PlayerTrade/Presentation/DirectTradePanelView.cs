using System;
using System.Globalization;
using Game.Inventory;
using Game.Inventory.Presentation.V2;
using Game.Items;
using Game.PlayerTrade.Model;
using Game.PlayerTrade.Protocol;
using Game.UI.Notice;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.PlayerTrade.Presentation
{
    [DisallowMultipleComponent]
    public sealed class DirectTradePanelView : MonoBehaviour
    {
        private enum Page { Closed, Role, Waiting, Incoming, Offer, Result }

        private const int MaximumPrice = 999999999;
        private const double ReplyTimeoutSeconds = 20;
        private static DirectTradeSession rememberedSession;

        [SerializeField] private Button inspectionEntry;
        [SerializeField] private GameObject background;
        [SerializeField] private TMP_Text heading;
        [SerializeField] private GameObject rolePage;
        [SerializeField] private GameObject waitingPage;
        [SerializeField] private TMP_Text waitingText;
        [SerializeField] private GameObject incomingPage;
        [SerializeField] private TMP_Text incomingText;
        [SerializeField] private GameObject offerPage;
        [SerializeField] private TMP_Text perspective;
        [SerializeField] private TMP_Text parties;
        [SerializeField] private PlayerTradeSellDropTarget itemDropTarget;
        [SerializeField] private Image itemIcon;
        [SerializeField] private TMP_Text itemInitial;
        [SerializeField] private TMP_Text itemName;
        [SerializeField] private TMP_Text itemQuantity;
        [SerializeField] private Button removeItem;
        [SerializeField] private Button submitPrice;
        [SerializeField] private TMP_InputField buyerPrice;
        [SerializeField] private TMP_Text sellerPrice;
        [SerializeField] private TMP_Text localStatus;
        [SerializeField] private TMP_Text otherStatus;
        [SerializeField] private TMP_Text offerHint;
        [SerializeField] private Button confirm;
        [SerializeField] private TMP_Text confirmLabel;
        [SerializeField] private Button retryWaiting;
        [SerializeField] private Button retryIncoming;
        [SerializeField] private Button retryOffer;
        [SerializeField] private GameObject resultPage;
        [SerializeField] private TMP_Text resultText;

        private DirectTradeSession session;
        private NetworkManager network;
        private GameSession gameSession;
        private InventoryModuleRuntime inventory;
        private NetMessageDispatcher dispatcher;
        private Page page;
        private RemotePlayerSync inviteTarget;
        private long inviteTargetId;
        private long selectionRevision, visibilityRevision;
        private string otherName;
        private string draft;
        private long observedEpoch;
        private string observedScene;
        private bool ready;
        private bool recoverOnReady;
        private double deadline;
        private double inventoryRefreshAt;
        private double nextCountdown;
        private double nextExpiryCheck;

        private DirectTradeState State => session?.State;
        private long Actor => session?.Actor ?? 0;
        private bool CanSend => ready && network != null && network == NetworkManager.Instance
            && network.IsConnected && !network.SceneOperationsPaused && gameSession != null
            && gameSession.IsWorldReady && gameSession.LocalCharacterDbId == Actor
            && network.ConnectionEpoch == observedEpoch && network.SceneSessionId == observedScene;
        private bool Idle => CanSend && session.Pending == null;
        private bool Negotiating => State?.phase == "negotiating";

        private void Awake()
        {
            itemDropTarget.SetDropHandler(OfferItem);
            Show(Page.Closed);
        }

        private void OnEnable()
        {
            if (inspectionEntry != null) inspectionEntry.onClick.AddListener(OpenFromInspection);
            buyerPrice.onValueChanged.AddListener(EditPrice);
            BindDispatcher();
        }

        private void OnDisable()
        {
            if (inspectionEntry != null) inspectionEntry.onClick.RemoveListener(OpenFromInspection);
            if (buyerPrice != null) buyerPrice.onValueChanged.RemoveListener(EditPrice);
            UnbindDispatcher();
            ready = false;
            recoverOnReady = true;
            draft = null;
            if (background != null) Show(Page.Closed);
        }

        private void Update()
        {
            SynchronizeContext();
            if (session == null) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (CanSend && session.Pending != null && !session.NeedsRecovery && now >= deadline)
            {
                session.NeedsRecovery = true;
                GameNoticeService.Show("交易暂未收到回复，请点击重试同步。");
                Render();
            }
            if (CanSend && State?.phase == "completed" && session.InventoryRefreshTradeId != State.tradeId
                && now >= inventoryRefreshAt)
                RefreshCompletedInventory();
            if (Idle && State?.IsActive == true && now >= nextExpiryCheck
                && State.expiresAtUnixMilliseconds > 0
                && State.expiresAtUnixMilliseconds <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            {
                nextExpiryCheck = now + 10;
                Send(DirectTradeMessages.Get, new JObject(), State.tradeId);
            }
            if ((page == Page.Waiting || page == Page.Incoming) && now >= nextCountdown)
            {
                nextCountdown = now + 1;
                Render();
            }
        }

        private void SynchronizeContext()
        {
            BindDispatcher();
            if (gameSession == null) gameSession = FindObjectOfType<GameSession>();
            NetworkManager current = NetworkManager.Instance;
            long epoch = current != null ? current.ConnectionEpoch : 0;
            string scene = current != null ? current.SceneSessionId : null;
            long actor = gameSession != null ? gameSession.LocalCharacterDbId : 0;
            bool changedActor = BindActor(actor);
            bool connected = dispatcher != null && current != null && current.IsConnected
                && !current.SceneOperationsPaused && gameSession != null && gameSession.IsWorldReady
                && actor > 0 && Guid.TryParseExact(scene, "D", out _);
            bool changed = network != current || epoch != observedEpoch || scene != observedScene;
            if (changed && ready && (State?.IsActive == true || session?.Pending != null))
                recoverOnReady = true;
            if (ready && !connected && (State?.IsActive == true || session?.Pending != null))
                recoverOnReady = true;
            if (!changed && !changedActor && ready == connected) return;

            network = current;
            observedEpoch = epoch;
            observedScene = scene;
            ready = connected;
            if (changed || !connected) draft = null;
            if (CanSend && recoverOnReady)
            {
                recoverOnReady = false;
                if (State?.IsActive == true || (State?.IsTerminal == true && session.Pending?.TradeId == State.tradeId))
                    Send(DirectTradeMessages.Get, new JObject(), State.tradeId);
                else if (session.Pending != null)
                    TransmitPending();
            }
            Render();
        }

        private bool BindActor(long actor)
        {
            if (actor <= 0 || Actor == actor) return false;
            if (rememberedSession?.Actor != actor) rememberedSession = new DirectTradeSession(actor);
            session = rememberedSession;
            recoverOnReady = State?.IsActive == true || session.Pending != null;
            inviteTarget = null;
            draft = null;
            Show(Page.Closed);
            return true;
        }

        private void OpenFromInspection()
        {
            if (session == null || !Idle)
            {
                GameNoticeService.Show("当前无法发起交易，请稍后重试。");
                return;
            }
            if (State?.IsActive == true)
            {
                Render();
                return;
            }
            TargetInspectionPanelToggle.ReadSelection(out var target, out selectionRevision);
            if (target.EntityType != "player" || !target.IsValid
                || !target.TargetTransform.TryGetComponent(out RemotePlayerSync player)
                || player.CharacterDbId <= 0 || player.CharacterDbId == Actor)
                return;
            session.DismissTerminal();
            inviteTarget = player;
            inviteTargetId = player.CharacterDbId;
            visibilityRevision = player.VisibilityRevision;
            otherName = string.IsNullOrWhiteSpace(player.DisplayName) ? "对方玩家" : player.DisplayName;
            Show(Page.Role);
        }

        public void ChooseBuy() => Invite("buyer");
        public void ChooseSell() => Invite("seller");

        private void Invite(string role)
        {
            if (page != Page.Role || !Idle) return;
            TargetInspectionPanelToggle.ReadSelection(out var target, out long revision);
            if (inviteTarget == null || !inviteTarget.isActiveAndEnabled || !target.IsValid
                || target.EntityType != "player" || target.TargetTransform != inviteTarget.transform
                || inviteTarget.CharacterDbId != inviteTargetId || inviteTarget.VisibilityRevision != visibilityRevision
                || revision != selectionRevision)
            {
                Show(Page.Closed);
                GameNoticeService.Show("目标已变化，请重新选中玩家后发起交易。");
                return;
            }
            Send(DirectTradeMessages.Invite, new JObject
            {
                ["targetCharacterDbId"] = inviteTargetId,
                ["sceneSessionId"] = observedScene,
                ["initiatorRole"] = role
            });
        }

        public void AcceptInvite() => Respond(true);
        public void DeclineInvite() => Respond(false);

        private void Respond(bool accepted)
        {
            if (!Idle || State?.phase != "invited" || State.initiatorId == Actor) return;
            Send(DirectTradeMessages.Respond, new JObject { ["accepted"] = accepted }, State.tradeId);
        }

        public void CloseOrCancel()
        {
            if (page == Page.Result)
            {
                session.DismissTerminal();
                Show(Page.Closed);
            }
            else if (page == Page.Role)
                Show(Page.Closed);
            else if (State?.IsActive == true && Idle)
                Send(DirectTradeMessages.Cancel, new JObject(), State.tradeId);
            else if (session?.Pending != null)
                GameNoticeService.Show("等待当前交易操作同步后再关闭。");
            else if (State?.IsActive == true)
                GameNoticeService.Show("等待连接恢复后再取消交易。");
        }

        private void OfferItem(InventoryBagDragSlot source)
        {
            if (!Idle || !Negotiating || State.IsBuyer(Actor)) return;
            if (State.OwnConfirmed(Actor))
            {
                GameNoticeService.Show("请先撤回确认，再更换物品。");
                return;
            }
            var snapshot = Inventory()?.CurrentSnapshot;
            if (snapshot == null || snapshot.CharacterDbId != Actor)
            {
                GameNoticeService.Show("正在读取背包，请稍后再拖入物品。");
                return;
            }
            string identity = source.DragIdentity;
            foreach (var stack in snapshot.Stacks)
            {
                if (stack.Identity != identity || stack.Count <= 0) continue;
                if (stack.IsBound) { ShowError("item_bound"); return; }
                SendOffer(DirectTradeMessages.SetItem,
                    new JObject { ["assetKind"] = "stack", ["stackId"] = stack.StackId });
                return;
            }
            foreach (var equipment in snapshot.Equipment)
            {
                if (equipment.Identity != identity || equipment.SlotCode != 0) continue;
                if (equipment.IsBound) { ShowError("item_bound"); return; }
                SendOffer(DirectTradeMessages.SetItem, new JObject
                {
                    ["assetKind"] = "equipment",
                    ["itemInstanceId"] = equipment.ItemInstanceId
                });
                return;
            }
            ShowError("item_not_found");
        }

        public void RemoveItem()
        {
            if (Idle && Negotiating && !State.IsBuyer(Actor) && !State.OwnConfirmed(Actor) && State.item != null)
                SendOffer(DirectTradeMessages.SetItem, new JObject());
        }

        private void EditPrice(string value)
        {
            if (!CanSend || !Negotiating || !State.IsBuyer(Actor) || State.item == null
                || State.OwnConfirmed(Actor)) return;
            DirectTradeCommand pending = session.Pending;
            if (pending != null && !IsClearingPrice(pending)) return;
            draft = value;
            if (pending == null && State.totalPrice.HasValue
                && (!TryReadPrice(value, out int amount) || amount != State.totalPrice.Value))
                SendOffer(DirectTradeMessages.SetPrice, new JObject { ["totalPrice"] = JValue.CreateNull() });
            else if (pending == null && State.totalPrice.HasValue)
                draft = null;
            Render();
        }

        public void SubmitPrice()
        {
            if (!Idle || !Negotiating || !State.IsBuyer(Actor) || State.item == null
                || State.OwnConfirmed(Actor) || State.totalPrice.HasValue || !TryReadPrice(draft, out int amount))
                return;
            SendOffer(DirectTradeMessages.SetPrice, new JObject { ["totalPrice"] = amount });
        }

        public void ToggleConfirmation()
        {
            if (!Idle || !Negotiating || State.item == null || !State.totalPrice.HasValue || draft != null) return;
            SendOffer(DirectTradeMessages.Confirm, new JObject { ["confirmed"] = !State.OwnConfirmed(Actor) });
        }

        public void RetryTrade()
        {
            if (CanSend && session.Pending != null && session.NeedsRecovery) TransmitPending();
        }

        private void SendOffer(string msgId, JObject body)
        {
            body["offerRevision"] = State.offerRevision;
            Send(msgId, body, State.tradeId);
        }

        private void Send(string msgId, JObject body, string tradeId = null)
        {
            if (!CanSend) return;
            session.Pending = new DirectTradeCommand(msgId, body, tradeId);
            TransmitPending();
        }

        private void TransmitPending()
        {
            session.NeedsRecovery = false;
            deadline = Time.realtimeSinceStartupAsDouble + ReplyTimeoutSeconds;
            if (!network.SendJson(session.Pending.Json))
            {
                session.NeedsRecovery = true;
                GameNoticeService.Show("交易连接中断，恢复后可重试同步。");
            }
            Render();
        }

        private void HandleState(string json) => ApplyState(Read<DirectTradeState>(json));

        private void ApplyState(DirectTradeState state)
        {
            DirectTradeState old = State;
            if (session == null || !session.Apply(state)) return;
            if (old?.tradeId != state.tradeId || old.offerRevision != state.offerRevision)
            {
                var pending = session.Pending;
                bool clearedForDraft = IsClearingPrice(pending) && state.item != null
                    && !state.totalPrice.HasValue && pending.TradeId == state.tradeId
                    && pending.OfferRevision + 1 == state.offerRevision;
                if (!clearedForDraft) draft = null;
            }
            if (state.IsTerminal)
            {
                draft = null;
                inventoryRefreshAt = Time.realtimeSinceStartupAsDouble + 0.5;
                if (session.Pending?.TradeId == state.tradeId && session.Pending.MessageId != DirectTradeMessages.Get)
                    CompletePending();
            }
            if (state.IsActive && state.errorCode?.Length > 0) ShowError(state.errorCode);
            Render();
        }

        private void HandleResult(string json)
        {
            DirectTradeResult result = Read<DirectTradeResult>(json);
            if (session == null || !session.Matches(result)) return;
            DirectTradeCommand action = session.Pending;
            ApplyState(result.state);
            if (result.errorCode == "direct_trade_retry")
            {
                if (session.Pending != null) session.NeedsRecovery = true;
                ShowError(result.errorCode);
                Render();
                return;
            }
            CompletePending();
            if (!result.success)
            {
                if (result.errorCode == "stale_offer" || result.errorCode == "withdraw_confirmation_first")
                    draft = null;
                if (result.errorCode == "trade_not_found" && State?.tradeId == action.TradeId)
                {
                    session.ForgetActive();
                    Show(Page.Closed);
                }
                if (action.MessageId == DirectTradeMessages.Invite && State?.IsActive != true)
                    Show(Page.Role);
                if (State?.errorCode != result.errorCode || result.state?.stateVersion != State?.stateVersion)
                    ShowError(result.errorCode);
                if (result.errorCode == "request_id_conflict" && State?.IsActive == true)
                    Send(DirectTradeMessages.Get, new JObject(), State.tradeId);
            }
            else if (action.MessageId == DirectTradeMessages.SetPrice && action.Price.HasValue)
                draft = null;
            Render();
        }

        private void HandleTransportError(string json)
        {
            var error = Read<GameSessionTransportError>(json);
            if (session?.Pending == null || session.Pending.MessageId != error?.requestMsgId) return;
            if (error.errorCode != "direct_trade_unavailable" && error.errorCode != "player_death_settlement_pending"
                && error.errorCode != "unknown_msg_id" && error.errorCode != "not_authenticated") return;
            bool inviting = session.Pending.MessageId == DirectTradeMessages.Invite;
            CompletePending();
            if (inviting && State?.IsActive != true) Show(Page.Role);
            ShowError(error.errorCode);
            Render();
        }

        private void CompletePending()
        {
            session.Pending = null;
            session.NeedsRecovery = false;
        }

        private void HandleInventory(string json)
        {
            var change = Read<DirectTradeInventory>(json);
            if (change == null || !Guid.TryParseExact(change.tradeId, "D", out _)) return;
            var module = Inventory();
            var ownership = module?.CurrentSnapshot;
            if (ownership == null || ownership.CharacterDbId != Actor)
            {
                module?.RequestReconciliation();
                return;
            }
            if (change.inventoryRevision > ownership.InventoryRevision)
                module.ApplyTradeInventoryChanges(change.inventoryRevision, change.requiresSnapshot, change.inventoryChanges);
            session.InventoryNoticeTradeId = change.tradeId;
        }

        private void RefreshCompletedInventory()
        {
            if (session.InventoryNoticeTradeId != State.tradeId)
            {
                var module = Inventory();
                if (module?.CurrentSnapshot?.CharacterDbId != Actor) return;
                module.RequestReconciliation();
            }
            session.InventoryRefreshTradeId = State.tradeId;
        }

        private InventoryModuleRuntime Inventory()
        {
            if (inventory == null) inventory = FindObjectOfType<InventoryModuleRuntime>();
            return inventory;
        }

        private void BindDispatcher()
        {
            if (dispatcher == NetMessageDispatcher.Instance) return;
            UnbindDispatcher();
            dispatcher = NetMessageDispatcher.Instance;
            if (dispatcher == null) return;
            dispatcher.Register(DirectTradeMessages.State, HandleState);
            dispatcher.Register(DirectTradeMessages.Result, HandleResult);
            dispatcher.Register(DirectTradeMessages.Inventory, HandleInventory);
            dispatcher.Register("error", HandleTransportError);
        }

        private void UnbindDispatcher()
        {
            if (dispatcher == null) return;
            dispatcher.Unregister(DirectTradeMessages.State, HandleState);
            dispatcher.Unregister(DirectTradeMessages.Result, HandleResult);
            dispatcher.Unregister(DirectTradeMessages.Inventory, HandleInventory);
            dispatcher.Unregister("error", HandleTransportError);
            dispatcher = null;
        }

        private T Read<T>(string json) where T : class
        {
            // Re-evaluate the current actor and transport before applying data from the dispatcher.
            if (gameSession == null) gameSession = FindObjectOfType<GameSession>();
            var current = NetworkManager.Instance;
            if (gameSession == null || current == null || !current.IsConnected
                || gameSession.LocalCharacterDbId <= 0 || string.IsNullOrEmpty(current.SceneSessionId))
                return null;
            if (BindActor(gameSession.LocalCharacterDbId)) ready = false;
            try { return DirectTradeMessages.Read<T>(json); }
            catch (JsonException ex) { Debug.LogWarning("[DirectTrade] " + ex.Message, this); return null; }
        }

        private void Render()
        {
            if (session == null) return;
            bool retry = CanSend && session.NeedsRecovery;
            retryWaiting.gameObject.SetActive(retry);
            retryIncoming.gameObject.SetActive(retry);
            retryOffer.gameObject.SetActive(retry);
            string busyText = !CanSend ? "等待游戏连接恢复" : session.NeedsRecovery ? "尚未收到回复，请重试同步"
                : session.Pending != null ? "正在同步交易…" : null;
            if (session.Pending?.MessageId == DirectTradeMessages.Invite && State?.IsActive != true)
            {
                waitingText.text = busyText ?? "正在发送交易邀请…";
                Show(Page.Waiting);
                return;
            }
            DirectTradeState state = State;
            if (state == null || session.TerminalDismissed) return;
            if (state.phase == "invited")
            {
                bool outgoing = state.initiatorId == Actor;
                bool buyer = state.IsBuyer(Actor);
                string peer = PeerName(state);
                long remaining = Math.Max(0, (long)Math.Ceiling(
                    (state.expiresAtUnixMilliseconds - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) / 1000d));
                string time = remaining > 0 ? $"剩余 {remaining} 秒" : "正在等待服务端状态";
                waitingText.text = $"等待 {peer} 接受{(buyer ? "求购" : "出售")}邀请\n{busyText ?? time}";
                incomingText.text = $"{peer} 想向你{(buyer ? "出售" : "购买")}物品\n"
                    + (buyer ? "接受后，由你填写价格" : "接受后，由你放入物品")
                    + "\n" + (busyText ?? time);
                Show(outgoing ? Page.Waiting : Page.Incoming);
            }
            else if (state.phase == "negotiating")
            {
                Show(Page.Offer);
                RenderOffer(state, busyText);
            }
            else
            {
                resultText.text = state.phase == "completed"
                    ? $"交易已完成\n{ItemDisplayName(state.item, out _)} × {state.item?.quantity ?? 1} / {FormatPrice(state.totalPrice ?? 0)} 灵石"
                    : state.endReason switch
                    {
                        "declined" => state.initiatorId == Actor ? "对方已拒绝交易邀请" : "你已拒绝交易邀请",
                        "expired" => "交易等待超时",
                        "session_ended" => "对方离开或游戏会话已结束",
                        _ => "交易已取消"
                    };
                Show(Page.Result);
            }
        }

        private void RenderOffer(DirectTradeState state, string busyText)
        {
            bool buyer = state.IsBuyer(Actor);
            bool ownConfirmed = state.OwnConfirmed(Actor);
            bool peerConfirmed = buyer ? state.sellerConfirmed : state.buyerConfirmed;
            bool hasItem = state.item != null;
            bool hasPrice = state.totalPrice.HasValue;
            string name = ItemDisplayName(state.item, out Sprite icon);
            perspective.text = buyer ? "我的身份 · 买家" : "我的身份 · 卖家";
            parties.text = $"交易对象  {PeerName(state)}";
            itemIcon.sprite = icon;
            itemIcon.enabled = icon != null;
            itemInitial.text = hasItem && icon == null ? "物" : "";
            itemName.text = hasItem ? name : buyer ? "等待卖家放入物品" : "将背包物品拖到这里";
            itemQuantity.text = FormatItemDetails(state.item);
            removeItem.gameObject.SetActive(!buyer && hasItem);
            removeItem.interactable = Idle && !ownConfirmed;
            buyerPrice.gameObject.SetActive(buyer);
            buyerPrice.interactable = buyer && hasItem && !ownConfirmed && CanSend
                && (session.Pending == null || (IsClearingPrice(session.Pending) && !session.NeedsRecovery));
            string price = draft ?? (hasPrice ? state.totalPrice.Value.ToString(CultureInfo.InvariantCulture) : "");
            if (buyerPrice.text != price) buyerPrice.SetTextWithoutNotify(price);
            sellerPrice.gameObject.SetActive(!buyer);
            sellerPrice.text = hasPrice ? FormatPrice(state.totalPrice.Value) : "等待买家报价";
            submitPrice.gameObject.SetActive(buyer);
            submitPrice.interactable = Idle && hasItem && !ownConfirmed && !hasPrice && TryReadPrice(draft, out _);
            localStatus.text = ownConfirmed ? "我方 · 已确认" : "我方 · 待确认";
            otherStatus.text = peerConfirmed ? "对方 · 已确认" : "对方 · 待确认";
            confirm.interactable = Idle && hasItem && hasPrice && draft == null;
            confirmLabel.text = ownConfirmed ? "撤回确认" : "确认本次交易";
            offerHint.text = busyText ?? (!hasItem ? "卖家放入物品后，买家可填写总价"
                : !hasPrice && buyer ? "填写有效的灵石总价后，点击提交报价"
                : !hasPrice ? "等待买家报价"
                : ownConfirmed ? "等待对方确认当前报价"
                : "核对物品和总价后确认");
        }

        private string PeerName(DirectTradeState state) =>
            (state.IsBuyer(Actor) ? state.sellerNickname : state.buyerNickname) ?? "对方玩家";

        private string ItemDisplayName(PlayerTradeAssetDto asset, out Sprite icon)
        {
            icon = null;
            if (asset == null) return "物品";
            var table = Inventory()?.ItemDefinitions;
            if (table != null && (table.TryGet(asset.itemId, out ItemDefinition definition)
                || table.TryGetByEquipmentId(asset.equipmentId, out definition)) && definition != null)
            {
                icon = definition.Icon;
                if (!string.IsNullOrWhiteSpace(definition.DisplayName)) return definition.DisplayName;
            }
            return string.IsNullOrWhiteSpace(asset.itemId) ? "交易物品" : asset.itemId;
        }

        private static string FormatItemDetails(PlayerTradeAssetDto asset)
        {
            if (asset == null) return "";
            string quantity = $"数量 {asset.quantity}";
            if (asset.kind == "equipment") return $"{quantity} · +{asset.enhanceLevel} · 耐久 {asset.durability}";
            return asset.remainingUses > 0 ? $"{quantity} · 剩余 {asset.remainingUses} 次" : quantity;
        }

        private static bool TryReadPrice(string value, out int price) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out price)
            && price > 0 && price <= MaximumPrice;

        private static string FormatPrice(int price) => price.ToString("N0", CultureInfo.InvariantCulture);

        private static bool IsClearingPrice(DirectTradeCommand pending) =>
            pending?.MessageId == DirectTradeMessages.SetPrice && !pending.Price.HasValue;

        private static void ShowError(string code)
        {
            GameNoticeService.Show(code switch
            {
                "trade_target_unavailable" => "该玩家当前不可交易。",
                "trade_busy" => "你或对方已有正在进行的交易。",
                "stale_offer" => "交易内容已变化，请重新核对。",
                "withdraw_confirmation_first" => "请先撤回确认，再修改交易内容。",
                "offer_incomplete" => "请先放入物品并提交报价。",
                "invalid_trade_price" => "请输入 1 至 999,999,999 的灵石总价。",
                "insufficient_payment_items" => "买家未绑定的灵石不足。",
                "inventory_full" => "一方的背包空间不足。",
                "trade_item_changed" or "item_not_found" => "交易物品已变化，请卖家重新放入。",
                "item_bound" => "绑定物品无法交易。",
                "item_not_tradeable" => "该物品无法交易。",
                "trade_ended" or "trade_not_found" => "这笔交易已结束或无法找到。",
                "request_id_conflict" => "交易状态已变化，正在重新同步。",
                "direct_trade_retry" => "交易结果暂未确认，请点击重试同步。",
                "player_death_settlement_pending" => "角色正在结算，请稍后再试。",
                "direct_trade_unavailable" or "unknown_msg_id" => "当前服务器暂未开放当面交易。",
                "not_authenticated" => "游戏会话已失效，请重新进入游戏。",
                _ => "交易操作失败，请核对当前状态后重试。"
            });
        }

        private void Show(Page next)
        {
            page = next;
            rolePage.SetActive(next == Page.Role);
            waitingPage.SetActive(next == Page.Waiting);
            incomingPage.SetActive(next == Page.Incoming);
            offerPage.SetActive(next == Page.Offer);
            resultPage.SetActive(next == Page.Result);
            background.SetActive(next != Page.Closed);
            heading.text = next switch
            {
                Page.Role => $"与 {otherName} 交易",
                Page.Waiting => "等待交易回应",
                Page.Incoming => "收到交易邀请",
                Page.Result => "交易结果",
                _ => "玩家交易"
            };
        }
    }
}
