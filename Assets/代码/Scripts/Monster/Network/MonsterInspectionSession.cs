using System;
using System.Globalization;

namespace Game.MonsterInspection
{
    public enum InspectionReply { Ignored, Applied, Failed }

    /// <summary>Owns only the on-demand query, never monster combat state or lifecycle.</summary>
    public sealed class MonsterInspectionSession
    {
        public const double QueryIntervalSeconds = 1;
        public const double TimeoutSeconds = 5;
        private long nextSequence, connectionEpoch, selectionRevision;
        private string sceneSessionId, targetId;
        private long generation;
        private double nextQueryAt, deadline;
        public bool Active { get; private set; }
        public bool Pending { get; private set; }
        public MonsterInspectRequest Request { get; private set; }
        public MonsterInspectResponse Result { get; private set; }

        public MonsterInspectRequest Begin(long epoch, string sceneSession, string target, long spawnGeneration,
            long selection, double now, out string message)
        {
            message = "";
            if (now < nextQueryAt) { message = "查询过于频繁，请稍后重试。"; return null; }
            if (epoch <= 0 || !Guid.TryParseExact(sceneSession, "D", out _) || string.IsNullOrWhiteSpace(target)
                || target.Length > 128 || spawnGeneration < 0 || nextSequence == long.MaxValue)
            { message = "怪物信息尚未同步，请稍后重试。"; return null; }
            Close();
            connectionEpoch = epoch; sceneSessionId = sceneSession; targetId = target;
            generation = spawnGeneration; selectionRevision = selection;
            Request = new MonsterInspectRequest { requestSequence = ++nextSequence, sceneSessionId = sceneSession,
                monsterInstanceId = target, spawnGeneration = spawnGeneration };
            Active = Pending = true; deadline = now + TimeoutSeconds; nextQueryAt = now + QueryIntervalSeconds;
            return Request;
        }

        public bool Matches(long epoch, string sceneSession, string target, long spawnGeneration, long selection) =>
            Active && epoch == connectionEpoch && sceneSession == sceneSessionId && target == targetId
            && spawnGeneration == generation && selection == selectionRevision;

        public InspectionReply Receive(MonsterInspectResponse response, long epoch, string sceneSession,
            string target, long spawnGeneration, long selection, double now, out string message)
        {
            message = "";
            if (!Matches(epoch, sceneSession, target, spawnGeneration, selection)) return InspectionReply.Ignored;
            if (!Pending || response == null || response.msgId != "monster_inspect_result" || response.type != response.msgId
                || response.requestSequence != Request.requestSequence || response.sceneSessionId != sceneSessionId
                || response.monsterInstanceId != targetId || response.spawnGeneration != generation) return InspectionReply.Ignored;
            if (CheckTimeout(now, out message)) return InspectionReply.Failed;
            if (!response.success)
            {
                message = string.IsNullOrWhiteSpace(response.message) ? "怪物当前不可查看，请重新选择。" : response.message;
                Close(); return InspectionReply.Failed;
            }
            if (!Valid(response))
            { message = "怪物详情数据无效，请重试。"; Close(); return InspectionReply.Failed; }
            Pending = false; Result = response;
            return InspectionReply.Applied;
        }

        public bool CheckTimeout(double now, out string message)
        {
            message = "";
            if (!Pending || now < deadline) return false;
            Close(); message = "探查超时，请稍后重试。"; return true;
        }

        public void Close()
        {
            Active = Pending = false; Request = null; Result = null;
            sceneSessionId = targetId = null;
        }

        public static string FormatAttributes(MonsterInspectionAttributes value) => string.Format(CultureInfo.InvariantCulture,
            "等级：{0}\n物理攻击：{1}\n物理防御：{2}\n魔法攻击：{3}\n魔法防御：{4}\n攻击类型：{5}",
            value.level, value.attack, value.defense, value.magicAttack, value.magicDefense,
            value.damageType == "magic" ? "魔法" : "物理");

        private static bool Valid(MonsterInspectResponse response)
        {
            var m = response.monster;
            if (m == null || string.IsNullOrWhiteSpace(m.name) || m.name.Length > 256 || string.IsNullOrWhiteSpace(response.sceneId)
                || m.level < 1 || m.hp <= 0 || m.maxHp < m.hp || m.attack < 0 || m.defense < 0 || m.magicAttack < 0 || m.magicDefense < 0
                || (m.damageType != "physical" && m.damageType != "magic") || m.combatRevision < 0) return false;
            string text = response.dropDescription ?? "";
            if (text.Replace("\r\n", "\n").Length > 2000) return false;
            int lines = 1;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\r') { lines++; if (i+1 < text.Length && text[i+1] == '\n') i++; }
                else if (c == '\n') lines++;
                else if (char.IsControl(c) && c != '\t') return false;
                if (lines > 50) return false;
            }
            return true;
        }
    }
}
