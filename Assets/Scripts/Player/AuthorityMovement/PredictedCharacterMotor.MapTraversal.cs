using Game.Client.MapTraversal;
using UnityEngine;

public sealed partial class PredictedCharacterMotor
{
    private const int TraversalSearchIterations = 10;
    // Gate treats clearance up to 10 cm as grounded for a natural fall report.
    private const double GroundContactRecoveryDistance = 0.1;
    // Match the baked ground traversal's maximum local step height. A distant
    // surface at the same X/Z must not become this character's reported footing.
    private const double MaxReportGroundOffset = 0.301;
    private Vector3 groundSlideAttempt;
    internal Vector3 GroundSlideBlockNormal { get; private set; }

    private void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (groundSlideAttempt == Vector3.zero || Mathf.Abs(hit.normal.y) >= .45f) return;
        Vector3 horizontalNormal = new Vector3(hit.normal.x, 0f, hit.normal.z).normalized;
        if (Vector3.Dot(groundSlideAttempt, horizontalNormal)
            < Vector3.Dot(groundSlideAttempt, GroundSlideBlockNormal))
            GroundSlideBlockNormal = horizontalNormal;
    }

    // Grounded motion follows the server support sheet. Airborne motion sweeps
    // the same capsule, allowing jumps over obstacles without ignoring walls.
    internal static bool TryTraversalTarget(MapTraversalQuery query, Vector3 from, Vector3 requested,
        float radius, float height, bool onGround, out Vector3 target, out bool landed)
    {
        target = requested;
        landed = false;
        if (query == null) return false;
        if (onGround)
            return query.CanTraverseGroundSegment(from.x, from.y, from.z, requested.x, requested.z,
                radius, height, out _);

        if (!query.IsInsideBounds(from.x, from.z) || !query.IsInsideBounds(requested.x, requested.z)
            || !query.TryGetGroundHeight(requested.x, requested.z, out double groundY)) return false;
        if (requested.y <= from.y && query.TryGetStandingHeight(requested.x, requested.z, radius, height, out double standingY))
            groundY = standingY;
        if (requested.y <= groundY && requested.y <= from.y)
        {
            // A falling character cannot land on a sheet above its current feet.
            if (groundY > from.y + .001) return false;
            target.y = (float)groundY;
            landed = true;
        }
        return !query.HasCollisionAlongSegment(from.x, from.y, from.z, target.x, target.y, target.z,
            radius, height);
    }

    internal static float GroundReportHeight(MapTraversalQuery query, Vector3 localPosition, float radius, float height)
    {
        if (query != null && query.TryGetStandingHeight(localPosition.x, localPosition.z, radius, height, out double standingY)
            && System.Math.Abs(localPosition.y - standingY) <= MaxReportGroundOffset)
            return (float)standingY;
        return localPosition.y;
    }

    internal CollisionFlags MoveLocally(Vector3 displacement, MapTraversalQuery query,
        float radius, float height, bool onGround, out bool horizontalBlocked, out bool playerBlocked,
        bool allowPlayerSlide, bool limitGroundSegment = false)
    {
        Vector3 from = transform.position;
        displacement = LimitPlayerDisplacement(query, from, displacement, radius, height,
            onGround, allowPlayerSlide, out playerBlocked);
        Vector3 requested = from + displacement;
        Vector3 target = requested;
        bool landed = false;
        bool allowed = TryTraversalTarget(query, from, requested, radius, height, onGround, out target, out landed);
        horizontalBlocked = false;
        CollisionFlags mapCollisions = CollisionFlags.None;

        if (!allowed)
        {
            horizontalBlocked = displacement.x != 0f || displacement.z != 0f;
            // Every accepted prefix is checked from the original position. Do
            // not shortcut across a corner or assume that endpoints are enough.
            target = from;
            if (onGround)
            {
                target.y = requested.y; // Keep the CharacterController ground probe.
                float low = 0f, high = 1f;
                for (int i = 0; query != null && horizontalBlocked && i < TraversalSearchIterations; i++)
                {
                    float middle = (low + high) * .5f;
                    Vector3 candidate = Vector3.LerpUnclamped(from, requested, middle);
                    candidate.y = requested.y;
                    if (TryTraversalTarget(query, from, candidate, radius, height, true, out _, out _))
                    { low = middle; target = candidate; }
                    else high = middle;
                }
            }
            else
            {
                // First preserve the jump/fall trajectory with a shorter
                // horizontal step. A side collision must not cancel gravity.
                Vector3 verticalTarget = new Vector3(from.x, requested.y, from.z);
                if (TryTraversalTarget(query, from, verticalTarget, radius, height, false, out target, out landed))
                {
                    float low = 0f, high = 1f;
                    for (int i = 0; horizontalBlocked && i < TraversalSearchIterations; i++)
                    {
                        float middle = (low + high) * .5f;
                        Vector3 candidate = Vector3.LerpUnclamped(verticalTarget, requested, middle);
                        if (TryTraversalTarget(query, from, candidate, radius, height, false,
                            out Vector3 accepted, out bool candidateLanded))
                        { low = middle; target = accepted; landed = candidateLanded; }
                        else high = middle;
                    }
                }
                else
                {
                    target = from;
                    landed = false;
                    float low = 0f, high = 1f;
                    for (int i = 0; query != null && i < TraversalSearchIterations; i++)
                    {
                        float middle = (low + high) * .5f;
                        Vector3 candidate = Vector3.LerpUnclamped(from, verticalTarget, middle);
                        if (TryTraversalTarget(query, from, candidate, radius, height, false,
                            out Vector3 accepted, out bool candidateLanded))
                        { low = middle; target = accepted; landed = candidateLanded; }
                        else high = middle;
                    }
                    if (query != null)
                        mapCollisions |= displacement.y > 0f ? CollisionFlags.Above : CollisionFlags.Below;
                }
            }
        }

        // Keep the native contact probe below the next point on a walkable slope.
        // A fixed probe can be shorter than the descent during a single movement step.
        if (onGround && target.y < from.y && query?.FormatVersion == 3)
            target.y -= GroundProbeExtraDrop(query, from, target);

        if (landed) mapCollisions |= CollisionFlags.Below;
        GroundSlideBlockNormal = Vector3.zero;
        if (onGround && limitGroundSegment)
            groundSlideAttempt = new Vector3(displacement.x, 0f, displacement.z).normalized;
        CollisionFlags collisions = controller.Move(target - from) | mapCollisions;
        groundSlideAttempt = Vector3.zero;
        Vector3 actual = transform.position;
        // Unity can slide away from the requested segment during overlap or
        // stair recovery. Validate that result before exposing/sending it.
        bool actualValid = TryTraversalTarget(query, from, actual, radius, height, onGround,
            out Vector3 checkedTarget, out _);
        if (!onGround && actualValid)
            actualValid = Mathf.Abs(checkedTarget.y - actual.y) < .001f;
        if (onGround && limitGroundSegment)
        {
            var horizontal = new Vector2(actual.x - from.x, actual.z - from.z);
            var permitted = new Vector2(target.x - from.x, target.z - from.z);
            // Contact recovery must stay inside the distance budget for this segment.
            actualValid &= horizontal.magnitude <= permitted.magnitude + .0001f;
            if ((collisions & CollisionFlags.Sides) != 0 && (horizontal - permitted).sqrMagnitude > .000001f)
                horizontalBlocked = true;
        }
        bool movedIntoPlayer = IsPlayerPathBlocked(from, actual - from, radius, height);
        playerBlocked |= movedIntoPlayer;
        if (actual != from && (!actualValid || movedIntoPlayer))
        {
            SetTransform(from, transform.rotation);
            horizontalBlocked |= !actualValid && (displacement.x != 0f || displacement.z != 0f);
            collisions = onGround || displacement.y < 0f ? CollisionFlags.Below
                : displacement.y > 0f ? CollisionFlags.Above : CollisionFlags.None;
        }
        else if (onGround && actualValid && (collisions & CollisionFlags.Below) == 0 &&
            TryRecoverGroundContact(query, from, actual, radius, height, out Vector3 supported))
        {
            if (supported.y != actual.y) SetTransform(supported, transform.rotation);
            collisions |= CollisionFlags.Below;
        }
        return collisions;
    }

    private static bool TryRecoverGroundContact(MapTraversalQuery query, Vector3 from, Vector3 actual,
        float radius, float height, out Vector3 supported)
    {
        supported = actual;
        if (!query.TryGetStandingHeight(actual.x, actual.z, radius, height, out double standingY) ||
            System.Math.Abs(actual.y - standingY) > GroundContactRecoveryDistance ||
            !query.TryGetStandingHeight(from.x, from.z, radius, height, out double previousStandingY) ||
            previousStandingY - standingY > GroundContactRecoveryDistance ||
            query.HasCollisionAlongSegment(actual.x, actual.y, actual.z, actual.x, standingY, actual.z,
                radius, height))
            return false;

        supported.y = (float)standingY;
        return true;
    }

    private float GroundProbeExtraDrop(MapTraversalQuery query, Vector3 from, Vector3 target)
    {
        var horizontal = new Vector2(target.x - from.x, target.z - from.z);
        if (horizontal.sqrMagnitude == 0f ||
            !query.TryGetGroundHeight(from.x, from.z, out double sourceGround) ||
            !query.TryGetGroundHeight(target.x, target.z, out double targetGround))
            return 0f;

        double drop = sourceGround - targetGround;
        float slope = Mathf.Min(controller.slopeLimit, 89f) * Mathf.Deg2Rad;
        float maxDrop = Mathf.Min(.1f, horizontal.magnitude * Mathf.Tan(slope) + .0001f);
        return drop > 0 && drop <= maxDrop ? (float)drop : 0f;
    }
}
