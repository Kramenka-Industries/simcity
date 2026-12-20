using System;
using System.Collections.Generic;
using Simcity;
using UnityEngine;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

foreach (var (key, ceiling, rear, side, deck, door) in new[]
{
    ("QuadVTOL1", "gearbox_R", "tail", "wall_RL", "floor", "ramp"),
    ("UtilityHelo1", "exhaust", "tail", "fuselage_RRL", "floor_R", "ramp"),
    ("CargoJet1", "CargoJet1", "tail", "sponson_R", "floor", "ramp"),
    ("Aryx_CargoPlane1", "Aryx_Cargo1_Fuselage_Top_Centre", "Aryx_Cargo1_Fuselage_Top_Rear",
        "Aryx_Cargo1_Fuselage_Ramp_Side_Left", "Aryx_Cargo1_Fuselage_Floor", "Aryx_Cargo1_Ramp")
})
foreach (var simple in new[] { true, false })
{
    var roof = new Collider(ceiling);
    var tail = new Collider(rear);
    var floor = new Collider(deck);
    var ramp = new Collider(door);
    var wall = new Collider(side);
    var plane = new Aircraft(key, [roof, tail, floor, ramp, wall], simple);
    Check(plane.GetComponentsInChildren<Collider>().Length == (simple ? 5 : 0), "Incorrect hierarchy fixture");
    var body = new Collider("body");
    var turret = new Collider("turret");
    var trailer = new GroundVehicle([body, turret]);

    // Another mod may already own an exclusion. Cleanup must leave that pair alone.
    Physics.IgnoreCollision(tail, body, true);
    int reported = -1;
    var drop = RampClearance.ProtectExit(plane, trailer, count => reported = count);
    Check(drop.MoveNext() && drop.Current is WaitForFixedUpdate, $"No protection before physics, simple={simple}");
    Check(Physics.GetIgnoreCollision(wall, body), "Vehicle can hit sidewall");
    Check(reported == 5 && Physics.GetIgnoreCollision(roof, turret) && Physics.GetIgnoreCollision(tail, turret)
        && Physics.GetIgnoreCollision(roof, body), "Missing overhead protection");
    Check(!Physics.GetIgnoreCollision(ramp, body) && !Physics.GetIgnoreCollision(floor, body), "Lost ramp support");
    turret.bounds = new Bounds(Vector3.back * 20f, Vector3.one);
    Check(drop.MoveNext(), "Trailer body still overlaps");
    // A short truck can be below the roof but still need to pass the lower tail.
    body.bounds = new Bounds(Vector3.down * 2f, Vector3.one);
    ramp.bounds = body.bounds;
    Check(drop.MoveNext(), "Restored collisions before reaching the end of the ramp");
    body.bounds = turret.bounds;
    Check(!drop.MoveNext() && Physics.OnlyIgnored(tail, body), "Collision restoration after exit");

    body.bounds = new Bounds(Vector3.zero, Vector3.one);
    var interrupted = RampClearance.ProtectExit(plane, trailer, _ => { });
    Check(interrupted.MoveNext(), "Missing protection for second drop");
    ((IDisposable)interrupted).Dispose();
    Check(Physics.OnlyIgnored(tail, body), "Collision restoration after interruption");
    Physics.IgnoreCollision(tail, body, false);

    var missing = RampClearance.ProtectExit(new Aircraft(key, [floor, ramp], simple), trailer, count => reported = count);
    Check(!missing.MoveNext() && reported == 0, "Missing parts must report zero protected pairs");
}
Console.WriteLine("All four aircraft ramp collision checks passed in simple and complex physics fixtures.");

/// <summary>Identifies the aircraft prefab in a simulated scene.</summary>
sealed record AircraftDefinition(string jsonKey);

/// <summary>Models the aircraft's persistent part registry across both physics modes.</summary>
sealed class Aircraft(string key, Collider[] parts, bool simple)
{
    public readonly AircraftDefinition definition = new(key);
    private readonly List<UnitPart> registry = new(Array.ConvertAll(parts, part => new UnitPart(part)));
    public List<UnitPart> GetAllParts() => registry;

    // AeroPart.CreateRB unparents the parts in complex physics.
    public T[] GetComponentsInChildren<T>() => simple ? (T[])(object)parts : [];
}

/// <summary>Represents an intact part carrying its own collider.</summary>
sealed class UnitPart(Collider collider)
{
    public bool IsDetached() => false;
    public T[] GetComponents<T>() => [(T)(object)collider];
}

/// <summary>Provides the trailer colliders present at deployment.</summary>
sealed class GroundVehicle(Collider[] parts)
{
    public T[] GetComponentsInChildren<T>() => (T[])(object)parts;
}

/// <summary>Provides movable bounds without starting the Unity player.</summary>
sealed class Collider(string id)
{
    public string name => id;
    public bool enabled => true;
    public bool isTrigger => false;
    public Bounds bounds = new(Vector3.zero, Vector3.one);
}

/// <summary>Tracks pair exclusions independently of Unity's native physics engine.</summary>
static class Physics
{
    private static readonly HashSet<(Collider, Collider)> Ignored = new();

    public static bool GetIgnoreCollision(Collider a, Collider b) => Ignored.Contains((a, b));
    public static bool OnlyIgnored(Collider a, Collider b) => Ignored.Count == 1 && GetIgnoreCollision(a, b);

    public static void IgnoreCollision(Collider a, Collider b, bool ignore)
    {
        if (ignore) Ignored.Add((a, b));
        else Ignored.Remove((a, b));
    }
}
