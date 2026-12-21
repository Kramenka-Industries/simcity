using System.Collections.Generic;
using System.Reflection;

namespace Simcity;

/// <summary>Sets cargo prices in millions for server checks, loadout totals and refunds.</summary>
internal static class CargoPricing
{
    private const float ConventionalTbmMillions = 35f;

    private const float NuclearTbmMillions = 90f;

    // The public manifest retains deployed units. Only the models still aboard have refund value.
    private static readonly FieldInfo CarriedUnits = typeof(UnitCargo).GetField("carriedUnits",
        BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>Returns the fixed cargo price in millions or null for units that use the bay rate.</summary>
    public static float? LauncherPrice(string key) => key switch
    {
        "HLT-TBM" or "Truck2-TBM" => ConventionalTbmMillions,
        "HLT-TBM-N" or "Truck2-TBM-N" => NuclearTbmMillions,
        _ => null
    };

    /// <summary>Applies the launcher price before the server checks and debits the loadout budget.</summary>
    public static void SetUnitPrice(string carriedUnit, ref float costPerUnit)
    {
        var price = LauncherPrice(carriedUnit);
        CargoLog.Trace?.Invoke($"Cargo price {carriedUnit} stock={costPerUnit}M, applied={price ?? costPerUnit}M");
        costPerUnit = price ?? costPerUnit;
    }

    /// <summary>Replaces the cargo portion of the aircraft value with the price of the remaining payload.</summary>
    public static void AdjustCurrentValue(Aircraft ___aircraft, bool includeCargo, ref float __result)
    {
        if (!includeCargo) return;
        foreach (var station in ___aircraft.weaponStations)
        {
            if (!station.Cargo) continue;
            var rate = station.WeaponInfo.costPerRound;
            float total = 0f;
            foreach (var weapon in station.Weapons)
            {
                if (weapon is not UnitCargo cargo)
                {
                    total += weapon.GetAmmoLoaded() * rate;
                    continue;
                }

                // The selector can change the bay contents before the station updates its ammo count.
                var models = (List<CarriedUnit>)CarriedUnits.GetValue(cargo);
                foreach (var model in models)
                    total += LauncherPrice(model.GetDefinition().jsonKey) ?? rate;
            }
            CargoLog.Trace?.Invoke($"{CargoDiagnostics.UnitLabel(___aircraft)} cargo value station={station.Number}, stock={station.Ammo * rate}M, remaining={total}M");
            __result += total - station.Ammo * rate;
        }
    }
}
