using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;

namespace Simcity;

/// <summary>Integrates aircraft cargo limits, vehicle selection and server deployment with Nuclear Option.</summary>
[BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
[BepInPlugin(PluginId, "SimcityCargo", "0.9.7")]
public sealed class SimcityPlugin : BaseUnityPlugin
{
    private const string PluginId = "ki.simcity";

    // Harmony callbacks share the live plugin until Unity destroys it.
    private static SimcityPlugin instance;
    private readonly CargoDeployment deployment = new();
    private Harmony harmony;
    private BlueprinterIntegration blueprinter;
    private ConfigEntry<string> vehicleSet;
    private ConfigEntry<string> denylist;
    private string[] denied;
    private readonly HashSet<CargoLimits> supportedBays = new();

    /// <summary>Binds the plugin configuration and registers game callbacks.</summary>
    private void Awake()
    {
        instance = this;
        BindSettings();
        InstallHooks();
    }

    /// <summary>Reads the cargo settings and subscribes to denylist updates.</summary>
    private void BindSettings()
    {
        vehicleSet = Config.Bind("Cargo", "VehicleSet", "HLT",
            new ConfigDescription("Logistics family in Manage Cargo. The MSV R9 is available in all three modes.",
                new AcceptableValueList<string>("HLT", "MSV", "Both")));
        denylist = Config.Bind("Cargo", "VehicleNameDenylist", "hypersonic,ballistic,nuclear",
            "Comma-separated words to hide in the cargo selector, ignoring case.");
        denied = CargoPolicy.ParseDenylist(denylist.Value);
        denylist.SettingChanged += OnDenylistChanged;
    }

    /// <summary>Replaces the cached search terms for the next cargo selector refresh.</summary>
    private void OnDenylistChanged(object sender, EventArgs args) =>
        denied = CargoPolicy.ParseDenylist(denylist.Value);

    /// <summary>Patches the game and subscribes to Blueprinter when available.</summary>
    private void InstallHooks()
    {
        harmony = new Harmony(PluginId);
        harmony.Patch(AccessTools.Method(typeof(Encyclopedia), "AfterLoad", Type.EmptyTypes),
            postfix: new HarmonyMethod(typeof(SimcityPlugin), nameof(ConfigureBays)));
        // The selector, saved loadouts and server reservations all read the same synchronized HQ flag.
        harmony.Patch(AccessTools.PropertySetter(typeof(FactionHQ), nameof(FactionHQ.NetworkignoreCargoSupply)),
            prefix: new HarmonyMethod(typeof(CargoPolicy), nameof(CargoPolicy.IgnoreCargoSupply)));
        harmony.Patch(AccessTools.Method(typeof(CargoManagerUI), "GetUnitsThatFit"),
            postfix: new HarmonyMethod(typeof(SimcityPlugin), nameof(FilterVehicles)));
        harmony.Patch(AccessTools.Method(typeof(WeaponChecker), nameof(WeaponChecker.VetCargo)),
            prefix: new HarmonyMethod(typeof(CargoPricing), nameof(CargoPricing.SetUnitPrice)));
        harmony.Patch(AccessTools.Method(typeof(WeaponManager), nameof(WeaponManager.GetCurrentValue)),
            postfix: new HarmonyMethod(typeof(CargoPricing), nameof(CargoPricing.AdjustCurrentValue)));
        harmony.Patch(AccessTools.Method(typeof(GroundVehicle), nameof(GroundVehicle.DeployFromRamp)),
            postfix: new HarmonyMethod(typeof(SimcityPlugin), nameof(OnRampDeployment)));
        harmony.Patch(AccessTools.Method(typeof(GroundVehicle), "OnStartClient"),
            postfix: new HarmonyMethod(typeof(SimcityPlugin), nameof(OnClientVehicleSpawn)));
        harmony.Patch(AccessTools.Method(typeof(UnitCargo), nameof(UnitCargo.Fire)),
            prefix: new HarmonyMethod(typeof(SimcityPlugin), nameof(OnCargoFire)));
        harmony.Patch(AccessTools.Method(typeof(UnitCargo), nameof(UnitCargo.DeployNext)),
            postfix: new HarmonyMethod(typeof(SimcityPlugin), nameof(OnDeployNext)));

        try
        {
            var api = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("Blueprinter.Api"))
                .FirstOrDefault(type => type != null);
            blueprinter = BlueprinterIntegration.Subscribe(api, OnBlueprinterReady);
        }
        catch (Exception error)
        {
            Logger.LogWarning("Blueprinter integration unavailable: " + error);
        }
    }

    /// <summary>Detaches configuration and loading callbacks and removes the plugin’s patches.</summary>
    private void OnDestroy()
    {
        if (denylist != null) denylist.SettingChanged -= OnDenylistChanged;
        blueprinter?.Dispose();
        harmony?.UnpatchSelf();
        instance = null;
    }

    /// <summary>Refreshes cargo limits for loaded mods and logs any failure.</summary>
    private void OnBlueprinterReady()
    {
        // Blueprinter invokes all subscribers synchronously. Keep our failures local.
        try
        {
            var encyclopedia = Encyclopedia.i;
            if (encyclopedia != null) ConfigureBays(encyclopedia);
        }
        catch (Exception error)
        {
            Logger.LogError("Could not refresh cargo after Blueprinter loaded: " + error);
        }
    }

    /// <summary>Updates aircraft prefabs and rebuilds the set of bay limits used by the selector.</summary>
    private static void ConfigureBays(Encyclopedia __instance)
    {
        instance.supportedBays.Clear();
        foreach (var definition in __instance.aircraft)
        {
            if (definition == null || !CargoPolicy.Supports(definition.jsonKey) || definition.unitPrefab == null) continue;
            var aircraft = definition.unitPrefab.GetComponent<Aircraft>();
            if (aircraft == null || aircraft.weaponManager == null || aircraft.weaponManager.hardpointSets == null) continue;

            foreach (var set in aircraft.weaponManager.hardpointSets)
            {
                if (set?.weaponOptions == null || !set.weaponOptions.Any(mount => mount != null && mount.Cargo)) continue;
                var stock = new CargoLimits(set.dimensions, set.massLimit);
                var limits = CargoPolicy.ExpandBay(definition.jsonKey, set.name, stock);
                // WeaponChecker and Hardpoint.SpawnMount both read these limits from the prefab.
                // The single native mount must retain its serialized list of unit keys.
                set.dimensions = limits.dimensions;
                set.massLimit = limits.massLimit;
                instance.supportedBays.Add(limits);
                instance.Logger.LogInfo($"{definition.unitName} {set.name}: {set.dimensions} m, {set.massLimit} kg");
            }
        }
    }

    /// <summary>Removes hidden vehicles from the displayed choices for supported cargo bays.</summary>
    private static void FilterVehicles(CargoLimits cargo, List<UnitDefinition> outList)
    {
        if (!instance.supportedBays.Contains(cargo)) return;
        // Filtering the picker alone preserves saved and remote loadouts.
        CargoPolicy.FilterVehicles(outList, instance.denied, instance.vehicleSet.Value);
    }

    /// <summary>Queues the local pilot's first ground release while leaving open ramps and airborne drops to the game.</summary>
    private static bool OnCargoFire(UnitCargo __instance, Unit owner, WeaponStation weaponStation,
        CarriedUnit ___currentlyDeployingUnit, bool ___serverDropPending)
    {
        if (owner is not Aircraft aircraft || !GameManager.IsLocalAircraft(aircraft)) return true;
        if (___serverDropPending || (___currentlyDeployingUnit != null && ___currentlyDeployingUnit.gameObject.activeSelf))
            return true;
        if (!instance.deployment.TryQueueGroundDrop(aircraft, __instance, weaponStation, aircraft.IsServer, aircraft.HasAuthority))
            return true;

        instance.Logger.LogInfo($"{aircraft.definition.jsonKey} queued ground release, station={weaponStation.Number}");
        return false;
    }

    /// <summary>Starts clearance for ground vehicles leaving a supported cargo bay.</summary>
    private static void OnRampDeployment(GroundVehicle __instance, Unit ownerUnit)
    {
        if (ownerUnit is Aircraft aircraft && aircraft.IsServer)
            instance.ProtectRamp(aircraft, __instance);
    }

    /// <summary>Protects a remote pilot's locally simulated aircraft when its vehicle appears on the ramp.</summary>
    private static void OnClientVehicleSpawn(GroundVehicle __instance)
    {
        // DeployFromRamp runs only on the server. ClientCollisionDelay changes the root layer
        // but leaves the child turret colliders active on the pilot's machine.
        if (__instance.IsServer || !GameManager.IsLocalPlayer(__instance.Networkowner) ||
            !GameManager.GetLocalAircraft(out var aircraft) || aircraft.radarAlt > 5f) return;
        var separation = __instance.transform.position - aircraft.transform.position;
        if (separation.sqrMagnitude <= aircraft.maxRadius * aircraft.maxRadius)
            instance.ProtectRamp(aircraft, __instance);
    }

    /// <summary>Starts clearance immediately and reports missing collider pairs in the BepInEx log.</summary>
    private void ProtectRamp(Aircraft aircraft, GroundVehicle vehicle)
    {
        var carrier = aircraft.definition.jsonKey;
        if (!CargoPolicy.Supports(carrier)) return;
        if (aircraft.IsServer) GroundRoll.Begin(this, aircraft, vehicle);
        StartCoroutine(RampClearance.ProtectExit(aircraft, vehicle, count =>
        {
            var message = $"{carrier} ramp {vehicle.definition.jsonKey}, server={aircraft.IsServer}, simplePhysics={aircraft.simplePhysics}, protected pairs={count}";
            if (count == 0) Logger.LogWarning(message);
            else Logger.LogInfo(message);
        }));
    }

    /// <summary>Schedules the next server drop for a Chimera Hexhound burst.</summary>
    private static void OnDeployNext(UnitCargo __instance, CarriedUnit ___currentlyDeployingUnit)
    {
        var aircraft = __instance.GetAircraft();
        if (aircraft == null || !aircraft.IsServer || ___currentlyDeployingUnit == null) return;
        instance.Logger.LogInfo($"{aircraft.definition.jsonKey} deploying {___currentlyDeployingUnit.GetDefinition().jsonKey}, remaining={__instance.GetAmmoLoaded()}");
        var next = instance.deployment.BeginDrop(aircraft, __instance, ___currentlyDeployingUnit);
        if (next != null) instance.StartCoroutine(next);
    }
}
