using System;
using System.Text;
using Game.Friend.Protocol;
using Game.Friend.Runtime;
using Game.Friend.UI;
using Game.InputSettings;
using Game.Inventory.Presentation.V2;
using Game.Items;
using Game.PlayerInspection;
using Game.UI.Notice;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class TargetInspectionPanelToggle : MonoBehaviour
{
    private const double ReplyTimeoutSeconds = 5;
    private static long nextRequestSequence;

    [SerializeField] private MonsterInspectionPanelToggle monsterPanel;
    [SerializeField] private GameObject playerBackground;
    [SerializeField] private Button closeButton;
    [SerializeField] private Button friendRequestButton;
    [SerializeField] private TMP_Text playerName;
    [SerializeField] private TMP_Text equipmentText;
    [SerializeField] private TMP_Text realmText;
    [SerializeField] private TMP_Text alchemyText;
    [SerializeField] private TMP_Text forgingText;
    [SerializeField] private ScrollRect equipmentScroll;
    [SerializeField] private ItemDefinitionTable itemDefinitions;

    private RemotePlayerSync inspectedPlayer;
    private long inspectedSelectionRevision;
    private NetworkManager inspectedNetwork;
    private long inspectedConnectionEpoch;
    private PlayerInspectRequest openRequest;
    private double replyDeadline;
    private NetMessageDispatcher dispatcher;
    private FriendSessionRuntime friendRequestRuntime;
    private FriendSendRequest pendingFriendRequest;

    private void Awake()
    {
        ClosePlayerPanel();
        foreach (TMP_Text text in new[] { playerName, equipmentText, realmText, alchemyText, forgingText })
        {
            if (text == null) continue;
            text.richText = false;
            text.raycastTarget = false;
        }
        if (equipmentText != null) equipmentText.enableWordWrapping = true;
    }

    private void OnEnable()
    {
        if (closeButton != null) closeButton.onClick.AddListener(ClosePlayerPanel);
        if (friendRequestButton != null) friendRequestButton.onClick.AddListener(SendFriendRequest);
    }

    private void OnDisable()
    {
        if (closeButton != null) closeButton.onClick.RemoveListener(ClosePlayerPanel);
        if (friendRequestButton != null) friendRequestButton.onClick.RemoveListener(SendFriendRequest);
        StopWatchingFriendRequest();
        ClosePlayerPanel();
        UnsubscribeDispatcher();
        if (monsterPanel != null) monsterPanel.ClosePanel();
    }

    private void Update()
    {
        WatchFriendRequest();
        bool playerPanelOpen = playerBackground != null && playerBackground.activeSelf;
        bool pressed = !GameplayUiInputGuard.BlocksWindowShortcuts
            && GameKeyboardInput.WasPressed(GameInputAction.MonsterInspection);
        if (!playerPanelOpen && !pressed) return;

        ReadSelection(out CombatTargetSelection target, out long revision);
        if (playerPanelOpen && !MatchesOpenPlayer(target, revision))
        {
            ClosePlayerPanel();
            playerPanelOpen = false;
        }

        if (pressed) HandleShortcut(target, revision, playerPanelOpen);
        else if (playerPanelOpen && replyDeadline > 0 && Time.realtimeSinceStartupAsDouble >= replyDeadline)
            FailPlayerQuery("探查玩家超时，请稍后重试。");
    }

    internal static void ReadSelection(out CombatTargetSelection target, out long revision)
    {
        target = default;
        revision = 0;
        LocalPlayerProvider provider = LocalPlayerProvider.Instance;
        Transform localPlayer = provider != null ? provider.PlayerTransform : null;
        if (localPlayer == null || !localPlayer.TryGetComponent(out LocalPlayerCombatController combat))
            return;

        combat.ReadInspectionSelection(out target, out revision);
    }

    private void HandleShortcut(CombatTargetSelection target, long selectionRevision, bool playerPanelOpen)
    {
        if (playerPanelOpen)
        {
            ClosePlayerPanel();
            return;
        }
        if (monsterPanel != null && monsterPanel.IsOpenFor(target, selectionRevision))
        {
            monsterPanel.ClosePanel();
            return;
        }

        if (monsterPanel != null) monsterPanel.ClosePanel();
        if (target.IsValid && target.EntityType == "monster" && monsterPanel != null)
            monsterPanel.OpenPanel(target, selectionRevision);
        else if (target.IsValid && target.EntityType == "player"
            && target.TargetTransform.TryGetComponent(out RemotePlayerSync player))
            OpenPlayerPanel(player, selectionRevision);
        else
            GameNoticeService.Show("请先选中一名玩家或一只怪物。");
    }

    private bool MatchesOpenPlayer(CombatTargetSelection target, long selectionRevision)
    {
        NetworkManager network = NetworkManager.Instance;
        return openRequest != null && dispatcher != null && dispatcher == NetMessageDispatcher.Instance
            && network != null && network == inspectedNetwork && network.IsConnected && !network.SceneOperationsPaused
            && network.ConnectionEpoch == inspectedConnectionEpoch && network.SceneSessionId == openRequest.sceneSessionId
            && inspectedPlayer != null && inspectedPlayer.isActiveAndEnabled
            && target.EntityType == "player" && target.TargetTransform == inspectedPlayer.transform
            && selectionRevision == inspectedSelectionRevision
            && inspectedPlayer.CharacterDbId == openRequest.targetCharacterDbId
            && inspectedPlayer.VisibilityRevision == openRequest.targetVisibilityRevision;
    }

    private void OpenPlayerPanel(RemotePlayerSync player, long selectionRevision)
    {
        if (playerBackground == null || closeButton == null || playerName == null
            || equipmentText == null || realmText == null || alchemyText == null
            || forgingText == null || equipmentScroll == null || equipmentScroll.content == null
            || itemDefinitions == null)
        {
            GameNoticeService.Show("人物探查面板尚未配置完整。");
            return;
        }
        NetworkManager network = NetworkManager.Instance;
        string scene = network != null ? network.SceneSessionId : null;
        if (network == null || !network.IsConnected || network.SceneOperationsPaused
            || !Guid.TryParseExact(scene, "D", out _) || NetMessageDispatcher.Instance == null)
        {
            GameNoticeService.Show("尚未进入游戏，请稍后重试。");
            return;
        }

        SubscribeDispatcher();
        var request = new PlayerInspectRequest
        {
            requestSequence = ++nextRequestSequence,
            sceneSessionId = scene,
            targetCharacterDbId = player.CharacterDbId,
            targetVisibilityRevision = player.VisibilityRevision
        };
        inspectedPlayer = player;
        inspectedSelectionRevision = selectionRevision;
        inspectedNetwork = network;
        inspectedConnectionEpoch = network.ConnectionEpoch;
        openRequest = request;
        replyDeadline = Time.realtimeSinceStartupAsDouble + ReplyTimeoutSeconds;

        SetPlayerText(player.DisplayName, "正在读取装备…", "—", "—", "—");
        playerBackground.SetActive(true);
        closeButton.gameObject.SetActive(true);
        FitEquipmentList();
        if (!network.Send(request))
            FailPlayerQuery("探查请求未发送，请稍后重试。");
    }

    private void SubscribeDispatcher()
    {
        if (dispatcher == NetMessageDispatcher.Instance) return;
        UnsubscribeDispatcher();
        dispatcher = NetMessageDispatcher.Instance;
        dispatcher.Register(PlayerInspectResult.MessageId, HandlePlayerResult);
        dispatcher.Register("error", HandleTransportError);
    }

    private void UnsubscribeDispatcher()
    {
        if (dispatcher != null)
        {
            dispatcher.Unregister(PlayerInspectResult.MessageId, HandlePlayerResult);
            dispatcher.Unregister("error", HandleTransportError);
        }
        dispatcher = null;
    }

    private bool CanReceivePlayerReply()
    {
        if (replyDeadline <= 0) return false;
        ReadSelection(out CombatTargetSelection target, out long revision);
        if (!MatchesOpenPlayer(target, revision))
        {
            ClosePlayerPanel();
            return false;
        }
        if (Time.realtimeSinceStartupAsDouble < replyDeadline) return true;
        FailPlayerQuery("探查玩家超时，请稍后重试。");
        return false;
    }

    private void HandlePlayerResult(string json)
    {
        if (!CanReceivePlayerReply()) return;
        PlayerInspectResult result;
        try { result = JsonConvert.DeserializeObject<PlayerInspectResult>(json); }
        catch (JsonException) { return; }
        if (!openRequest.Matches(result)) return;
        if (!result.success)
        {
            string message = result.errorCode switch
            {
                "invalid_player_inspect_request" => "探查玩家请求无效，请重新选择目标。",
                "player_inspect_stale_scene" => "场景已变化，请重新选择玩家。",
                "player_inspect_target_unavailable" => "该玩家当前不可探查。",
                "player_inspect_rate_limited" => "探查过于频繁，请稍后重试。",
                _ => "暂时无法读取玩家资料，请稍后重试。"
            };
            FailPlayerQuery(message);
            return;
        }

        PlayerInspectionProfile profile = result.player;
        if (profile == null || !profile.HasDisplayFields)
        {
            FailPlayerQuery("玩家资料不完整，请稍后重试。");
            return;
        }

        replyDeadline = 0;
        SetPlayerText(profile.nickname, FormatEquipment(profile.equippedItems), profile.jingjieName,
            profile.alchemyProfession.rankName, profile.forgingProfession.rankName);
        if (friendRequestButton != null) friendRequestButton.interactable = true;
        FitEquipmentList();
    }

    private void SendFriendRequest()
    {
        if (playerBackground == null || !playerBackground.activeInHierarchy || replyDeadline > 0) return;
        ReadSelection(out CombatTargetSelection target, out long revision);
        if (!MatchesOpenPlayer(target, revision))
        {
            FailPlayerQuery("目标已变化，请重新探查后再发送好友申请。");
            return;
        }

        FriendSessionRuntime runtime = FriendSessionRuntime.Instance;
        long targetId = openRequest.targetCharacterDbId;
        string blocked = GetFriendRequestBlockReason(runtime, targetId);
        if (blocked != null)
        {
            GameNoticeService.Show(blocked);
            return;
        }

        if (!runtime.SendRequest(targetId) || !(runtime.Requests.Pending is FriendSendRequest request))
        {
            GameNoticeService.Show("申请暂不可发送");
            return;
        }
        StopWatchingFriendRequest();
        friendRequestRuntime = runtime;
        pendingFriendRequest = request;
        runtime.Requests.Completed += HandleFriendRequestCompleted;
        GameNoticeService.Show("正在发送申请...");
    }

    private string GetFriendRequestBlockReason(FriendSessionRuntime runtime, long targetId)
    {
        if (runtime == null || runtime.gameObject != inspectedNetwork.gameObject
            || runtime.Requests.ConnectionEpoch != inspectedConnectionEpoch
            || !runtime.State.HasSnapshot)
            return "好友信息尚未加载完成";
        if (targetId == runtime.State.CharacterDbId) return "不能添加自己为好友";
        if (runtime.State.Friends.ContainsKey(targetId)) return "已经是好友";
        if (runtime.State.HasPendingSentTo(targetId)) return "申请已发送，等待对方处理";
        if (runtime.Requests.NeedsRecovery) return "好友状态不明，请重新连接";
        if (runtime.Requests.Pending != null || runtime.Requests.WaitingCount > 0)
            return "好友请求处理中，请稍后";
        return null;
    }

    private void HandleFriendRequestCompleted(FriendRequestMessage request, bool success, string errorCode)
    {
        if (!ReferenceEquals(request, pendingFriendRequest)) return;
        FriendSessionRuntime runtime = friendRequestRuntime;
        StopWatchingFriendRequest();
        GameNoticeService.Show(success
            ? "申请已发送，等待对方处理"
            : FriendSearchPanelController.DescribeError(errorCode));
        if (!success && errorCode == "already_friends") runtime.RequestList();
    }

    private void WatchFriendRequest()
    {
        if (pendingFriendRequest == null) return;
        if (friendRequestRuntime == null || friendRequestRuntime != FriendSessionRuntime.Instance
            || !ReferenceEquals(friendRequestRuntime.Requests.Pending, pendingFriendRequest))
            StopWatchingFriendRequest();
        else if (friendRequestRuntime.Requests.NeedsRecovery)
        {
            StopWatchingFriendRequest();
            GameNoticeService.Show("暂时无法确认好友申请是否送达，请重新连接后查看。");
        }
    }

    private void StopWatchingFriendRequest()
    {
        if (friendRequestRuntime != null) friendRequestRuntime.Requests.Completed -= HandleFriendRequestCompleted;
        friendRequestRuntime = null;
        pendingFriendRequest = null;
    }

    private void HandleTransportError(string json)
    {
        if (replyDeadline <= 0) return;
        GameSessionTransportError error;
        try { error = JsonUtility.FromJson<GameSessionTransportError>(json); }
        catch (ArgumentException) { return; }
        if (error?.requestMsgId == PlayerInspectRequest.MessageId
            && (error.errorCode == "not_authenticated" || error.errorCode == "unknown_msg_id")
            && CanReceivePlayerReply())
            FailPlayerQuery("当前服务端未开放玩家探查，或游戏会话已失效。");
    }

    private string FormatEquipment(PlayerInspectionEquipment[] items)
    {
        if (items.Length == 0) return "未穿戴装备";
        var names = new StringBuilder();
        foreach (PlayerInspectionEquipment item in items)
        {
            if (names.Length > 0) names.Append('\n');
            if (itemDefinitions.TryGetByEquipmentId(item.equipmentId, out ItemDefinition definition)
                || itemDefinitions.TryGet(item.itemId, out definition))
                names.Append(string.IsNullOrWhiteSpace(definition.DisplayName) ? "未知装备" : definition.DisplayName);
            else
                names.Append("未知装备");
        }
        return names.ToString();
    }

    private void FitEquipmentList()
    {
        Canvas.ForceUpdateCanvases();
        InventorySelectedItemDetailPanel.FitScroll(equipmentScroll, equipmentText);
    }

    private void FailPlayerQuery(string message)
    {
        ClosePlayerPanel();
        GameNoticeService.Show(message);
    }

    private void ClosePlayerPanel()
    {
        inspectedPlayer = null;
        inspectedNetwork = null;
        openRequest = null;
        replyDeadline = 0;
        if (playerBackground != null) playerBackground.SetActive(false);
        if (closeButton != null) closeButton.gameObject.SetActive(false);
        if (friendRequestButton != null) friendRequestButton.interactable = false;
        SetPlayerText("", "", "", "", "");
    }

    private void SetPlayerText(string nickname, string equipment, string realm, string alchemy, string forging)
    {
        if (playerName != null) playerName.text = nickname;
        if (equipmentText != null) equipmentText.text = equipment;
        if (realmText != null) realmText.text = realm;
        if (alchemyText != null) alchemyText.text = alchemy;
        if (forgingText != null) forgingText.text = forging;
    }
}
