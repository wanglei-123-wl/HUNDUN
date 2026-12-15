using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class MonsterTargetingController : MonoBehaviour
{
    private const float RecentEngagementSeconds = 8f;

    [SerializeField] private Camera targetCamera;
    [SerializeField, Min(0.1f)] private float maxTargetDistance = 100f;
    [SerializeField, Min(0.1f)] private float fallbackTargetDistance = 12f;
    [SerializeField, Range(0f, 180f)] private float fallbackHalfAngle = 60f;
    [SerializeField, Min(0.1f)] private float cycleTargetDistance = 40f;
    [SerializeField] private LayerMask targetLayers = ~0;

    private CombatTargetSelection currentTarget;
    private MonsterNetworkView targetMonster;
    private RemotePlayerSync targetPlayer;
    private (CombatTargetSelection Target, RemotePlayerSync Player, long VisibilityRevision, long SelectionRevision) downedInspection;
    private GameSession gameSession;
    private CombatMessageReceiver combatReceiver;
    private long engagementEpoch;
    private string engagementScene;
    private long engagementCharacterId;
    private readonly List<(string Type, string Id, float ExpiresAt)> engagements =
        new List<(string, string, float)>();
    private readonly List<(CombatTargetSelection Target, float Score, bool Engaged)> cycleTargets =
        new List<(CombatTargetSelection, float, bool)>();
    private readonly List<CombatTargetSelection> cycleOrder = new List<CombatTargetSelection>();
    private long lastCycleRevision = -1;

    public CombatTargetSelection CurrentTarget => IsValidTarget(currentTarget)
        ? currentTarget
        : default;

    public CombatTargetSelection LockedTarget => CurrentTarget;
    internal long SelectionRevision { get; private set; }

    private void OnEnable()
    {
        gameSession = FindObjectOfType<GameSession>();
        combatReceiver = FindObjectOfType<CombatMessageReceiver>();
        if (combatReceiver != null)
        {
            combatReceiver.CombatEventApplied += TrackEngagement;
            combatReceiver.MonsterHitConfirmed += TrackEngagement;
        }
    }

    private void LateUpdate()
    {
        if (currentTarget.EntityId != null && !CurrentTarget.IsValid)
            ClearInvalidTarget();
        if (downedInspection.Target.IsValid && !IsVisiblePlayer(downedInspection.Target,
                downedInspection.Player, downedInspection.VisibilityRevision))
            downedInspection = default;
    }

    internal void ReadInspectionSelection(out CombatTargetSelection target, out long revision)
    {
        target = CurrentTarget;
        revision = SelectionRevision;
        if (target.IsValid) return;
        if (IsSelectedPlayerDowned())
        {
            target = currentTarget;
            return;
        }
        if (IsVisiblePlayer(downedInspection.Target, downedInspection.Player, downedInspection.VisibilityRevision))
        {
            target = downedInspection.Target;
            revision = downedInspection.SelectionRevision;
        }
    }

    private bool IsSelectedPlayerDowned() => targetPlayer != null && targetPlayer.IsDead
        && IsVisiblePlayer(currentTarget, targetPlayer, targetPlayer.VisibilityRevision);

    private static bool IsVisiblePlayer(CombatTargetSelection target, RemotePlayerSync player, long revision) =>
        target.EntityType == "player" && player != null && player.isActiveAndEnabled
        && player.VisibilityRevision == revision && player.CharacterDbId > 0
        && player.CharacterDbId.ToString(CultureInfo.InvariantCulture) == target.EntityId;

    private void ClearInvalidTarget()
    {
        var inspection = IsSelectedPlayerDowned()
            ? (currentTarget, targetPlayer, targetPlayer.VisibilityRevision, SelectionRevision)
            : default;
        ClearTarget();
        downedInspection = inspection;
    }

    private void OnDisable()
    {
        if (combatReceiver != null)
        {
            combatReceiver.CombatEventApplied -= TrackEngagement;
            combatReceiver.MonsterHitConfirmed -= TrackEngagement;
        }
        engagements.Clear();
        cycleOrder.Clear();
        ClearTarget();
    }

    internal bool TryCycleEnemyTarget()
    {
        if (!isActiveAndEnabled) return false;
        ResolveCamera();
        if (targetCamera == null || !targetCamera.isActiveAndEnabled) return false;

        RefreshEngagementContext();
        cycleTargets.Clear();
        foreach (MonsterNetworkView monster in FindObjectsOfType<MonsterNetworkView>())
            if (TryCreateMonsterTarget(monster, out CombatTargetSelection target) && monster.SelectionRing != null)
                AddCycleCandidate(target, IsEngaged(target));

        if (gameSession != null && gameSession.PvpEnabled)
        {
            foreach (RemotePlayerSync player in FindObjectsOfType<RemotePlayerSync>())
                if (TryCreatePlayerTarget(player, out CombatTargetSelection target) && IsEngaged(target)
                    && gameSession.CanCycleToPlayer(transform.position, player.transform.position))
                    AddCycleCandidate(target, true);
        }

        if (cycleTargets.Exists(target => target.Engaged))
            cycleTargets.RemoveAll(target => !target.Engaged);
        if (cycleTargets.Count == 0)
        {
            cycleOrder.Clear();
            return false;
        }

        RefreshCycleOrder();
        int current = cycleOrder.IndexOf(currentTarget);
        int next = (current + 1) % cycleOrder.Count;
        if (next == current || !TryLockTarget(cycleOrder[next])) return false;
        lastCycleRevision = SelectionRevision;
        return true;
    }

    private void RefreshCycleOrder()
    {
        // Nearby movement can change scores without changing which targets can be selected.
        if (lastCycleRevision == SelectionRevision && cycleTargets.Count == cycleOrder.Count
            && cycleTargets.TrueForAll(candidate => cycleOrder.Contains(candidate.Target)))
            return;
        cycleTargets.Sort((left, right) =>
        {
            int result = left.Score.CompareTo(right.Score);
            if (result != 0) return result;
            result = string.CompareOrdinal(left.Target.EntityType, right.Target.EntityType);
            return result != 0 ? result : string.CompareOrdinal(left.Target.EntityId, right.Target.EntityId);
        });
        cycleOrder.Clear();
        foreach (var candidate in cycleTargets)
            cycleOrder.Add(candidate.Target);
    }

    private void AddCycleCandidate(CombatTargetSelection target, bool engaged)
    {
        if (!IsValidTarget(target)) return;
        Transform root = target.TargetTransform;
        float distance = (root.position - transform.position).magnitude;
        if (distance > cycleTargetDistance) return;

        Collider body = root.GetComponentInChildren<Collider>();
        Vector3 point = body != null ? body.bounds.center : root.position + Vector3.up;
        Vector3 viewport = targetCamera.WorldToViewportPoint(point);
        if (viewport.z <= 0f || viewport.x < 0f || viewport.x > 1f || viewport.y < 0f || viewport.y > 1f
            || !HasLineOfSight(root, point))
            return;

        float dx = viewport.x - 0.5f;
        float dy = viewport.y - 0.5f;
        cycleTargets.Add((target, distance + (dx * dx + dy * dy) * cycleTargetDistance, engaged));
    }

    private bool HasLineOfSight(Transform target, Vector3 point)
    {
        Vector3 origin = targetCamera.transform.position;
        Vector3 direction = point - origin;
        foreach (RaycastHit hit in Physics.RaycastAll(origin, direction.normalized, direction.magnitude,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            Transform obstacle = hit.transform;
            if (!obstacle.IsChildOf(transform) && !obstacle.IsChildOf(target)
                && obstacle.GetComponentInParent<MonsterNetworkView>() == null
                && obstacle.GetComponentInParent<RemotePlayerSync>() == null)
                return false;
        }
        return true;
    }

    private void TrackEngagement(CombatEventMessage message)
    {
        if (gameSession == null || !gameSession.IsWorldReady || gameSession.LocalCharacterDbId <= 0
            || message?.source == null || message.target == null
            || (message.eventType != "attack" && (message.eventType != "damage" || message.damage <= 0)))
            return;

        string localId = gameSession.LocalCharacterDbId.ToString(CultureInfo.InvariantCulture);
        CombatEntityMessage other = null;
        if (message.source.entityType == "player" && message.source.entityId == localId)
            other = message.target;
        else if (message.target.entityType == "player" && message.target.entityId == localId)
            other = message.source;
        if (other == null || (other.entityType != "monster" && other.entityType != "player")
            || (other.entityType == "player" && (other.entityId == localId || message.eventType != "damage")))
            return;

        RefreshEngagementContext();
        float now = Time.unscaledTime;
        engagements.RemoveAll(entry => entry.ExpiresAt <= now
            || (entry.Type == other.entityType && entry.Id == other.entityId));
        engagements.Add((other.entityType, other.entityId, now + RecentEngagementSeconds));
    }

    private void RefreshEngagementContext()
    {
        long epoch = NetworkManager.Instance?.ConnectionEpoch ?? 0;
        string scene = gameSession?.SceneSessionId;
        long characterId = gameSession?.LocalCharacterDbId ?? 0;
        if (epoch == engagementEpoch && scene == engagementScene && characterId == engagementCharacterId)
            return;
        engagements.Clear();
        cycleOrder.Clear();
        engagementEpoch = epoch;
        engagementScene = scene;
        engagementCharacterId = characterId;
    }

    private bool IsEngaged(CombatTargetSelection target) =>
        engagements.Exists(entry => entry.ExpiresAt > Time.unscaledTime
            && entry.Type == target.EntityType && entry.Id == target.EntityId);

    public bool TryResolveCombatTarget(out CombatTargetSelection target)
    {
        target = default;
        if (!isActiveAndEnabled) return false;

        CombatTargetSelection lockedTarget = LockedTarget;
        if (lockedTarget.IsValid)
        {
            target = lockedTarget;
            return true;
        }

        CombatTargetSelection previousTarget = CurrentTarget;
        if (currentTarget.EntityId != null && !previousTarget.IsValid)
            ClearInvalidTarget();

        ResolveCamera();
        if (targetCamera == null)
        {
            ClearTarget();
            return false;
        }

        if (TryRaycastTarget(out target))
            return true;

        if (TryGetFallbackMetrics(previousTarget, out _, out _))
        {
            target = previousTarget;
            return true;
        }

        if (TryFindBestFallbackTarget(out target))
            return true;

        ClearTarget();
        return false;
    }

    public void ClearTarget()
    {
        downedInspection = default;
        if (currentTarget.EntityId != null) SelectionRevision++;
        if (targetMonster != null)
            targetMonster.SetSelected(false);
        if (targetPlayer != null)
            targetPlayer.SetSelectionRingVisible(false);

        targetMonster = null;
        targetPlayer = null;
        currentTarget = default;
    }

    internal bool TryPickTargetUnderPointer(out CombatTargetSelection target)
    {
        target = default;
        if (!isActiveAndEnabled) return false;
        ResolveCamera();
        if (targetCamera == null) return false;

        foreach (RaycastHit hit in GetPointerHits(~0))
        {
            Collider collider = hit.collider;
            if ((targetLayers.value & (1 << collider.gameObject.layer)) != 0
                && TryCreatePointerTarget(collider, out target))
            {
                if (target.EntityType == "player"
                    || (target.TargetTransform.TryGetComponent(out MonsterNetworkView monster)
                        && monster.SelectionRing != null))
                    return true;
            }

            if (!collider.isTrigger)
                break;
        }

        target = default;
        return false;
    }

    internal bool TryLockMonster(MonsterNetworkView monster)
    {
        if (!isActiveAndEnabled || monster == null || monster.SelectionRing == null
            || !TryCreateMonsterTarget(monster, out CombatTargetSelection target))
            return false;

        return TryLockTarget(target);
    }

    internal bool TryLockTarget(CombatTargetSelection target)
    {
        if (!isActiveAndEnabled || !IsValidTarget(target)) return false;
        if (target.EntityType == "monster"
            && (!target.TargetTransform.TryGetComponent(out MonsterNetworkView monster)
                || monster.SelectionRing == null))
            return false;

        ConfirmCombatTarget(target);
        return true;
    }

    internal void ConfirmCombatTarget(CombatTargetSelection target)
    {
        if (!isActiveAndEnabled || !IsValidTarget(target)) return;
        if (currentTarget.TargetTransform == target.TargetTransform
            && currentTarget.EntityId == target.EntityId && currentTarget.EntityType == target.EntityType
            && currentTarget.SpawnGeneration == target.SpawnGeneration)
            return;

        ClearTarget();
        currentTarget = target;
        SelectionRevision++;
        target.TargetTransform.TryGetComponent(out targetMonster);
        target.TargetTransform.TryGetComponent(out targetPlayer);
        if (targetMonster != null)
            targetMonster.SetSelected(true);
        if (targetPlayer != null)
            targetPlayer.SetSelectionRingVisible(true);
    }

    private void ResolveCamera()
    {
        if (targetCamera != null) return;
        targetCamera = Camera.main;
        if (targetCamera != null) return;

        ThirdPersonCameraFollow cameraFollow = FindObjectOfType<ThirdPersonCameraFollow>();
        if (cameraFollow != null) targetCamera = cameraFollow.GetComponent<Camera>();
        if (targetCamera != null) return;

        Camera[] cameras = Camera.allCameras;
        for (int index = 0; index < cameras.Length; index++)
        {
            if (cameras[index] != null && cameras[index].isActiveAndEnabled)
            {
                targetCamera = cameras[index];
                return;
            }
        }
    }

    private bool TryRaycastTarget(out CombatTargetSelection target)
    {
        target = default;
        RaycastHit[] hits = GetPointerHits(targetLayers);

        for (int index = 0; index < hits.Length; index++)
        {
            if (TryCreatePointerTarget(hits[index].collider, out target)) return true;
        }

        return false;
    }

    private static bool TryCreatePointerTarget(Collider collider, out CombatTargetSelection target)
    {
        RemotePlayerSync player = collider.GetComponentInParent<RemotePlayerSync>();
        // Model-side sync components can still be present until the end of their spawn frame.
        while (player != null)
        {
            if (TryCreatePlayerTarget(player, out target)) return true;
            Transform parent = player.transform.parent;
            player = parent == null ? null : parent.GetComponentInParent<RemotePlayerSync>();
        }

        return TryCreateMonsterTarget(collider.GetComponentInParent<MonsterNetworkView>(), out target);
    }

    private RaycastHit[] GetPointerHits(int layers)
    {
        Ray ray = targetCamera.ScreenPointToRay(Input.mousePosition);
        RaycastHit[] hits = Physics.RaycastAll(ray, maxTargetDistance, layers, QueryTriggerInteraction.Collide);
        Array.Sort(hits, (left, right) => left.distance.CompareTo(right.distance));
        return hits;
    }

    private bool TryFindBestFallbackTarget(out CombatTargetSelection target)
    {
        target = default;
        float bestScore = float.PositiveInfinity;

        RemotePlayerSync[] players = FindObjectsOfType<RemotePlayerSync>();
        for (int index = 0; index < players.Length; index++)
        {
            if (TryCreatePlayerTarget(players[index], out CombatTargetSelection candidate))
            {
                ConsiderFallback(candidate, ref target, ref bestScore);
            }
        }

        MonsterNetworkView[] monsters = FindObjectsOfType<MonsterNetworkView>();
        for (int index = 0; index < monsters.Length; index++)
        {
            if (TryCreateMonsterTarget(monsters[index], out CombatTargetSelection candidate))
            {
                ConsiderFallback(candidate, ref target, ref bestScore);
            }
        }

        return target.IsValid;
    }

    private void ConsiderFallback(CombatTargetSelection candidate, ref CombatTargetSelection target, ref float bestScore)
    {
        if (!TryGetFallbackMetrics(candidate, out float distance, out float angle)) return;
        float score = distance + angle * 0.1f;
        if (score >= bestScore) return;
        bestScore = score;
        target = candidate;
    }

    private bool TryGetFallbackMetrics(CombatTargetSelection target, out float distance, out float angle)
    {
        distance = 0f;
        angle = 0f;
        if (!IsValidTarget(target) || targetCamera == null) return false;

        Vector3 offset = target.TargetTransform.position - transform.position;
        offset.y = 0f;
        distance = offset.magnitude;
        if (distance <= 0.001f || distance > fallbackTargetDistance) return false;

        Vector3 forward = targetCamera.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.001f)
        {
            forward = transform.forward;
            forward.y = 0f;
        }

        angle = Vector3.Angle(forward, offset);
        return angle <= fallbackHalfAngle;
    }

    internal static bool IsValidTarget(CombatTargetSelection target)
    {
        if (!target.IsValid || !target.TargetTransform.gameObject.activeInHierarchy) return false;
        if (target.EntityType == "monster")
            return target.TargetTransform.TryGetComponent(out MonsterNetworkView monster)
                && monster.IsTargetable && monster.EntityId == target.EntityId
                && (!target.SpawnGeneration.HasValue || (monster.HasAuthoritativeSpawnGeneration
                    && monster.SpawnGeneration == target.SpawnGeneration.Value));
        if (target.EntityType == "player")
            return target.TargetTransform.TryGetComponent(out RemotePlayerSync player)
                && player.isActiveAndEnabled && !player.IsDead && player.CharacterDbId > 0
                && player.CharacterDbId.ToString(CultureInfo.InvariantCulture) == target.EntityId;
        return false;
    }

    private static bool TryCreatePlayerTarget(RemotePlayerSync player, out CombatTargetSelection target)
    {
        if (player == null || !player.isActiveAndEnabled || player.IsDead || player.CharacterDbId <= 0)
        {
            target = default;
            return false;
        }

        target = new CombatTargetSelection(
            "player",
            player.CharacterDbId.ToString(CultureInfo.InvariantCulture),
            player.transform);
        return true;
    }

    private static bool TryCreateMonsterTarget(MonsterNetworkView monster, out CombatTargetSelection target)
    {
        if (monster == null || !monster.IsTargetable)
        {
            target = default;
            return false;
        }

        target = new CombatTargetSelection("monster", monster.EntityId, monster.transform,
            monster.HasAuthoritativeSpawnGeneration ? monster.SpawnGeneration : (long?)null);
        return true;
    }
}
