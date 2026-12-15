using System.Collections.Generic;
using UnityEngine;

internal static class PlayerBodyCollision
{
    private const float ContactClearance = .001f;

    internal static Vector3 LimitDisplacement(IReadOnlyList<Vector3> players, Vector3 from,
        Vector3 displacement, float radius, float height, bool slide, out bool stopped)
    {
        stopped = false;
        if (!TryFirstContact(players, from, displacement, radius, height,
            out float fraction, out Vector2 normal))
            return displacement;

        Vector2 horizontal = new Vector2(displacement.x, displacement.z);
        float safeFraction = Mathf.Max(0f, fraction - ContactClearance / horizontal.magnitude);
        Vector2 prefix = horizontal * safeFraction;
        if (slide)
        {
            Vector2 remaining = horizontal * (1f - fraction);
            Vector2 tangent = remaining - normal * Vector2.Dot(remaining, normal);
            Vector2 slid = prefix + tangent;
            Vector3 candidate = new Vector3(slid.x, displacement.y, slid.y);
            if (tangent.sqrMagnitude > ContactClearance * ContactClearance
                && !TryFirstContact(players, from, candidate, radius, height, out _, out _))
                return candidate;
        }

        stopped = true;
        return new Vector3(prefix.x, displacement.y, prefix.y);
    }

    internal static bool Blocks(IReadOnlyList<Vector3> players, Vector3 from,
        Vector3 displacement, float radius, float height) =>
        TryFirstContact(players, from, displacement, radius, height, out _, out _);

    private static bool TryFirstContact(IReadOnlyList<Vector3> players, Vector3 from,
        Vector3 displacement, float radius, float height, out float first, out Vector2 normal)
    {
        first = 1f;
        normal = Vector2.zero;
        Vector2 travel = new Vector2(displacement.x, displacement.z);
        float lengthSquared = travel.sqrMagnitude;
        if (lengthSquared == 0f) return false;

        float combinedRadius = radius + radius;
        for (int index = 0; index < players.Count; index++)
        {
            Vector3 player = players[index];
            if (!TryVerticalOverlap(from.y - player.y, displacement.y, height,
                out float verticalEnter, out float verticalExit))
                continue;

            Vector2 offset = new Vector2(from.x - player.x, from.z - player.z);
            float dot = Vector2.Dot(offset, travel);
            // An already overlapping player may move only in a non-inward direction.
            if (dot >= 0f) continue;
            float distanceSquared = offset.sqrMagnitude - combinedRadius * combinedRadius;
            float discriminant = dot * dot - lengthSquared * distanceSquared;
            if (discriminant <= 0f) continue;

            float root = Mathf.Sqrt(discriminant);
            float exit = (-dot + root) / lengthSquared;
            // Calculate the entry on the horizontal plane, using a stable form
            // near contact. The vertical motion still uses the entire time step.
            float enter = distanceSquared <= 0f ? 0f : distanceSquared / (-dot + root);
            if (enter >= first || enter >= verticalExit || exit <= verticalEnter)
                continue;

            first = enter;
            normal = (offset + travel * enter).normalized;
        }
        return first < 1f;
    }

    private static bool TryVerticalOverlap(float offset, float travel, float height,
        out float enter, out float exit)
    {
        enter = 0f;
        exit = 1f;
        if (travel == 0f) return Mathf.Abs(offset) < height;
        float bottom = (-height - offset) / travel;
        float top = (height - offset) / travel;
        enter = Mathf.Max(0f, Mathf.Min(bottom, top));
        exit = Mathf.Min(1f, Mathf.Max(bottom, top));
        return enter < exit;
    }
}
