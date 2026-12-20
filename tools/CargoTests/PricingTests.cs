using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Simcity;

internal static class PricingTests
{
    private static T Create<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void Run()
    {
        var plane = Create<Aircraft>();
        plane.weaponStations = new();
        var manager = Create<WeaponManager>();
        manager.hardpointSets = Array.Empty<HardpointSet>();
        typeof(WeaponManager).GetField("aircraft", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(manager, plane);
        var info = Create<WeaponInfo>();
        info.cargo = true;
        info.costPerRound = 2f;
        var station = new WeaponStation(plane, true, false, false, false) { WeaponInfo = info };
        plane.weaponStations.Add(station);
        var cargo = Create<UnitCargo>();
        cargo.SetLimits(default, null);
        station.Weapons.Add(cargo);
        var models = (List<CarriedUnit>)typeof(UnitCargo).GetField("carriedUnits",
            BindingFlags.Instance | BindingFlags.NonPublic).GetValue(cargo);

        void Load(VehicleDefinition vehicle)
        {
            var model = Create<CarriedUnit>();
            typeof(CarriedUnit).GetField("definition", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(model, vehicle);
            cargo.GetCargoDefinitions().Add(vehicle);
            models.Add(model);
        }

        float Total(bool includeCargo = true)
        {
            var total = manager.GetCurrentValue(includeCargo);
            CargoPricing.AdjustCurrentValue(plane, includeCargo, ref total);
            return total;
        }

        var other = Create<VehicleDefinition>();
        other.jsonKey = "Other";
        other.unitName = "Other Nuclear Launcher";
        Load(other);
        var denied = CargoPolicy.ParseDenylist("hypersonic,ballistic,nuclear");
        foreach (var (key, name, expected) in new[]
        {
            ("HLT-TBM", "HLT TBM Launcher", 35f),
            ("Truck2-TBM", "MSV Ballistic Missile Launcher", 35f),
            ("HLT-TBM-N", "HLT Nuclear TBM Launcher", 90f),
            ("Truck2-TBM-N", "MSV Nuclear Ballistic Missile Launcher", 90f)
        })
        {
            var vehicle = Create<VehicleDefinition>();
            vehicle.jsonKey = key;
            vehicle.unitName = name;
            var options = new List<UnitDefinition> { vehicle, other };
            CargoPolicy.FilterVehicles(options, denied, key.StartsWith("HLT") ? "HLT" : "MSV");
            Check(options.Count == 1 && ReferenceEquals(options[0], vehicle), key + " visibility");
            CargoPolicy.FilterVehicles(options, new[] { "Launcher" }, "Both");
            Check(options.Count == 0, key + " custom denylist");

            var price = info.costPerRound;
            CargoPricing.SetUnitPrice(key, ref price);
            Check(price == expected, key + " server price");
            CheckBudget(vehicle, price, expected - 1f);
            Load(vehicle);
            Check(Total() == expected + 2f, key + " selection preview");
            station.Ammo = models.Count;
            Check(Total() == expected + 2f && Total(false) == 0f, key + " mixed loadout");
            models.RemoveAt(1);
            station.Ammo--;
            Check(Total() == 2f, key + " no refund for a deployed launcher");
        }
    }

    /// <summary>Checks that the game rejects a launcher before reserving depot stock.</summary>
    private static void CheckBudget(VehicleDefinition vehicle, float price, float budget)
    {
        var original = Encyclopedia.Lookup;
        try
        {
            Encyclopedia.Lookup = new() { [vehicle.jsonKey] = vehicle };
            vehicle.mass = 18000f;
            vehicle.width = 2.7f;
            vehicle.height = 3.4f;
            vehicle.length = 10.1f;
            var limits = new CargoLimits(new UnityEngine.Vector3(3.5f, 4f, 12f), 24000f);
            var resources = new WeaponChecker.LoadoutResources(budget, 0, new());
            float mass = 0f;
            var accepted = WeaponChecker.VetCargo(limits, new RectPacker(3.5f, 12f), ref mass, price,
                vehicle.jsonKey, true, null, ref resources, out var reason, out _);
            Check(!accepted && reason.Contains("exceeds player budget"), vehicle.jsonKey + " budget check");
        }
        finally
        {
            Encyclopedia.Lookup = original;
        }
    }
}
