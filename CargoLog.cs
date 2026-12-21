using System;

namespace Simcity;

/// <summary>Controls how much detail SimcityCargo sends to its own BepInEx log source.</summary>
internal enum CargoVerbosity { Errors, Warnings, Info, Debug, Trace }

/// <summary>Provides level-specific sinks. Conditional invocation avoids formatting disabled messages.</summary>
internal static class CargoLog
{
    internal static Action<string> Error { get; private set; }
    internal static Action<string> Warning { get; private set; }
    internal static Action<string> Info { get; private set; }
    internal static Action<string> Debug { get; private set; }
    internal static Action<string> Trace { get; private set; }

    /// <summary>Applies a new threshold immediately without changing other plugins' log settings.</summary>
    internal static void Configure(CargoVerbosity level, Action<string> error, Action<string> warning, Action<string> info)
    {
        Error = error;
        Warning = level >= CargoVerbosity.Warnings ? warning : null;
        void Detail(string tag, string message) => info($"[{DateTime.UtcNow:HH:mm:ss.fff}Z] [{tag}] {message}");
        Info = level >= CargoVerbosity.Info ? message => Detail("Info", message) : null;
        // BepInEx normally excludes Debug from LogOutput.log. Keep detailed events on our Info channel.
        Debug = level >= CargoVerbosity.Debug ? message => Detail("Debug", message) : null;
        Trace = level >= CargoVerbosity.Trace ? message => Detail("Trace", message) : null;
    }

    /// <summary>Releases references to the plugin logger on unload.</summary>
    internal static void Reset() => Error = Warning = Info = Debug = Trace = null;
}
