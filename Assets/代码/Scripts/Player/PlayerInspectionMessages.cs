using System;
using Newtonsoft.Json;

namespace Game.PlayerInspection
{
    [Serializable]
    internal sealed class PlayerInspectRequest : NetMessageBase
    {
        internal const string MessageId = "player_inspect";
        public long requestSequence;
        public string sceneSessionId;
        public long targetCharacterDbId;
        public long targetVisibilityRevision;

        public PlayerInspectRequest() { msgId = type = MessageId; }

        public bool Matches(PlayerInspectResult result) => result != null
            && result.requestSequence == requestSequence
            && result.sceneSessionId == sceneSessionId
            && result.targetCharacterDbId == targetCharacterDbId
            && result.targetVisibilityRevision == targetVisibilityRevision;
    }

    internal sealed class PlayerInspectResult
    {
        internal const string MessageId = "player_inspect_result";
        [JsonProperty(Required = Required.Always)] public long requestSequence;
        [JsonProperty(Required = Required.Always)] public string sceneSessionId;
        [JsonProperty(Required = Required.Always)] public long targetCharacterDbId;
        [JsonProperty(Required = Required.Always)] public long targetVisibilityRevision;
        [JsonProperty(Required = Required.Always)] public bool success;
        [JsonProperty] public string errorCode;
        [JsonProperty] public PlayerInspectionProfile player;
    }

    internal sealed class PlayerInspectionProfile
    {
        [JsonProperty] public string nickname;
        [JsonProperty] public string jingjieName;
        [JsonProperty] public PlayerInspectionEquipment[] equippedItems;
        [JsonProperty] public PlayerInspectionProfession alchemyProfession;
        [JsonProperty] public PlayerInspectionProfession forgingProfession;

        public bool HasDisplayFields => !string.IsNullOrWhiteSpace(nickname)
            && !string.IsNullOrWhiteSpace(jingjieName) && equippedItems != null
            && Array.TrueForAll(equippedItems, item => item != null
                && (!string.IsNullOrWhiteSpace(item.itemId) || !string.IsNullOrWhiteSpace(item.equipmentId)))
            && !string.IsNullOrWhiteSpace(alchemyProfession?.rankName)
            && !string.IsNullOrWhiteSpace(forgingProfession?.rankName);
    }

    internal sealed class PlayerInspectionEquipment
    {
        [JsonProperty] public string itemId;
        [JsonProperty] public string equipmentId;
    }

    internal sealed class PlayerInspectionProfession
    {
        [JsonProperty] public string rankName;
    }
}
