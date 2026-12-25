using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;

namespace Simcity;

/// <summary>Skips scene cleanup when a supported ramp deployment loses its vehicle during shutdown.</summary>
internal static class RampCleanup
{
    /// <summary>Finds the game's asynchronous ramp continuation without relying on compiler numbering.</summary>
    internal static MethodInfo Continuation()
    {
        var sequence = typeof(GroundVehicle).GetMethod("RampDeploySequence", BindingFlags.Instance | BindingFlags.NonPublic);
        return sequence?.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType
            .GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    }

    /// <summary>Routes cancelled carrier drops to the existing successful task exit.</summary>
    internal static IEnumerable<CodeInstruction> Guard(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var code = instructions.ToList();
        var cancelled = typeof(CancellationToken).GetProperty(nameof(CancellationToken.IsCancellationRequested)).GetMethod;
        int check = code.FindIndex(i => i.Calls(cancelled));
        var tangible = typeof(GroundVehicle).GetMethod(nameof(GroundVehicle.SetTangible));
        int restore = code.FindIndex(i => i.Calls(tangible));
        int exit = restore < 0 ? -1 : code.FindIndex(restore, i => i.opcode == OpCodes.Leave || i.opcode == OpCodes.Leave_S);
        if (check < 0 || check + 3 >= code.Count || restore <= check || exit < 0 ||
            (code[check + 1].opcode != OpCodes.Brtrue_S && code[check + 1].opcode != OpCodes.Brtrue) ||
            code[check + 2].opcode != OpCodes.Ldarg_0 || code[check + 3].opcode != OpCodes.Ldfld ||
            code[check + 3].operand is not FieldInfo owner || owner.Name != "ownerUnit" || owner.FieldType != typeof(Unit))
            throw new InvalidOperationException("Unrecognized ground vehicle ramp continuation");

        // The cancellation branch shares a destination with normal rollout. Only the former
        // has lost the vehicle. Reuse the leave inside the try block so UniTask completes.
        var resume = generator.DefineLabel();
        var done = generator.DefineLabel();
        code[check + 2].labels.Add(resume);
        code[exit].labels.Add(done);
        code.InsertRange(check + 1, new[]
        {
            new CodeInstruction(OpCodes.Brfalse, resume),
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Ldfld, owner),
            new CodeInstruction(OpCodes.Call, typeof(RampCleanup).GetMethod(nameof(SupportedOwner))),
            new CodeInstruction(OpCodes.Brtrue, done),
            new CodeInstruction(OpCodes.Ldc_I4_1)
        });
        return code;
    }

    /// <summary>Checks the carrier's managed definition even after Unity destroys its scene object.</summary>
    public static bool SupportedOwner(Unit owner) => owner is Aircraft && CargoPolicy.Supports(owner.definition?.jsonKey);
}
