$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$targeting = Get-Content -LiteralPath (Join-Path $root 'Assets/代码/Scripts/Combat/MonsterTargetingController.cs') -Raw
$selection = Get-Content -LiteralPath (Join-Path $root 'Assets/代码/Scripts/Combat/CombatTargetSelection.cs') -Raw
$combat = Get-Content -LiteralPath (Join-Path $root 'Assets/代码/Scripts/Combat/LocalPlayerCombatController.cs') -Raw
$input = Get-Content -LiteralPath (Join-Path $root 'Assets/代码/Scripts/Player/AuthorityMovement/LocalPlayerInputController.cs') -Raw

function Read-Method([string] $source, [string] $signature) {
    $start = $source.IndexOf($signature)
    if ($start -lt 0) { throw "Missing production method: $signature" }
    $body = $source.IndexOf('{', $start)
    $depth = 1
    for ($end = $body + 1; $end -lt $source.Length; $end++) {
        if ($source[$end] -eq '{') { $depth++ }
        if ($source[$end] -eq '}') { $depth-- }
        if ($depth -eq 0) { return $source.Substring($start, $end - $start + 1) }
    }
    throw "Unclosed production method: $signature"
}

$combatMethods = @(
    [regex]::Match($combat, '(?s)internal CombatTargetSelection LockedTarget =>.*?;').Value
    (Read-Method $combat 'internal void ClearCombatTarget(')
    (Read-Method $combat 'internal bool TryPickTargetUnderPointer(')
    (Read-Method $combat 'internal bool TryCycleEnemyTarget(')
    (Read-Method $combat 'internal void ToggleClickedTargetLock(')
    (Read-Method $combat 'public bool TrySendBasicAttack(')
    (Read-Method $combat 'private sealed class PendingCombatApproach')
    [regex]::Match($combat, '(?s)private static bool SameTarget\(.*?;').Value
    (Read-Method $combat 'private bool TryGetMonsterBasicAttackRanges(')
    (Read-Method $combat 'private static Vector3 ApproachTargetPosition(')
    (Read-Method $combat 'private PendingCombatApproach GetCurrentCombatApproach(')
    (Read-Method $combat 'internal bool LimitMonsterApproachMovement(')
    (Read-Method $combat 'internal static bool LimitMonsterApproachStep(')
    (Read-Method $combat 'internal bool TryHoldMonsterApproachAtAttackRange(')
    (Read-Method $combat 'internal bool TryReadCombatApproach(')
    [regex]::Match($combat, '(?s)private bool IsInsideApproachRange\(Vector3 delta,.*?;').Value
    (Read-Method $combat 'private void FaceAttackTarget(')
) -join "`n"
$clickMethod = Read-Method $input 'private void HandleTargetRightClick('

$harness = @'
namespace UnityEngine
{
    [AttributeUsage(AttributeTargets.Class)] public class DisallowMultipleComponent : Attribute { }
    [AttributeUsage(AttributeTargets.Field)] public class SerializeField : Attribute { }
    [AttributeUsage(AttributeTargets.Field)] public class MinAttribute : Attribute { public MinAttribute(float n) { } }
    [AttributeUsage(AttributeTargets.Field)] public class RangeAttribute : Attribute { public RangeAttribute(float a, float b) { } }
    public class GameObject
    {
        public readonly List<object> Components = new List<object>();
        public readonly Transform transform;
        public bool activeSelf = true;
        public int layer;
        public bool activeInHierarchy => activeSelf && (transform.parent == null || transform.parent.gameObject.activeInHierarchy);
        public GameObject() { transform = new Transform { gameObject = this }; }
        public void SetActive(bool active) { activeSelf = active; }
    }
    public class Transform
    {
        public GameObject gameObject;
        public Transform parent;
        public Vector3 position, forward = new Vector3(0, 0, 1);
        public Quaternion rotation;
        public bool TryGetComponent<T>(out T value) where T : class
        { value = gameObject.Components.OfType<T>().FirstOrDefault(); return value != null; }
        public T GetComponentInParent<T>() where T : class
        {
            for (Transform t = this; t != null; t = t.parent)
                if (t.TryGetComponent(out T result)) return result;
            return null;
        }
        public T GetComponentInChildren<T>() where T : class => null;
        public bool IsChildOf(Transform root)
        {
            for (Transform t = this; t != null; t = t.parent)
                if (t == root) return true;
            return false;
        }
    }
    public struct Quaternion
    {
        public static Quaternion Euler(float x, float y, float z) => default;
    }
    public class MonoBehaviour
    {
        private static readonly List<MonoBehaviour> Objects = new List<MonoBehaviour>();
        public readonly GameObject gameObject = new GameObject();
        public Transform transform => gameObject.transform;
        public bool enabled = true;
        public bool isActiveAndEnabled => enabled && gameObject.activeInHierarchy;
        public MonoBehaviour() { gameObject.Components.Add(this); Objects.Add(this); }
        public T GetComponent<T>() where T : class { transform.TryGetComponent(out T result); return result; }
        public T GetComponentInParent<T>() where T : class => transform.GetComponentInParent<T>();
        public static T[] FindObjectsOfType<T>() where T : MonoBehaviour => Objects.OfType<T>().Where(x => x.isActiveAndEnabled).ToArray();
        public static T FindObjectOfType<T>() where T : MonoBehaviour => FindObjectsOfType<T>().FirstOrDefault();
        public static void ResetObjects() { Objects.Clear(); }
    }
    public struct Bounds { public Vector3 center; }
    public class Collider : MonoBehaviour { public bool isTrigger; public Bounds bounds; }
    public class Camera : MonoBehaviour
    {
        public static Camera main;
        public static Camera[] allCameras => main == null ? new Camera[0] : new[] { main };
        public Ray ScreenPointToRay(Vector3 position) => new Ray();
        public Vector3 WorldToViewportPoint(Vector3 position) =>
            new Vector3(0.5f + position.x / 40f, 0.5f, position.z);
    }
    public struct Ray { }
    public struct RaycastHit { public Collider collider; public float distance; public Transform transform => collider.transform; }
    public enum QueryTriggerInteraction { Collide, Ignore }
    public static class Physics
    {
        public const int DefaultRaycastLayers = ~0;
        public static RaycastHit[] Hits = new RaycastHit[0];
        public static Func<Vector3, RaycastHit[]> SightHits;
        public static RaycastHit[] RaycastAll(Ray ray, float distance, int layers, QueryTriggerInteraction triggers)
            => Hits.Where(h => h.distance <= distance && (layers & (1 << h.collider.gameObject.layer)) != 0).ToArray();
        public static RaycastHit[] RaycastAll(Vector3 origin, Vector3 direction, float distance, int layers,
            QueryTriggerInteraction triggers) => SightHits?.Invoke(direction) ?? Array.Empty<RaycastHit>();
    }
    public struct LayerMask { public int value; public static implicit operator LayerMask(int n) => new LayerMask { value = n }; public static implicit operator int(LayerMask m) => m.value; }
    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float a, float b, float c) { x = a; y = b; z = c; }
        public float sqrMagnitude => x*x + y*y + z*z;
        public float magnitude => (float)Math.Sqrt(sqrMagnitude);
        public Vector3 normalized => magnitude > 0 ? new Vector3(x/magnitude,y/magnitude,z/magnitude) : default;
        public static Vector3 zero => default;
        public static Vector3 up => new Vector3(0,1,0);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x+b.x, a.y+b.y, a.z+b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x-b.x, a.y-b.y, a.z-b.z);
        public static Vector3 operator /(Vector3 a, float divisor) => new Vector3(a.x/divisor, a.y/divisor, a.z/divisor);
        public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static float Angle(Vector3 a, Vector3 b) => (float)(Math.Acos(Math.Clamp((a.x*b.x+a.y*b.y+a.z*b.z)/(a.magnitude*b.magnitude), -1f, 1f))*180d/Math.PI);
    }
    public static class Mathf
    {
        public const float Rad2Deg = (float)(180d/Math.PI);
        public static float Abs(float n) => Math.Abs(n);
        public static float Min(float a, float b) => Math.Min(a, b);
        public static float Atan2(float a, float b) => (float)Math.Atan2(a,b);
        public static float Repeat(float a, float b) => a-(float)Math.Floor(a/b)*b;
    }
    public static class Input
    {
        public static bool Left, Right, Down, Up;
        public static Vector3 mousePosition;
        public static bool GetMouseButton(int index) => index == 0 ? Left : Right;
        public static bool GetMouseButtonDown(int index) => Down;
        public static bool GetMouseButtonUp(int index) => Up;
    }
    public static class Time { public static float unscaledTime; }
}
namespace UnityEngine.EventSystems
{
    public class EventSystem
    {
        public static EventSystem current;
        public bool OverUi;
        public bool IsPointerOverGameObject() => OverUi;
    }
}
public class RemotePlayerSync : MonoBehaviour
{
    public long CharacterDbId;
    public long VisibilityRevision;
    public bool IsDead;
    public GameObject SelectionRing = new GameObject();
    public void SetSelectionRingVisible(bool visible) { SelectionRing.SetActive(visible); }
}
public class MonsterNetworkView : MonoBehaviour
{
    public bool HasAuthoritativeSpawnGeneration;
    public long SpawnGeneration;
    public string EntityId;
    public bool Alive = true;
    public bool OverheadSelected;
    public float CollisionRadius = .6f;
    public float DesiredGap = .2f;
    public Vector3 ApproachTravel;
    public bool IsTargetable => Alive && isActiveAndEnabled;
    public GameObject SelectionRing = new GameObject();
    internal bool TryGetApproachPositions(double startTime, double endTime, out Vector3 start, out Vector3 end)
    {
        start = transform.position;
        end = start + ApproachTravel;
        return true;
    }
    public void SetSelected(bool selected)
    {
        SelectionRing.SetActive(selected);
        OverheadSelected = selected;
    }
}
public class ThirdPersonCameraFollow : MonoBehaviour { public void AlignWithAttackFacing(float yaw) { } }
public class LootClickBridge : MonoBehaviour { public bool TryGetLootUnderPointer(out object loot) { loot = null; return false; } }
public static class MapTeleporterInteraction { public static object FindTeleporterUnderPointer(Camera c, Vector3 p) => null; }
public class LocalPlayerVisualSmoother
{
    public Vector3 VisualWorldPosition;
    public float FacingYaw;
    public void ClearCombatFacing() { }
    public void FaceCombatTargetImmediately(float yaw) { FacingYaw = yaw; }
}
public class CombatActionRequest { public long actionSequence, clientTick; public string actionId, targetType, targetId; public float aimYaw; }
public class NetworkManager
{
    public static NetworkManager Instance = new NetworkManager();
    public bool IsConnected = true;
    public long ConnectionEpoch = 1;
    public bool MovementReady = true, SceneOperationsPaused;
    public string SceneSessionId = "map-a";
    public bool AreLocalPlayerActionsBlocked;
    public CombatActionRequest LastAttack;
    public bool SendCombatAction(CombatActionRequest request) { LastAttack = request; return true; }
}
public sealed class GameSession : MonoBehaviour {
    public bool IsWorldReady = true, PvpEnabled = true, InSafeZone, IsLocalPlayerDead;
    public long LocalCharacterDbId = 42;
    public string SceneSessionId = "map-a";
    public SkillSnapshot LocalSkillSnapshot;
    public float PlayerRadius = .5f, AttackEdgeRange = .3f;
    internal bool TryGetMonsterBasicAttackSettings(out float edgeRange, out float playerRadius)
    {
        edgeRange = AttackEdgeRange;
        playerRadius = PlayerRadius;
        return true;
    }
    internal bool CanCycleToPlayer(Vector3 from, Vector3 target) => PvpEnabled && !InSafeZone;
}
public sealed class SkillSnapshot { public SkillSnapshotEntry[] skills; }
public sealed class SkillSnapshotEntry { public string skillId; public SkillProgress progress; }
public sealed class SkillProgress { public SkillAttributes attributes; }
public sealed class SkillAttributes { public double range; }
public sealed class CombatEntityMessage { public string entityType, entityId; }
public sealed class CombatEventMessage {
    public string eventType;
    public int damage;
    public CombatEntityMessage source, target;
}
public sealed class CombatMessageReceiver : MonoBehaviour {
    public event Action<CombatEventMessage> CombatEventApplied;
    public event Action<CombatEventMessage> MonsterHitConfirmed;
    public void Damage(string type, string id) => CombatEventApplied?.Invoke(new CombatEventMessage {
        eventType = "damage", damage = 1,
        source = new CombatEntityMessage { entityType = "player", entityId = "42" },
        target = new CombatEntityMessage { entityType = type, entityId = id }
    });
}
public enum GameInputAction { ToggleTarget, PickUpLoot, OpenTeleporter, MonsterInspection }
public static class GameKeyboardInput
{
    public static bool InspectionPressed;
    public static bool WasPressed(GameInputAction action) => action == GameInputAction.MonsterInspection && InspectionPressed;
}
public static class GameplayUiInputGuard { public static bool BlocksWindowShortcuts; }
public sealed class LocalPlayerProvider
{
    public static LocalPlayerProvider Instance;
    public Transform PlayerTransform;
}
public static class GamePointerInput
{
    public static bool Dragging;
    public static bool PressedInWorld(GameInputAction action) => Input.Down;
    public static bool HeldInWorld(GameInputAction action) => Input.Right;
    public static bool ClickedInWorld(GameInputAction action) => Input.Up && !Input.Left && !Dragging;
}
public class LocalPlayerCombatController : MonoBehaviour
{
    public MonsterTargetingController targetingController;
    public LocalPlayerVisualSmoother visualSmoother = new LocalPlayerVisualSmoother();
    private ThirdPersonCameraFollow cameraFollow;
    public bool combatEnabled = true;
    private long nextActionSequence;
    private string basicAttackActionId = "basic_attack";
    private float basicAttackRange = 15f;
    private const float ApproachStallSeconds = 1.5f;
    private const float MonsterAttackMarginWaitSeconds = 0.25f;
    private float attackMaxVerticalDifference = 3f;
    private PendingCombatApproach pendingCombatApproach;
    private readonly List<int> recentAttacks = new List<int>();
    private void ResolveReferences() { }
    private void CancelCombatApproach(string reason = null) { pendingCombatApproach = null; }
    private float ApproachStoppingRange(float range) => range;
    private void BeginCombatApproach(CombatTargetSelection target, string skill, float range, GameSession session)
    {
        pendingCombatApproach = new PendingCombatApproach
        {
            Target = target, SkillId = skill, Range = range, Session = session,
            ConnectionEpoch = NetworkManager.Instance.ConnectionEpoch, SceneSessionId = NetworkManager.Instance.SceneSessionId,
            LastProgressPosition = transform.position, LastProgressAt = Time.unscaledTime
        };
    }
    private void TrackAttackForLock(NetworkManager network, string action, long sequence) { }
__COMBAT__
}
public static class GameNoticeService
{
    public static void Show(string message) { }
}
public class LocalPlayerInputController : MonoBehaviour
{
    public LocalPlayerCombatController combatController;
    public ThirdPersonCameraFollow cameraFollow = new ThirdPersonCameraFollow();
    private CombatTargetSelection rightClickTarget;
    private void ResolveCombatController() { }
    public void Tick(bool blocked = false) { HandleTargetRightClick(blocked); }
__CLICK__
}
public static class PlayerTargetLockTests
{
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Update(MonsterTargetingController targeting)
    { typeof(MonsterTargetingController).GetMethod("LateUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(targeting, null); }
    private static Collider Body(MonoBehaviour owner)
    { var collider = new Collider(); collider.transform.parent = owner.transform; return collider; }
    private static void PointAt(Collider body)
    { Physics.Hits = new[] { new RaycastHit { collider = body, distance = 3 } }; }
    private static void Click(LocalPlayerInputController input)
    {
        Input.Down = Input.Right = true; Input.Up = false; input.Tick();
        Input.Down = Input.Right = false; Input.Up = true; input.Tick(); Input.Up = false;
    }
    private static MonsterNetworkView Mob(string id, float x, float z)
    {
        var target = new MonsterNetworkView { EntityId = id };
        target.transform.position = new Vector3(x, 0, z);
        target.SelectionRing.SetActive(false);
        return target;
    }
    private static void CheckTargetCycling()
    {
        MonoBehaviour.ResetObjects();
        Camera.main = new Camera();
        NetworkManager.Instance = new NetworkManager();
        var session = new GameSession();
        var receiver = new CombatMessageReceiver();
        var targeting = new MonsterTargetingController();
        typeof(MonsterTargetingController).GetMethod("OnEnable",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(targeting, null);
        var combat = new LocalPlayerCombatController { targetingController = targeting };
        var near = Mob("near", 0, 4);
        var far = Mob("far", 0, 9);
        Mob("behind", 0, -2);
        Mob("very-far", 0, 50);
        Mob("outside-view", -22, 2);
        Mob("dead", 0, 1).Alive = false;
        Mob("covered", 1, 2);
        var wall = new Collider();
        Physics.SightHits = direction => direction.x > 0.1f
            ? new[] { new RaycastHit { collider = wall, distance = 1 } } : Array.Empty<RaycastHit>();
        var other = new RemotePlayerSync { CharacterDbId = 43 };
        other.transform.position = new Vector3(0, 0, 2);
        other.SelectionRing.SetActive(false);
        Check(combat.TryCycleEnemyTarget() && targeting.LockedTarget.EntityId == "near" && near.OverheadSelected,
            "Initial Tab must select the closest eligible visible enemy, excluding unconfirmed players.");
        far.transform.position = new Vector3(0, 0, 3);
        Check(combat.TryCycleEnemyTarget() && targeting.LockedTarget.EntityId == "far" && !near.OverheadSelected,
            "Tab must skip dead, covered, out-of-view and out-of-range targets.");
        Check(combat.TryCycleEnemyTarget() && targeting.LockedTarget.EntityId == "near"
            && NetworkManager.Instance.LastAttack == null, "Tab wraps without attacking.");
        receiver.Damage("monster", "far");
        Check(combat.TryCycleEnemyTarget() && targeting.LockedTarget.EntityId == "far"
            && !combat.TryCycleEnemyTarget(), "An eligible engaged target must take precedence.");
        far.Alive = false;
        Check(combat.TryCycleEnemyTarget() && targeting.LockedTarget.EntityId == "near",
            "With no visible engaged target, Tab must select a nearby new enemy.");
        receiver.Damage("player", "43");
        Check(combat.TryCycleEnemyTarget() && targeting.LockedTarget.EntityId == "43",
            "Recently confirmed PvP opponents can be cycled in an eligible map.");
        session.InSafeZone = true;
        Check(combat.TryCycleEnemyTarget() && targeting.LockedTarget.EntityId == "near",
            "Tab must leave the opponent out of the cycle in a safe zone.");
        session.InSafeZone = false;
        session.SceneSessionId = "map-b";
        Check(!combat.TryCycleEnemyTarget() && targeting.LockedTarget.EntityId == "near",
            "Combat targeting history must not carry across map transfers.");
    }
    private static void CheckBlockedMonsterApproach()
    {
        var targeting = new MonsterTargetingController();
        var combat = new LocalPlayerCombatController { targetingController = targeting };
        var monster = new MonsterNetworkView { EntityId = "blocked-monster" };
        var session = new GameSession();
        monster.transform.position = new Vector3(2f, 0f, 0f);
        Check(targeting.TryLockMonster(monster), "The monster must be eligible for combat.");
        Time.unscaledTime = 0f;
        Check(!combat.TrySendBasicAttack(2, 0, session), "An out-of-range request must start an approach.");
        monster.transform.position = new Vector3(1.35f, 0f, 0f);
        Check(combat.TryReadCombatApproach(out var direction, out var basic) && basic && direction.x > 0f,
            "An unobstructed approach should still aim for the preferred stopping distance.");
        combat.transform.position = new Vector3(1f, 0f, 0f);
        monster.transform.position = new Vector3(2.35f, 0f, 0f);
        Time.unscaledTime = 0.3f;
        Check(combat.TryReadCombatApproach(out direction, out basic) && basic && direction.sqrMagnitude == 0f,
            "An approach must stop when a moving monster remains inside legal reach without closing the gap.");
        Check(combat.TrySendBasicAttack(3, 0, session) && NetworkManager.Instance.LastAttack.targetId == "blocked-monster",
            "The attack must be sent with the locked monster after the approach stops.");
        monster.transform.position = new Vector3(3f, 0f, 0f);
        Check(!combat.TrySendBasicAttack(4, 0, session), "A second out-of-range request must start an approach.");
        Time.unscaledTime = 2f;
        Check(!combat.TryReadCombatApproach(out _, out _), "A stalled approach outside legal reach must cancel.");
        Check(!combat.TrySendBasicAttack(5, 0, session), "The approach must be available again after cancellation.");
        monster.transform.position = new Vector3(2.35f, 4f, 0f);
        Time.unscaledTime = 4f;
        Check(!combat.TryReadCombatApproach(out _, out _), "The fallback must respect the height limit.");
    }

    private static void CheckMonsterApproachStop()
    {
        var targeting = new MonsterTargetingController();
        var combat = new LocalPlayerCombatController { targetingController = targeting };
        var monster = new MonsterNetworkView { EntityId = "red-flower", CollisionRadius = 1.5f, DesiredGap = .2f };
        var session = new GameSession { PlayerRadius = .3f, AttackEdgeRange = .5f };
        monster.transform.position = new Vector3(4f, 0f, 0f);
        Check(targeting.TryLockMonster(monster), "Lock the test monster.");
        Check(!combat.TrySendBasicAttack(10, 0f, session), "Start approaching from outside attack reach.");

        combat.transform.position = new Vector3(122.0352f, 20.7577648f, 12.0716629f);
        monster.transform.position = new Vector3(123.6558944f, 20.7999937f, 13.2435657f);
        foreach (int ms in new[] { 16, 16, 16, 6 })
        {
            var movement = new Vector3(4.0314646f * ms * .001f, -.015f, 2.9151187f * ms * .001f);
            Check(combat.LimitMonsterApproachMovement(0, ms * .001, ref movement) &&
                Math.Abs(movement.x) < .00001f && Math.Abs(movement.z) < .00001f && movement.y == -.015f,
                "The logged 54 ms movement must stop at the push-out boundary while preserving ground support.");
        }
        Check(combat.TryHoldMonsterApproachAtAttackRange(), "Stopping at two meters is within legal attack reach.");
        monster.transform.position = new Vector3(123.77829f, 20.7999937f, 13.33207f);
        Check(combat.TryReadCombatApproach(out var direction, out bool basic) && basic && direction.sqrMagnitude == 0f,
            "After stopping, remain idle if the target only retreats within attack reach.");
        monster.transform.position = new Vector3(125f, 20.7999937f, 14f);
        Check(combat.TryReadCombatApproach(out direction, out basic) && basic && direction.sqrMagnitude > 0f,
            "Resume approach when the target retreats out of reach.");

        combat.transform.position = Vector3.zero;
        monster.transform.position = new Vector3(2.13f, 0f, 0f);
        monster.ApproachTravel = new Vector3(-.08f, 0f, 0f);
        var headOn = new Vector3(.09f, -.015f, 0f);
        Check(combat.LimitMonsterApproachMovement(0, .016, ref headOn) && Math.Abs(headOn.x - .05f) < .00001f,
            "Reserve the approaching monster's whole substep when clipping the player's movement.");
        monster.ApproachTravel = new Vector3(.08f, 0f, 0f);
        var retreating = new Vector3(.09f, -.015f, 0f);
        Check(!combat.LimitMonsterApproachMovement(0, .016, ref retreating) && retreating.x == .09f,
            "A retreating monster does not cause premature stopping.");

        monster.CollisionRadius = .7f;
        monster.DesiredGap = .12f;
        monster.transform.position = new Vector3(1.2f, 2.5f, 0f);
        monster.ApproachTravel = new Vector3(-.03f, 0f, 0f);
        var smallerFlyingMonster = new Vector3(.08f, -.015f, 0f);
        Check(combat.LimitMonsterApproachMovement(0, .016, ref smallerFlyingMonster) &&
            Math.Abs(smallerFlyingMonster.x - .05f) < .00001f,
            "A smaller moving monster uses its own radius, gap and travel on the horizontal plane.");
        monster.transform.position = new Vector3(1.2f, 4f, 0f);
        Check(!combat.TryHoldMonsterApproachAtAttackRange(), "Stopping horizontally does not bypass attack height.");

        session.AttackEdgeRange = .1f;
        var incompatible = new Vector3(.08f, 0f, 0f);
        Check(!combat.LimitMonsterApproachMovement(0, .016, ref incompatible),
            "An incompatible attack range must not be treated as a legal stop.");
        combat.ClearCombatTarget();
        var unchanged = new Vector3(.08f, 0f, 0f);
        Check(!combat.LimitMonsterApproachMovement(0, .016, ref unchanged) && unchanged.x == .08f,
            "A cancelled approach must leave ordinary movement alone.");
    }

    public static void Run()
    {
        MonoBehaviour.ResetObjects(); Camera.main = new Camera();
        var targeting = new MonsterTargetingController();
        var combat = new LocalPlayerCombatController { targetingController = targeting };
        var input = new LocalPlayerInputController { combatController = combat };
        LocalPlayerProvider.Instance = new LocalPlayerProvider { PlayerTransform = combat.transform };
        var player = new RemotePlayerSync { CharacterDbId = 41 };
        player.transform.position = new Vector3(10, 0, 0); player.SelectionRing.SetActive(false);
        var body = Body(player); PointAt(body); Click(input);
        Check(targeting.LockedTarget.EntityType == "player" && targeting.LockedTarget.EntityId == "41" && player.SelectionRing.activeSelf,
            "Right click on a player's model collider must lock the root player and show its ring.");
        var monster = new MonsterNetworkView { EntityId = "monster_1" }; monster.SelectionRing.SetActive(false);
        var monsterBody = Body(monster); PointAt(monsterBody);
        Check(targeting.TryResolveCombatTarget(out var selected) && selected.EntityId == "41",
            "A locked player must remain the combat target after moving the pointer onto a monster.");
        Check(combat.TrySendBasicAttack(1, 0, new GameSession()) && NetworkManager.Instance.LastAttack.targetType == "player"
            && NetworkManager.Instance.LastAttack.targetId == "41" && Math.Abs(NetworkManager.Instance.LastAttack.aimYaw - 90) < .001f
            && Math.Abs(combat.visualSmoother.FacingYaw - 90) < .001f,
            "Basic attack requests and character facing must use the locked player's identity and yaw.");
        Click(input);
        Check(targeting.LockedTarget.EntityType == "monster" && !player.SelectionRing.activeSelf && monster.SelectionRing.activeSelf,
            "Switching from player to monster must hide the old ring and show the new ring.");
        Check(monster.OverheadSelected, "The locked monster must receive the overhead selection state.");
        // Protocol-backed inspection is validated by MonsterInspectionSession and the Unity scene probe.
        var otherMonster = new MonsterNetworkView { EntityId = "monster_2" };
        var otherBody = Body(otherMonster); PointAt(otherBody); Click(input);
        Check(!monster.OverheadSelected && otherMonster.OverheadSelected,
            "Switching monsters must clear the old overhead selection and select the new one.");
        Click(input);
        Check(!otherMonster.OverheadSelected && !targeting.LockedTarget.IsValid,
            "Clicking the selected monster again must clear its overhead selection.");
        PointAt(monsterBody); Click(input); monster.Alive = false; Update(targeting);
        Check(!monster.OverheadSelected && !targeting.LockedTarget.IsValid,
            "A monster becoming untargetable must clear its overhead selection.");
        monster.Alive = true; Click(input);
        PointAt(body); Click(input);
        Check(!monster.SelectionRing.activeSelf && !monster.OverheadSelected && player.SelectionRing.activeSelf,
            "Switching back to a player must clear the monster ring and overhead selection.");
        Click(input);
        Check(!targeting.LockedTarget.IsValid && !player.SelectionRing.activeSelf, "Right clicking the same player again must cancel its lock.");
        Click(input); player.IsDead = true;
        targeting.ReadInspectionSelection(out var downedSelection, out long inspectionRevision);
        Check(downedSelection.TargetTransform == player.transform, "Inspection can read a selected player on the frame they go down.");
        Update(targeting);
        Check(!targeting.LockedTarget.IsValid && !player.SelectionRing.activeSelf, "A player's death must release its lock and ring.");
        Check(!targeting.TryPickTargetUnderPointer(out _), "Dead players must not be selectable.");
        targeting.ReadInspectionSelection(out downedSelection, out long retainedRevision);
        Check(downedSelection.TargetTransform == player.transform && inspectionRevision == retainedRevision,
            "Dropping a dead player's combat lock must preserve an existing inspection of the same visible instance.");
        player.VisibilityRevision++;
        targeting.ReadInspectionSelection(out downedSelection, out _);
        Check(!downedSelection.IsValid, "An old inspection selection must not follow the same player into a new visibility lifetime.");
        Update(targeting);
        player.IsDead = false; Click(input); player.gameObject.SetActive(false); Update(targeting);
        Check(!targeting.LockedTarget.IsValid && !player.SelectionRing.activeSelf, "A leaving player must release its lock and ring.");
        player.gameObject.SetActive(true); Click(input); player.CharacterDbId = 42; Update(targeting);
        Check(!targeting.LockedTarget.IsValid && !player.SelectionRing.activeSelf, "A stale character identity must invalidate the lock.");
        player.CharacterDbId = 41;
        var legacy = new RemotePlayerSync { CharacterDbId = 0, enabled = false }; legacy.transform.parent = player.transform;
        PointAt(Body(legacy)); Click(input);
        Check(targeting.LockedTarget.TargetTransform == player.transform, "A disabled model-side sync must not hide the real parent player.");
        combat.ClearCombatTarget();
        var wall = new Collider(); Physics.Hits = new[] { new RaycastHit { collider = body, distance = 3 }, new RaycastHit { collider = wall, distance = 1 } };
        Click(input); Check(!targeting.LockedTarget.IsValid, "Right-click locking must not select a player through a solid wall.");
        PointAt(body); GamePointerInput.Dragging = true; Click(input); GamePointerInput.Dragging = false;
        Check(!targeting.LockedTarget.IsValid, "Right-drag camera movement must not lock a player.");
        EventSystem.current = new EventSystem { OverUi = true }; Click(input); EventSystem.current = null;
        Check(!targeting.LockedTarget.IsValid, "Clicks over UI must not lock a player.");
        Input.Left = true; Click(input); Input.Left = false;
        Check(!targeting.LockedTarget.IsValid, "Both-button movement must not lock a player.");
        Click(input); combat.combatEnabled = false; Click(input);
        Check(targeting.LockedTarget.IsValid, "Disabled combat input must not toggle an existing selection.");
        combat.combatEnabled = true; combat.ClearCombatTarget();
        Check(!targeting.LockedTarget.IsValid && !player.SelectionRing.activeSelf, "Clearing combat must clear the player's ring.");
        CheckTargetCycling();
        CheckBlockedMonsterApproach();
        CheckMonsterApproachStop();
    }
}
'@
$harness = $harness.Replace('__COMBAT__', $combatMethods).Replace('__CLICK__', $clickMethod)
$sources = (@($targeting, $selection, $harness) -join "`n") -replace '(?m)^using [^;]+;\r?\n', ''
$sources = "using System; using System.Collections.Generic; using System.Globalization; using System.Linq; using UnityEngine; using UnityEngine.EventSystems;`n" + $sources
Add-Type -TypeDefinition $sources -IgnoreWarnings -WarningAction SilentlyContinue
[PlayerTargetLockTests]::Run()
Write-Output 'PASS: target locking, attack facing, stationary and head-on monster approach, and range/lifecycle guards.'
