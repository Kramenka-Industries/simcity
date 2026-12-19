using System;
using System.Collections.Generic;
using Simcity;
using UnityEngine;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

foreach (var simple in new[] { true, false })
{
    var roof = new Collider("gearbox_R");
    var tail = new Collider("tail");
    var floor = new Collider("floor");
    var ramp = new Collider("ramp");
    var plane = new Aircraft([roof, tail, floor, ramp], simple);
    Check(plane.GetComponentsInChildren<Collider>().Length == (simple ? 4 : 0), "Incorrect hierarchy fixture");
    var body = new Collider("body");
    var turret = new Collider("turret");
    var trailer = new GroundVehicle([body, turret]);

    // Another mod may already own an exclusion. Cleanup must leave that pair alone.
    Physics.IgnoreCollision(tail, body, true);
    int reported = -1;
    var drop = RampClearance.ProtectExit(plane, trailer, count => reported = count);
    Check(drop.MoveNext() && drop.Current is WaitForFixedUpdate, $"No protection before physics, simple={simple}");
    Check(reported == 3 && Physics.GetIgnoreCollision(roof, turret) && Physics.GetIgnoreCollision(tail, turret)
        && Physics.GetIgnoreCollision(roof, body), "Missing overhead protection");
    Check(!Physics.GetIgnoreCollision(ramp, body) && !Physics.GetIgnoreCollision(floor, body), "Lost ramp support");
    turret.bounds = new Bounds(Vector3.back * 20f, Vector3.one);
    Check(drop.MoveNext(), "Trailer body still overlaps");
    body.bounds = turret.bounds;
    Check(!drop.MoveNext() && Physics.OnlyIgnored(tail, body), "Collision restoration after exit");

    body.bounds = new Bounds(Vector3.zero, Vector3.one);
    var interrupted = RampClearance.ProtectExit(plane, trailer);
    Check(interrupted.MoveNext(), "Missing protection for second drop");
    ((IDisposable)interrupted).Dispose();
    Check(Physics.OnlyIgnored(tail, body), "Collision restoration after interruption");
    Physics.IgnoreCollision(tail, body, false);

    var missing = RampClearance.ProtectExit(new Aircraft([floor, ramp], simple), trailer, count => reported = count);
    Check(!missing.MoveNext() && reported == 0, "Missing parts must report zero protected pairs");
}
Console.WriteLine("VL-49 ramp collision checks passed in simple and complex physics fixtures.");

/// <summary>Models the aircraft's persistent part registry across both physics modes.</summary>
sealed class Aircraft(Collider[] parts, bool simple)
{
    private readonly List<UnitPart> registry = new(Array.ConvertAll(parts, part => new UnitPart(part)));
    public List<UnitPart> GetAllParts() => registry;

    // AeroPart.CreateRB unparents all four parts in complex physics.
    public T[] GetComponentsInChildren<T>() => simple ? (T[])(object)parts : [];
}

/// <summary>Represents an intact part carrying its own collider.</summary>
sealed class UnitPart(Collider collider)
{
    public string name => collider.name;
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
