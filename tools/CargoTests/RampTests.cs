using System;
using UnityEngine;
using Simcity;

/// <summary>Checks the VL-49 rear roof against the 0.35.2 trailer colliders at ground deployment.</summary>
internal static class RampTests
{
    public static void Run()
    {
        var axle = new Bounds(new Vector3(0f, -1.36f, -2.93f), new Vector3(3f, 1.3f, 3f));
        var (rear, front) = GroundRoll.SupportBounds(axle, 2.03f);
        if (rear.min.z > -4.8f || rear.max.z < -4.8f || front.min.z > 1.5f || front.max.z < 1.5f)
            throw new Exception("HLT supports must cover both stabilizer rows");
        if (rear.max.z >= 0f || front.min.z <= 0f)
            throw new Exception("CRAM and HEL suspension rays hit the trailer support before the ground");
        foreach (var skid in new[] { rear, front })
            if (skid.size.x != axle.size.x || Math.Abs(skid.min.y + 2.03f) > 0.001f)
                throw new Exception("HLT supports must retain axle width and meet the ground");

        // A half-metre lateral error should converge without a sideways jump.
        foreach (float start in new[] { -0.5f, 0.5f })
        {
            float error = start, velocity = 0f;
            for (int tick = 0; tick < 150; tick++)
            {
                var acceleration = GroundRoll.Correction(error, velocity);
                if (Math.Abs(acceleration) > 2f) throw new Exception("Abrupt lateral acceleration");
                velocity += acceleration * 0.02f;
                error += velocity * 0.02f;
            }
            if (Math.Abs(error) > 0.02f || Math.Abs(velocity) > 0.03f)
                throw new Exception("Lateral error failed to settle");
        }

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
            if (!RampClearance.ObstructsExit("QuadVTOL1", "gearbox_R"))
                failures.Add(key);
            // Sweep across the seam and clear the tail at the native ground deployment speed.
            for (int tick = 0; tick < 60; tick++)
            {
                turret.center -= Vector3.forward * 0.1f;
                if (!overhead.Intersects(turret)) throw new Exception("Early collision reset for " + key);
            }
            turret.center -= Vector3.forward * 3f;
            if (overhead.Intersects(turret)) throw new Exception("Trailer should be clear for " + key);
        }
        // Truck2-CRAM enables a 3.62 m wide deployment box at the start of the ground roll.
        var truck = new Bounds(origin + new Vector3(0f, -1.11f, -0.505f), new Vector3(3.62f, 0.96f, 8.11f));
        var wall = new Bounds(new Vector3(-2.637f, -2.517f, -7.741f), new Vector3(2.08f, 3.802f, 9.414f));
        if (!truck.Intersects(wall) || !RampClearance.ObstructsExit("QuadVTOL1", "wall_RL"))
            throw new Exception("MSV CRAM deployment box at VL-49 sidewall");
        if (RampClearance.ObstructsExit("Unknown", "tail")) throw new Exception("Unknown aircraft");
        if (failures.Count != 0) throw new Exception("Active VL-49 roof contacts at spawn: " + string.Join(", ", failures));
    }
}
