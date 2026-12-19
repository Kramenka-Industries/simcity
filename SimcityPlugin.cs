using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace Simcity;

/// <summary>Integrates aircraft cargo limits, vehicle selection and server deployment with Nuclear Option.</summary>
[BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
[BepInPlugin(PluginId, "SimcityCargo", "0.9.1")]
public sealed class SimcityPlugin : BaseUnityPlugin
{
    private const string PluginId = "ki.simcity";
    private const float DefaultTallHeightMeters = 3.6f;
    private const float DefaultClearanceMeters = 20f;

    // Harmony callbacks share the live plugin until Unity destroys it.
    private static SimcityPlugin instance;
    private readonly CargoDeployment deployment = new();
    private Harmony harmony;
    private BlueprinterIntegration blueprinter;
    private ConfigEntry<float> tallCargoHeightThreshold;
    private ConfigEntry<float> tallCargoClearanceDistance;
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
        tallCargoHeightThreshold = Config.Bind("Cargo deployment", "TallCargoHeightThreshold", DefaultTallHeightMeters,
            "Vehicles taller than this in meters are spawned clear of the ramp.");
        tallCargoClearanceDistance = Config.Bind("Cargo deployment", "TallCargoClearanceDistance", DefaultClearanceMeters,
            "Additional distance in meters behind the ramp for tall vehicles. Set to 0 to disable.");
        vehicleSet = Config.Bind("Cargo", "VehicleSet", "HLT",
            new ConfigDescription("Which logistics vehicle family to show in the cargo selector.",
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
        harmony.Patch(AccessTools.Method(typeof(Spawner), nameof(Spawner.SpawnUnit)),
            prefix: new HarmonyMethod(typeof(SimcityPlugin), nameof(ClearRamp)));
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
        var family = instance.vehicleSet.Value;
        var denied = instance.denied;
        // Filtering the picker alone preserves saved and remote loadouts.
        outList.RemoveAll(item => item is VehicleDefinition &&
            !CargoPolicy.ShowVehicle(item.jsonKey, item.unitName, family, denied));
    }

    /// <summary>Applies the current clearance settings to a pending server spawn.</summary>
    private static void ClearRamp(UnitDefinition unit, Unit owner, ref Vector3 spawnPosition)
    {
        if (owner is not Aircraft aircraft) return;
        instance.deployment.ClearRamp(aircraft, unit, ref spawnPosition,
            instance.tallCargoHeightThreshold.Value, instance.tallCargoClearanceDistance.Value);
    }

    /// <summary>Registers a server drop and starts any follow-up sequence.</summary>
    private static void OnDeployNext(UnitCargo __instance, CarriedUnit ___currentlyDeployingUnit)
    {
        var aircraft = __instance.GetAircraft();
        if (aircraft == null || !aircraft.IsServer || ___currentlyDeployingUnit == null) return;
        var next = instance.deployment.BeginDrop(aircraft, __instance, ___currentlyDeployingUnit);
        if (next != null) instance.StartCoroutine(next);
    }
}
