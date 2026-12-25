using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Simcity;

/// <summary>Temporarily isolates a departing vehicle from the walls and ceiling of its carrier.</summary>
internal static class RampClearance
{
    /// <summary>Identifies solid parts along the path from the bay to the end of the ramp.</summary>
    internal static bool ObstructsExit(string aircraft, string part) => aircraft switch
    {
        "QuadVTOL1" => part is "gearbox_R" or "tail" or "wall_RL" or "wall_RR",
        "UtilityHelo1" => part is "UtilityHelo1" or "exhaust" or "tail" or "fuselage_L" or "fuselage_R"
            or "fuselage_RL" or "fuselage_RR" or "fuselage_RRL" or "fuselage_RRR" or "sponson_L" or "sponson_R",
        "CargoJet1" => part is "CargoJet1" or "tail" or "sponson_L" or "sponson_R" or "tailboom1_L" or "tailboom1_R",
        "Aryx_CargoPlane1" => part is "Aryx_Cargo1_Fuselage_Top_Centre" or "Aryx_Cargo1_Fuselage_Top_Rear"
            or "Aryx_Cargo1_Fuselage_Rear_Left" or "Aryx_Cargo1_Fuselage_Rear_Right"
            or "Aryx_Cargo1_Fuselage_Ramp_Side_Left" or "Aryx_Cargo1_Fuselage_Ramp_Side_Right"
            or "Aryx_Cargo1_Fuselage_Hip_Left" or "Aryx_Cargo1_Fuselage_Hip_Right"
            or "Aryx_Cargo1_Fuselage_Rear_Tip" or "Aryx_Cargo1_Strake_Left" or "Aryx_Cargo1_Strake_Right",
        _ => false
    };

    /// <summary>Collects the exit colliders in both simple and complex aircraft physics.</summary>
    private static HashSet<Collider> ExitColliders(Aircraft aircraft, string key)
    {
        var exit = new HashSet<Collider>();
        void Collect(Collider collider)
        {
            if (!collider.enabled || collider.isTrigger) return;
            if (IsRamp(collider) || ObstructsExit(key, collider.name)) exit.Add(collider);
        }

        // AeroPart.CreateRB unparents parts in complex physics. The root can also carry its own collider.
        foreach (var collider in aircraft.GetComponentsInChildren<Collider>()) Collect(collider);
        foreach (var part in aircraft.GetAllParts())
        {
            if (part == null || part.IsDetached()) continue;
            foreach (var collider in part.GetComponents<Collider>()) Collect(collider);
        }
        return exit;
    }

    /// <summary>Identifies the load-bearing ramp used to measure clearance.</summary>
    private static bool IsRamp(Collider collider) => collider.name is "ramp" or "Aryx_Cargo1_Ramp";

    /// <summary>Suppresses contacts until the vehicle clears the exit or the coroutine is disposed.</summary>
    internal static IEnumerator ProtectExit(Aircraft aircraft, GroundVehicle vehicle, Action<int> reportPairs, Action restored = null)
    {
        var exit = ExitColliders(aircraft, aircraft.definition.jsonKey);
        var cargo = vehicle.GetComponentsInChildren<Collider>();
        var pairs = new List<(Collider obstacle, Collider body)>();
        try
        {
            foreach (var obstacle in exit)
            {
                if (IsRamp(obstacle)) continue;
                foreach (var body in cargo)
                {
                    if (!body.enabled || body.isTrigger || Physics.GetIgnoreCollision(obstacle, body)) continue;
                    Physics.IgnoreCollision(obstacle, body, true);
                    pairs.Add((obstacle, body));
                }
            }

            reportPairs(pairs.Count);
            if (pairs.Count == 0) yield break;
            var step = new WaitForFixedUpdate();
            do
            {
                yield return step;
            }
            while (aircraft != null && vehicle != null && OverlapsExit(exit, cargo));
        }
        finally
        {
            foreach (var (obstacle, body) in pairs)
                if (obstacle != null && body != null) Physics.IgnoreCollision(obstacle, body, false);
            restored?.Invoke();
        }
    }

    /// <summary>Checks the moving exit and cargo bounds in world space.</summary>
    private static bool OverlapsExit(HashSet<Collider> exit, Collider[] cargo)
    {
        // Include the ramp so a short vehicle stays protected on its way to a lower tail section.
        Bounds? opening = null;
        foreach (var part in exit)
            if (part != null && part.enabled) opening = Include(opening, part.bounds);
        if (!opening.HasValue) return false;
        foreach (var body in cargo)
            if (body != null && body.enabled && !body.isTrigger && opening.Value.Intersects(body.bounds)) return true;
        return false;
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
