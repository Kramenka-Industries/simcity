using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Mono.Cecil;
using Simcity;

/// <summary>Checks the installed game's ramp cancellation path and rearm diagnostic hook.</summary>
internal static class DeploymentDiagnosticsTests
{
    /// <summary>Exercises the production guard without launching the Unity player.</summary>
    internal static void Run(Aircraft aircraft)
    {
        if (!RampCleanup.SupportedOwner(aircraft) || RampCleanup.SupportedOwner(null))
            throw new Exception("Unexpected ramp guard scope");
        var key = aircraft.definition.jsonKey;
        aircraft.definition.jsonKey = "Unsupported";
        if (RampCleanup.SupportedOwner(aircraft)) throw new Exception("Guard changed an unrelated aircraft");
        aircraft.definition.jsonKey = key;
        var handler = CargoDiagnostics.RearmHandler();
        if (handler.ReturnType != typeof(void)) throw new Exception("Unexpected rearm handler");
        var stations = new int[aircraft.weaponStations.Count];
        var args = new RearmEventArgs { Stations = stations };
        if (CargoDiagnostics.RearmMismatch(aircraft, args) != null)
            throw new Exception("Matching station count reported");
        foreach (var sent in new[] { null, new int[stations.Length + 1], Array.Empty<int>() })
        {
            args.Stations = sent;
            var warning = CargoDiagnostics.RearmMismatch(aircraft, args);
            if (warning == null || !warning.Contains("QuadVTOL1#") || !warning.Contains($"local={stations.Length}") ||
                !warning.Contains($"received={sent?.Length.ToString() ?? "null"}"))
                throw new Exception("Missing rearm mismatch context");
        }
        CheckContinuation();
    }

    /// <summary>Checks the control flow against the game's actual MoveNext body.</summary>
    private static void CheckContinuation()
    {
        var method = RampCleanup.Continuation() ?? throw new Exception("Missing ramp continuation");
        // BepInEx's MonoMod cannot copy a method body on CoreCLR. Read the installed IL with Cecil.
        using var assembly = AssemblyDefinition.ReadAssembly(method.Module.FullyQualifiedName);
        var definition = (MethodDefinition)assembly.MainModule.LookupToken(method.MetadataToken);
        var opcodes = typeof(OpCodes).GetFields().Select(field => (OpCode)field.GetValue(null))
            .ToDictionary(op => op.Value);
        var code = definition.Body.Instructions.Select(i => new CodeInstruction(opcodes[i.OpCode.Value],
            i.Operand is MemberReference member && member is not TypeReference
                ? method.Module.ResolveMember(member.MetadataToken.ToInt32()) : i.Operand)).ToList();
        var generator = new DynamicMethod("RampTest", typeof(void), Type.EmptyTypes).GetILGenerator();
        try
        {
            RampCleanup.Guard(Array.Empty<CodeInstruction>(), generator).ToList();
            throw new Exception("Unrecognized continuation accepted");
        }
        catch (InvalidOperationException) { }

        var patched = RampCleanup.Guard(code, generator).ToList();
        int guard = patched.FindIndex(i => i.operand is MethodInfo m && m.Name == nameof(RampCleanup.SupportedOwner));
        if (guard < 3 || !patched[guard + 1].Branches(out var done) ||
            !patched[guard - 3].Branches(out var resume))
            throw new Exception("Missing cancellation branches");
        int exit = patched.FindIndex(i => i.labels.Contains(done.Value));
        int normal = patched.FindIndex(i => i.labels.Contains(resume.Value));
        if (normal != guard + 4 || patched[normal].opcode != OpCodes.Ldarg_0 ||
            exit <= normal || !patched[exit].opcode.Name.StartsWith("leave") ||
            patched[exit - 1].operand is not MethodInfo { Name: "Destroy" })
            throw new Exception("Cancellation must skip restoration and reach the normal task exit");
    }
}
