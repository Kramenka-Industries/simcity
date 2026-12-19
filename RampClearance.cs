using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Simcity;

/// <summary>Prevents tall HLT trailers from catching on the VL-49 roof during ground deployment.</summary>
internal static class RampClearance
{
    /// <summary>Identifies the two trailers that overlap the rear roof at the VL-49 ramp exit.</summary>
    internal static bool NeedsClearance(string aircraft, string vehicle) =>
        aircraft == "QuadVTOL1" && vehicle is "CRAMTrailer1" or "LaserTrailer1";

    /// <summary>Identifies the overhead colliders on the VL-49 prefab.</summary>
    internal static bool IsRoof(string part) => part is "gearbox_R" or "tail";

    /// <summary>Finds the active roof colliders in either aircraft physics mode.</summary>
    private static IEnumerable<Collider> RoofColliders(Aircraft aircraft)
    {
        // AeroPart.CreateRB unparents each part in complex physics. The registry retains ownership.
        foreach (var part in aircraft.GetAllParts())
        {
            if (part == null || part.IsDetached() || !IsRoof(part.name)) continue;
            foreach (var collider in part.GetComponents<Collider>())
                if (collider.enabled && !collider.isTrigger) yield return collider;
        }
    }

    /// <summary>Suppresses new roof contacts until the trailer clears the aircraft or the iterator is disposed.</summary>
    /// <param name="reportPairs">Receives the number of newly protected pairs before the first physics step.</param>
    /// <param name="aircraft">VL-49 unloading the trailer.</param>
    /// <param name="trailer">Spawned HLT trailer.</param>
    internal static IEnumerator ProtectExit(Aircraft aircraft, GroundVehicle trailer, System.Action<int> reportPairs = null)
    {
        var pairs = new List<(Collider roof, Collider cargo)>();
        var cargoParts = trailer.GetComponentsInChildren<Collider>();
        try
        {
            // DeployFromRamp activates the trailer while its front is still inside the bay.
            // Keep the floor and ramp solid so the trailer can slide down to the ground.
            foreach (var roof in RoofColliders(aircraft))
            {
                foreach (var cargo in cargoParts)
                {
                    if (!cargo.enabled || cargo.isTrigger || Physics.GetIgnoreCollision(roof, cargo)) continue;
                    Physics.IgnoreCollision(roof, cargo, true);
                    pairs.Add((roof, cargo));
                }
            }

            reportPairs?.Invoke(pairs.Count);
            if (pairs.Count == 0) yield break;
            var step = new WaitForFixedUpdate();
            do
            {
                yield return step;
            }
            while (aircraft != null && trailer != null && OverlapsRoof(pairs));
        }
        finally
        {
            foreach (var (roof, cargo) in pairs)
                if (roof != null && cargo != null) Physics.IgnoreCollision(roof, cargo, false);
        }
    }

    /// <summary>Checks the remaining overlap in world space as the aircraft and trailer move.</summary>
    private static bool OverlapsRoof(List<(Collider roof, Collider cargo)> pairs)
    {
        // The turret can drop below the gearbox before it reaches the lower tail.
        Bounds? overhead = null;
        Bounds? trailer = null;
        foreach (var (roof, cargo) in pairs)
        {
            if (roof == null || cargo == null) continue;
            overhead = Include(overhead, roof.bounds);
            trailer = Include(trailer, cargo.bounds);
        }
        return overhead.HasValue && overhead.Value.Intersects(trailer.Value);
    }

    /// <summary>Expands a shared envelope to include another collider, starting with the first live part.</summary>
    internal static Bounds Include(Bounds? envelope, Bounds part)
    {
        if (!envelope.HasValue) return part;
        var bounds = envelope.Value;
        bounds.Encapsulate(part);
        return bounds;
    }
}
