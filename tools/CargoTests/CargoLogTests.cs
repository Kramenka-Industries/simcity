using System;
using System.Collections.Generic;
using System.Linq;
using Simcity;

/// <summary>Verifies live threshold changes and detailed cargo diagnostics without BepInEx.</summary>
internal static class CargoLogTests
{
    internal static void Run()
    {
        var lines = new List<string>();
        void Set(CargoVerbosity level) => CargoLog.Configure(level,
            message => lines.Add("error " + message), message => lines.Add("warning " + message), lines.Add);

        foreach (var level in Enum.GetValues<CargoVerbosity>().Reverse())
        {
            lines.Clear();
            Set(level);
            int formatted = 0;
            CargoLog.Error?.Invoke($"failure {++formatted}");
            CargoLog.Warning?.Invoke($"warning {++formatted}");
            CargoLog.Info?.Invoke($"deployment {++formatted}");
            CargoLog.Debug?.Invoke($"request {++formatted}");
            CargoLog.Trace?.Invoke($"bounds {++formatted}");
            if (lines.Count != (int)level + 1 || formatted != lines.Count || lines[0] != "error failure 1" ||
                (lines.Count > 1 && lines[1] != "warning warning 2") ||
                (lines.Count > 3 && !lines[3].Contains("[Debug] request")) ||
                (lines.Count > 4 && !lines[4].Contains("[Trace] bounds")))
                throw new Exception($"Unexpected logging at {level}");
        }

        lines.Clear();
        Set(CargoVerbosity.Trace);
        PricingTests.Run();
        if (!lines.Any(line => line.Contains("Selector HLT-TBM")) ||
            !lines.Any(line => line.Contains("cargo value station=")))
            throw new Exception("Missing selector or pricing trace");
        CargoLog.Reset();
        if (CargoLog.Error != null || CargoLog.Trace != null)
            throw new Exception("Logger still attached after shutdown");
    }
}
