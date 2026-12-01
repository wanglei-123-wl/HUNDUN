using System;
using Game.InputSettings;
using Game.MonsterInspection;
using Game.UI.Notice;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class MonsterInspectionPanelToggle : MonoBehaviour
{
    [SerializeField] private GameObject panelContent;
    [SerializeField] private TMP_Text monsterName;
    [SerializeField] private TMP_Text attributesText;
    [SerializeField] private TMP_Text dropsText;
    [SerializeField] private ScrollRect attributesScroll;
    [SerializeField] private ScrollRect dropsScroll;

    private readonly MonsterInspectionSession session = new MonsterInspectionSession();
    private NetMessageDispatcher dispatcher;
    private CombatStateStore combatState;
    private double nextServiceSearch;
    private bool arranging;

    private void Awake()
    {
        ConfigureText(monsterName);
        ConfigureText(attributesText);
        ConfigureText(dropsText);
        ConfigureScroll(attributesScroll);
        ConfigureScroll(dropsScroll);
        ClosePanel();
    }

    private void OnEnable() => EnsureServices();

    private void OnDisable()
    {
        ClosePanel();
        RemoveDispatcher();
        if (combatState != null) combatState.StateChanged -= HandleCombatState;
        combatState = null;
    }

    private void Update()
    {
        EnsureServices();
        if (session.Active)
        {
            if (!CurrentContext(out _, out _, out _)) ClosePanel();
            else if (session.CheckTimeout(Time.realtimeSinceStartupAsDouble, out string timeout))
            { ClosePanel(); GameNoticeService.Show(timeout); }
        }
        if (panelContent == null || !GameKeyboardInput.WasPressed(GameInputAction.MonsterInspection)
            || GameplayUiInputGuard.BlocksWindowShortcuts)
            return;

        if (panelContent.activeSelf) { ClosePanel(); return; }
        OpenPanel();
    }

    private void OpenPanel()
    {
        if (monsterName == null || attributesText == null || dropsText == null || attributesScroll == null || dropsScroll == null)
        { GameNoticeService.Show("探查面板尚未配置完整。"); return; }
        var network = NetworkManager.Instance;
        if (network == null || !network.IsConnected || network.SceneOperationsPaused || string.IsNullOrEmpty(network.SceneSessionId)
            || dispatcher == null)
        { GameNoticeService.Show("尚未进入游戏，请稍后重试。"); return; }
        if (!TrySelected(out var target, out long revision))
        { GameNoticeService.Show("请先选中一只存活的怪物。"); return; }
        if (!target.SpawnGeneration.HasValue)
        {
            FindObjectOfType<MonsterSnapshotManager>()?.RequestInspectionSnapshotRepair(target.EntityId);
            GameNoticeService.Show("怪物信息正在同步，请重新选中后再试。");
            return;
        }
        if (!AliveInCombatStore(target))
        { GameNoticeService.Show("目标已变化，请重新选择。"); return; }
        var request = session.Begin(network.ConnectionEpoch, network.SceneSessionId, target.EntityId,
            target.SpawnGeneration.Value, revision, Time.realtimeSinceStartupAsDouble, out string message);
        if (request == null) { GameNoticeService.Show(message); return; }
        monsterName.text = "正在探查…";
        attributesText.text = "正在读取属性…";
        dropsText.text = "正在读取掉落信息…";
        panelContent.SetActive(true);
        Arrange();
        if (!network.Send(request))
        { ClosePanel(); GameNoticeService.Show("探查请求未发送，请稍后重试。"); }
    }

    private static bool TrySelected(out CombatTargetSelection target, out long revision)
    {
        target = default;
        revision = 0;
        LocalPlayerProvider provider = LocalPlayerProvider.Instance;
        Transform player = provider != null ? provider.PlayerTransform : null;
        if (player != null && player.TryGetComponent(out LocalPlayerCombatController combat)
            && combat.LockedTarget.EntityType == "monster")
        {
            target = combat.LockedTarget;
            revision = combat.LockedTargetRevision;
            return MonsterTargetingController.IsValidTarget(target);
        }
        return false;
    }

    private bool CurrentContext(out NetworkManager network, out CombatTargetSelection target, out long revision)
    {
        network = NetworkManager.Instance;
        target = default; revision = 0;
        return network != null && network.IsConnected && !network.SceneOperationsPaused
            && TrySelected(out target, out revision) && target.SpawnGeneration.HasValue
            && session.Matches(network.ConnectionEpoch, network.SceneSessionId, target.EntityId, target.SpawnGeneration.Value, revision)
            && AliveInCombatStore(target);
    }

    private bool AliveInCombatStore(CombatTargetSelection target)
    {
        if (combatState == null || !combatState.TryGetState("monster", target.EntityId, out CombatStateData state)) return true;
        return (!target.SpawnGeneration.HasValue || state.SpawnGeneration == target.SpawnGeneration.Value)
            && state.Hp > 0 && string.Equals(state.LifeState, "Alive", StringComparison.OrdinalIgnoreCase);
    }

    private void HandleResult(string json)
    {
        if (!session.Active) return;
        if (!CurrentContext(out var network, out var target, out long revision)) { ClosePanel(); return; }
        MonsterInspectResponse response;
        try { response = JsonUtility.FromJson<MonsterInspectResponse>(json); }
        catch (ArgumentException) { ClosePanel(); GameNoticeService.Show("怪物详情数据无效，请重试。"); return; }
        var result = session.Receive(response, network.ConnectionEpoch, network.SceneSessionId, target.EntityId,
            target.SpawnGeneration.Value, revision, Time.realtimeSinceStartupAsDouble, out string message);
        if (result == InspectionReply.Ignored) return;
        if (result == InspectionReply.Failed) { ClosePanel(); GameNoticeService.Show(message); return; }
        Render(response);
    }

    private void Render(MonsterInspectResponse response)
    {
        // Information only: never merge this response into monster HP or lifecycle stores.
        monsterName.text = response.monster.name;
        attributesText.text = MonsterInspectionSession.FormatAttributes(response.monster);
        dropsText.text = string.IsNullOrEmpty(response.dropDescription) ? "暂未填写掉落说明" : response.dropDescription;
        Arrange();
    }

    private void HandleTransportError(string json)
    {
        if (!session.Pending || !CurrentContext(out _, out _, out _)) return;
        GameSessionTransportError error;
        try { error = JsonUtility.FromJson<GameSessionTransportError>(json); } catch (ArgumentException) { return; }
        if (error == null || error.requestMsgId != "monster_inspect") return;
        // Legacy errors have no query sequence. Handle only connection/feature-wide failures.
        if (error.errorCode == "not_authenticated" || (error.errorCode ?? "").IndexOf("unknown", StringComparison.OrdinalIgnoreCase) >= 0)
        { ClosePanel(); GameNoticeService.Show("服务端尚未开放怪物探查，或当前游戏会话已失效。"); }
    }

    private void HandleCombatState(CombatEntityKey key, CombatStateData state)
    {
        if (session.Active && session.Request != null && key.EntityType == "monster"
            && key.EntityId == session.Request.monsterInstanceId && !CurrentContext(out _, out _, out _)) ClosePanel();
    }

    private void EnsureServices()
    {
        if (dispatcher != NetMessageDispatcher.Instance)
        {
            ClosePanel(); RemoveDispatcher(); dispatcher = NetMessageDispatcher.Instance;
            if (dispatcher != null)
            {
                dispatcher.Register("monster_inspect_result", HandleResult);
                dispatcher.Register("error", HandleTransportError);
            }
        }
        if (combatState == null && Time.realtimeSinceStartupAsDouble >= nextServiceSearch)
        {
            nextServiceSearch = Time.realtimeSinceStartupAsDouble + .5;
            combatState = FindObjectOfType<CombatStateStore>();
            if (combatState != null) combatState.StateChanged += HandleCombatState;
        }
    }

    private void RemoveDispatcher()
    {
        if (dispatcher == null) return;
        dispatcher.Unregister("monster_inspect_result", HandleResult);
        dispatcher.Unregister("error", HandleTransportError);
        dispatcher = null;
    }

    private void ClosePanel()
    {
        session.Close();
        if (panelContent != null) panelContent.SetActive(false);
        if (monsterName != null) monsterName.text = "";
        if (attributesText != null) attributesText.text = "";
        if (dropsText != null) dropsText.text = "";
    }

    private static void ConfigureText(TMP_Text text)
    {
        if (text == null) return;
        text.richText = false;
        text.raycastTarget = false;
    }

    private static void ConfigureScroll(ScrollRect scroll)
    {
        if (scroll == null) return;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
    }

    private void OnRectTransformDimensionsChange()
    { if (panelContent != null && panelContent.activeInHierarchy) Arrange(); }

    private void Arrange()
    {
        if (arranging) return;
        arranging = true;
        try { Fit(attributesScroll, attributesText); Fit(dropsScroll, dropsText); }
        finally { arranging = false; }
    }

    private static void Fit(ScrollRect scroll, TMP_Text text)
    {
        if (scroll == null || scroll.content == null || scroll.viewport == null || text == null) return;
        text.enableWordWrapping = true;
        text.overflowMode = TextOverflowModes.Overflow;
        text.alignment = TextAlignmentOptions.TopLeft;
        float width = Mathf.Max(1, scroll.viewport.rect.width - 8);
        float height = Mathf.Max(1, text.GetPreferredValues(text.text, width, Mathf.Infinity).y);
        var content = scroll.content;
        content.anchorMin = new Vector2(0, 1); content.anchorMax = new Vector2(1, 1); content.pivot = new Vector2(.5f, 1);
        content.sizeDelta = new Vector2(0, Mathf.Max(scroll.viewport.rect.height, height + 8));
        content.anchoredPosition = Vector2.zero;
        var rect = text.rectTransform;
        rect.anchorMin = new Vector2(0, 1); rect.anchorMax = new Vector2(1, 1); rect.pivot = new Vector2(.5f, 1);
        rect.sizeDelta = new Vector2(-8, height); rect.anchoredPosition = new Vector2(0, -4);
        scroll.StopMovement(); scroll.verticalNormalizedPosition = 1;
    }
}
