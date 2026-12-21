using System.Collections;
using UnityEngine;

namespace Simcity;

/// <summary>Keeps individual ground releases on the ramp centreline and supports unhitched HLT trailers.</summary>
internal static class GroundRoll
{
    /// <summary>Returns the sole cargo bay with a single original payload, or null for mixed or repeated drops.</summary>
    internal static UnitCargo SingleLoad(Aircraft aircraft)
    {
        UnitCargo result = null;
        // The original manifest survives each drop. The last vehicle in a convoy still needs space to turn.
        foreach (var station in aircraft.weaponStations)
        {
            if (!station.Cargo) continue;
            foreach (var weapon in station.Weapons)
            {
                if (weapon is not UnitCargo bay) continue;
                int count = bay.GetCargoDefinitions().Count;
                if (count == 0) continue;
                if (count > 1 || result is not null) return null;
                result = bay;
            }
        }
        return result;
    }

    /// <summary>Applies server-side guidance during the native rollout of a parked aircraft.</summary>
    internal static void Begin(SimcityPlugin plugin, Aircraft aircraft, GroundVehicle vehicle)
    {
        if (!aircraft.IsLanded())
        {
            CargoLog.Debug?.Invoke($"{CargoDiagnostics.UnitLabel(vehicle)} no guidance, carrier speed={aircraft.speed:F1}, radarAlt={aircraft.radarAlt:F2}");
            return;
        }
        if (vehicle.definition.jsonKey is "CRAMTrailer1" or "LaserTrailer1")
            plugin.StartCoroutine(SupportTrailer(vehicle));

        var bay = SingleLoad(aircraft);
        if (bay == null)
        {
            CargoLog.Debug?.Invoke($"{CargoDiagnostics.UnitLabel(vehicle)} retaining native spread for multiple or missing loads");
            return;
        }
        // Deploy hides the carried model at spawn and destroys it when the game stops pushing the vehicle.
        foreach (var model in bay.GetComponentsInChildren<CarriedUnit>(true))
        {
            if (model.gameObject.activeSelf || model.GetDefinition().jsonKey != vehicle.definition.jsonKey) continue;
            plugin.StartCoroutine(Guide(aircraft, vehicle, model));
            return;
        }
        CargoLog.Debug?.Invoke($"{CargoDiagnostics.UnitLabel(vehicle)} no matching carried model for guidance");
    }

    /// <summary>Returns a limited sideways acceleration in m/s² without changing roll speed or gravity.</summary>
    internal static float Correction(float error, float lateralSpeed) =>
        Mathf.Clamp(-4f * error - 4f * lateralSpeed, -2f, 2f);

    /// <summary>Holds the initial heading while allowing the wheels to follow the ramp and ground slope.</summary>
    private static IEnumerator Guide(Aircraft aircraft, GroundVehicle vehicle, CarriedUnit model)
    {
        var body = vehicle.rb;
        var start = model.transform.GlobalPosition();
        var right = Vector3.Cross(Vector3.up, model.transform.forward).normalized;
        var step = new WaitForFixedUpdate();
        // CarriedUnit.Deploy applies random yaw torque after 10 m. Keep pitch and roll free.
        const RigidbodyConstraints yaw = RigidbodyConstraints.FreezeRotationY;
        bool wasLocked = (body.constraints & yaw) != 0;
        try
        {
            CargoLog.Debug?.Invoke($"{CargoDiagnostics.UnitLabel(vehicle)} centreline guidance started at {start}");
            body.constraints |= yaw;
            while (model != null && aircraft != null && aircraft.IsLanded() && vehicle != null &&
                   !vehicle.disabled && !vehicle.enabled && body != null && !body.isKinematic)
            {
                var error = Vector3.Dot(body.position - start.ToLocalPosition(), right);
                var speed = Vector3.Dot(body.linearVelocity, right);
                body.AddForce(right * Correction(error, speed), ForceMode.Acceleration);
                yield return step;
            }
        }
        finally
        {
            if (!wasLocked && body != null) body.constraints &= ~yaw;
            CargoLog.Debug?.Invoke($"{CargoDiagnostics.UnitLabel(vehicle)} centreline guidance ended");
        }
    }

    /// <summary>Returns separate contact boxes under the HLT trailer's rear and front stabilizers.</summary>
    internal static (Bounds rear, Bounds front) SupportBounds(Bounds axle, float groundHeight)
    {
        // GroundVehicleJob_Math1 casts down from z = 0 and accepts hits on its own rigidbody.
        // Keep the ray between the two boxes when suspension resumes after rollout.
        axle.Encapsulate(new Vector3(0f, -groundHeight, -4.85f));
        var front = axle;
        front.SetMinMax(new Vector3(axle.min.x, axle.min.y, 0.55f),
                        new Vector3(axle.max.x, axle.max.y, 1.55f));
        return (axle, front);
    }

    /// <summary>Supports the trailer nose until the trailer is anchored or released from its hold.</summary>
    private static IEnumerator SupportTrailer(GroundVehicle vehicle)
    {
        foreach (var box in vehicle.GetComponents<BoxCollider>())
        {
            var original = new Bounds(box.center, box.size);
            if (!box.enabled || box.isTrigger || original.max.z >= 0f || original.max.y >= 0f) continue;
            var (rear, front) = SupportBounds(original, vehicle.definition.spawnOffset.y);
            var skid = vehicle.gameObject.AddComponent<BoxCollider>();
            try
            {
                skid.center = front.center;
                skid.size = front.size;
                skid.sharedMaterial = box.sharedMaterial;
                box.center = rear.center;
                box.size = rear.size;
                var step = new WaitForFixedUpdate();
                CargoLog.Debug?.Invoke($"{CargoDiagnostics.UnitLabel(vehicle)} trailer supports fitted");
                CargoLog.Trace?.Invoke($"{CargoDiagnostics.UnitLabel(vehicle)} support bounds rear={rear}, front={front}");
                float nextSample = 0f;
                bool suspension = vehicle.enabled;
                // GroundVehicle resumes its suspension before it anchors. Removing support then lets the nose dip again.
                while (vehicle != null && !vehicle.disabled && box != null && skid != null && !vehicle.rb.isKinematic &&
                       (!vehicle.enabled || vehicle.GetHoldPosition()))
                {
                    if (vehicle.enabled != suspension)
                    {
                        suspension = vehicle.enabled;
                        CargoLog.Debug?.Invoke($"{CargoDiagnostics.UnitLabel(vehicle)} suspension enabled={suspension}");
                        nextSample = 0f;
                    }
                    if (CargoLog.Trace != null && Time.time >= nextSample)
                    {
                        CargoLog.Trace?.Invoke($"{CargoDiagnostics.UnitLabel(vehicle)} position={vehicle.transform.GlobalPosition()}, " +
                            $"velocity={vehicle.rb.linearVelocity}, suspension={suspension}, hold={vehicle.GetHoldPosition()}");
                        nextSample = Time.time + 1f;
                    }
                    yield return step;
                }
            }
            finally
            {
                if (skid != null)
                {
                    skid.enabled = false;
                    Object.Destroy(skid);
                }
                if (box != null)
                {
                    box.center = original.center;
                    box.size = original.size;
                }
                CargoLog.Debug?.Invoke($"{CargoDiagnostics.UnitLabel(vehicle)} trailer supports removed, anchored={vehicle != null && vehicle.rb != null && vehicle.rb.isKinematic}");
            }
            yield break;
        }
        CargoLog.Warning?.Invoke($"{CargoDiagnostics.UnitLabel(vehicle)} no matching axle collider for trailer support");
    }
}
