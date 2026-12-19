using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Simcity;

/// <summary>Tracks server cargo drops and schedules follow-up drops on the Unity main thread.</summary>
internal sealed class CargoDeployment
{
    private const int HexhoundsPerVariant = 8;
    private const float BurstIntervalSeconds = 0.6f;
    private const string GrenadeKey = "UGV1_grenade";
    private const string SamKey = "UGV1_SAM";

    /// <summary>Provides live scene state and server requests for a cargo ramp.</summary>
    internal interface IRamp
    {
        /// <summary>Returns whether a model is still moving down the ramp.</summary>
        bool IsMoving(CarriedUnit model);

        /// <summary>Returns the forward direction of an inactive model at the spawn point, or null if it does not match.</summary>
        Vector3? ExitDirection(CarriedUnit model, Vector3 position);

        /// <summary>Returns whether the bay still exists in the scene.</summary>
        bool Exists(UnitCargo cargo);

        /// <summary>Requests one drop from the server.</summary>
        void RequestDrop(UnitCargo cargo);
    }

    /// <summary>Reads Unity model lifetimes and transforms on the main thread.</summary>
    private sealed class UnityRamp : IRamp
    {
        /// <inheritdoc/>
        public bool IsMoving(CarriedUnit model) => model != null && model.gameObject.activeSelf;

        /// <inheritdoc/>
        public Vector3? ExitDirection(CarriedUnit model, Vector3 position)
        {
            // CarriedUnit.Deploy deactivates the model immediately before spawning at its position.
            if (model == null || model.gameObject.activeSelf) return null;
            var transform = model.transform;
            return transform.position == position ? transform.forward : null;
        }

        /// <inheritdoc/>
        public bool Exists(UnitCargo cargo) => cargo != null;

        /// <inheritdoc/>
        public void RequestDrop(UnitCargo cargo) => cargo.ServerCargoDrop();
    }

    private readonly IRamp ramp;

    // Separate bays can deploy identical vehicles at the same time. An abandoned drop must not retain its aircraft.
    private readonly ConditionalWeakTable<Aircraft, List<CarriedUnit>> activeDrops = new();

    /// <summary>Uses the live Unity ramp unless a scene adapter is supplied.</summary>
    public CargoDeployment(IRamp ramp = null) => this.ramp = ramp ?? new UnityRamp();

    /// <summary>Tracks the departing model and returns a follow-up coroutine for a Hexhound burst, or null for a single drop.</summary>
    public IEnumerator BeginDrop(Aircraft aircraft, UnitCargo cargo, CarriedUnit departing)
    {
        var key = aircraft.definition.jsonKey;
        if (!CargoPolicy.Supports(key)) return null;

        // DeployNext starts an asynchronous ramp animation before the server spawns the unit.
        var drops = activeDrops.GetOrCreateValue(aircraft);
        for (int i = drops.Count - 1; i >= 0; i--)
            if (!ramp.IsMoving(drops[i])) drops.RemoveAt(i);
        drops.Add(departing);

        // DeployNext removes the model but retains the original manifest.
        var remaining = cargo.GetAmmoLoaded();
        return key == CargoPolicy.Chimera && remaining > 0 && IsHexhoundBurst(cargo.GetCargoDefinitions())
            ? DropNextHexhound(cargo, departing, remaining)
            : null;
    }

    /// <summary>Consumes a matching drop and moves tall vehicles behind the ramp. Distances are in meters.</summary>
    public void ClearRamp(Aircraft aircraft, UnitDefinition unit, ref Vector3 position, float threshold, float distance)
    {
        if (!activeDrops.TryGetValue(aircraft, out var drops)) return;

        for (int i = drops.Count - 1; i >= 0; i--)
        {
            var model = drops[i];
            if (!ReferenceEquals(model.GetDefinition(), unit) ||
                ramp.ExitDirection(model, position) is not Vector3 forward) continue;

            drops.RemoveAt(i);
            if (unit is VehicleDefinition && unit.height > threshold && distance > 0f)
                position -= forward * distance;
            return;
        }
    }

    /// <summary>Returns whether the manifest contains exactly eight GMG and eight SAM Hexhounds.</summary>
    private static bool IsHexhoundBurst(IReadOnlyList<UnitDefinition> manifest)
    {
        if (manifest.Count != HexhoundsPerVariant * 2) return false;
        int grenades = 0;
        for (int i = 0; i < manifest.Count; i++)
        {
            switch (manifest[i].jsonKey)
            {
                case GrenadeKey: grenades++; break;
                case SamKey: break;
                default: return false;
            }
        }
        return grenades == HexhoundsPerVariant;
    }

    /// <summary>Waits for the interval and ramp clearance, then requests one server drop unless the load changed.</summary>
    private IEnumerator DropNextHexhound(UnitCargo cargo, CarriedUnit departing, int remaining)
    {
        yield return new WaitForSeconds(BurstIntervalSeconds);
        // ServerCargoDrop ignores requests while the previous model is on the ramp.
        while (ramp.Exists(cargo) && cargo.GetAmmoLoaded() == remaining)
        {
            if (!ramp.IsMoving(departing))
            {
                ramp.RequestDrop(cargo);
                yield break;
            }
            yield return null;
        }
    }
}
