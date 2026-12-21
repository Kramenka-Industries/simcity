using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;

namespace Simcity;

/// <summary>Integrates aircraft cargo limits, vehicle selection and server deployment with Nuclear Option.</summary>
[BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
[BepInPlugin(PluginId, "SimcityCargo", "0.9.8")]
public sealed class SimcityPlugin : BaseUnityPlugin
{
    private const string PluginId = "ki.simcity";

    // Harmony callbacks share the live plugin until Unity destroys it.
    private static SimcityPlugin instance;
    private readonly CargoDeployment deployment = new();
    private Harmony harmony;
    private BlueprinterIntegration blueprinter;
    private ConfigEntry<CargoVerbosity> verbosity;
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
        verbosity = Config.Bind("Logging", "Verbosity", CargoVerbosity.Info,
            "SimcityCargo only. Errors, Warnings, Info (deployments), Debug (decisions), Trace (vehicles and physics).");
        verbosity.SettingChanged += ConfigureLogging;
        vehicleSet = Config.Bind("Cargo", "VehicleSet", "HLT",
            new ConfigDescription("Logistics family in Manage Cargo. The MSV R9 is available in all three modes.",
                new AcceptableValueList<string>("HLT", "MSV", "Both")));
        denylist = Config.Bind("Cargo", "VehicleNameDenylist", "hypersonic,ballistic,nuclear",
            "Comma-separated words to hide in the cargo selector, ignoring case.");
        denied = CargoPolicy.ParseDenylist(denylist.Value);
        denylist.SettingChanged += OnCargoSettingsChanged;
        vehicleSet.SettingChanged += OnCargoSettingsChanged;
        ConfigureLogging(this, EventArgs.Empty);
    }

    /// <summary>Routes enabled levels to the plugin's BepInEx source.</summary>
    private void ConfigureLogging(object sender, EventArgs args)
    {
        CargoLog.Configure(verbosity.Value, Logger.LogError, Logger.LogWarning, Logger.LogInfo);
        CargoLog.Info?.Invoke($"Logging at {verbosity.Value}, vehicle set={vehicleSet.Value}");
        CargoLog.Debug?.Invoke($"Denylist={denylist.Value}");
    }

    /// <summary>Refreshes the selector settings and records changes for troubleshooting.</summary>
    private void OnCargoSettingsChanged(object sender, EventArgs args)
    {
        denied = CargoPolicy.ParseDenylist(denylist.Value);
        CargoLog.Debug?.Invoke($"Vehicle set={vehicleSet.Value}, denylist={denylist.Value}");
    }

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
        harmony.Patch(AccessTools.Method(typeof(UnitCargo), nameof(UnitCargo.ServerCargoDrop)),
            prefix: new HarmonyMethod(typeof(SimcityPlugin), nameof(OnServerRequest)));
        harmony.Patch(AccessTools.Method(typeof(UnitCargo), nameof(UnitCargo.DeployNext)),
            postfix: new HarmonyMethod(typeof(SimcityPlugin), nameof(OnDeployNext)));

        // A game update can change either generated method independently of the cargo hooks.
        try
        {
            harmony.Patch(RampCleanup.Continuation(),
                transpiler: new HarmonyMethod(typeof(RampCleanup), nameof(RampCleanup.Guard)));
            CargoLog.Debug?.Invoke("Ramp shutdown guard installed");
        }
        catch (Exception error)
        {
            CargoLog.Warning?.Invoke("Ramp shutdown guard unavailable: " + error);
        }

        try
        {
            harmony.Patch(CargoDiagnostics.RearmHandler(),
                prefix: new HarmonyMethod(typeof(SimcityPlugin), nameof(OnRearm)));
        }
        catch (Exception error)
        {
            CargoLog.Warning?.Invoke("Rearm diagnostics unavailable: " + error);
        }

        try
        {
            var api = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("Blueprinter.Api"))
                .FirstOrDefault(type => type != null);
            blueprinter = BlueprinterIntegration.Subscribe(api, OnBlueprinterReady);
            CargoLog.Debug?.Invoke(blueprinter == null ? "Blueprinter absent" : "Subscribed to Blueprinter");
        }
        catch (Exception error)
        {
            CargoLog.Warning?.Invoke("Blueprinter integration unavailable: " + error);
        }
    }

    /// <summary>Detaches configuration and loading callbacks and removes the plugin’s patches.</summary>
    private void OnDestroy()
    {
        CargoLog.Debug?.Invoke("Removing cargo hooks");
        if (verbosity != null) verbosity.SettingChanged -= ConfigureLogging;
        if (vehicleSet != null) vehicleSet.SettingChanged -= OnCargoSettingsChanged;
        if (denylist != null) denylist.SettingChanged -= OnCargoSettingsChanged;
        blueprinter?.Dispose();
        harmony?.UnpatchSelf();
        CargoLog.Reset();
        instance = null;
    }

    /// <summary>Refreshes cargo limits for loaded mods and logs any failure.</summary>
    private void OnBlueprinterReady()
    {
        // Blueprinter invokes all subscribers synchronously. Keep our failures local.
        try
        {
            CargoLog.Debug?.Invoke("Blueprinter ready, refreshing cargo limits");
            var encyclopedia = Encyclopedia.i;
            if (encyclopedia != null) ConfigureBays(encyclopedia);
        }
        catch (Exception error)
        {
            CargoLog.Error?.Invoke("Could not refresh cargo after Blueprinter loaded: " + error);
        }
    }

    /// <summary>Updates aircraft prefabs and rebuilds the set of bay limits used by the selector.</summary>
    private static void ConfigureBays(Encyclopedia __instance)
    {
        CargoLog.Debug?.Invoke("Refreshing supported cargo bays");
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
                CargoLog.Debug?.Invoke($"{definition.jsonKey} {set.name} {stock.dimensions} m, {stock.massLimit} kg -> {set.dimensions} m, {set.massLimit} kg");
            }
        }
    }

    /// <summary>Removes hidden vehicles from the displayed choices for supported cargo bays.</summary>
    private static void FilterVehicles(CargoLimits cargo, List<UnitDefinition> outList)
    {
        if (!instance.supportedBays.Contains(cargo))
        {
            CargoLog.Trace?.Invoke($"Selector skipped unknown bay {cargo.dimensions} m, {cargo.massLimit} kg");
            return;
        }
        // Filtering the picker alone preserves saved and remote loadouts.
        int before = outList.Count;
        CargoPolicy.FilterVehicles(outList, instance.denied, instance.vehicleSet.Value);
        CargoLog.Debug?.Invoke($"Selector {instance.vehicleSet.Value}, {cargo.massLimit} kg, showing {outList.Count}/{before} choices");
    }

    /// <summary>Reports a station mismatch before the game processes the unchanged rearm message.</summary>
    private static void OnRearm(Unit __instance, RearmEventArgs __0)
    {
        if (CargoLog.Warning == null) return;
        var warning = CargoDiagnostics.RearmMismatch(__instance, __0);
        if (warning != null) CargoLog.Warning?.Invoke(warning);
    }

    /// <summary>Queues the local pilot's first ground release while leaving open ramps and airborne drops to the game.</summary>
    private static bool OnCargoFire(UnitCargo __instance, Unit owner, WeaponStation weaponStation,
        CarriedUnit ___currentlyDeployingUnit, bool ___serverDropPending)
    {
        if (owner is not Aircraft aircraft || !GameManager.IsLocalAircraft(aircraft) ||
            !CargoPolicy.Supports(aircraft.definition.jsonKey)) return true;
        bool moving = ___currentlyDeployingUnit != null && ___currentlyDeployingUnit.gameObject.activeSelf;
        if (___serverDropPending || moving)
        {
            CargoLog.Trace?.Invoke($"{CargoDiagnostics.Carrier(aircraft)} release busy, pending={___serverDropPending}, moving={moving}");
            return true;
        }
        CargoLog.Debug?.Invoke($"{CargoDiagnostics.Carrier(aircraft)} release requested, station={weaponStation.Number}, " +
            $"loaded={__instance.GetAmmoLoaded()}, speed={aircraft.speed:F1} m/s, radarAlt={aircraft.radarAlt:F2} m");
        return !instance.deployment.TryQueueGroundDrop(aircraft, __instance, weaponStation, aircraft.IsServer, aircraft.HasAuthority);
    }

    /// <summary>Records the server's bay state before it accepts or ignores a release request.</summary>
    private static void OnServerRequest(UnitCargo __instance, CarriedUnit ___currentlyDeployingUnit, bool ___serverDropPending)
    {
        if (CargoLog.Debug == null) return;
        var aircraft = __instance.GetAircraft();
        if (aircraft == null || !aircraft.IsServer || !CargoPolicy.Supports(aircraft.definition.jsonKey)) return;
        bool moving = ___currentlyDeployingUnit != null && ___currentlyDeployingUnit.gameObject.activeSelf;
        CargoLog.Debug?.Invoke($"{CargoDiagnostics.Carrier(aircraft)} release received, loaded={__instance.GetAmmoLoaded()}, " +
            $"pending={___serverDropPending}, moving={moving}, radarAlt={aircraft.radarAlt:F2} m");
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
            var log = count == 0 ? CargoLog.Warning : CargoLog.Debug;
            log?.Invoke($"{CargoDiagnostics.Carrier(aircraft)} ramp {CargoDiagnostics.UnitLabel(vehicle)}, " +
                $"simplePhysics={aircraft.simplePhysics}, protected pairs={count}");
        }, () => CargoLog.Debug?.Invoke($"{CargoDiagnostics.UnitLabel(vehicle)} ramp protection ended")));
    }

    /// <summary>Reports confirmed drops to the pilot and schedules server-side Hexhound bursts.</summary>
    private static void OnDeployNext(UnitCargo __instance, CarriedUnit ___currentlyDeployingUnit)
    {
        var aircraft = __instance.GetAircraft();
        if (aircraft == null || ___currentlyDeployingUnit == null) return;
        if (!CargoPolicy.Supports(aircraft.definition.jsonKey) || (!aircraft.IsServer && !GameManager.IsLocalAircraft(aircraft))) return;
        CargoLog.Info?.Invoke($"{CargoDiagnostics.Carrier(aircraft)} deploying {___currentlyDeployingUnit.GetDefinition().jsonKey}, remaining={__instance.GetAmmoLoaded()}");
        if (!aircraft.IsServer) return;
        var next = instance.deployment.BeginDrop(aircraft, __instance, ___currentlyDeployingUnit);
        if (next != null) instance.StartCoroutine(next);
    }
}
