using UnityEngine;

public partial class GameSession
{
    public bool TryGetLocalPlayerCoordinates(out Vector2 coordinates)
    {
        coordinates = default;
        if (!TryGetLocalPlayerWorldPosition(out Vector3 position)) return false;
        coordinates = new Vector2(position.x, position.z);
        return true;
    }

    internal bool TryGetLocalPlayerWorldPosition(out Vector3 position)
    {
        position = default;
        if (!IsWorldReady || mapTransferPaused
            || networkManager == null || !networkManager.IsConnected
            || localPlayerRootObject == null || !localPlayerRootObject.activeInHierarchy) return false;

        // The movement root already uses the map's Unity world coordinates.
        // Visual smoothing, foot offsets and animation do not change this root.
        Vector3 current = localPlayerRootObject.transform.position;
        if (float.IsNaN(current.x) || float.IsInfinity(current.x)
            || float.IsNaN(current.z) || float.IsInfinity(current.z)) return false;
        position = current;
        return true;
    }
}
