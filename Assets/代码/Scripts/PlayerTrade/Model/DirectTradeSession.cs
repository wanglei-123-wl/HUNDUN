using System;
using System.Collections.Generic;
using Game.PlayerTrade.Protocol;

namespace Game.PlayerTrade.Model
{
    internal sealed class DirectTradeSession
    {
        private readonly Queue<string> finishedTrades = new Queue<string>();

        internal long Actor { get; }
        internal DirectTradeState State { get; private set; }
        internal DirectTradeCommand Pending { get; set; }
        internal bool NeedsRecovery { get; set; }
        internal bool TerminalDismissed { get; private set; }
        internal string InventoryNoticeTradeId { get; set; }
        internal string InventoryRefreshTradeId { get; set; }

        internal DirectTradeSession(long actor) => Actor = actor;

        internal bool Matches(DirectTradeResult result) => result != null && Pending != null
            && result.clientRequestId == Pending.RequestId && result.requestMsgId == Pending.MessageId;

        internal bool Apply(DirectTradeState update)
        {
            if (update == null || !Guid.TryParseExact(update.tradeId, "D", out _)
                || update.buyerId <= 0 || update.sellerId <= 0 || update.buyerId == update.sellerId
                || (update.buyerId != Actor && update.sellerId != Actor)
                || (update.initiatorId != update.buyerId && update.initiatorId != update.sellerId)
                || update.stateVersion <= 0 || update.offerRevision < 0
                || (!update.IsActive && !update.IsTerminal))
                return false;

            if (State?.tradeId == update.tradeId)
            {
                if (update.stateVersion <= State.stateVersion || State.IsTerminal) return false;
            }
            else
            {
                if (State?.IsActive == true || finishedTrades.Contains(update.tradeId)) return false;
                bool matchesInvite = Pending?.MessageId == DirectTradeMessages.Invite
                    && update.initiatorId == Actor && update.Peer(Actor) == Pending.TargetId
                    && update.IsBuyer(Actor) == (Pending.Role == "buyer");
                if (!matchesInvite && (update.initiatorId == Actor || !update.IsActive)) return false;
                TerminalDismissed = false;
            }
            State = update;
            if (State.IsTerminal)
            {
                finishedTrades.Enqueue(update.tradeId);
                if (finishedTrades.Count > 32) finishedTrades.Dequeue();
            }
            return true;
        }

        internal void DismissTerminal() => TerminalDismissed = State?.IsTerminal == true;

        internal void ForgetActive()
        {
            if (State?.IsActive != true) return;
            finishedTrades.Enqueue(State.tradeId);
            if (finishedTrades.Count > 32) finishedTrades.Dequeue();
            State = null;
        }
    }
}
