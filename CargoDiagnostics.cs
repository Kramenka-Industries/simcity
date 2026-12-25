using System;
using System.Linq;
using System.Reflection;

namespace Simcity;

/// <summary>Identifies cargo events across server and pilot logs using the game's persistent unit IDs.</summary>
internal static class CargoDiagnostics
{
    /// <summary>Finds the receiving side of the rearm RPC by signature, independent of Mirage's generated suffix.</summary>
    internal static MethodInfo RearmHandler() =>
        typeof(Unit).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(method => method.Name.StartsWith("UserCode_RpcRearm_", StringComparison.Ordinal) &&
                method.GetParameters() is [{ ParameterType: var type }] && type == typeof(RearmEventArgs));

    /// <summary>Returns the type and mission ID, including for units that have already left the scene.</summary>
    internal static string UnitLabel(Unit unit) => unit is null
        ? "unknown"
        : $"{unit.definition?.jsonKey ?? unit.unitName}#{unit.persistentID}";

    /// <summary>Identifies which side of the connection recorded a carrier event.</summary>
    internal static string Carrier(Aircraft aircraft) => $"{UnitLabel(aircraft)} server={aircraft.IsServer}";

    /// <summary>Returns a warning for unequal station counts, or null for a matching rearm message.</summary>
    internal static string RearmMismatch(Unit unit, RearmEventArgs args)
    {
        var received = args.Stations?.Length;
        int local = unit.weaponStations.Count;
        if (received == local) return null;
        return $"Rearm station mismatch for {UnitLabel(unit)}, rearmer={UnitLabel(args.Rearmer)}, " +
            $"received={received?.ToString() ?? "null"}, local={local}";
    }
}
