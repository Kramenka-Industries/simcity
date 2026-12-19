using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("CargoTests")]

namespace Simcity;

/// <summary>Defines aircraft cargo capacities and vehicle visibility in the loadout selector.</summary>
internal static class CargoPolicy
{
    internal const string Chimera = "Aryx_CargoPlane1";
    private const StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;

    private const float TarantulaFullKg = 24000f;
    private const float TarantulaSplitKg = 12000f;
    private const float IbisFullKg = 8000f;
    private const float IbisSplitKg = 4000f;
    private const float ChimeraMissionKg = 90000f;
    private const float ChimeraSplitKg = 45000f;
    private const float Lcv25WidthMeters = 2.4f;
    private const float Lcv25HeightMeters = 2.6f;

    // The game checks fixed heights even when stowed. HLT-HEL and R9 both need 7.9 m.
    private const float LauncherHeightMeters = 7.9f;
    // The MC-260 fits three Hexhounds across. Six 2.7 m rows accommodate the full burst.
    private const float ChimeraLengthMeters = 16.2f;

    private static readonly Dictionary<string, Func<string, CargoLimits, CargoLimits>> AircraftRules = new()
    {
        ["QuadVTOL1"] = (bay, stock) => IsSplit(bay)
            ? AtLeast(stock, TarantulaSplitKg)
            : AtLeast(stock, TarantulaFullKg, height: LauncherHeightMeters),
        ["UtilityHelo1"] = (bay, stock) => IsSplit(bay)
            ? AtLeast(stock, IbisSplitKg)
            : AtLeast(stock, IbisFullKg, Lcv25WidthMeters, Lcv25HeightMeters),
        ["CargoJet1"] = (_, stock) => AtLeast(stock, stock.massLimit, height: LauncherHeightMeters),
        [Chimera] = (bay, stock) => string.Equals(bay, "Cargo Bay", IgnoreCase)
            ? AtLeast(stock, stock.massLimit, height: LauncherHeightMeters, length: ChimeraLengthMeters)
            : AtLeast(stock, string.Equals(bay, "Mission Bay", IgnoreCase) ? ChimeraMissionKg : ChimeraSplitKg,
                height: LauncherHeightMeters)
    };

    /// <summary>Enables cargo loading without faction inventory when the host applies mission settings.</summary>
    public static void IgnoreCargoSupply(ref bool __0)
    {
        // The editor must preserve the mission author's choice when saving a mission.
        if (GameManager.gameState != GameState.Editor) __0 = true;
    }

    /// <summary>Returns whether the aircraft key has cargo rules.</summary>
    public static bool Supports(string aircraft) => aircraft != null && AircraftRules.ContainsKey(aircraft);

    /// <summary>Returns expanded limits without reducing existing capacity. Unknown aircraft keep their stock limits.</summary>
    public static CargoLimits ExpandBay(string aircraft, string bay, CargoLimits stock) =>
        aircraft != null && AircraftRules.TryGetValue(aircraft, out var rule) ? rule(bay, stock) : stock;

    /// <summary>Identifies front and rear compartments by their bay names.</summary>
    private static bool IsSplit(string bay) =>
        bay?.IndexOf("front", IgnoreCase) >= 0 || bay?.IndexOf("rear", IgnoreCase) >= 0;

    /// <summary>Applies minimum mass in kilograms and dimensions in meters to a copy of the bay limits.</summary>
    private static CargoLimits AtLeast(CargoLimits stock, float mass, float width = 0, float height = 0, float length = 0)
    {
        var size = stock.dimensions;
        size.x = Math.Max(size.x, width);
        size.y = Math.Max(size.y, height);
        size.z = Math.Max(size.z, length);
        return new CargoLimits(size, Math.Max(stock.massLimit, mass));
    }

    /// <summary>Returns the nonempty, trimmed terms in a comma-separated vehicle denylist.</summary>
    public static string[] ParseDenylist(string value) =>
        (value ?? "").Split(',').Select(word => word.Trim()).Where(word => word.Length > 0).ToArray();

    /// <summary>Returns whether the vehicle passes the selected family and case-insensitive name filters.</summary>
    public static bool ShowVehicle(string key, string name, string family, string[] denied)
    {
        name ??= "";
        key ??= "";
        if (family == "HLT" && (name.StartsWith("MSV", IgnoreCase) || key.StartsWith("Truck2-", IgnoreCase))) return false;
        if (family == "MSV" && (name.StartsWith("HLT", IgnoreCase) || key.StartsWith("HLT-", IgnoreCase))) return false;

        foreach (var word in denied)
            if (name.IndexOf(word, IgnoreCase) >= 0) return false;
        return true;
    }
}
