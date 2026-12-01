using System;

namespace Game.MonsterInspection
{
    [Serializable]
    public sealed class MonsterInspectRequest : NetMessageBase
    {
        public long requestSequence;
        public string sceneSessionId;
        public string monsterInstanceId;
        public long spawnGeneration;
        public MonsterInspectRequest() { msgId = type = "monster_inspect"; }
    }

    [Serializable]
    public sealed class MonsterInspectionAttributes
    {
        public string name;
        public int level, hp, maxHp, attack, defense, magicAttack, magicDefense;
        public string damageType;
        public int critRateBps, critDamageBps;
        public long combatRevision;
    }

    [Serializable]
    public sealed class MonsterInspectResponse : NetMessageBase
    {
        public long requestSequence;
        public bool success;
        public string errorCode, message, sceneSessionId, sceneId, monsterInstanceId;
        public long spawnGeneration, serverTick, serverTime;
        public MonsterInspectionAttributes monster;
        public string dropDescription;
        public int dropDescriptionVersion;
    }
}
