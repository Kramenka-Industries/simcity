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

    /// <summary>Suppresses roof contacts until the trailer clears the aircraft, preserving existing collision exclusions.</summary>
    internal static IEnumerator ProtectExit(Aircraft aircraft, GroundVehicle trailer)
    {
        var pairs = new List<(Collider roof, Collider cargo)>();
        var cargoParts = trailer.GetComponentsInChildren<Collider>();
        try
        {
            // DeployFromRamp activates the trailer while its front is still inside the bay.
            // Keep the floor and ramp solid so the trailer can slide down to the ground.
            foreach (var roof in aircraft.GetComponentsInChildren<Collider>())
            {
                if (!roof.enabled || roof.isTrigger || !IsRoof(roof.name)) continue;
                foreach (var cargo in cargoParts)
                {
                    if (!cargo.enabled || cargo.isTrigger || Physics.GetIgnoreCollision(roof, cargo)) continue;
                    Physics.IgnoreCollision(roof, cargo, true);
                    pairs.Add((roof, cargo));
                }
            }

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
