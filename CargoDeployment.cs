using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Simcity;

/// <summary>Queues ground releases and schedules Chimera Hexhound drops on the Unity main thread.</summary>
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

        /// <summary>Returns whether the bay still exists in the scene.</summary>
        bool Exists(UnitCargo cargo);

        /// <summary>Returns whether the ramp still needs to open before release.</summary>
        bool WaitingForRamp(UnitCargo cargo);

        /// <summary>Opens the local ramp and asks the server to release one vehicle.</summary>
        void SendDrop(Aircraft aircraft, UnitCargo cargo, byte station, byte bay);

        /// <summary>Requests one drop from the server.</summary>
        void RequestDrop(UnitCargo cargo);
    }

    /// <summary>Reads Unity model lifetimes on the main thread.</summary>
    private sealed class UnityRamp : IRamp
    {
        /// <inheritdoc/>
        public bool IsMoving(CarriedUnit model) => model != null && model.gameObject.activeSelf;

        /// <inheritdoc/>
        public bool Exists(UnitCargo cargo) => cargo != null;

        /// <inheritdoc/>
        public bool WaitingForRamp(UnitCargo cargo) => cargo.TryGetCargoRamp(out var door) && door != null && !door.IsOpen();

        /// <inheritdoc/>
        public void SendDrop(Aircraft aircraft, UnitCargo cargo, byte station, byte bay)
        {
            cargo.SpringOpenBayDoors();
            aircraft.CmdCargoDrop(station, bay);
        }

        /// <inheritdoc/>
        public void RequestDrop(UnitCargo cargo) => cargo.ServerCargoDrop();
    }

    private readonly IRamp ramp;

    /// <summary>Uses the live Unity ramp unless a scene adapter is supplied.</summary>
    public CargoDeployment(IRamp ramp = null) => this.ramp = ramp ?? new UnityRamp();

    /// <summary>Queues a ground release when the ramp is closed. Returns true to skip the open-only command.</summary>
    public bool TryQueueGroundDrop(Aircraft aircraft, UnitCargo cargo, WeaponStation station, bool server, bool authority)
    {
        // CarriedUnit.Deploy uses radar height alone. IsLanded drops out at 2.5 m/s even on the runway.
        if (!CargoPolicy.Supports(aircraft.definition.jsonKey)) return false;
        string nativeReason = aircraft.radarAlt > 5f ? "airdrop" : cargo.GetAmmoLoaded() <= 0 ? "empty bay" :
            !ramp.WaitingForRamp(cargo) ? "ramp open or absent" : null;
        if (nativeReason != null)
        {
            CargoLog.Trace?.Invoke($"{CargoDiagnostics.UnitLabel(aircraft)} native release, {nativeReason}");
            return false;
        }

        // ServerCargoDrop owns the pending flag, waits for the doors and synchronizes DeployNext.
        if (server)
        {
            CargoLog.Debug?.Invoke($"{CargoDiagnostics.UnitLabel(aircraft)} queued ground release locally, station={station.Number}");
            ramp.RequestDrop(cargo);
            return true;
        }

        if (!authority)
        {
            CargoLog.Debug?.Invoke($"{CargoDiagnostics.UnitLabel(aircraft)} no local authority for release");
            return false;
        }
        int index = station.Weapons.FindIndex(weapon => ReferenceEquals(weapon, cargo));
        if (index < 0 || index > byte.MaxValue)
        {
            CargoLog.Warning?.Invoke($"{CargoDiagnostics.UnitLabel(aircraft)} invalid bay index={index}, station={station.Number}");
            return false;
        }
        CargoLog.Debug?.Invoke($"{CargoDiagnostics.UnitLabel(aircraft)} sending ground release, station={station.Number}, bay={index}");
        ramp.SendDrop(aircraft, cargo, station.Number, (byte)index);
        return true;
    }

    /// <summary>Returns a follow-up coroutine for a Hexhound burst, or null for a single drop.</summary>
    public IEnumerator BeginDrop(Aircraft aircraft, UnitCargo cargo, CarriedUnit departing)
    {
        if (aircraft.definition.jsonKey != CargoPolicy.Chimera) return null;

        // DeployNext removes the model but retains the original manifest.
        var remaining = cargo.GetAmmoLoaded();
        return remaining > 0 && IsHexhoundBurst(cargo.GetCargoDefinitions())
            ? DropNextHexhound(cargo, departing, remaining)
            : null;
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
        CargoLog.Debug?.Invoke($"Hexhound burst waiting for ramp, remaining={remaining}");
        yield return new WaitForSeconds(BurstIntervalSeconds);
        // ServerCargoDrop ignores requests while the previous model is on the ramp.
        while (ramp.Exists(cargo) && cargo.GetAmmoLoaded() == remaining)
        {
            if (!ramp.IsMoving(departing))
            {
                CargoLog.Debug?.Invoke($"Hexhound burst requesting next vehicle, remaining={remaining}");
                ramp.RequestDrop(cargo);
                yield break;
            }
            yield return null;
        }
        CargoLog.Debug?.Invoke("Hexhound burst stopped, bay removed or load changed");
    }
}
