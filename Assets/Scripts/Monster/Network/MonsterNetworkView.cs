using System;
using System.Collections.Generic;
using Game.Client.BattleSync.Protocol;
using UnityEngine;

public class MonsterNetworkView : MonoBehaviour
{
    [SerializeField] private MonsterViewRoot viewRoot;

    private long lastStateSequence;
    private long lastEventSequence;
    private bool hasStateSequence;
    private bool hasEventSequence;
    private bool receivedDeathState;
    private readonly Dictionary<Collider, bool> deathColliderStates = new Dictionary<Collider, bool>();

    public string EntityId => viewRoot == null ? "" : viewRoot.EntityId;
    public long LastStateSequence => lastStateSequence;
    public long LastEventSequence => lastEventSequence;
    public int CurrentHp { get; private set; }
    public int MaxHp { get; private set; }
    internal float BasicAttackTargetRadius { get; private set; }
    internal bool HasAuthoritativeSpawnGeneration { get; private set; }
    internal long SpawnGeneration { get; private set; }

    internal void BindSpawnGeneration(long generation)
    {
        if (generation < 0 || (HasAuthoritativeSpawnGeneration && generation < SpawnGeneration)) return;
        SpawnGeneration = generation;
        HasAuthoritativeSpawnGeneration = true;
    }
    internal bool IsTargetable => isActiveAndEnabled && !receivedDeathState && MaxHp > 0 && CurrentHp > 0
        && !string.IsNullOrWhiteSpace(EntityId);
    internal GameObject SelectionRing { get; set; }

    public event Action<int, int> OnHealthChanged;

    private void Awake()
    {
        ResolveViewRoot();
    }

    internal void SetSelected(bool selected)
    {
        if (SelectionRing != null)
            SelectionRing.SetActive(selected);
        if (TryGetComponent(out MonsterHealthBarPresenter healthBar))
            healthBar.SetSelected(selected);
    }

    public void Initialize(MonsterViewState initialState)
    {
        HasAuthoritativeSpawnGeneration = false;
        SpawnGeneration = 0;
        ApplyBasicAttackTargetRadius(initialState.basicAttackTargetRadius.GetValueOrDefault());
        ResolveViewRoot();

        lastStateSequence = initialState.stateSequence;
        hasStateSequence = true;
        lastEventSequence = 0;
        hasEventSequence = false;
        receivedDeathState = false;

        viewRoot?.Initialize(initialState.entityId, initialState);
        ApplyHealth(initialState.hp, initialState.maxHp);
    }

    public void RebindAnimator()
    {
        ResolveViewRoot();
        viewRoot?.RebindAnimator();
    }

    public void BootstrapState(string state)
    {
        if (string.Equals(state, "Dead", StringComparison.OrdinalIgnoreCase))
        {
            receivedDeathState = true;
            SetDeathCollidersDisabled(true);
            StopMovement();
        }

        ResolveViewRoot();
        viewRoot?.BootstrapState(state);
    }

    internal void SetMovementPath(MonsterPathDto path,long serverTime) =>
        viewRoot?.TransformInterpolator?.SetMovementPath(receivedDeathState ? null : path,serverTime);

    internal void CorrectMovementPath(Vector3 position,long serverTime) =>
        viewRoot?.TransformInterpolator?.CorrectMovementPath(position,serverTime);

    internal bool IsFinishingMovement => viewRoot?.TransformInterpolator?.IsFinishingMovement == true;

    internal void FinishMovement(long serverTime, string restingState)
    {
        MonsterTransformInterpolator interpolator = viewRoot?.TransformInterpolator;
        if (interpolator == null)
            BootstrapState(restingState);
        else
            interpolator.FinishMovement(serverTime, () => BootstrapState(restingState));
    }

    public void StopMovement() => viewRoot?.TransformInterpolator?.StopMovement();

    public bool ApplyState(MonsterViewState state)
    {
        ResolveViewRoot();

        if (viewRoot == null || !IsMatchingEntity(state.entityId))
        {
            return false;
        }

        if (hasStateSequence && state.stateSequence <= lastStateSequence)
        {
            return false;
        }

        lastStateSequence = state.stateSequence;
        hasStateSequence = true;
        if (state.basicAttackTargetRadius.HasValue)
            ApplyBasicAttackTargetRadius(state.basicAttackTargetRadius.Value);
        viewRoot.ApplyState(state);
        ApplyHealth(state.hp, state.maxHp);
        return true;
    }

    public bool PlayAction(MonsterActionData action)
    {
        ResolveViewRoot();

        if (viewRoot == null || !IsMatchingEntity(action.entityId))
        {
            return false;
        }

        if (hasEventSequence && action.eventSequence <= lastEventSequence)
        {
            return false;
        }

        lastEventSequence = action.eventSequence;
        hasEventSequence = true;
        viewRoot.PlayAction(action);
        return true;
    }

    public void ResetView()
    {
        HasAuthoritativeSpawnGeneration = false;
        SpawnGeneration = 0;
        ResolveViewRoot();

        SetDeathCollidersDisabled(false);
        receivedDeathState = false;
        lastStateSequence = 0;
        lastEventSequence = 0;
        hasStateSequence = false;
        hasEventSequence = false;
        CurrentHp = 0;
        MaxHp = 0;
        BasicAttackTargetRadius = 0f;
        viewRoot?.ResetView();
    }

    private void ApplyBasicAttackTargetRadius(float radius)
    {
        BasicAttackTargetRadius = radius > 0f && !float.IsInfinity(radius) ? radius : 0f;
    }

    public void StopNetworkInterpolation()
    {
        ResolveViewRoot();
        viewRoot?.TransformInterpolator?.ResetView();
    }

    public void ClearPendingSnapshots()
    {
        lastStateSequence = 0;
        lastEventSequence = 0;
        hasStateSequence = false;
        hasEventSequence = false;
        viewRoot?.ResetView();
    }

    public void ApplyHealth(int currentHp, int maxHp)
    {
        int safeMaxHp = Mathf.Max(0, maxHp);
        int safeCurrentHp = safeMaxHp > 0
            ? Mathf.Clamp(currentHp, 0, safeMaxHp)
            : Mathf.Max(0, currentHp);

        bool healthChanged = CurrentHp != safeCurrentHp || MaxHp != safeMaxHp;
        if (CurrentHp == 0 && safeCurrentHp > 0)
            receivedDeathState = false;

        CurrentHp = safeCurrentHp;
        MaxHp = safeMaxHp;
        // MaxHp == 0 is the uninitialized view, not proof of death.
        // Reconcile even unchanged HP so reinitializing a pooled view can
        // restore colliders after a death-only notification.
        SetDeathCollidersDisabled(receivedDeathState || (MaxHp > 0 && CurrentHp == 0));
        if (healthChanged && MaxHp > 0 && CurrentHp == 0) StopMovement();
        if (healthChanged) OnHealthChanged?.Invoke(CurrentHp, MaxHp);
    }

    private void SetDeathCollidersDisabled(bool disabled)
    {
        if (disabled)
        {
            foreach (Collider collider in GetComponentsInChildren<Collider>(true))
            {
                if (collider == null) continue;
                if (!deathColliderStates.ContainsKey(collider))
                    deathColliderStates.Add(collider, collider.enabled);
                collider.enabled = false;
            }
            return;
        }

        foreach (KeyValuePair<Collider, bool> saved in deathColliderStates)
        {
            if (saved.Key != null) saved.Key.enabled = saved.Value;
        }
        deathColliderStates.Clear();
    }

    private bool IsMatchingEntity(string incomingEntityId)
    {
        return string.IsNullOrEmpty(incomingEntityId)
            || string.IsNullOrEmpty(EntityId)
            || incomingEntityId == EntityId;
    }

    private void ResolveViewRoot()
    {
        if (viewRoot == null)
        {
            viewRoot = GetComponent<MonsterViewRoot>();
        }

        if (viewRoot == null)
        {
            Debug.LogError("MonsterNetworkView requires a MonsterViewRoot.", this);
        }
    }
}
