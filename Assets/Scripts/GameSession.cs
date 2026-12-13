using System.Collections;
using System.Collections.Generic;
using Game.Alchemy.Runtime;
using Game.Forging.Protocol;
using Game.Forging.Runtime;
using Game.Chat.Transport;
using Game.CharacterPanel.Runtime;
using Game.CharacterPanel.Protocol;
using Game.Cultivation.Runtime;
using Game.Client.BattleSync;
using Game.Client.MapTraversal;
using Game.Inventory.Protocol.V2;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;
using Game.Client.SafeZone;
using Game.Client.Vfx;

public partial class GameSession : MonoBehaviour
{
    private const string SelectedCharacterIdKey = "selected_character_id";
    private const string SelectedCharacterDbIdKey = "selected_character_db_id";
    private const float AttackModeReplyTimeoutSeconds = 2f;

    [Header("Session")]
    [SerializeField] private float authSessionWaitTimeout = 10f;
    [SerializeField] private string sceneId = "world_001";
    [SerializeField] private bool startOnSceneLoad = true;

    [Header("Server Spawn")]
    [SerializeField] private float serverSpawnWaitTimeout = 3f;
    [SerializeField] private string exitSceneName = "SampleScene";

    [Header("Session Recovery")]
    [SerializeField, Min(0f)] private float worldRecoveryReconnectDelay = 0.25f;
    [SerializeField, Min(1f)] private float worldRecoveryTimeout = 30f;
    [SerializeField, Min(1f)] private float gateEnterWorldTimeout = 10f;
    [SerializeField, Min(1f)] private float mapTransferSnapshotTimeout = 20f;
    [SerializeField, Min(1f)] private float mapTraversalLoadTimeout = 60f;
    private readonly MapTraversalSession mapTraversal = new MapTraversalSession();
    private BattleSyncReadyContext? mapTraversalWaitingTransferReady;

    [Header("References")]
    [SerializeField] private NetworkManager networkManager;
    [SerializeField] private NetMessageDispatcher messageDispatcher;
    [SerializeField] private BattleSyncRuntime battleSyncRuntime;

    [Header("Scene References")]
    [FormerlySerializedAs("localPlayerMoveReporterObject")]
    [SerializeField] private GameObject localPlayerRootObject;
    [SerializeField] private GameObject entityManagerObject;

    [Header("Local Player Root")]
    [SerializeField] private string localPlayerRootName = "LocalPlayerRoot";
    [SerializeField] private Vector3 localPlayerControllerCenter = new Vector3(0f, 1f, 0f);
    [SerializeField] private float localPlayerControllerHeight = 2f;
    [SerializeField] private float localPlayerControllerRadius = 0.5f;
    [SerializeField] private float localPlayerControllerSlopeLimit = 45f;
    [SerializeField] private float localPlayerControllerStepOffset = 0.3f;
    [SerializeField] private float localPlayerControllerSkinWidth = 0.08f;
    [SerializeField] private float localPlayerControllerMinMoveDistance = 0.001f;

    [Header("Player Presentation")]
    [SerializeField, InspectorName("玩家公共表现配置")] private PlayerPresentationSettings playerPresentationSettings;

    [Header("Local Character Visuals")]
    [SerializeField] private Transform localCharacterVisualRoot;
    [SerializeField] private GameObject defaultLocalCharacterVisual;
    [SerializeField] private PlayerGroundRingEffect localGroundRingPrefab;
    [SerializeField] private LocalCharacterVisualSlot[] localCharacterVisualSlots =
    {
        new LocalCharacterVisualSlot("character_001"),
        new LocalCharacterVisualSlot("character_002"),
        new LocalCharacterVisualSlot("character_003"),
        new LocalCharacterVisualSlot("character_004"),
        new LocalCharacterVisualSlot("character_005"),
        new LocalCharacterVisualSlot("character_006")
    };

    private bool sessionStarted;
    private bool enterWorldConfirmed;
    private Coroutine enterWorldCoroutine;
    private Coroutine missingServerSpawnCoroutine;
    private Coroutine worldRecoveryCoroutine;
    private GameObject spawnedLocalCharacterVisual;
    private Transform localSkillReleasePoint;
    private float lastHeartbeatReplyTime;
    private long lastHeartbeatServerTime;
    private LocalPlayerInputController localPlayerInputController;
    private PredictedCharacterMotor predictedCharacterMotor;
    private LocalPlayerReconciler localPlayerReconciler;
    private LocalPlayerVisualSmoother localPlayerVisualSmoother;
    private LocalPlayerVisualGrounding localPlayerVisualGrounding;
    private PlayerGroundRingEffect localGroundRing;
    private PlayerOverheadPresenter localPlayerOverhead;
    private bool localPlayerDead;
    private long localCharacterDbId;
    private bool legacyWorldSnapshotRegistered;
    private bool battleSyncReadySubscribed;
    private bool battleSyncRepairRecoverySubscribed;
    private bool worldRecoveryPending;
    private bool worldHandoffInProgress;
    private bool mapTransferPaused;
    private bool inputWasEnabledForTransfer;
    private MapTransferCoordinator mapTransferCoordinator;
    private MapTransferResult pendingMapTransfer;
    private Coroutine mapTransferLoadCoroutine;
    private Coroutine mapTransferCompletionCoroutine;
    private AsyncOperationHandle<SceneInstance> mapTransferSceneOperation;
    private Scene mapTransferSourceScene;
    private float mapTransferSnapshotDeadline;
    private float worldRecoveryDeadline;
    private GateEntryCoordinator recoveryGate;
    private long lastWorldEnteredEpoch;
    private bool gameSessionAccepted;
    private int monsterSyncVersion;
    private bool returningToLogin;
    private string activeMapId;
    private long nextAttributeSnapshotSequence;
    private long pendingAttributeSnapshotSequence;
    private float lastAttributeSnapshotRequestAt = float.NegativeInfinity;
    private bool attributeRefreshQueued;
    private const float BreakthroughAttributeWaitSeconds = 0.5f;
    private float breakthroughAttributeRefreshAt = float.PositiveInfinity;
    private long breakthroughAttributeServerTime;
    private bool breakthroughAttributeRepairQueued;
    private long nextProgressionSnapshotSequence;
    private long pendingProgressionSnapshotSequence;
    private float lastProgressionSnapshotRequestAt = float.NegativeInfinity;
    private bool progressionRefreshQueued;
    private bool breakthroughProgressionRefreshQueued;
    private long manaUpdateVersion;
    private long progressionRequestManaVersion;
    private int currentLocalMp = -1;
    private int maxLocalMp;
    private long manaServerTime;
    private long manaCombatRevision = -1;
    private long nextAttackModeRequestSequence;
    private long defaultAttackModeConnectionEpoch;
    private PlayerMovementSettings playerMovementSettings;
    private long playerMovementSettingsConnectionEpoch;
    private string defaultAttackModeSceneSessionId;
    private AttackModeSetRequest pendingDefaultAttackMode;
    private float defaultAttackModeReplyDeadline;
    private bool defaultAttackModeRetried;

    public float LastHeartbeatReplyTime => lastHeartbeatReplyTime;
    public long LastHeartbeatServerTime => lastHeartbeatServerTime;
    public long LocalCharacterDbId => localCharacterDbId;
    public string LocalNickname { get; private set; } = string.Empty;
    public string EquipmentOperationSessionId { get; private set; } = string.Empty;
    public string WorldDropOperationSessionId { get; private set; } = string.Empty;
    public string ItemUseOperationSessionId { get; private set; } = string.Empty;
    public string QuickbarOperationSessionId { get; private set; } = string.Empty;
    public int QuickbarSlotCount { get; private set; }
    public int QuickbarProtocolVersion { get; private set; }
    public string PlayerTradeOperationSessionId { get; private set; } = string.Empty;
    public string JingjieOperationSessionId { get; private set; } = string.Empty;
    public string CultivationOperationSessionId { get; private set; } = string.Empty;
    public string AlchemyOperationSessionId { get; private set; } = string.Empty;
    public int ForgingProtocolVersion { get; private set; }
    public string ForgingOperationSessionId { get; private set; } = string.Empty;
    public bool IsWorldReady => sessionStarted && gameSessionAccepted
        && enterWorldConfirmed && !returningToLogin;
    internal bool IsReturningToLogin => returningToLogin;
    internal bool IsLocalPlayerDead => localPlayerDead;
    internal bool IsLocalPlayerMovingHorizontally => predictedCharacterMotor != null
        && predictedCharacterMotor.IsMovingHorizontally;
    internal bool IsSettingDefaultAttackMode => pendingDefaultAttackMode != null && IsCurrentAttackModeSession();
    internal BattleSyncRuntime BattleSync => battleSyncRuntime;
    public string SceneSessionId => networkManager == null ? null
        : networkManager.SceneSessionId;
    internal bool TryGetMonsterBasicAttackSettings(out float edgeRange, out float playerRadius)
    {
        edgeRange = 0f;
        playerRadius = 0f;
        PlayerMovementSettings settings = playerMovementSettings;
        if (settings == null || !IsWorldReady || networkManager == null || !networkManager.IsConnected
            || networkManager.ConnectionEpoch != playerMovementSettingsConnectionEpoch
            || !(settings.playerMonsterBasicAttackEdgeRange > 0f)
            || float.IsInfinity(settings.playerMonsterBasicAttackEdgeRange)
            || !(settings.playerRadius > 0f) || float.IsInfinity(settings.playerRadius))
            return false;
        edgeRange = settings.playerMonsterBasicAttackEdgeRange;
        playerRadius = settings.playerRadius;
        return true;
    }

    public bool IsCurrentMap(string worldSceneId, string mapId) => IsWorldReady
        && string.Equals(sceneId, worldSceneId, System.StringComparison.Ordinal)
        && string.Equals(activeMapId, mapId, System.StringComparison.Ordinal);
    internal bool TryGetMinimapPose(out string worldSceneId, out string mapId,
        out Vector2 positionXZ, out float yaw, bool allowPendingTransfer = true)
    {
        worldSceneId = null;
        mapId = null;
        positionXZ = default;
        yaw = 0f;
        bool preparingTransfer = allowPendingTransfer && pendingMapTransfer != null
            && sceneId == pendingMapTransfer.sceneId && activeMapId == pendingMapTransfer.mapId
            && IsMapTraversalReady(sceneId, activeMapId);
        if ((!IsWorldReady && !preparingTransfer) || worldRecoveryPending
            || (mapTransferPaused && !preparingTransfer)
            || WorldEntryLoadingView.ActiveWorldEntry != null
            || string.IsNullOrEmpty(activeMapId)
            || localPlayerRootObject == null || !localPlayerRootObject.activeInHierarchy)
            return false;

        Transform player = localPlayerRootObject.transform;
        Vector3 position = player.position;
        worldSceneId = sceneId;
        mapId = activeMapId;
        positionXZ = new Vector2(position.x, position.z);
        yaw = player.eulerAngles.y;
        return true;
    }

    public MapTraversalQuery CurrentMapTraversal => IsWorldReady && mapTraversal.IsReady(sceneId, activeMapId)
        ? mapTraversal.Current : null;
    internal bool IsMapTraversalReady(string worldSceneId, string mapId) => mapTraversal.IsReady(worldSceneId, mapId);
    internal bool IsMapTraversalPrepared(string worldSceneId, string mapId) => mapTraversal.IsPrepared(worldSceneId, mapId);
    internal bool CommitMapTraversal(string worldSceneId, string mapId) => mapTraversal.Commit(worldSceneId, mapId);

    internal IEnumerator PrepareMapTraversal(string worldSceneId, string mapId, long epoch, System.Func<bool> extraValid = null)
    {
        NetworkManager owner = NetworkManager.Instance;
        yield return mapTraversal.Prepare(worldSceneId, mapId,
            () => this != null && !returningToLogin && owner != null && NetworkManager.Instance == owner
                && owner.IsConnected && owner.ConnectionEpoch == epoch && (extraValid == null || extraValid()),
            mapTraversalLoadTimeout);
    }
    public bool PvpEnabled { get; private set; }
    private MapTransferSafeZone activeSafeZone;
    internal bool CanCycleToPlayer(Vector3 from, Vector3 target) => PvpEnabled
        && (activeSafeZone == null || (!activeSafeZone.Contains(from.x, from.z)
            && !activeSafeZone.Contains(target.x, target.z)));
    public int LocalEnterWorldHp { get; private set; } = -1;
    public int LocalEnterWorldMaxHp { get; private set; }
    public long LocalEnterWorldCombatRevision { get; private set; } = -1;
    public AttributeSnapshotResult LocalAttributeSnapshot { get; private set; }
    public ProgressionSnapshotResult LocalProgressionSnapshot { get; private set; }
    public long CurrentClientTick => localPlayerInputController == null
        ? 1L
        : localPlayerInputController.CurrentClientTick;

    public event System.Action LocalRespawnControlReceived;
    public event System.Action<long, long> LocalWorldEntered;
    public event System.Action<AttributeSnapshotResult> LocalAttributeSnapshotChanged;
    public event System.Action<ProgressionSnapshotResult> LocalProgressionSnapshotChanged;
    public event System.Action LocalManaChanged;

    public void Logout()
    {
        if (returningToLogin || (AuthSession.Instance != null && AuthSession.Instance.IsLoggingOut)) return;
        StopWorldRecovery();
        StopEnterWorldWhenReady();
        StopLocalPlayerInput();
        AuthSession auth = AuthSession.Instance;
        if (auth == null) ReturnToLogin("logout");
        else auth.LogoutGameSession(() => ReturnToLogin("logout"));
    }

    internal bool ReturnToCharacterSelect()
    {
        AuthSession auth = AuthSession.Instance;
        if (returningToLogin || (auth != null && auth.IsLoggingOut)) return false;

        StopWorldRecovery();
        StopEnterWorldWhenReady();
        StopLocalPlayerInput();
        if (auth == null)
        {
            ReturnToLogin("return_to_character_select", false, "游戏会话已失效，请重新登录。");
            return true;
        }

        auth.ReturnToCharacterSelect(result =>
        {
            if (result != null && result.success)
            {
                ReturnToLogin("return_to_character_select", true, null);
                return;
            }

            string message = result?.errorCode == "token_invalid_or_expired"
                ? "游戏会话已失效，请重新登录。"
                : "暂时无法返回角色选择，请重新登录。";
            ReturnToLogin("return_to_character_select", false, message);
        });
        return true;
    }

    internal bool QuitGame()
    {
        AuthSession auth = AuthSession.Instance;
        if (returningToLogin || (auth != null && auth.IsLoggingOut)) return false;

        returningToLogin = true;
        StopWorldRecovery();
        StopEnterWorldWhenReady();
        StopLocalPlayerInput();
        if (auth != null) auth.QuitGame();
        else AuthSession.CloseGame();
        return true;
    }

    private void HandleGameSessionEnded(string reason)
    {
        GateEntryHandoff.SetFailure(AuthSession.GameSessionEndedMessage(reason));
        ReturnToLogin(reason);
    }

    public void ReturnToLogin(string reason) => ReturnToLogin(reason, false, null);

    private void ReturnToLogin(string reason, bool keepLoginSession, string exitFailure)
    {
        if (returningToLogin) return;
        returningToLogin = true;
        playerMovementSettings = null;
        mapTraversal.Dispose();
        WorldEntryLoadingView entryView = WorldEntryLoadingView.ActiveWorldEntry;
        LocalNickname = string.Empty;
        EquipmentOperationSessionId = string.Empty;
        WorldDropOperationSessionId = string.Empty;
        ItemUseOperationSessionId = string.Empty;
        QuickbarOperationSessionId = string.Empty;
        QuickbarSlotCount = 0;
        QuickbarProtocolVersion = 0;
        PlayerTradeOperationSessionId = string.Empty;
        JingjieOperationSessionId = string.Empty;
        JingjieBreakthroughRuntime.Instance?.SuspendSession(this);
        RefiningSessionRuntime.Instance?.SuspendSession(this);
        CultivationOperationSessionId = string.Empty;
        CultivationSessionRuntime.Instance?.SuspendSession(this);
        AlchemyOperationSessionId = string.Empty;
        AlchemySessionRuntime.Instance?.SuspendSession(this);
        ForgingProtocolVersion = 0;
        ForgingOperationSessionId = string.Empty;
        锻造会话运行时.Instance?.SuspendSession(this);
        Game.PlayerTrade.Protocol.PlayerTradeRequestSequence.Suspend();
        LocalEnterWorldHp = -1;
        LocalEnterWorldMaxHp = 0;
        LocalEnterWorldCombatRevision = -1;
        ResetAttributeSnapshot();
        ResetProgressionSnapshot();
        ResetSkillSnapshot();
        GateEntryHandoff.Clear();
        NetMessageDispatcher activeDispatcher = NetMessageDispatcher.Instance != null
            ? NetMessageDispatcher.Instance : messageDispatcher;
        activeDispatcher?.ClearDeferredWorldMessages();
        AuthSession auth = AuthSession.Instance;
        bool sessionRejected = reason == "game_session_rejected"
            || reason == "game_session_missing_or_expired"
            || AuthSession.IsTerminalGameSessionReason(reason);
        if (!keepLoginSession && exitFailure == null && entryView != null && !sessionRejected
            && auth != null && auth.HasValidGameSession
            && long.TryParse(PlayerPrefs.GetString(SelectedCharacterDbIdKey, ""), out long retryCharacterDbId)
            && retryCharacterDbId > 0
            && !string.IsNullOrWhiteSpace(PlayerPrefs.GetString(SelectedCharacterIdKey, "")))
        {
            GateEntryHandoff.AllowCharacterRetry(retryCharacterDbId);
        }
        else
        {
            if (!keepLoginSession) auth?.ClearSession();
            PlayerPrefs.DeleteKey(SelectedCharacterIdKey);
            PlayerPrefs.DeleteKey(SelectedCharacterDbIdKey);
            PlayerPrefs.Save();
            if (keepLoginSession || exitFailure != null)
                GateEntryHandoff.SetFailure(exitFailure);
            else if (entryView != null && sessionRejected)
                GateEntryHandoff.SetFailure(AuthSession.GameSessionEndedMessage(reason));
        }
        Debug.Log("Returning to login scene. reason=" + (reason ?? string.Empty));
        StopWorldRecovery();
        pendingMapTransfer = null;
        CancelMapTransferLoad();
        StopLocalPlayerInput();
        mapTransferPaused = false;
        StopEnterWorldWhenReady();
        StopMissingServerSpawnTimeout();

        NetworkManager activeNetwork = NetworkManager.Instance != null
            ? NetworkManager.Instance : networkManager;
        activeNetwork?.Disconnect();

        string loginScene = string.IsNullOrWhiteSpace(exitSceneName)
            ? RemoteGameContent.LoginSceneName : exitSceneName;
        if (entryView != null)
            entryView.ReturnToLoginScene(loginScene);
        else
            RemoteGameContent.LoadSceneOrLog(loginScene);
    }

    public void RecoverWorldSession(string reason)
    {
        if (!sessionStarted || worldRecoveryPending || returningToLogin
            || (AuthSession.Instance != null && AuthSession.Instance.IsLoggingOut))
            return;
        if (AuthSession.Instance == null || !AuthSession.Instance.HasValidGameSession)
        {
            ReturnToLogin("game_session_missing_or_expired");
            return;
        }

        ResolveReferences();
        if (networkManager == null)
        {
            Debug.LogError("World session recovery failed: NetworkManager is missing.");
            ReturnToLogin(reason);
            return;
        }

        BeginWorldRecovery(reason);
        worldRecoveryCoroutine = StartCoroutine(RecoverWorldSessionCoroutine());
    }

    private void BeginWorldRecovery(string reason)
    {
        mapTransferCoordinator?.NotifyWorldRecovery(reason == "map_transfer_snapshots_incomplete"
            ? "地图准备超时，玩家、怪物、场景或小地图尚未就绪，正在重新连接" : null);
        Debug.LogWarning("Recovering world session with a new connection. reason="
            + (reason ?? string.Empty));
        Game.UI.Notice.GameNoticeService.Show("正在重新连接，请稍后。");
        worldRecoveryPending = true;
        pendingMapTransfer = null;
        mapTransferSnapshotDeadline = 0f;
        CancelMapTransferLoad();
        messageDispatcher?.ClearDeferredWorldMessages();
        mapTransferPaused = false;
        inputWasEnabledForTransfer = false;
        worldRecoveryDeadline = Time.realtimeSinceStartup + 50f;
        gameSessionAccepted = false;
        playerMovementSettings = null;
        enterWorldConfirmed = false;
        localCharacterDbId = 0;
        LocalNickname = string.Empty;
        EquipmentOperationSessionId = string.Empty;
        WorldDropOperationSessionId = string.Empty;
        ItemUseOperationSessionId = string.Empty;
        QuickbarOperationSessionId = string.Empty;
        QuickbarSlotCount = 0;
        QuickbarProtocolVersion = 0;
        PlayerTradeOperationSessionId = string.Empty;
        JingjieOperationSessionId = string.Empty;
        JingjieBreakthroughRuntime.Instance?.SuspendSession(this);
        RefiningSessionRuntime.Instance?.SuspendSession(this);
        CultivationOperationSessionId = string.Empty;
        CultivationSessionRuntime.Instance?.SuspendSession(this);
        AlchemyOperationSessionId = string.Empty;
        AlchemySessionRuntime.Instance?.SuspendSession(this);
        ForgingProtocolVersion = 0;
        ForgingOperationSessionId = string.Empty;
        锻造会话运行时.Instance?.SuspendSession(this);
        Game.PlayerTrade.Protocol.PlayerTradeRequestSequence.Suspend();
        LocalEnterWorldHp = -1;
        LocalEnterWorldMaxHp = 0;
        LocalEnterWorldCombatRevision = -1;
        ResetAttributeSnapshot();
        ResetProgressionSnapshot();
        ResetSkillSnapshot();
        ClearLocalPlayerProvider();
        StopLocalPlayerInput();
        StopEnterWorldWhenReady();
        StopMissingServerSpawnTimeout();
        messageDispatcher?.ClearDeferredWorldMessages();
    }

    private IEnumerator RecoverWorldSessionCoroutine()
    {
        networkManager.Disconnect();
        yield return null;

        float delay = Mathf.Max(0f, worldRecoveryReconnectDelay);
        if (delay > 0f)
        {
            yield return new WaitForSecondsRealtime(delay);
        }

        worldRecoveryCoroutine = null;
        if (!sessionStarted || !worldRecoveryPending || returningToLogin
            || (AuthSession.Instance != null && AuthSession.Instance.IsLoggingOut))
        {
            yield break;
        }

        networkManager.Connect();
    }

    private void BeginRecoveryGate()
    {
        if (!worldRecoveryPending || recoveryGate != null || !sessionStarted)
            return;

        string characterId = PlayerPrefs.GetString(SelectedCharacterIdKey, "");
        string selectedDbId = PlayerPrefs.GetString(SelectedCharacterDbIdKey, "");
        if (messageDispatcher == null || !long.TryParse(selectedDbId, out long characterDbId)
            || characterDbId <= 0 || string.IsNullOrWhiteSpace(characterId))
        {
            HandleRecoveryFailed("Selected character is missing. Please log in again.");
            return;
        }

        recoveryGate = new GateEntryCoordinator(networkManager, messageDispatcher,
            characterDbId, characterId, worldRecoveryDeadline - Time.realtimeSinceStartup,
            HandleRecoveryAccepted, HandleRecoveryFailed, retryConnectionLoss: true,
            responseTimeout: gateEnterWorldTimeout);
        recoveryGate.Begin();
        if (worldRecoveryPending && networkManager.IsConnected)
            battleSyncRuntime?.NotifyEnterWorldSent(networkManager.ConnectionEpoch);
    }

    private void HandleRecoveryAccepted()
    {
        if (!worldRecoveryPending || returningToLogin) return;

        string selectedDbId = PlayerPrefs.GetString(SelectedCharacterDbIdKey, "");
        long epoch = networkManager.ConnectionEpoch;
        if (!long.TryParse(selectedDbId, out long characterDbId)
            || !networkManager.IsConnected || messageDispatcher == null
            || messageDispatcher.HasDeferredWorldOverflow
            || !GateEntryHandoff.TryGetDestination(epoch, characterDbId,
                out string serverSceneId, out string serverMapId)
            || !WorldMapSceneCatalog.TryGetAddress(serverSceneId, serverMapId, out _))
        {
            HandleRecoveryFailed("Gate world destination was lost. Please log in again.");
            return;
        }

        if (string.Equals(sceneId, serverSceneId, System.StringComparison.Ordinal)
            && string.Equals(activeMapId, serverMapId, System.StringComparison.Ordinal))
        {
            recoveryGate?.Dispose();
            recoveryGate = null;
            if (!GateEntryHandoff.TryTake(epoch, characterDbId, sceneId, activeMapId,
                    out string acceptedResult))
            {
                HandleRecoveryFailed("Gate session changed during recovery. Please log in again.");
                return;
            }

            worldRecoveryPending = false;
            HandleEnterWorldResult(acceptedResult);
            if (!gameSessionAccepted || localCharacterDbId != characterDbId
                || returningToLogin)
            {
                messageDispatcher.ClearDeferredWorldMessages();
                if (!returningToLogin)
                    HandleRecoveryFailed("Gate recovery was rejected. Please log in again.");
                return;
            }

            messageDispatcher.ReplayDeferredWorldMessages();
            if (!IsMapTraversalReady(sceneId, activeMapId))
                StartCoroutine(PrepareRecoveredMapTraversal(sceneId, activeMapId, epoch));
            return;
        }

        worldHandoffInProgress = true;
        worldRecoveryDeadline = Time.realtimeSinceStartup + Mathf.Max(1f, worldRecoveryTimeout);
        StartCoroutine(LoadRecoveredWorldShell());
    }

    private IEnumerator LoadRecoveredWorldShell()
    {
        AsyncOperationHandle<SceneInstance> operation;
        try
        {
            operation = RemoteGameContent.LoadSceneAsync(RemoteGameContent.WorldSceneName);
        }
        catch (System.Exception error)
        {
            Debug.LogError("Recovered world shell load failed: " + error);
            HandleRecoveryFailed("World resources failed to load. Please update game resources.");
            yield break;
        }

        yield return operation;
        if (operation.Status != AsyncOperationStatus.Succeeded)
        {
            Debug.LogError("Recovered world shell load failed: " + operation.OperationException);
            if (operation.IsValid()) Addressables.Release(operation);
            HandleRecoveryFailed("World resources failed to load. Please update game resources.");
        }
    }

    private IEnumerator PrepareRecoveredMapTraversal(string recoveredSceneId, string recoveredMapId, long epoch)
    {
        yield return PrepareMapTraversal(recoveredSceneId, recoveredMapId, epoch);
        if (this == null || returningToLogin || networkManager == null || !networkManager.IsConnected
            || networkManager.ConnectionEpoch != epoch || sceneId != recoveredSceneId || activeMapId != recoveredMapId)
            yield break;
        if (!CommitMapTraversal(recoveredSceneId, recoveredMapId))
        {
            HandleRecoveryFailed("地图资源准备失败，请更新游戏资源后重试。");
            yield break;
        }
        StartLocalPlayerInput();
    }

    private void HandleRecoveryFailed(string message)
    {
        if (!sessionStarted || returningToLogin) return;
        Debug.LogError("World session recovery failed: " + message);
        GateEntryHandoff.SetFailure(message);
        ReturnToLogin("world_recovery_failed");
    }

    private void Start()
    {
        if (startOnSceneLoad)
            StartSession();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        GrassRenderDiagnostics.LogWorld();
#endif
    }

    private void Update()
    {
        if (AuthSession.Instance != null && AuthSession.Instance.IsLoggingOut) return;
        if (gameSessionAccepted && !worldRecoveryPending && !returningToLogin
            && networkManager != null && networkManager.HasHeartbeatReplyTimedOut)
        {
            RecoverWorldSession("heartbeat_response_timeout");
            return;
        }
        if (worldRecoveryPending && !returningToLogin)
        {
            if (Time.realtimeSinceStartup >= worldRecoveryDeadline)
            {
                HandleRecoveryFailed(recoveryGate?.LastRetryReason == "character_departure_pending"
                    ? "角色存档暂未完成，请稍后重试。"
                    : "重新连接超时，请重新登录。");
                return;
            }
            recoveryGate?.CheckTimeout();
        }
        if (pendingMapTransfer != null && mapTransferSnapshotDeadline > 0f
            && Time.realtimeSinceStartup >= mapTransferSnapshotDeadline)
        {
            RecoverWorldSession("map_transfer_snapshots_incomplete");
            return;
        }
        FlushSnapshotRefreshes();
        RetryTimedOutSkillLearn();
        UpdateSkillBarSave();
        UpdateDefaultAttackMode();
    }

    private void LateUpdate()
    {
        bool showLocalOverhead = IsWorldReady && !mapTransferPaused;
        if (localPlayerOverhead != null && localPlayerOverhead.gameObject.activeSelf != showLocalOverhead)
            localPlayerOverhead.gameObject.SetActive(showLocalOverhead);
        if (localGroundRing != null)
            localGroundRing.enabled = IsWorldReady && !mapTransferPaused && !localPlayerDead;
    }

    private void OnDisable()
    {
        if (localPlayerOverhead != null)
            localPlayerOverhead.gameObject.SetActive(false);
        if (localGroundRing != null)
            localGroundRing.enabled = false;
    }

    private void OnDestroy()
    {
        mapTraversal.Dispose();
        if (localGroundRing != null)
            Destroy(localGroundRing.gameObject);
        if (localPlayerOverhead != null)
            Destroy(localPlayerOverhead.gameObject);
        StopSession(false);
    }

    public void StartSession()
    {
        if (sessionStarted)
        {
            return;
        }

        if (GateEntryHandoff.RequiresHandoff)
        {
            NetworkManager gateNetwork = NetworkManager.Instance;
            string savedCharacterDbId = PlayerPrefs.GetString(SelectedCharacterDbIdKey, "");
            if (gateNetwork == null || !gateNetwork.IsConnected
                || !long.TryParse(savedCharacterDbId, out long selectedCharacterDbId)
                || !GateEntryHandoff.TryGetDestination(gateNetwork.ConnectionEpoch,
                    selectedCharacterDbId, out string serverSceneId, out string serverMapId)
                || !WorldMapSceneCatalog.TryGetAddress(serverSceneId, serverMapId, out _))
            {
                GateEntryHandoff.SetFailure("Gate world destination was lost. Please log in again.");
                ReturnToLogin("map_handoff_invalid");
                return;
            }

            sceneId = serverSceneId;
            activeMapId = serverMapId;
        }

        sessionStarted = true;
        enterWorldConfirmed = false;
        LocalNickname = string.Empty;
        EquipmentOperationSessionId = string.Empty;
        WorldDropOperationSessionId = string.Empty;
        ItemUseOperationSessionId = string.Empty;
        QuickbarOperationSessionId = string.Empty;
        QuickbarSlotCount = 0;
        QuickbarProtocolVersion = 0;
        PlayerTradeOperationSessionId = string.Empty;
        JingjieOperationSessionId = string.Empty;
        JingjieBreakthroughRuntime.Instance?.SuspendSession(this);
        RefiningSessionRuntime.Instance?.SuspendSession(this);
        CultivationOperationSessionId = string.Empty;
        CultivationSessionRuntime.Instance?.SuspendSession(this);
        AlchemyOperationSessionId = string.Empty;
        AlchemySessionRuntime.Instance?.SuspendSession(this);
        ForgingProtocolVersion = 0;
        ForgingOperationSessionId = string.Empty;
        锻造会话运行时.Instance?.SuspendSession(this);
        Game.PlayerTrade.Protocol.PlayerTradeRequestSequence.Suspend();
        LocalEnterWorldHp = -1;
        LocalEnterWorldMaxHp = 0;
        LocalEnterWorldCombatRevision = -1;
        ResetAttributeSnapshot();
        ResetProgressionSnapshot();

        ResolveReferences();

        if (networkManager != null && messageDispatcher != null)
        {
            JingjieBreakthroughRuntime.Ensure(networkManager, this);
            RefiningSessionRuntime.Ensure(networkManager, this);
            CultivationSessionRuntime.Ensure(networkManager, this);
            AlchemySessionRuntime.Ensure(networkManager, this);
            锻造会话运行时.Ensure(networkManager, this);
            Game.Friend.Runtime.FriendSessionRuntime
                .Ensure(networkManager, messageDispatcher, this);
            WorldChatTransportInbox inbox =
                WorldChatTransportInbox.Ensure(networkManager, messageDispatcher);
            if (!GateEntryHandoff.RequiresHandoff)
            {
                inbox.PrepareEnterWorld();
                Game.Chat.Runtime.WorldChatSessionRuntime
                    .Ensure(networkManager, inbox).BeginSession();
            }
            else
            {
                Game.Chat.Runtime.WorldChatSessionRuntime.Ensure(networkManager, inbox);
            }
        }

        if (battleSyncRuntime != null)
        {
            battleSyncRuntime.Initialize();
            if (battleSyncRuntime.OwnsSnapshotRouting && !battleSyncReadySubscribed)
            {
                battleSyncRuntime.Ready += HandleBattleSyncReady;
                battleSyncReadySubscribed = true;
            }
            if (battleSyncRuntime.OwnsSnapshotRouting && !battleSyncRepairRecoverySubscribed)
            {
                battleSyncRuntime.RepairRecoveryRequired += HandleBattleSyncRepairRecoveryRequired;
                battleSyncRepairRecoverySubscribed = true;
            }
        }

        RegisterMessages();
        mapTransferCoordinator = GetComponent<MapTransferCoordinator>();
        if (mapTransferCoordinator == null)
            mapTransferCoordinator = gameObject.AddComponent<MapTransferCoordinator>();
        mapTransferCoordinator.Initialize(this);
        if (!TryGetComponent(out MapTeleporterInteraction teleporterInteraction))
            teleporterInteraction = gameObject.AddComponent<MapTeleporterInteraction>();
        teleporterInteraction.Initialize(this);
        if (battleSyncRuntime != null && battleSyncRuntime.OwnsSnapshotRouting
            && messageDispatcher != null)
            mapTransferCoordinator.SetCommitHandler(HandleMapTransferCommitted);

        if (networkManager == null)
        {
            Debug.LogError("GameSession start failed: NetworkManager is missing.");
            return;
        }

        networkManager.OnConnected += HandleNetworkConnected;
        networkManager.OnDisconnected += HandleNetworkDisconnected;
        if (AuthSession.Instance != null) AuthSession.Instance.GameSessionEnded += HandleGameSessionEnded;

        if (GateEntryHandoff.RequiresHandoff)
        {
            string savedCharacterDbId = PlayerPrefs.GetString(SelectedCharacterDbIdKey, "");
            if (!long.TryParse(savedCharacterDbId, out long selectedCharacterDbId)
                || !networkManager.IsConnected
                || messageDispatcher == null || messageDispatcher.HasDeferredWorldOverflow
                || !GateEntryHandoff.TryTake(networkManager.ConnectionEpoch,
                    selectedCharacterDbId, sceneId, activeMapId, out string acceptedResult))
            {
                GateEntryHandoff.SetFailure(
                    "Gate session was lost while loading. Please log in again.");
                GateEntryHandoff.Clear();
                messageDispatcher?.ClearDeferredWorldMessages();
                ReturnToLogin("gate_entry_handoff_invalid");
                return;
            }

            battleSyncRuntime?.NotifyEnterWorldSent(networkManager.ConnectionEpoch);
            HandleEnterWorldResult(acceptedResult);
            if (!gameSessionAccepted || returningToLogin)
            {
                messageDispatcher?.ClearDeferredWorldMessages();
                ReturnToLogin("gate_entry_handoff_rejected");
                return;
            }

            messageDispatcher?.ReplayDeferredWorldMessages();
            return;
        }

        if (networkManager.IsConnected)
        {
            StartEnterWorldWhenReady();
        }
        else
        {
            networkManager.Connect();
        }
    }

    public void StopSession()
    {
        StopSession(true);
    }

    private void StopSession(bool restoreLegacyRouting)
    {
        if (!sessionStarted)
        {
            return;
        }

        sessionStarted = false;
        playerMovementSettings = null;
        mapTraversal.Dispose();
        pendingDefaultAttackMode = null;
        defaultAttackModeSceneSessionId = null;
        mapTransferPaused = false;
        pendingMapTransfer = null;
        mapTransferSnapshotDeadline = 0f;
        CancelMapTransferLoad();
        if (mapTransferCoordinator != null)
        {
            mapTransferCoordinator.Shutdown();
            Destroy(mapTransferCoordinator);
            mapTransferCoordinator = null;
        }
        activeMapId = null;
        Game.Friend.Runtime.FriendSessionRuntime.Instance?.DetachSession(this);
        enterWorldConfirmed = false;
        LocalNickname = string.Empty;
        EquipmentOperationSessionId = string.Empty;
        WorldDropOperationSessionId = string.Empty;
        ItemUseOperationSessionId = string.Empty;
        QuickbarOperationSessionId = string.Empty;
        QuickbarSlotCount = 0;
        QuickbarProtocolVersion = 0;
        PlayerTradeOperationSessionId = string.Empty;
        JingjieOperationSessionId = string.Empty;
        JingjieBreakthroughRuntime.Instance?.SuspendSession(this);
        RefiningSessionRuntime.Instance?.SuspendSession(this);
        CultivationOperationSessionId = string.Empty;
        CultivationSessionRuntime.Instance?.SuspendSession(this);
        AlchemyOperationSessionId = string.Empty;
        AlchemySessionRuntime.Instance?.SuspendSession(this);
        ForgingProtocolVersion = 0;
        ForgingOperationSessionId = string.Empty;
        锻造会话运行时.Instance?.SuspendSession(this);
        Game.PlayerTrade.Protocol.PlayerTradeRequestSequence.Suspend();
        LocalEnterWorldHp = -1;
        LocalEnterWorldMaxHp = 0;
        LocalEnterWorldCombatRevision = -1;
        ResetAttributeSnapshot();
        ResetProgressionSnapshot();
        ResetSkillSnapshot();

        ClearLocalPlayerProvider();
        if (localPlayerRootObject != null && localPlayerRootObject.TryGetComponent(out PlayerEffectPresenter effects))
            effects.ClearBinding();
        StopLocalPlayerInput();
        StopEnterWorldWhenReady();
        StopMissingServerSpawnTimeout();
        StopWorldRecovery();
        if (!worldHandoffInProgress) SendLeaveWorld();
        UnregisterMessages();

        if (networkManager != null)
        {
            networkManager.OnConnected -= HandleNetworkConnected;
            networkManager.OnDisconnected -= HandleNetworkDisconnected;
        }
        if (AuthSession.Instance != null) AuthSession.Instance.GameSessionEnded -= HandleGameSessionEnded;

        if (battleSyncRuntime != null)
        {
            if (battleSyncReadySubscribed)
            {
                battleSyncRuntime.Ready -= HandleBattleSyncReady;
                battleSyncReadySubscribed = false;
            }
            if (battleSyncRepairRecoverySubscribed)
            {
                battleSyncRuntime.RepairRecoveryRequired -= HandleBattleSyncRepairRecoveryRequired;
                battleSyncRepairRecoverySubscribed = false;
            }
            battleSyncRuntime.Shutdown(restoreLegacyRouting);
        }
    }

    private void ResolveReferences()
    {
        if (battleSyncRuntime == null)
        {
            battleSyncRuntime = FindObjectOfType<BattleSyncRuntime>(true);
            if (battleSyncRuntime == null)
            {
                battleSyncRuntime = gameObject.AddComponent<BattleSyncRuntime>();
            }
        }

        if (NetworkManager.Instance != null)
        {
            networkManager = NetworkManager.Instance;
        }

        if (NetMessageDispatcher.Instance != null)
        {
            messageDispatcher = NetMessageDispatcher.Instance;
        }

        if (entityManagerObject == null)
        {
            EntityManager entityManager = FindObjectOfType<EntityManager>();
            if (entityManager != null)
            {
                entityManagerObject = entityManager.gameObject;
            }
        }
    }

    private void RegisterMessages()
    {
        ResolveReferences();

        if (messageDispatcher == null)
        {
            Debug.LogError("GameSession register failed: NetMessageDispatcher is missing.");
            return;
        }

        messageDispatcher.Register("enter_world_result", HandleEnterWorldResult);
        messageDispatcher.Register("error", HandleEnterWorldProtocolError);
        RegisterMeditationMessages();
        messageDispatcher.Register("attribute_snapshot_result", HandleAttributeSnapshotResult);
        messageDispatcher.Register("progression_snapshot_result", HandleProgressionSnapshotResult);
        messageDispatcher.Register("skill_snapshot_result", HandleSkillSnapshotResult);
        messageDispatcher.Register("skill_learn_result", HandleSkillLearnResult);
        messageDispatcher.Register("skill_bar_save_result", HandleSkillBarSaveResult);
        messageDispatcher.Register("skill_progress_result", HandleSkillProgressResult);
        messageDispatcher.Register("attack_mode_result", HandleAttackModeResult);
        legacyWorldSnapshotRegistered = battleSyncRuntime == null || !battleSyncRuntime.OwnsSnapshotRouting;
        if (legacyWorldSnapshotRegistered) messageDispatcher.Register("world_snapshot", HandleWorldSnapshot);
        messageDispatcher.Register("player_authoritative_state", HandlePlayerAuthoritativeState);
        messageDispatcher.Register("movement_correction", HandleMovementCorrection);
        messageDispatcher.Register("movement_control_result", HandleMovementControlResult);
        messageDispatcher.Register("movement_control", HandleMovementControl);
        messageDispatcher.Register("heartbeat_result", HandleHeartbeatReply);
    }

    private void UnregisterMessages()
    {
        if (messageDispatcher == null)
        {
            return;
        }

        messageDispatcher.Unregister("enter_world_result", HandleEnterWorldResult);
        messageDispatcher.Unregister("error", HandleEnterWorldProtocolError);
        UnregisterMeditationMessages();
        messageDispatcher.Unregister("attribute_snapshot_result", HandleAttributeSnapshotResult);
        messageDispatcher.Unregister("progression_snapshot_result", HandleProgressionSnapshotResult);
        messageDispatcher.Unregister("skill_snapshot_result", HandleSkillSnapshotResult);
        messageDispatcher.Unregister("skill_learn_result", HandleSkillLearnResult);
        messageDispatcher.Unregister("skill_bar_save_result", HandleSkillBarSaveResult);
        messageDispatcher.Unregister("skill_progress_result", HandleSkillProgressResult);
        messageDispatcher.Unregister("attack_mode_result", HandleAttackModeResult);
        if (legacyWorldSnapshotRegistered)
        {
            messageDispatcher.Unregister("world_snapshot", HandleWorldSnapshot);
            legacyWorldSnapshotRegistered = false;
        }
        messageDispatcher.Unregister("player_authoritative_state", HandlePlayerAuthoritativeState);
        messageDispatcher.Unregister("movement_correction", HandleMovementCorrection);
        messageDispatcher.Unregister("movement_control_result", HandleMovementControlResult);
        messageDispatcher.Unregister("movement_control", HandleMovementControl);
        messageDispatcher.Unregister("heartbeat_result", HandleHeartbeatReply);
    }

    private void HandleNetworkConnected()
    {
        if (returningToLogin || (AuthSession.Instance != null && AuthSession.Instance.IsLoggingOut)) return;
        Debug.Log("GameSession network connected.");
        if (worldHandoffInProgress) return;
        if (worldRecoveryPending)
        {
            BeginRecoveryGate();
            return;
        }
        if (messageDispatcher != null)
        {
            WorldChatTransportInbox inbox =
                WorldChatTransportInbox.Ensure(networkManager, messageDispatcher);
            inbox.PrepareEnterWorld();
            Game.Chat.Runtime.WorldChatSessionRuntime
                .Ensure(networkManager, inbox).BeginSession();
        }
        StartEnterWorldWhenReady();
    }

    private void StartEnterWorldWhenReady()
    {
        StopEnterWorldWhenReady();
        enterWorldCoroutine = StartCoroutine(SendEnterWorldWhenReady());
    }

    private void StopEnterWorldWhenReady()
    {
        if (enterWorldCoroutine != null)
        {
            StopCoroutine(enterWorldCoroutine);
            enterWorldCoroutine = null;
        }
    }

    private IEnumerator SendEnterWorldWhenReady()
    {
        float startTime = Time.realtimeSinceStartup;

        while (sessionStarted && (AuthSession.Instance == null || string.IsNullOrEmpty(AuthSession.Instance.UserId)))
        {
            if (authSessionWaitTimeout > 0f && Time.realtimeSinceStartup - startTime >= authSessionWaitTimeout)
            {
                Debug.LogWarning("Send enter_world waiting stopped: AuthSession.UserId is empty. Start from login scene and make sure login success saves userId.");
                enterWorldCoroutine = null;
                yield break;
            }

            yield return null;
        }

        enterWorldCoroutine = null;
        SendEnterWorld();
    }

    private void HandleNetworkDisconnected(string reason)
    {
        if (returningToLogin || (AuthSession.Instance != null && AuthSession.Instance.IsLoggingOut)) return;
        if (worldRecoveryPending && !worldHandoffInProgress) return;
        if (gameSessionAccepted && !worldHandoffInProgress)
        {
            if (AuthSession.Instance != null && AuthSession.Instance.HasValidGameSession)
                BeginWorldRecovery("game_session_closed: " + reason);
            else
                ReturnToLogin("game_session_missing_or_expired");
            return;
        }
        if (WorldEntryLoadingView.ActiveWorldEntry != null)
        {
            GateEntryHandoff.SetFailure("准备角色时与游戏服务器的连接已中断。");
            ReturnToLogin("initial_player_disconnected");
            return;
        }
        if (worldHandoffInProgress)
        {
            HandleRecoveryFailed("Gate disconnected while loading the world. Please log in again.");
            return;
        }
        Debug.LogWarning("GameSession network disconnected: " + reason);
        enterWorldConfirmed = false;
        LocalNickname = string.Empty;
        EquipmentOperationSessionId = string.Empty;
        WorldDropOperationSessionId = string.Empty;
        QuickbarOperationSessionId = string.Empty;
        QuickbarSlotCount = 0;
        QuickbarProtocolVersion = 0;
        PlayerTradeOperationSessionId = string.Empty;
        JingjieOperationSessionId = string.Empty;
        JingjieBreakthroughRuntime.Instance?.SuspendSession(this);
        RefiningSessionRuntime.Instance?.SuspendSession(this);
        CultivationOperationSessionId = string.Empty;
        CultivationSessionRuntime.Instance?.SuspendSession(this);
        AlchemyOperationSessionId = string.Empty;
        AlchemySessionRuntime.Instance?.SuspendSession(this);
        ForgingProtocolVersion = 0;
        ForgingOperationSessionId = string.Empty;
        锻造会话运行时.Instance?.SuspendSession(this);
        Game.PlayerTrade.Protocol.PlayerTradeRequestSequence.Suspend();
        LocalEnterWorldHp = -1;
        LocalEnterWorldMaxHp = 0;
        LocalEnterWorldCombatRevision = -1;
        ResetAttributeSnapshot();
        ResetProgressionSnapshot();
        ClearLocalPlayerProvider();
        StopLocalPlayerInput();
    }

    private void HandleBattleSyncRepairRecoveryRequired(InitialSnapshotKind missing)
    {
        if (!sessionStarted)
        {
            return;
        }

        if (WorldEntryLoadingView.ActiveWorldEntry != null)
        {
            var missingNames = new List<string>();
            if ((missing & InitialSnapshotKind.World) != 0) missingNames.Add("附近玩家");
            if ((missing & InitialSnapshotKind.Monster) != 0) missingNames.Add("附近怪物");
            if ((missing & InitialSnapshotKind.Loot) != 0) missingNames.Add("地面掉落");
            if ((missing & InitialSnapshotKind.Combat) != 0) missingNames.Add("战斗状态");
            string details = missingNames.Count == 0 ? "首批世界快照" : string.Join("、", missingNames);
            GateEntryHandoff.SetFailure("首批世界数据补发超时，未同步「" + details + "」。");
            ReturnToLogin("initial_world_snapshot_repair_exhausted");
            return;
        }

        RecoverWorldSession("battle_sync_repair_exhausted");
    }

    public void SendEnterWorld()
    {
        if (returningToLogin) return;
        ResolveReferences();

        if (networkManager == null || !networkManager.IsConnected)
        {
            Debug.LogWarning("Send enter_world failed: network is not connected.");
            return;
        }

        if (AuthSession.Instance == null || string.IsNullOrEmpty(AuthSession.Instance.UserId))
        {
            Debug.LogError("Send enter_world failed: userId is empty.");
            return;
        }

        if (!AuthSession.Instance.HasValidGameSession)
        {
            ReturnToLogin("game_session_missing_or_expired");
            return;
        }

        string selectedCharacterId = PlayerPrefs.GetString(SelectedCharacterIdKey, "");
        string selectedCharacterDbIdText = PlayerPrefs.GetString(SelectedCharacterDbIdKey, "");
        if (!long.TryParse(selectedCharacterDbIdText, out long selectedCharacterDbId) || selectedCharacterDbId <= 0)
        {
            Debug.LogError("Send enter_world failed: selected characterDbId is missing or invalid.");
            return;
        }

        bool sent = AuthSession.Instance.TrySendEnterWorld(networkManager, messageDispatcher,
            selectedCharacterDbId, selectedCharacterId);

        if (sent && battleSyncRuntime != null)
        {
            battleSyncRuntime.NotifyEnterWorldSent(
                networkManager.ConnectionEpoch);
        }

        if (sent)
        {
            Debug.Log("Send enter_world: characterDbId=" + selectedCharacterDbId + ", characterId=" + selectedCharacterId);
        }
        else
        {
            Debug.LogWarning("Send enter_world failed: network send returned false.");
        }
    }

    private void HandleEnterWorldProtocolError(string json)
    {
        if (returningToLogin || worldRecoveryPending || enterWorldConfirmed || gameSessionAccepted)
            return;

        AuthSession auth = AuthSession.Instance;
        if (networkManager == null || auth == null
            || !auth.IsCurrentGameEntry(networkManager, networkManager.ConnectionEpoch))
            return;

        var error = JsonUtility.FromJson<ServerErrorMessage>(json);
        if (!MovementEventPolicy.IsAdmissionError(error)) return;

        GateEntryHandoff.SetFailure(
            string.IsNullOrWhiteSpace(error.message) ? MovementEventPolicy.IncompatibleServerMessage : error.message);
        ReturnToLogin("movement_protocol_version_invalid");
    }

    public void HandleEnterWorldResult(string json)
    {
        if (returningToLogin || worldRecoveryPending) return;
        AuthSession auth = AuthSession.Instance;
        long epoch = networkManager == null ? 0 : networkManager.ConnectionEpoch;
        if (auth == null || !auth.IsCurrentGameEntry(networkManager, epoch)) return;
        JingjieBreakthroughRuntime.Instance?.SuspendSession(this);
        RefiningSessionRuntime.Instance?.SuspendSession(this);
        CultivationSessionRuntime.Instance?.SuspendSession(this);
        AlchemySessionRuntime.Instance?.SuspendSession(this);
        锻造会话运行时.Instance?.SuspendSession(this);
        JingjieOperationSessionId = string.Empty;
        CultivationOperationSessionId = string.Empty;
        AlchemyOperationSessionId = string.Empty;
        ForgingProtocolVersion = 0;
        ForgingOperationSessionId = string.Empty;
        EnterWorldResult result = JsonUtility.FromJson<EnterWorldResult>(json);

        if (result == null || !result.success)
        {
            ResetSkillSnapshot();
            ItemUseOperationSessionId = string.Empty;
            QuickbarOperationSessionId = string.Empty;
            QuickbarSlotCount = 0;
            QuickbarProtocolVersion = 0;
            PlayerTradeOperationSessionId = string.Empty;
            Game.PlayerTrade.Protocol.PlayerTradeRequestSequence.Suspend();
            string message = result == null ? "Bad enter_world_result" : result.message;
            Debug.LogError("Enter world failed: " + message);
            enterWorldConfirmed = false;
            StopLocalPlayerInput();
            if (AuthSession.IsTerminalGameSessionReason(result?.reason))
                HandleGameSessionEnded(result.reason);
            else if (AuthSession.IsRetryableGameSessionReason(result?.reason))
                RecoverWorldSession(result.reason);
            else if (!string.IsNullOrEmpty(message)
                && (message.IndexOf("token format is invalid", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || message.IndexOf("token is invalid or expired", System.StringComparison.OrdinalIgnoreCase) >= 0))
                ReturnToLogin("game_session_rejected");
            return;
        }

        if (!WorldMapSceneCatalog.TryGetAddress(result.sceneId, result.mapId, out _)
            || !string.Equals(sceneId, result.sceneId, System.StringComparison.Ordinal)
            || !string.Equals(activeMapId, result.mapId, System.StringComparison.Ordinal))
        {
            GateEntryHandoff.SetFailure(
                "Server world map does not match the loaded map. Please update game resources.");
            ReturnToLogin("world_map_mismatch");
            return;
        }

        if (!MovementEventPolicy.Accepts(result))
        {
            GateEntryHandoff.SetFailure(MovementEventPolicy.IncompatibleServerMessage);
            ReturnToLogin("movement_protocol_version_invalid");
            return;
        }

        if (!auth.AcceptGameEntry(networkManager, epoch, result)
            || !networkManager.SetSceneSessionId(epoch, result.sceneSessionId))
        {
            GateEntryHandoff.SetFailure("Gate did not provide a valid scene session.");
            ReturnToLogin("scene_session_missing");
            return;
        }

        gameSessionAccepted = true;
        monsterSyncVersion = result.monsterSyncVersion;
        PlayerNetworkState selfState = result.self;
        if (selfState == null && !HasServerSpawnTransform(json))
        {
            ResetSkillSnapshot();
            Debug.LogError("Enter world success but server spawn transform is missing. Waiting " + serverSpawnWaitTimeout + " seconds before leaving game scene.");
            enterWorldConfirmed = false;
            StopLocalPlayerInput();
            StartMissingServerSpawnTimeout();
            return;
        }

        StopMissingServerSpawnTimeout();

        string characterId = selfState != null && !string.IsNullOrWhiteSpace(selfState.characterId)
            ? selfState.characterId
            : GetEnterWorldCharacterId(result);
        Vector3 spawnPosition = result.movementControl.Position;
        Quaternion spawnRotation = result.movementControl.Rotation;
        long resultCharacterDbId = result.characterDbId > 0
            ? result.characterDbId
            : (selfState == null ? 0 : selfState.characterDbId);

        if (resultCharacterDbId <= 0)
        {
            ResetSkillSnapshot();
            Debug.LogError("Enter world success but characterDbId is missing or invalid.");
            enterWorldConfirmed = false;
            StopLocalPlayerInput();
            return;
        }

        playerMovementSettings = result.movementSettings;
        playerMovementSettingsConnectionEpoch = epoch;
        localCharacterDbId = resultCharacterDbId;
        PvpEnabled = result.pvpEnabled;
        activeSafeZone = result.safeZone;
        LocalNickname = ResolveLocalNickname(result, resultCharacterDbId);
        EquipmentOperationSessionId = result.equipmentOperationSessionId ?? string.Empty;
        WorldDropOperationSessionId = result.worldDropOperationSessionId ?? string.Empty;
        ItemUseOperationSessionId = result.itemUseOperationSessionId ?? string.Empty;
        QuickbarOperationSessionId = result.quickbarOperationSessionId ?? string.Empty;
        QuickbarSlotCount = result.quickbarSlotCount;
        QuickbarProtocolVersion = result.quickbarProtocolVersion;
        PlayerTradeOperationSessionId = result.playerTradeOperationSessionId ?? string.Empty;
        JingjieOperationSessionId = result.jingjieOperationSessionId ?? string.Empty;
        CultivationOperationSessionId = result.cultivationProtocolVersion == 1
            ? result.cultivationOperationSessionId ?? string.Empty
            : string.Empty;
        AlchemyOperationSessionId = result.alchemyOperationSessionId ?? string.Empty;
        ForgingProtocolVersion = result.forgingProtocolVersion;
        ForgingOperationSessionId = 锻造消息.IsSupportedVersion(result.forgingProtocolVersion)
            && System.Guid.TryParseExact(result.forgingOperationSessionId, "D",
                out _)
            ? result.forgingOperationSessionId : string.Empty;
        Debug.Log("[Forging][EnterWorld] protocolVersion="
            + ForgingProtocolVersion + " supported="
            + 锻造消息.IsSupportedVersion(ForgingProtocolVersion)
            + " sessionIdValid=" + System.Guid.TryParseExact(
                result.forgingOperationSessionId, "D", out _)
            + " runtimePresent=" + (锻造会话运行时.Instance != null));
        Debug.Log("[Cultivation][EnterWorld] protocolVersion="
            + result.cultivationProtocolVersion
            + " sessionIdValid="
            + System.Guid.TryParseExact(CultivationOperationSessionId, "D", out _)
            + " runtimePresent=" + (CultivationSessionRuntime.Instance != null));
        JingjieBreakthroughRuntime.Instance?.BeginSession(this,
            resultCharacterDbId, JingjieOperationSessionId);
        RefiningSessionRuntime.Instance?.BeginSession(this,
            resultCharacterDbId, JingjieOperationSessionId);
        CultivationSessionRuntime.Instance?.BeginSession(this,
            resultCharacterDbId, CultivationOperationSessionId);
        AlchemySessionRuntime.Instance?.BeginSession(this,
            resultCharacterDbId, AlchemyOperationSessionId);
        锻造会话运行时.Instance?.BeginSession(this,
            resultCharacterDbId, ForgingProtocolVersion, ForgingOperationSessionId);
        Game.PlayerTrade.Protocol.PlayerTradeRequestSequence.EnterWorld(
            PlayerTradeOperationSessionId, resultCharacterDbId);
        LocalEnterWorldMaxHp = selfState?.maxHp ?? 0;
        LocalEnterWorldHp = LocalEnterWorldMaxHp > 0
            ? Mathf.Clamp(selfState.hp, 0, LocalEnterWorldMaxHp) : -1;
        SetLocalPlayerDead(IsLocalPlayerDeadAtSpawn(selfState));
        LocalEnterWorldCombatRevision = selfState == null
            ? -1 : selfState.combatRevision;
        ResetAttributeSnapshot();
        ResetProgressionSnapshot();
        BeginSkillSession(resultCharacterDbId, result.learnSessionId);

        if (battleSyncRuntime != null)
        {
            if (string.IsNullOrWhiteSpace(result.sceneId))
            {
                Debug.LogWarning("Battle sync lifecycle skipped: enter_world_result sceneId is missing.");
            }
            else if (result.snapshotRevision <= 0)
            {
                Debug.LogWarning("Battle sync lifecycle skipped: enter_world_result snapshotRevision is missing or invalid.");
            }
            else if (result.serverTime <= 0)
            {
                Debug.LogWarning("Battle sync lifecycle skipped: enter_world_result serverTime is missing or invalid.");
            }
            else
            {
                BattleSyncEnterWorldContext context =
                    new BattleSyncEnterWorldContext(
                        networkManager.ConnectionEpoch,
                        result.sceneId,
                        resultCharacterDbId,
                        result.snapshotRevision,
                        result.serverTime,
                        result.reason, result.sceneSessionId, monsterSyncVersion);

                battleSyncRuntime.NotifyEnterWorldAccepted(
                    context, WorldEntryLoadingView.ActiveWorldEntry != null);
            }
        }

        ApplyLocalCharacterVisual(characterId, spawnPosition, spawnRotation);
        localPlayerInputController?.BeginMovement(result.movementControl, result.movementPolicy);
        localPlayerInputController?.SeedMeditationState(selfState.meditation);
        ResolveReferences();

        if (entityManagerObject != null)
        {
            entityManagerObject.SendMessage("ApplyEnterWorldResultJson", json, SendMessageOptions.DontRequireReceiver);
            if (battleSyncRuntime != null && battleSyncRuntime.OwnsSnapshotRouting)
            {
                bool registrySeeded = battleSyncRuntime.SeedInitialVisiblePlayers(
                    networkManager.ConnectionEpoch, result.sceneId,
                    result.snapshotRevision, result.visiblePlayers);
                if (registrySeeded)
                {
                    battleSyncRuntime.NotifyInitialWorldSeedApplied(networkManager.ConnectionEpoch,
                        result.sceneId, result.snapshotRevision, result.serverTime,
                        result.reason, result.visiblePlayers);
                }
                else
                {
                    Debug.LogError("Enter world visible player registry seed failed; local input remains disabled.");
                }
            }
        }
        else
        {
            Debug.LogError("Enter world visible players were not applied because EntityManager is missing.");
        }

        if (WorldEntryLoadingView.ActiveWorldEntry != null && LocalEnterWorldHp >= 0)
        {
            CombatStateStore store = FindObjectOfType<CombatStateStore>();
            if (store != null)
            {
                store.BeginScene(sceneId);
                store.MergeState(sceneId, new CombatStateMessage
                {
                    entity = new CombatEntityMessage
                    {
                        entityType = "player",
                        entityId = localCharacterDbId.ToString(
                            System.Globalization.CultureInfo.InvariantCulture)
                    },
                    hp = LocalEnterWorldHp,
                    maxHp = selfState.maxHp,
                    lifeState = selfState.lifeState,
                    combatRevision = selfState.combatRevision
                });
            }
        }

        bool battleSyncOwnsSnapshotRouting =
            battleSyncRuntime != null && battleSyncRuntime.OwnsSnapshotRouting;
        if (!battleSyncOwnsSnapshotRouting) enterWorldConfirmed = true;
        Debug.Log("Enter world success: characterDbId=" + localCharacterDbId + ", characterId=" + characterId + ", spawn=" + spawnPosition);

        BeginDefaultAttackMode();
        long connectionEpoch = networkManager == null ? 0 : networkManager.ConnectionEpoch;
        if (connectionEpoch > 0 && connectionEpoch != lastWorldEnteredEpoch
            && localPlayerRootObject != null)
        {
            lastWorldEnteredEpoch = connectionEpoch;
            LocalWorldEntered?.Invoke(connectionEpoch, localCharacterDbId);
        }

        RequestAttributeSnapshot();
        RequestProgressionSnapshot();
        if (enterWorldConfirmed) StartLocalPlayerInput();
    }

    private void BeginDefaultAttackMode()
    {
        if (localPlayerDead) return;

        long epoch = networkManager.ConnectionEpoch;
        string sceneSessionId = networkManager.SceneSessionId;
        if (epoch == defaultAttackModeConnectionEpoch && sceneSessionId == defaultAttackModeSceneSessionId)
            return;

        defaultAttackModeConnectionEpoch = epoch;
        defaultAttackModeSceneSessionId = sceneSessionId;
        pendingDefaultAttackMode = new AttackModeSetRequest(++nextAttackModeRequestSequence,
            AttackModeSetRequest.FreeMode);
        defaultAttackModeReplyDeadline = Time.realtimeSinceStartup + AttackModeReplyTimeoutSeconds;
        defaultAttackModeRetried = false;
        networkManager.Send(pendingDefaultAttackMode);
    }

    private bool IsCurrentAttackModeSession() => sessionStarted && gameSessionAccepted
        && !returningToLogin && !worldRecoveryPending && !mapTransferPaused
        && networkManager != null && networkManager.IsConnected
        && networkManager.ConnectionEpoch == defaultAttackModeConnectionEpoch
        && networkManager.SceneSessionId == defaultAttackModeSceneSessionId;

    private void UpdateDefaultAttackMode()
    {
        if (pendingDefaultAttackMode == null)
            return;
        if (!IsCurrentAttackModeSession())
        {
            pendingDefaultAttackMode = null;
            return;
        }
        if (Time.realtimeSinceStartup < defaultAttackModeReplyDeadline)
            return;

        if (!defaultAttackModeRetried)
        {
            defaultAttackModeRetried = true;
            defaultAttackModeReplyDeadline = Time.realtimeSinceStartup + AttackModeReplyTimeoutSeconds;
            networkManager.Send(pendingDefaultAttackMode);
            return;
        }

        pendingDefaultAttackMode = null;
        Debug.LogWarning("[AttackMode] 未收到全体模式切换回执。");
    }

    private void HandleAttackModeResult(string json)
    {
        if (!IsSettingDefaultAttackMode)
            return;

        AttackModeResult result = ReadSkillMessage<AttackModeResult>(json);
        if (result == null || result.requestSequence != pendingDefaultAttackMode.requestSequence)
            return;

        pendingDefaultAttackMode = null;
        if (result.success && result.mode == AttackModeSetRequest.FreeMode)
            Debug.Log("[AttackMode] 服务端已确认全体模式。");
        else
            Debug.LogWarning("[AttackMode] 全体模式切换未确认。errorCode=" + result.errorCode);
    }

    private void FlushSnapshotRefreshes()
    {
        if (Time.unscaledTime >= breakthroughAttributeRefreshAt)
        {
            breakthroughAttributeRefreshAt = float.PositiveInfinity;
            breakthroughAttributeRepairQueued = true;
            attributeRefreshQueued = true;
        }
        if (attributeRefreshQueued) RequestAttributeSnapshot();
        if (progressionRefreshQueued) RequestProgressionSnapshot();
    }

    public void RequestAttributeSnapshot()
    {
        if (!sessionStarted || returningToLogin || !gameSessionAccepted
            || localCharacterDbId <= 0 || networkManager == null
            || !networkManager.IsConnected
            || Time.unscaledTime - lastAttributeSnapshotRequestAt < 1f) return;
        if (pendingAttributeSnapshotSequence != 0
            && Time.unscaledTime - lastAttributeSnapshotRequestAt < 10f) return;

        long sequence = nextAttributeSnapshotSequence + 1;
        if (!networkManager.Send(new AttributeSnapshotRequest(sequence))) return;
        nextAttributeSnapshotSequence = sequence;
        pendingAttributeSnapshotSequence = sequence;
        lastAttributeSnapshotRequestAt = Time.unscaledTime;
        attributeRefreshQueued = false;
        if (breakthroughAttributeRepairQueued)
        {
            breakthroughAttributeRepairQueued = false;
            // Gate handles the repair query before the growth query on this connection.
            breakthroughProgressionRefreshQueued = true;
            progressionRefreshQueued = true;
        }
        Debug.Log("[AttributeSnapshot][TX] requestSequence=" + sequence);
    }

    public void QueueAttributeSnapshotRefresh()
    {
        if (!sessionStarted || returningToLogin || !gameSessionAccepted) return;
        attributeRefreshQueued = true;
        RequestAttributeSnapshot();
    }

    public void RequestProgressionSnapshot()
    {
        if (!sessionStarted || returningToLogin || !gameSessionAccepted
            || localCharacterDbId <= 0 || networkManager == null
            || !networkManager.IsConnected) return;
        float elapsed = Time.unscaledTime - lastProgressionSnapshotRequestAt;
        if (!breakthroughProgressionRefreshQueued && elapsed < 1f) return;
        if (pendingProgressionSnapshotSequence != 0 && elapsed < 10f) return;

        long sequence = nextProgressionSnapshotSequence + 1;
        if (!networkManager.Send(new ProgressionSnapshotRequest(sequence))) return;
        nextProgressionSnapshotSequence = sequence;
        pendingProgressionSnapshotSequence = sequence;
        progressionRequestManaVersion = manaUpdateVersion;
        lastProgressionSnapshotRequestAt = Time.unscaledTime;
        progressionRefreshQueued = false;
        breakthroughProgressionRefreshQueued = false;
        Debug.Log("[ProgressionSnapshot][TX] requestSequence=" + sequence);
    }

    public void QueueProgressionSnapshotRefresh()
    {
        if (!IsWorldReady)
            return;
        progressionRefreshQueued = true;
        RequestProgressionSnapshot();
    }

    public void ReconcileJingjieBreakthrough(JingjieBreakthroughResultDto result)
    {
        if (!IsWorldReady || result == null
            || result.characterDbId != localCharacterDbId)
            return;

        bool freshSuccess = result.success && !result.idempotentReplay;
        progressionRefreshQueued = true;
        // Keep one request in flight. Its reply is ignored if a breakthrough needs newer data.
        breakthroughProgressionRefreshQueued = true;
        if (freshSuccess)
        {
            breakthroughAttributeServerTime = result.serverTime;
            breakthroughAttributeRefreshAt = Time.unscaledTime + BreakthroughAttributeWaitSeconds;
        }
        if (freshSuccess && LocalProgressionSnapshot != null
            && !string.IsNullOrWhiteSpace(result.jingjieId)
            && !string.IsNullOrWhiteSpace(result.jingjieName)
            && result.jingjieStage >= 0 && result.jingjieExp >= 0
            && result.requiredJingjieExp >= 0 && result.totalJingjieExp >= 0
            && JingjieNextRealmFields.IsValid(result.hasNextJingjie,
                result.nextJingjieId, result.nextJingjieStage,
                result.nextJingjieName))
        {
            LocalProgressionSnapshot.jingjieId = result.jingjieId;
            LocalProgressionSnapshot.jingjieStage = result.jingjieStage;
            LocalProgressionSnapshot.jingjieName = result.jingjieName;
            LocalProgressionSnapshot.hasNextJingjie = result.hasNextJingjie;
            LocalProgressionSnapshot.nextJingjieId = result.nextJingjieId;
            LocalProgressionSnapshot.nextJingjieStage = result.nextJingjieStage;
            LocalProgressionSnapshot.nextJingjieName = result.nextJingjieName;
            LocalProgressionSnapshot.successRateBps = ProgressionSnapshotResult.UnknownSuccessRateBps;
            LocalProgressionSnapshot.jingjieExp = result.jingjieExp;
            LocalProgressionSnapshot.requiredJingjieExp = result.requiredJingjieExp;
            LocalProgressionSnapshot.totalJingjieExp = result.totalJingjieExp;
            LocalProgressionSnapshotChanged?.Invoke(LocalProgressionSnapshot);
        }
        if (result.success)
            RefiningSessionRuntime.Instance?.RequestSnapshot();
    }

    public bool TryGetLocalMana(out int currentMp, out int maxMp)
    {
        currentMp = currentLocalMp;
        maxMp = maxLocalMp;
        return currentMp >= 0;
    }

    public bool ApplyItemUseMana(int currentMp, int maxMp, long serverTime = 0, long combatRevision = -1)
    {
        if (!StoreLocalMana(currentMp, maxMp, serverTime, combatRevision))
            return false;

        LocalManaChanged?.Invoke();
        if (LocalProgressionSnapshot != null)
            LocalProgressionSnapshotChanged?.Invoke(LocalProgressionSnapshot);
        return true;
    }

    private bool StoreLocalMana(int currentMp, int maxMp, long serverTime, long combatRevision)
    {
        if (currentMp < 0 || maxMp < currentMp
            || (combatRevision >= 0 && combatRevision < manaCombatRevision)
            || (serverTime > 0 && serverTime < manaServerTime))
            return false;

        currentLocalMp = currentMp;
        maxLocalMp = maxMp;
        manaServerTime = System.Math.Max(manaServerTime, serverTime);
        manaCombatRevision = System.Math.Max(manaCombatRevision, combatRevision);
        manaUpdateVersion++;
        if (LocalProgressionSnapshot != null)
        {
            LocalProgressionSnapshot.currentMp = currentMp;
            LocalProgressionSnapshot.maxMp = maxMp;
        }
        return true;
    }

    internal bool ApplyEquipmentStats(long characterDbId, InventoryV2EquipmentCharacterStatsDto stats,
        long serverTime, CombatStateStore store)
    {
        if (!IsWorldReady || characterDbId <= 0 || characterDbId != localCharacterDbId || store == null
            || stats?.final == null || string.IsNullOrWhiteSpace(stats.sceneSessionId)
            || !string.Equals(stats.sceneSessionId, SceneSessionId, System.StringComparison.Ordinal)
            || !string.Equals(stats.sceneId, sceneId, System.StringComparison.Ordinal)
            || !string.Equals(stats.sceneId, store.ActiveSceneId, System.StringComparison.Ordinal)
            || stats.attributeRevision < 0 || stats.combatRevision <= 0
            || stats.combatRevision < LocalEnterWorldCombatRevision || serverTime <= 0
            || stats.final.maxHp <= 0 || stats.currentHp < 0 || stats.currentHp > stats.final.maxHp
            || (stats.currentHp == 0 ? stats.lifeState != "Dead" : stats.lifeState != "Alive")
            || stats.currentMp < 0 || stats.maxMp < stats.currentMp)
            return false;

        bool acceptAttributes = IsAttributeSnapshotCurrent(stats.attributeRevision, stats.combatRevision);
        if (acceptAttributes)
            LocalAttributeSnapshot = new AttributeSnapshotResult
            {
                success = true,
                characterDbId = characterDbId,
                attributeRevision = stats.attributeRevision,
                combatRevision = stats.combatRevision,
                final = stats.final,
                serverTime = serverTime
            };

        string entityId = characterDbId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        bool playerAlreadyDead = IsLocalPlayerDead
            || (store.TryGetState("player", entityId, out CombatStateData current) && current.Hp == 0);
        bool canApplyResources = acceptAttributes && (!playerAlreadyDead || stats.lifeState == "Dead");
        bool manaChanged = canApplyResources &&
            StoreLocalMana(stats.currentMp, stats.maxMp, serverTime, stats.combatRevision);
        if (canApplyResources)
            store.TryApplyEquipmentHealth(stats.sceneId, entityId, stats.currentHp, stats.final.maxHp,
                stats.lifeState, stats.combatRevision);
        if (acceptAttributes) LocalAttributeSnapshotChanged?.Invoke(LocalAttributeSnapshot);
        if (manaChanged) LocalManaChanged?.Invoke();
        return true;
    }

    public void ApplyItemUseJingjieBalance(long? current, long? total)
    {
        if (!IsWorldReady)
            return;
        if ((current != null || total != null)
            && LocalProgressionSnapshot != null
            && (total == null || total >= LocalProgressionSnapshot.totalJingjieExp))
        {
            if (current != null) LocalProgressionSnapshot.jingjieExp = current.Value;
            if (total != null) LocalProgressionSnapshot.totalJingjieExp = total.Value;
            LocalProgressionSnapshotChanged?.Invoke(LocalProgressionSnapshot);
        }
        // A snapshot sent before the use result must not replace its newer balance.
        pendingProgressionSnapshotSequence = 0;
        QueueProgressionSnapshotRefresh();
    }

    private void HandleAttributeSnapshotResult(string json)
    {
        AttributeSnapshotResult result;
        try { result = JsonUtility.FromJson<AttributeSnapshotResult>(json); }
        catch (System.Exception) { return; }
        if (result == null || localCharacterDbId <= 0
            || result.characterDbId != localCharacterDbId
            || !sessionStarted || !gameSessionAccepted || returningToLogin) return;

        bool automatic = result.requestSequence == 0;
        if (automatic ? !IsWorldReady : result.requestSequence != pendingAttributeSnapshotSequence)
            return;
        if (!automatic)
            pendingAttributeSnapshotSequence = 0;
        Debug.Log("[AttributeSnapshot][RX] requestSequence=" + result.requestSequence
            + " success=" + result.success
            + " attributeRevision=" + result.attributeRevision);
        if (!result.success || result.final == null || result.final.maxHp <= 0
            || result.attributeRevision < 0 || result.combatRevision < 0)
        {
            Debug.LogWarning("Attribute snapshot failed: " + (result.errorCode ?? result.message));
            return;
        }
        if (!IsAttributeSnapshotCurrent(result.attributeRevision, result.combatRevision)) return;

        if (result.serverTime >= breakthroughAttributeServerTime)
            breakthroughAttributeRefreshAt = float.PositiveInfinity;
        LocalAttributeSnapshot = result;
        LocalAttributeSnapshotChanged?.Invoke(result);
    }

    private bool IsAttributeSnapshotCurrent(long attributeRevision, long combatRevision) =>
        LocalAttributeSnapshot == null || attributeRevision > LocalAttributeSnapshot.attributeRevision
        || (attributeRevision == LocalAttributeSnapshot.attributeRevision
            && combatRevision >= LocalAttributeSnapshot.combatRevision);

    private void HandleProgressionSnapshotResult(string json)
    {
        // Preserve the unknown rate when an older server omits the optional field.
        var result = new ProgressionSnapshotResult();
        try { JsonUtility.FromJsonOverwrite(json, result); }
        catch (System.Exception) { return; }

        if (!sessionStarted || !gameSessionAccepted || returningToLogin
            || pendingProgressionSnapshotSequence == 0)
            return;
        if (result.requestSequence != pendingProgressionSnapshotSequence)
            return;
        if (result.characterDbId != localCharacterDbId)
            return;
        pendingProgressionSnapshotSequence = 0;
        if (breakthroughProgressionRefreshQueued)
            return;
        if (!result.success)
        {
            Debug.LogWarning("Progression snapshot failed: "
                + (result.errorCode ?? result.message));
            return;
        }
        if (result.currentMp < 0 || result.maxMp < 0 || result.currentMp > result.maxMp)
            return;
        if (string.IsNullOrWhiteSpace(result.jingjieId)
            || string.IsNullOrWhiteSpace(result.jingjieName)
            || result.jingjieStage < 0 || result.jingjieExp < 0
            || result.requiredJingjieExp < 0 || result.totalJingjieExp < 0
            || !JingjieNextRealmFields.IsValid(result.hasNextJingjie,
                result.nextJingjieId, result.nextJingjieStage,
                result.nextJingjieName))
        {
            Debug.LogWarning("Progression snapshot has invalid realm fields.");
            return;
        }

        bool manaChanged = progressionRequestManaVersion == manaUpdateVersion
            && StoreLocalMana(result.currentMp, result.maxMp, result.serverTime, -1);
        if (!manaChanged && TryGetLocalMana(out int currentMp, out int maxMp))
        {
            if (result.maxMp != maxMp)
                progressionRefreshQueued = true;
            result.currentMp = currentMp;
            result.maxMp = maxMp;
        }
        LocalProgressionSnapshot = result;
        Debug.Log("[ProgressionSnapshot][RX] requestSequence=" + result.requestSequence
            + " currentMp=" + result.currentMp
            + " maxMp=" + result.maxMp);
        if (manaChanged) LocalManaChanged?.Invoke();
        LocalProgressionSnapshotChanged?.Invoke(result);
    }

    private void ResetAttributeSnapshot()
    {
        LocalAttributeSnapshot = null;
        nextAttributeSnapshotSequence = 0;
        pendingAttributeSnapshotSequence = 0;
        lastAttributeSnapshotRequestAt = float.NegativeInfinity;
        attributeRefreshQueued = false;
        breakthroughAttributeRefreshAt = float.PositiveInfinity;
        breakthroughAttributeServerTime = 0;
        breakthroughAttributeRepairQueued = false;
    }

    private void ResetProgressionSnapshot()
    {
        LocalProgressionSnapshot = null;
        nextProgressionSnapshotSequence = 0;
        pendingProgressionSnapshotSequence = 0;
        lastProgressionSnapshotRequestAt = float.NegativeInfinity;
        progressionRefreshQueued = false;
        breakthroughProgressionRefreshQueued = false;
        manaUpdateVersion = 0;
        progressionRequestManaVersion = 0;
        currentLocalMp = -1;
        maxLocalMp = 0;
        manaServerTime = 0;
        manaCombatRevision = -1;
    }

    private void HandleBattleSyncReady(BattleSyncReadyContext context)
    {
        if (pendingMapTransfer != null)
        {
            MapTransferResult transfer = pendingMapTransfer;
            if (!sessionStarted || networkManager == null || !networkManager.IsConnected
                || networkManager.ConnectionEpoch != context.ConnectionEpoch
                || localCharacterDbId != context.CharacterDbId
                || context.SceneId != transfer.sceneId
                || context.SnapshotRevision != transfer.snapshotRevision
                || context.Reason != "map_transfer")
                return;

            if (!EnsureLocalPlayerScene()
                || mapTransferSourceScene == gameObject.scene
                || !TryGetLocalPlayerInputController(out LocalPlayerInputController transferInput))
            {
                RecoverWorldSession("map_transfer_local_player_unavailable");
                return;
            }

            if (!IsMapTraversalReady(transfer.sceneId, transfer.mapId))
            {
                mapTraversalWaitingTransferReady = context;
                return;
            }

            if (mapTransferCompletionCoroutine == null)
                mapTransferCompletionCoroutine = StartCoroutine(CompleteMapTransferPresentation(context, transfer));
            return;
        }
        if (!sessionStarted || enterWorldConfirmed || networkManager == null
            || networkManager.ConnectionEpoch != context.ConnectionEpoch
            || localCharacterDbId != context.CharacterDbId
            || !string.Equals(sceneId, context.SceneId, System.StringComparison.Ordinal)) return;
        enterWorldConfirmed = true;
        if (mapTransferSourceScene.IsValid() && mapTransferSourceScene.isLoaded
            && mapTransferSourceScene != SceneManager.GetActiveScene())
            SceneManager.UnloadSceneAsync(mapTransferSourceScene);
        mapTransferSourceScene = default;
        StartLocalPlayerInput();
    }

    private void CancelMapTransferLoad()
    {
        if (mapTransferCompletionCoroutine != null)
        {
            StopCoroutine(mapTransferCompletionCoroutine);
            mapTransferCompletionCoroutine = null;
        }
        mapTraversal.CancelPending();
        mapTraversalWaitingTransferReady = null;
        if (mapTransferLoadCoroutine != null)
        {
            StopCoroutine(mapTransferLoadCoroutine);
            mapTransferLoadCoroutine = null;
        }
        if (!mapTransferSceneOperation.IsValid())
            return;

        AsyncOperationHandle<SceneInstance> abandoned = mapTransferSceneOperation;
        mapTransferSceneOperation = default;
        abandoned.Completed += completed =>
        {
            if (completed.Status == AsyncOperationStatus.Succeeded
                && completed.Result.Scene.IsValid()
                && completed.Result.Scene.isLoaded
                && completed.Result.Scene != SceneManager.GetActiveScene())
                SceneManager.UnloadSceneAsync(completed.Result.Scene);
            else if (completed.Status != AsyncOperationStatus.Succeeded
                && completed.IsValid())
                Addressables.Release(completed);
        };
    }

    private IEnumerator CompleteMapTransferPresentation(BattleSyncReadyContext context, MapTransferResult transfer)
    {
        // Keep movement paused until the destination is visible and the minimum display time has elapsed.
        var minimap = FindObjectOfType<Game.Minimap.MinimapPresenter>(true);
        var cameraFollow = FindObjectOfType<ThirdPersonCameraFollow>();
        while (pendingMapTransfer == transfer && sessionStarted && !worldRecoveryPending && !returningToLogin)
        {
            if (networkManager == null || !networkManager.IsConnected
                || networkManager.ConnectionEpoch != context.ConnectionEpoch
                || networkManager.SceneSessionId != transfer.sceneSessionId)
            {
                RecoverWorldSession("map_transfer_connection_changed");
                yield break;
            }

            bool sceneReady = mapTransferLoadCoroutine == null
                && IsMapTraversalReady(transfer.sceneId, transfer.mapId);
            bool snapshotsReady = battleSyncRuntime?.SessionState?.IsReady == true;
            bool playerReady = HasPreparedLocalCharacter(cameraFollow);
            bool minimapReady = minimap != null && minimap.IsPreparedForMap(transfer.sceneId, transfer.mapId);
            if (sceneReady && snapshotsReady && playerReady && minimapReady
                && mapTransferCoordinator?.CanCompletePresentation == true)
            {
                Scene oldMap = mapTransferSourceScene;
                if (oldMap.IsValid() && oldMap.isLoaded && oldMap != SceneManager.GetActiveScene())
                {
                    AsyncOperation unload = SceneManager.UnloadSceneAsync(oldMap);
                    if (unload == null)
                    {
                        RecoverWorldSession("map_transfer_source_unload_failed");
                        yield break;
                    }
                    yield return unload;
                    if (pendingMapTransfer != transfer || worldRecoveryPending || returningToLogin) yield break;
                    if (oldMap.isLoaded)
                    {
                        RecoverWorldSession("map_transfer_source_unload_failed");
                        yield break;
                    }
                    mapTransferSourceScene = default;
                    // Unloading can span frames; recheck the destination and connection before revealing it.
                    continue;
                }
                break;
            }

            mapTransferCoordinator?.ReportPreparationStatus(!sceneReady ? "正在准备地图和寻路数据"
                : !snapshotsReady ? "正在同步玩家、怪物、掉落和战斗状态"
                : !playerReady ? "正在准备角色和相机"
                : !minimapReady ? "正在准备小地图" : "地图准备完成，即将抵达");
            yield return null;
        }
        if (pendingMapTransfer != transfer || !sessionStarted || worldRecoveryPending || returningToLogin) yield break;
        if (networkManager == null || !networkManager.IsConnected
            || networkManager.ConnectionEpoch != context.ConnectionEpoch
            || networkManager.SceneSessionId != transfer.sceneSessionId
            || !HasPreparedLocalCharacter(cameraFollow)
            || !networkManager.SetSceneOperationsPaused(context.ConnectionEpoch, false))
        {
            RecoverWorldSession("map_transfer_input_resume_failed");
            yield break;
        }

        pendingMapTransfer = null;
        mapTraversalWaitingTransferReady = null;
        mapTransferSnapshotDeadline = 0f;
        mapTransferSourceScene = default;
        enterWorldConfirmed = true;
        mapTransferPaused = false;
        mapTransferCompletionCoroutine = null;
        if (!localPlayerDead && inputWasEnabledForTransfer)
            localPlayerInputController.SetInputEnabled(true);
        mapTransferCoordinator?.CompleteCommittedTransfer();
    }

    private void HandleMapTransferCommitted(MapTransferResult result)
    {
        if (result == null || pendingMapTransfer != null || !mapTransferPaused
            || battleSyncRuntime == null || !battleSyncRuntime.OwnsSnapshotRouting
            || messageDispatcher == null || networkManager == null
            || !networkManager.IsConnected || localPlayerRootObject == null
            || result.movementControl?.IsValidFor(result.sceneSessionId) != true
            || result.self == null || result.self.characterDbId != localCharacterDbId
            || result.self.sceneId != result.sceneId || result.serverTime <= 0
            || !WorldMapSceneCatalog.TryGetAddress(result.sceneId, result.mapId,
                out string mapAddress))
        {
            RecoverWorldSession("map_transfer_commit_invalid");
            return;
        }

        mapTransferSourceScene = SceneManager.GetActiveScene();
        if (!mapTransferSourceScene.IsValid()
            || mapTransferSourceScene.name == RemoteGameContent.WorldSceneName)
        {
            RecoverWorldSession("map_transfer_source_map_missing");
            return;
        }

        pendingMapTransfer = result;
        if (result.itemUse != null)
            FindObjectOfType<Game.Inventory.InventoryModuleRuntime>()?.ApplyTeleportStoneUse(result.itemUse);
        enterWorldConfirmed = false;
        mapTransferSnapshotDeadline = Time.realtimeSinceStartup
            + Mathf.Max(1f, mapTransferSnapshotTimeout);
        messageDispatcher.BeginDeferredMapTransferMessages();
        long epoch = networkManager.ConnectionEpoch;
        mapTransferLoadCoroutine = StartCoroutine(
            LoadMapTransferDestination(result, mapAddress, epoch));
    }

    private IEnumerator LoadMapTransferDestination(
        MapTransferResult result, string mapAddress, long epoch)
    {
        Scene destination = mapTransferSourceScene;
        // Keep coroutine assignment and packet deferral ordered on same-map transfers.
        yield return null;
        if (pendingMapTransfer != result || networkManager == null || !networkManager.IsConnected ||
            networkManager.ConnectionEpoch != epoch)
            yield break;
        if (result.sceneId != sceneId || result.mapId != activeMapId)
        {
            AsyncOperationHandle<SceneInstance> operation;
            try
            {
                operation = RemoteGameContent.LoadMapSceneAsync(mapAddress);
                mapTransferSceneOperation = operation;
            }
            catch (System.Exception error)
            {
                Debug.LogError("Map transfer load failed: " + error);
                RecoverWorldSession("map_transfer_load_failed");
                yield break;
            }

            yield return operation;
            if (pendingMapTransfer != result || networkManager == null
                || !networkManager.IsConnected || networkManager.ConnectionEpoch != epoch
                || messageDispatcher == null || messageDispatcher.HasDeferredWorldOverflow)
            {
                if (operation.Status == AsyncOperationStatus.Succeeded
                    && operation.Result.Scene.IsValid())
                {
                    SceneManager.UnloadSceneAsync(operation.Result.Scene);
                    mapTransferSceneOperation = default;
                }
                RecoverWorldSession("map_transfer_connection_changed");
                yield break;
            }

            if (operation.Status != AsyncOperationStatus.Succeeded
                || !operation.Result.Scene.IsValid())
            {
                Debug.LogError("Map transfer load failed: " + operation.OperationException);
                if (operation.IsValid()) Addressables.Release(operation);
                RecoverWorldSession("map_transfer_load_failed");
                yield break;
            }
            destination = operation.Result.Scene;
        }

        if (!SceneManager.SetActiveScene(destination)
            || !networkManager.SetSceneSessionId(epoch, result.sceneSessionId)
            || !battleSyncRuntime.BeginMapTransfer(new BattleSyncEnterWorldContext(
                epoch, result.sceneId, localCharacterDbId, result.snapshotRevision,
                result.serverTime, "map_transfer", result.sceneSessionId, monsterSyncVersion)))
        {
            RecoverWorldSession("map_transfer_destination_initialization_failed");
            yield break;
        }

        sceneId = result.sceneId;
        activeMapId = result.mapId;
        mapTransferSnapshotDeadline = Time.realtimeSinceStartup
            + Mathf.Max(mapTransferSnapshotTimeout, mapTraversalLoadTimeout);
        if (!TryGetLocalPlayerInputController(out var movementInput) || !movementInput.ApplyMovementControl(result.movementControl))
        {
            RecoverWorldSession("map_transfer_movement_control_failed");
            yield break;
        }
        movementInput.SeedMeditationState(result.self.meditation);
        LocalEnterWorldMaxHp = result.self.maxHp;
        LocalEnterWorldHp = LocalEnterWorldMaxHp > 0
            ? Mathf.Clamp(result.self.hp, 0, LocalEnterWorldMaxHp) : -1;
        if (IsLocalPlayerDeadAtSpawn(result.self)) EnterLocalDeadState();
        if (localGroundRing != null)
            localGroundRing.SetGroundScene(destination);
        LocalEnterWorldCombatRevision = result.self.combatRevision;
        PvpEnabled = result.pvpEnabled;
        activeSafeZone = result.safeZone;
        SafeZoneBoundaryRenderer boundary =
            FindObjectOfType<SafeZoneBoundaryRenderer>(true);
        if (boundary != null)
        {
            if (result.safeZone != null && result.safeZone.radius > 0f)
                boundary.SetZone(result.safeZone.x, result.y,
                    result.safeZone.z, result.safeZone.radius);
            else
                boundary.Hide();
        }

        messageDispatcher.ReplayDeferredWorldMessages();
        if (messageDispatcher.HasDeferredWorldOverflow)
        {
            RecoverWorldSession("map_transfer_message_overflow");
            yield break;
        }
        if (!IsMapTraversalReady(result.sceneId, result.mapId))
        {
            // Movement control is acknowledged above while resource preparation keeps input paused.
            yield return PrepareMapTraversal(result.sceneId, result.mapId, epoch, () => pendingMapTransfer == result);
            if (this == null || returningToLogin || networkManager == null || !networkManager.IsConnected
                || networkManager.ConnectionEpoch != epoch || pendingMapTransfer != result)
                yield break;
            if (!CommitMapTraversal(result.sceneId, result.mapId))
            {
                RecoverWorldSession("map_transfer_traversal_data_failed");
                yield break;
            }
        }
        mapTransferLoadCoroutine = null;
        mapTransferSceneOperation = default;
        if (pendingMapTransfer != null)
            mapTransferSnapshotDeadline = Time.realtimeSinceStartup + Mathf.Max(1f, mapTransferSnapshotTimeout);
        if (mapTraversalWaitingTransferReady.HasValue)
        {
            BattleSyncReadyContext ready = mapTraversalWaitingTransferReady.Value;
            mapTraversalWaitingTransferReady = null;
            HandleBattleSyncReady(ready);
        }
    }

    public void HandleWorldSnapshot(string json)
    {
        if (entityManagerObject == null)
        {
            Debug.Log("World snapshot received, but EntityManager is not assigned yet.");
            return;
        }

        entityManagerObject.SendMessage("ApplyWorldSnapshotJson", json, SendMessageOptions.DontRequireReceiver);
    }

    public void HandlePlayerLeave(string json)
    {
        if (entityManagerObject == null)
        {
            return;
        }

        entityManagerObject.SendMessage("RemoveRemotePlayerByLeaveJson", json, SendMessageOptions.DontRequireReceiver);
    }

    public void HandlePlayerAuthoritativeState(string json)
    {
        var state = JsonUtility.FromJson<PlayerAuthoritativeState>(json);
        if (state != null && !localPlayerDead && !mapTransferPaused)
            localPlayerInputController?.ApplyOwnedMovement(state);
    }

    private void HandleMovementControl(string json) =>
        ApplyMovementControl(JsonUtility.FromJson<MovementControlNotification>(json)?.control);

    private void HandleMovementControlResult(string json)
    {
        var result = JsonUtility.FromJson<MovementControlReply>(json)?.result;
        BattleSyncDiagnosticsLogger.LogMovementControlReply(
            networkManager == null ? 0 : networkManager.ConnectionEpoch, sceneId, activeMapId, result, false);
        localPlayerInputController?.ReceiveMovementControlResult(result);
    }

    private void HandleMovementCorrection(string json)
    {
        var result = JsonUtility.FromJson<MovementControlReply>(json)?.result;
        BattleSyncDiagnosticsLogger.LogMovementControlReply(
            networkManager == null ? 0 : networkManager.ConnectionEpoch, sceneId, activeMapId, result, true);
        if (result?.needsControlAck == true)
            ApplyMovementControl(result.control);
    }

    private void ApplyMovementControl(MovementEventControl control)
    {
        if (control == null || (mapTransferPaused && pendingMapTransfer == null && control.mode == "normal"))
            return;
        bool diagnostics = BattleSyncDiagnosticsLogger.Enabled;
        Transform localRoot = localPlayerRootObject == null ? null : localPlayerRootObject.transform;
        Vector3 localBefore = diagnostics && localRoot != null ? localRoot.position : Vector3.zero;
        Vector3 velocityBefore = diagnostics && predictedCharacterMotor != null
            ? predictedCharacterMotor.Velocity : Vector3.zero;
        bool accepted = localPlayerInputController?.ApplyMovementControl(control) == true;
        if (diagnostics)
            BattleSyncDiagnosticsLogger.LogMovementControl(
                networkManager == null ? 0 : networkManager.ConnectionEpoch, sceneId, activeMapId,
                control, localBefore, localRoot == null ? localBefore : localRoot.position, velocityBefore,
                localRoot == null ? null : localRoot.GetComponent<CharacterController>(), accepted);
        if (accepted && control.reason == "respawn")
            LocalRespawnControlReceived?.Invoke();
    }

    public void HandleHeartbeatReply(string json)
    {
        HeartbeatAckMessage result = JsonUtility.FromJson<HeartbeatAckMessage>(json);
        if (result == null)
        {
            Debug.LogWarning("Heartbeat result parse failed.");
            return;
        }

        lastHeartbeatReplyTime = Time.unscaledTime;
        lastHeartbeatServerTime = result.time;
    }

    public void HandlePlayerEnter(string json)
    {
    }

    internal bool HasPreparedLocalCharacter(ThirdPersonCameraFollow cameraFollow)
    {
        GameObject visual = spawnedLocalCharacterVisual != null
            ? spawnedLocalCharacterVisual : defaultLocalCharacterVisual;
        return localPlayerRootObject != null && localPlayerRootObject.activeInHierarchy
            && visual != null && visual.activeInHierarchy
            && localPlayerInputController != null && localPlayerInputController.isActiveAndEnabled
            && cameraFollow != null && cameraFollow.isActiveAndEnabled
            && cameraFollow.rotationTarget == localPlayerRootObject.transform;
    }

    internal void StartLocalPlayerInput()
    {
        if (localPlayerDead || !enterWorldConfirmed || WorldEntryLoadingView.ActiveWorldEntry != null
            || !IsMapTraversalReady(sceneId, activeMapId))
        {
            return;
        }

        if (localPlayerRootObject == null)
        {
            Debug.LogError("Start local player input failed: server spawn has not created local player root.");
            return;
        }

        BindLocalPlayerComponents(localPlayerRootObject, null);
        if (TryGetLocalPlayerInputController(out LocalPlayerInputController inputController))
        {
            inputController.SetInputEnabled(true, resetSequence: true);
        }
    }

    internal bool TryUseTeleportStone(Game.Inventory.Protocol.V2.InventoryV2ItemUseRequestDto request) =>
        mapTransferCoordinator != null && mapTransferCoordinator.TryUseStone(request);

    public bool TryPauseForMapTransfer()
    {
        if (!IsWorldReady || localPlayerDead || mapTransferPaused || networkManager == null
            || battleSyncRuntime == null || !battleSyncRuntime.OwnsSnapshotRouting
            || battleSyncRuntime.SessionState == null
            || !battleSyncRuntime.SessionState.IsReady
            || !networkManager.MovementReady
            || localPlayerInputController?.StopMovementForTransfer() != true
            || !networkManager.SetSceneOperationsPaused(networkManager.ConnectionEpoch, true))
            return false;

        mapTransferPaused = true;
        inputWasEnabledForTransfer = TryGetLocalPlayerInputController(
            out LocalPlayerInputController input) && input.IsInputEnabled;
        StopLocalPlayerInput();
        return true;
    }

    public void ResumeAfterMapTransferFailure(MovementEventControl control)
    {
        if (!mapTransferPaused)
            return;

        mapTransferPaused = false;
        if (networkManager == null
            || !networkManager.SetSceneOperationsPaused(networkManager.ConnectionEpoch, false))
            return;

        if (TryGetLocalPlayerInputController(out LocalPlayerInputController input))
        {
            if (control != null) input.ApplyMovementControl(control);
            if (IsWorldReady && !localPlayerDead && inputWasEnabledForTransfer && IsMapTraversalReady(sceneId, activeMapId))
                input.SetInputEnabled(true);
        }
    }

    private void SetLocalPlayerDead(bool dead)
    {
        localPlayerDead = dead;
        networkManager?.SetLocalPlayerActionsBlocked(dead);
        PlayerDeathAnimation.SetDead(predictedCharacterMotor?.VisualAnimator, dead);
    }

    public void EnterLocalDeadState()
    {
        if (!localPlayerDead) localPlayerInputController?.RecordDeathMovementEpoch();
        SetLocalPlayerDead(true);
        StopLocalPlayerInput();
        predictedCharacterMotor?.StopForDeath();
    }

    public void PrepareLocalRespawn()
    {
        EnterLocalDeadState();
    }

    public bool TryApplyLocalRespawnControl()
    {
        if (!IsWorldReady || localPlayerInputController?.RestoreRespawnControl() != true)
            return false;
        SetLocalPlayerDead(false);
        pendingProgressionSnapshotSequence = 0;
        QueueProgressionSnapshotRefresh();
        return true;
    }

    private static bool IsLocalPlayerDeadAtSpawn(PlayerNetworkState state)
    {
        return state != null && ((state.maxHp > 0 && state.hp <= 0)
            || string.Equals(state.lifeState, "Dead", System.StringComparison.OrdinalIgnoreCase));
    }

    public void ResumeLocalPlayerControl()
    {
        if (localPlayerDead || mapTransferPaused || !enterWorldConfirmed
            || WorldEntryLoadingView.ActiveWorldEntry != null || !IsMapTraversalReady(sceneId, activeMapId))
        {
            return;
        }

        if (networkManager != null) BeginDefaultAttackMode();
        if (TryGetLocalPlayerInputController(out LocalPlayerInputController inputController))
        {
            inputController.SetInputEnabled(true);
        }
    }

    private void ApplyLocalCharacterVisual(string characterId, Vector3 spawnPosition, Quaternion spawnRotation)
    {
        if (string.IsNullOrWhiteSpace(characterId))
        {
            Debug.LogError("Apply local character visual failed: characterId is empty.");
            return;
        }

        GameObject localPlayerRoot = EnsureLocalPlayerRoot(spawnPosition, spawnRotation);
        if (localPlayerRoot == null)
        {
            Debug.LogError("Apply local character visual failed: local player root is missing.");
            return;
        }

        LocalCharacterVisualSlot slot = FindLocalCharacterVisualSlot(characterId);
        if (slot == null || slot.prefab == null)
        {
            UseDefaultLocalCharacterVisual(localPlayerRoot, characterId);
            PlayerEffectPresenter.Bind(localPlayerRoot, playerPresentationSettings,
                LocalPresentationRoot, localSkillReleasePoint, defaultLocalCharacterVisual);
            return;
        }

        if (spawnedLocalCharacterVisual != null)
        {
            Destroy(spawnedLocalCharacterVisual);
            spawnedLocalCharacterVisual = null;
        }

        Transform parent = localCharacterVisualRoot;

        if (defaultLocalCharacterVisual != null)
        {
            defaultLocalCharacterVisual.SetActive(false);
        }

        spawnedLocalCharacterVisual = Instantiate(slot.prefab, parent);
        spawnedLocalCharacterVisual.name = "LocalCharacter_" + characterId;
        spawnedLocalCharacterVisual.transform.localPosition = Vector3.zero;
        spawnedLocalCharacterVisual.transform.localRotation = Quaternion.identity;

        DisableGameplayComponentsOnVisual(spawnedLocalCharacterVisual);
        BindLocalPlayerComponents(localPlayerRoot, spawnedLocalCharacterVisual.GetComponentInChildren<Animator>(true));
        PlayerEffectPresenter.Bind(localPlayerRoot, playerPresentationSettings,
            LocalPresentationRoot, localSkillReleasePoint, spawnedLocalCharacterVisual);
    }

    private GameObject EnsureLocalPlayerRoot(Vector3 spawnPosition, Quaternion spawnRotation)
    {
        if (localPlayerRootObject == null)
        {
            GameObject existingRoot = string.IsNullOrWhiteSpace(localPlayerRootName)
                ? null
                : GameObject.Find(localPlayerRootName);

            localPlayerRootObject = existingRoot == null
                ? CreateLocalPlayerRoot()
                : existingRoot;
        }

        if (!EnsureLocalPlayerScene())
            return null;

        localPlayerRootObject.transform.SetPositionAndRotation(spawnPosition, spawnRotation);
        EnsureLocalCharacterVisualRoot(localPlayerRootObject.transform);
        BindLocalPlayerComponents(localPlayerRootObject, null);
        BindLocalPlayerProvider(localPlayerRootObject.transform);
        return localPlayerRootObject;
    }

    private bool EnsureLocalPlayerScene()
    {
        Scene sessionScene = gameObject.scene;
        if (localPlayerRootObject == null || !sessionScene.IsValid() || !sessionScene.isLoaded)
            return false;

        if (localPlayerRootObject.scene != sessionScene)
        {
            localPlayerRootObject.transform.SetParent(null, true);
            SceneManager.MoveGameObjectToScene(localPlayerRootObject, sessionScene);
        }

        return localPlayerRootObject.scene == sessionScene;
    }

    private void BindLocalPlayerProvider(Transform playerTransform)
    {
        LocalPlayerProvider provider = LocalPlayerProvider.Instance;
        if (provider == null)
        {
            Debug.LogWarning(
                "Local player was created, but LocalPlayerProvider is missing from the scene.");
            return;
        }

        provider.SetPlayer(playerTransform);
    }

    private void ClearLocalPlayerProvider()
    {
        LocalPlayerProvider provider = LocalPlayerProvider.Instance;
        if (provider == null)
        {
            return;
        }

        Transform playerTransform = localPlayerRootObject == null
            ? null
            : localPlayerRootObject.transform;
        provider.ClearPlayer(playerTransform);
    }

    private GameObject CreateLocalPlayerRoot()
    {
        return new GameObject(string.IsNullOrWhiteSpace(localPlayerRootName) ? "LocalPlayerRoot" : localPlayerRootName);
    }

    private void EnsureLocalCharacterVisualRoot(Transform localPlayerRoot)
    {
        if (localCharacterVisualRoot == null)
        {
            GameObject visualRootObject = new GameObject("LocalCharacterVisualRoot");
            localCharacterVisualRoot = visualRootObject.transform;
        }

        if (localCharacterVisualRoot != localPlayerRoot && !localCharacterVisualRoot.IsChildOf(localPlayerRoot))
        {
            localCharacterVisualRoot.SetParent(localPlayerRoot, false);
        }

        localCharacterVisualRoot.localPosition = Vector3.zero;
        localCharacterVisualRoot.localRotation = Quaternion.identity;
        localCharacterVisualRoot.localScale = Vector3.one;
    }

    private void UseDefaultLocalCharacterVisual(GameObject localPlayerRoot, string characterId)
    {
        if (spawnedLocalCharacterVisual != null)
        {
            Destroy(spawnedLocalCharacterVisual);
            spawnedLocalCharacterVisual = null;
        }

        if (defaultLocalCharacterVisual == null)
        {
            Debug.LogWarning("No local character visual prefab configured for characterId: " + characterId);
            BindLocalPlayerComponents(localPlayerRoot, null);
            return;
        }

        Transform parent = localCharacterVisualRoot;
        if (defaultLocalCharacterVisual.transform != parent && !defaultLocalCharacterVisual.transform.IsChildOf(parent))
        {
            defaultLocalCharacterVisual.transform.SetParent(parent, false);
        }

        defaultLocalCharacterVisual.transform.localPosition = Vector3.zero;
        defaultLocalCharacterVisual.transform.localRotation = Quaternion.identity;
        defaultLocalCharacterVisual.SetActive(true);
        BindLocalPlayerComponents(localPlayerRoot, defaultLocalCharacterVisual.GetComponentInChildren<Animator>(true));
    }

    private void BindLocalPlayerComponents(GameObject localPlayerRoot, Animator animator)
    {
        if (localPlayerRoot == null)
        {
            return;
        }

        CharacterController controller = localPlayerRoot.GetComponent<CharacterController>();
        if (controller == null)
        {
            controller = localPlayerRoot.AddComponent<CharacterController>();
        }

        controller.center = localPlayerControllerCenter;
        controller.height = Mathf.Max(localPlayerControllerHeight, localPlayerControllerRadius * 2f);
        controller.radius = Mathf.Max(0.01f, localPlayerControllerRadius);
        controller.slopeLimit = Mathf.Clamp(localPlayerControllerSlopeLimit, 0f, 90f);
        controller.stepOffset = Mathf.Clamp(
            localPlayerControllerStepOffset,
            0f,
            controller.height
        );
        controller.skinWidth = Mathf.Max(0.001f, localPlayerControllerSkinWidth);
        controller.minMoveDistance = Mathf.Max(0f, localPlayerControllerMinMoveDistance);
        controller.detectCollisions = true;
        controller.enableOverlapRecovery = true;

        predictedCharacterMotor = localPlayerRoot.GetComponent<PredictedCharacterMotor>();
        if (predictedCharacterMotor == null)
        {
            predictedCharacterMotor = localPlayerRoot.AddComponent<PredictedCharacterMotor>();
        }

        GameObject currentVisual = spawnedLocalCharacterVisual != null ? spawnedLocalCharacterVisual : defaultLocalCharacterVisual;
        Animator boundAnimator = animator != null ? animator
            : currentVisual != null ? currentVisual.GetComponentInChildren<Animator>(true)
            : localPlayerRoot.GetComponentInChildren<Animator>(true);
        predictedCharacterMotor.BindAnimator(boundAnimator);
        PlayerDeathAnimation.SetDead(boundAnimator, localPlayerDead, alreadyDeadAtSpawn: true);

        localPlayerVisualSmoother = localPlayerRoot.GetComponent<LocalPlayerVisualSmoother>();
        if (localPlayerVisualSmoother == null)
        {
            localPlayerVisualSmoother = localPlayerRoot.AddComponent<LocalPlayerVisualSmoother>();
        }

        localPlayerVisualSmoother.Bind(localPlayerRoot.transform, localCharacterVisualRoot);

        localPlayerVisualGrounding = localPlayerRoot.GetComponent<LocalPlayerVisualGrounding>();
        if (localPlayerVisualGrounding == null)
            localPlayerVisualGrounding = localPlayerRoot.AddComponent<LocalPlayerVisualGrounding>();
        localPlayerVisualGrounding.Bind(this, predictedCharacterMotor, localCharacterVisualRoot, currentVisual, boundAnimator);

        localPlayerReconciler = localPlayerRoot.GetComponent<LocalPlayerReconciler>();
        if (localPlayerReconciler == null)
        {
            localPlayerReconciler = localPlayerRoot.AddComponent<LocalPlayerReconciler>();
        }

        localPlayerInputController = localPlayerRoot.GetComponent<LocalPlayerInputController>();
        if (localPlayerInputController == null)
        {
            localPlayerInputController = localPlayerRoot.AddComponent<LocalPlayerInputController>();
        }

        predictedCharacterMotor.BindPlayerCollisions(entityManagerObject == null
            ? null : entityManagerObject.GetComponent<EntityManager>());
        localPlayerReconciler.Bind(predictedCharacterMotor, localPlayerVisualSmoother);
        localPlayerInputController.Bind(
            predictedCharacterMotor,
            localPlayerReconciler,
            localPlayerVisualSmoother,
            this
        );

        BindLocalSkillRelease(localPlayerRoot);

        RemotePlayerSync remoteSync = localPlayerRoot.GetComponent<RemotePlayerSync>();
        if (remoteSync != null)
        {
            remoteSync.enabled = false;
        }

        Transform cameraFollowTarget = localCharacterVisualRoot == null
            ? localPlayerRoot.transform
            : localCharacterVisualRoot;
        BindCameraFollow(cameraFollowTarget, localPlayerRoot.transform, currentVisual, boundAnimator);
        BindLocalGroundRing(cameraFollowTarget, localPlayerRoot.transform);
        BindLocalPlayerOverhead(localPlayerRoot.transform, boundAnimator);
    }

    private Transform LocalPresentationRoot => localPlayerVisualGrounding != null
        && localPlayerVisualGrounding.PresentationRoot != null
        ? localPlayerVisualGrounding.PresentationRoot : localCharacterVisualRoot;

    private void BindLocalSkillRelease(GameObject localPlayerRoot)
    {
        if (localSkillReleasePoint == null)
        {
            localSkillReleasePoint = new GameObject("施法挂点").transform;
        }
        if (localSkillReleasePoint.parent != LocalPresentationRoot)
            localSkillReleasePoint.SetParent(LocalPresentationRoot, false);

        localSkillReleasePoint.localPosition = playerPresentationSettings != null
            ? playerPresentationSettings.SkillReleaseOffset
            : PlayerPresentationSettings.DefaultSkillReleaseOffset;

        if (!localPlayerRoot.TryGetComponent(out 技能目标瞄准器 aimer))
        {
            aimer = localPlayerRoot.AddComponent<技能目标瞄准器>();
        }

        localPlayerRoot.GetComponent<LocalPlayerCombatController>()
            .BindSkillRelease(localSkillReleasePoint, aimer);
    }

    private void BindLocalPlayerOverhead(Transform playerRoot, Animator animator)
    {
        if (entityManagerObject == null || !entityManagerObject.TryGetComponent(out EntityManager entityManager))
            return;

        if (localPlayerOverhead == null)
        {
            GameObject overhead = entityManager.CreatePlayerOverhead(playerRoot);
            if (overhead == null) return;
            if (!overhead.TryGetComponent(out localPlayerOverhead))
            {
                Destroy(overhead);
                return;
            }
            localPlayerOverhead.ConfigureForLocalPlayer();
            overhead.SetActive(IsWorldReady && !mapTransferPaused);
        }

        localPlayerOverhead.BindModel(animator, entityManager.PlayerOverheadOffset);
        localPlayerOverhead.SetNickname(LocalNickname);
        entityManager.BindPlayerOverheadHealth(localPlayerOverhead.gameObject, LocalCharacterDbId, isLocalPlayer: true);
    }

    private void BindLocalGroundRing(Transform followTarget, Transform playerRoot)
    {
        if (localGroundRing == null)
        {
            if (localGroundRingPrefab == null)
                return;

            localGroundRing = Instantiate(localGroundRingPrefab, playerRoot, false);
            localGroundRing.enabled = false;
        }

        localGroundRing.SetFollowTarget(followTarget, playerRoot, GroundRingSurfaceFilter.Allows);
        localGroundRing.SetGroundScene(SceneManager.GetActiveScene());
    }

    private void BindCameraFollow(Transform followTarget, Transform rotationTarget, GameObject visual, Animator animator)
    {
        if (followTarget == null || rotationTarget == null)
        {
            return;
        }

        ThirdPersonCameraFollow cameraFollow = FindObjectOfType<ThirdPersonCameraFollow>();
        if (cameraFollow != null)
        {
            cameraFollow.BindTargets(followTarget, rotationTarget);
            cameraFollow.BindVisualModel(visual, animator);
        }
    }

    private void DisableGameplayComponentsOnVisual(GameObject visualObject)
    {
        if (visualObject == null)
        {
            return;
        }

        SetBehavioursEnabled<RemotePlayerSync>(visualObject, false);
        SetBehavioursEnabled<LocalPlayerInputController>(visualObject, false);
        SetBehavioursEnabled<PredictedCharacterMotor>(visualObject, false);
        SetBehavioursEnabled<LocalPlayerReconciler>(visualObject, false);
        SetBehavioursEnabled<LocalPlayerVisualSmoother>(visualObject, false);
        SetBehavioursEnabled<LocalPlayerVisualGrounding>(visualObject, false);

        CharacterController[] controllers = visualObject.GetComponentsInChildren<CharacterController>(true);
        for (int index = 0; index < controllers.Length; index++)
        {
            controllers[index].enabled = false;
        }
    }

    private void SetBehavioursEnabled<T>(GameObject root, bool enabled) where T : Behaviour
    {
        T[] behaviours = root.GetComponentsInChildren<T>(true);
        for (int index = 0; index < behaviours.Length; index++)
        {
            behaviours[index].enabled = enabled;
        }
    }

    private string GetEnterWorldCharacterId(EnterWorldResult result)
    {
        if (result == null)
        {
            return PlayerPrefs.GetString(SelectedCharacterIdKey, "");
        }

        if (!string.IsNullOrWhiteSpace(result.characterId))
        {
            return result.characterId;
        }

        if (!string.IsNullOrWhiteSpace(result.roleId))
        {
            return result.roleId;
        }

        return PlayerPrefs.GetString(SelectedCharacterIdKey, "");
    }

    private static string ResolveLocalNickname(EnterWorldResult result, long characterDbId)
    {
        if (result == null || characterDbId <= 0) return string.Empty;
        if (!long.TryParse(PlayerPrefs.GetString(SelectedCharacterDbIdKey, ""),
                out long selectedCharacterDbId) || selectedCharacterDbId != characterDbId)
            return string.Empty;
        if (result.self != null && result.self.characterDbId > 0
            && result.self.characterDbId != characterDbId)
            return string.Empty;
        if (result.self != null && result.self.characterDbId == characterDbId
            && !string.IsNullOrWhiteSpace(result.self.nickname))
            return result.self.nickname.Trim();
        if (result.characterDbId == characterDbId
            && !string.IsNullOrWhiteSpace(result.nickname))
            return result.nickname.Trim();
        return string.Empty;
    }

    private bool HasServerSpawnTransform(string json)
    {
        return JsonHasField(json, "x")
            && JsonHasField(json, "y")
            && JsonHasField(json, "z")
            && JsonHasField(json, "rotY");
    }

    private bool JsonHasField(string json, string fieldName)
    {
        return !string.IsNullOrEmpty(json) && json.Contains("\"" + fieldName + "\"");
    }

    private void StartMissingServerSpawnTimeout()
    {
        StopMissingServerSpawnTimeout();
        missingServerSpawnCoroutine = StartCoroutine(ExitGameSceneAfterMissingServerSpawnTimeout());
    }

    private void StopMissingServerSpawnTimeout()
    {
        if (missingServerSpawnCoroutine != null)
        {
            StopCoroutine(missingServerSpawnCoroutine);
            missingServerSpawnCoroutine = null;
        }
    }

    private void StopWorldRecovery()
    {
        recoveryGate?.Dispose();
        recoveryGate = null;
        if (worldRecoveryCoroutine != null)
        {
            StopCoroutine(worldRecoveryCoroutine);
            worldRecoveryCoroutine = null;
        }
        worldRecoveryPending = false;
    }

    private IEnumerator ExitGameSceneAfterMissingServerSpawnTimeout()
    {
        float startTime = Time.realtimeSinceStartup;
        float timeout = Mathf.Max(0f, serverSpawnWaitTimeout);

        while (sessionStarted && Time.realtimeSinceStartup - startTime < timeout)
        {
            yield return null;
        }

        missingServerSpawnCoroutine = null;

        if (!sessionStarted)
        {
            yield break;
        }

        Debug.LogError("Server did not provide spawn coordinates. Returning to exit scene: " + exitSceneName);
        ReturnToLogin("server_spawn_missing");
    }

    private LocalCharacterVisualSlot FindLocalCharacterVisualSlot(string characterId)
    {
        if (localCharacterVisualSlots == null)
        {
            return null;
        }

        for (int index = 0; index < localCharacterVisualSlots.Length; index++)
        {
            LocalCharacterVisualSlot slot = localCharacterVisualSlots[index];
            if (slot != null && string.Equals(slot.characterId, characterId, System.StringComparison.Ordinal))
            {
                return slot;
            }
        }

        return null;
    }

    private void StopLocalPlayerInput()
    {
        if (TryGetLocalPlayerInputController(out LocalPlayerInputController inputController))
        {
            inputController.SetInputEnabled(false);
        }
    }

    private bool TryGetLocalPlayerInputController(out LocalPlayerInputController inputController)
    {
        inputController = localPlayerInputController;
        if (inputController != null)
        {
            return true;
        }

        localPlayerInputController = null;
        return false;
    }

    private void SendLeaveWorld()
    {
        if (networkManager == null || !networkManager.IsConnected)
        {
            return;
        }

        if (AuthSession.Instance == null || string.IsNullOrEmpty(AuthSession.Instance.UserId))
        {
            return;
        }

        LeaveWorldRequest request = new LeaveWorldRequest();
        request.userId = AuthSession.Instance.UserId;
        request.username = AuthSession.Instance.Username;

        networkManager.Send(request);
    }
}

[System.Serializable]
public class LocalCharacterVisualSlot
{
    public string characterId;
    public GameObject prefab;

    public LocalCharacterVisualSlot()
    {
    }

    public LocalCharacterVisualSlot(string characterId)
    {
        this.characterId = characterId;
    }
}
