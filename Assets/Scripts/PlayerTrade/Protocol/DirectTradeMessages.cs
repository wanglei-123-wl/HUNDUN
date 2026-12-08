using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Game.PlayerTrade.Protocol
{
    internal static class DirectTradeMessages
    {
        internal const string Invite = "direct_trade_invite";
        internal const string Respond = "direct_trade_respond";
        internal const string SetItem = "direct_trade_set_item";
        internal const string SetPrice = "direct_trade_set_price";
        internal const string Confirm = "direct_trade_confirm";
        internal const string Cancel = "direct_trade_cancel";
        internal const string Get = "direct_trade_get";
        internal const string State = "direct_trade_state";
        internal const string Result = "direct_trade_result";
        internal const string Inventory = "direct_trade_inventory";

        private static readonly JsonSerializerSettings ReadSettings = new JsonSerializerSettings
        {
            NullValueHandling = NullValueHandling.Ignore
        };

        internal static T Read<T>(string json) => JsonConvert.DeserializeObject<T>(json, ReadSettings);
    }

    internal sealed class DirectTradeCommand
    {
        internal readonly string MessageId;
        internal readonly string RequestId;
        internal readonly string Json;
        internal readonly string TradeId;
        internal readonly long TargetId;
        internal readonly string Role;
        internal readonly long? OfferRevision;
        internal readonly int? Price;

        internal DirectTradeCommand(string messageId, JObject body, string tradeId = null)
        {
            MessageId = messageId;
            TradeId = tradeId;
            RequestId = Guid.NewGuid().ToString("D");
            TargetId = (long?)body["targetCharacterDbId"] ?? 0;
            Role = (string)body["initiatorRole"];
            OfferRevision = (long?)body["offerRevision"];
            Price = (int?)body["totalPrice"];
            body["msgId"] = MessageId;
            body["clientRequestId"] = RequestId;
            if (tradeId != null) body["tradeId"] = tradeId;
            Json = body.ToString(Formatting.None);
        }
    }

    internal sealed class DirectTradeState
    {
        public string tradeId, phase, buyerNickname, sellerNickname, currencyId, endReason, errorCode;
        public long initiatorId, buyerId, sellerId, stateVersion, offerRevision, expiresAtUnixMilliseconds;
        public PlayerTradeAssetDto item;
        public int? totalPrice;
        public bool buyerConfirmed, sellerConfirmed;

        internal bool IsActive => phase == "invited" || phase == "negotiating";
        internal bool IsTerminal => phase == "completed" || phase == "ended";
        internal bool IsBuyer(long actor) => actor == buyerId;
        internal long Peer(long actor) => IsBuyer(actor) ? sellerId : buyerId;
        internal bool OwnConfirmed(long actor) => IsBuyer(actor) ? buyerConfirmed : sellerConfirmed;
    }

    internal sealed class DirectTradeResult
    {
        public string requestMsgId, clientRequestId, errorCode;
        public bool success;
        public DirectTradeState state;
    }

    internal sealed class DirectTradeInventory
    {
        public string tradeId;
        public long inventoryRevision;
        public bool requiresSnapshot;
        public PlayerTradeInventoryChangeDto[] inventoryChanges;
    }
}
