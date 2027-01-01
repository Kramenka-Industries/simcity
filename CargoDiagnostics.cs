namespace Simcity;

/// <summary>Identifies cargo events across server and pilot logs using the game's persistent unit IDs.</summary>
internal static class CargoDiagnostics
{
    /// <summary>Returns the type and mission ID, including for units that have already left the scene.</summary>
    internal static string UnitLabel(Unit unit) => unit is null
        ? "unknown"
        : $"{unit.definition?.jsonKey ?? unit.unitName}#{unit.persistentID}";

    /// <summary>Identifies which side of the connection recorded a carrier event.</summary>
    internal static string Carrier(Aircraft aircraft) => $"{UnitLabel(aircraft)} server={aircraft.IsServer}";
}
