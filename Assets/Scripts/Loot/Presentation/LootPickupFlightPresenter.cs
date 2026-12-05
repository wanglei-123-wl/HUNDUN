using System.Collections.Generic;
using UnityEngine;

internal sealed class LootPickupFlightPresenter
{
    private const float Duration = 0.32f;
    private const float PlayerCenterHeight = 1f;
    private const float ArcHeight = 0.28f;

    private readonly List<Flight> flights = new List<Flight>();
    private long preparedSequence;
    private Transform preparedOrb;

    internal void Prepare(long requestSequence, Transform visual)
    {
        Cancel(preparedSequence);
        if (visual == null || !visual.gameObject.activeInHierarchy)
        {
            return;
        }

        // The authoritative ground removal can arrive before the pickup result.
        preparedOrb = Object.Instantiate(visual, visual.position, visual.rotation);
        preparedOrb.gameObject.SetActive(false);
        preparedOrb.localScale = visual.lossyScale;
        preparedSequence = requestSequence;

        Renderer[] sourceRenderers = visual.GetComponentsInChildren<Renderer>(true);
        Renderer[] flightRenderers = preparedOrb.GetComponentsInChildren<Renderer>(true);
        var properties = new MaterialPropertyBlock();
        for (int index = 0; index < sourceRenderers.Length; index++)
        {
            sourceRenderers[index].GetPropertyBlock(properties);
            flightRenderers[index].SetPropertyBlock(properties);
        }
    }

    internal bool Play(long requestSequence, Transform player, Transform currentVisual)
    {
        if (preparedSequence != requestSequence || preparedOrb == null)
        {
            return false;
        }

        if (player == null)
        {
            Cancel(requestSequence);
            return false;
        }

        Transform orb = preparedOrb;
        preparedSequence = 0;
        preparedOrb = null;
        if (currentVisual != null)
        {
            orb.SetPositionAndRotation(currentVisual.position, currentVisual.rotation);
            orb.localScale = currentVisual.lossyScale;
        }

        flights.Add(new Flight(orb, player));
        orb.gameObject.SetActive(true);
        return true;
    }

    internal void Update(float deltaTime)
    {
        for (int index = flights.Count - 1; index >= 0; index--)
        {
            Flight flight = flights[index];
            if (flight.Advance(deltaTime))
            {
                continue;
            }

            if (flight.Orb != null)
            {
                Object.Destroy(flight.Orb.gameObject);
            }
            flights.RemoveAt(index);
        }
    }

    internal void Cancel(long requestSequence)
    {
        if (preparedSequence == requestSequence)
        {
            if (preparedOrb != null)
            {
                Object.Destroy(preparedOrb.gameObject);
            }
            preparedOrb = null;
            preparedSequence = 0;
        }
    }

    internal void Clear()
    {
        Cancel(preparedSequence);
        foreach (Flight flight in flights)
        {
            if (flight.Orb != null)
            {
                flight.Orb.gameObject.SetActive(false);
                Object.Destroy(flight.Orb.gameObject);
            }
        }
        flights.Clear();
    }

    private sealed class Flight
    {
        internal readonly Transform Orb;
        private readonly Transform player;
        private readonly Vector3 origin;
        private readonly Vector3 scale;
        private float elapsed;

        internal Flight(Transform orb, Transform player)
        {
            Orb = orb;
            this.player = player;
            origin = orb.position;
            scale = orb.localScale;
        }

        internal bool Advance(float deltaTime)
        {
            elapsed += deltaTime;
            if (Orb == null || player == null || !player.gameObject.activeInHierarchy || elapsed >= Duration)
            {
                return false;
            }

            float progress = elapsed / Duration;
            Vector3 destination = player.position + Vector3.up * PlayerCenterHeight;
            float rise = Mathf.Sin(progress * Mathf.PI) * ArcHeight;
            Orb.position = Vector3.Lerp(origin, destination, progress * progress) + Vector3.up * rise;
            Orb.localScale = scale * Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.4f, 1f, progress));
            return true;
        }
    }
}
