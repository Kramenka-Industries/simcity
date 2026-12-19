using System;
using UnityEngine;
using Simcity;

/// <summary>Checks the VL-49 rear roof against the 0.35.2 trailer colliders at ground deployment.</summary>
internal static class RampTests
{
    public static void Run()
    {
        // The full bay mount is 0.18 m above the floor. Ground deployment starts 1 m past the bay.
        var origin = new Vector3(0f, -4.366f + 0.18f + 2.03f, -1.244f + 1f - 6f - 1f);
        var roof = new Bounds(new Vector3(0f, 0.044f, -6.509f), new Vector3(4.79f, 1.167f, 6.9f));
        var tail = new Bounds(new Vector3(0f, -0.484f, -11.72f), new Vector3(4.7f, 1.794f, 3.42f));
        var overhead = RampClearance.Include(roof, tail);
        var failures = new System.Collections.Generic.List<string>();
        foreach (var (key, center, size) in new[]
        {
            ("CRAMTrailer1", new Vector3(0f, 2.655f, -0.042f), new Vector3(1.264f, 3.574f, 1.264f)),
            ("LaserTrailer1", new Vector3(0f, 2.479f, 0.806f), Vector3.one * 0.8f)
        })
        {
            var turret = new Bounds(origin + center, size);
            if (!roof.Intersects(turret)) throw new Exception("Invalid ramp fixture for " + key);
            if (!RampClearance.NeedsClearance("QuadVTOL1", key) || !RampClearance.IsRoof("gearbox_R"))
                failures.Add(key);
            // Sweep across the seam and clear the tail at the native ground deployment speed.
            for (int tick = 0; tick < 60; tick++)
            {
                turret.center -= Vector3.forward * 0.1f;
                if (!overhead.Intersects(turret)) throw new Exception("Early collision reset for " + key);
            }
            turret.center -= Vector3.forward * 3f;
            if (overhead.Intersects(turret)) throw new Exception("Trailer should be clear for " + key);
            if (RampClearance.NeedsClearance("CargoJet1", key)) throw new Exception("Unexpected C-75 change");
        }
        if (!RampClearance.IsRoof("tail") || RampClearance.IsRoof("floor") || RampClearance.IsRoof("ramp"))
            throw new Exception("Only overhead parts should be bypassed");
        if (RampClearance.NeedsClearance("QuadVTOL1", "Truck2-RSAM"))
            throw new Exception("Unexpected MSV ramp change");
        if (failures.Count != 0) throw new Exception("Active VL-49 roof contacts at spawn: " + string.Join(", ", failures));
    }
}
