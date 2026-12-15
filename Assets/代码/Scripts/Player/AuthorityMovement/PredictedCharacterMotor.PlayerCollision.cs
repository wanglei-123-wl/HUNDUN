using System.Collections.Generic;
using Game.Client.MapTraversal;
using UnityEngine;

public sealed partial class PredictedCharacterMotor
{
    private readonly List<Vector3> nearbyPlayerBodies = new List<Vector3>();
    private readonly HashSet<Collider> ignoredPlayerColliders = new HashSet<Collider>();
    private EntityManager playerCollisionEntities;

    internal void BindPlayerCollisions(EntityManager entities)
    {
        if (playerCollisionEntities == entities) return;
        ReleasePlayerCollisions();
        playerCollisionEntities = entities;
    }

    private void OnDisable() => ReleasePlayerCollisions();

    private void ReleasePlayerCollisions()
    {
        if (controller != null && controller.enabled && controller.gameObject.activeInHierarchy)
        {
            foreach (Collider other in ignoredPlayerColliders)
                if (other != null && other.enabled && other.gameObject.activeInHierarchy)
                    Physics.IgnoreCollision(controller, other, false);
        }
        ignoredPlayerColliders.Clear();
        nearbyPlayerBodies.Clear();
    }

    internal void PreparePlayerCollisions(float reach)
    {
        nearbyPlayerBodies.Clear();
        if (playerCollisionEntities == null || !playerCollisionEntities.isActiveAndEnabled
            || controller == null || !controller.enabled)
            return;

        ignoredPlayerColliders.RemoveWhere(other => other == null);
        Vector3 origin = transform.position;
        float range = controller.radius * 2f + controller.height + reach;
        foreach (RemotePlayerSync player in playerCollisionEntities.RemotePlayers)
        {
            if (player == null || !player.TryGetBodyPosition(out Vector3 position)) continue;
            Vector2 offset = new Vector2(position.x - origin.x, position.z - origin.z);
            if (offset.sqrMagnitude > range * range) continue;

            nearbyPlayerBodies.Add(position);
            foreach (Collider other in player.BodyColliders)
            {
                if (other == null || !other.enabled || other.isTrigger || !other.gameObject.activeInHierarchy
                    || Physics.GetIgnoreCollision(controller, other))
                    continue;

                Physics.IgnoreCollision(controller, other);
                ignoredPlayerColliders.Add(other);
            }
        }
    }

    internal bool IsPlayerPathBlocked(Vector3 from, Vector3 displacement, float radius, float height) =>
        PlayerBodyCollision.Blocks(nearbyPlayerBodies, from, displacement, radius, height);

    internal Vector3 LimitPlayerDisplacement(MapTraversalQuery query, Vector3 from, Vector3 displacement,
        float radius, float height, bool onGround, bool allowSlide, out bool stopped)
    {
        Vector3 limited = PlayerBodyCollision.LimitDisplacement(nearbyPlayerBodies, from,
            displacement, radius, height, allowSlide, out stopped);
        if (!allowSlide || stopped || limited == displacement
            || TryTraversalTarget(query, from, from + limited, radius, height, onGround, out _, out _))
            return limited;

        // A wall can block the tangent while the contact point is still reachable.
        return PlayerBodyCollision.LimitDisplacement(nearbyPlayerBodies, from,
            displacement, radius, height, false, out stopped);
    }
}
