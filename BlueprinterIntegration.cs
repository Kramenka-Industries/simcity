using System;
using System.Reflection;

namespace Simcity;

/// <summary>A disposable subscription to Blueprinter’s public loading events.</summary>
internal sealed class BlueprinterIntegration : IDisposable
{
    private const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;
    private readonly EventInfo stateChanged;
    private readonly Delegate handler;
    private readonly Action onReady;

    /// <summary>Invokes the callback synchronously whenever Blueprinter reaches Ready, including at subscription.
    /// Returns null for a missing API. An incompatible API or a failing initial callback raises an exception.</summary>
    public static BlueprinterIntegration Subscribe(Type api, Action onReady) =>
        api == null ? null : new BlueprinterIntegration(api, onReady);

    /// <summary>Attaches the handler and detaches it if the initial state check fails.</summary>
    private BlueprinterIntegration(Type api, Action onReady)
    {
        this.onReady = onReady;
        var current = api.GetProperty("CurrentState", PublicStatic);
        stateChanged = api.GetEvent("StateChanged", PublicStatic);
        if (current?.GetMethod == null || stateChanged == null || !current.PropertyType.IsEnum ||
            !Enum.IsDefined(current.PropertyType, "Ready"))
            throw new InvalidOperationException("Expected Blueprinter.Api.CurrentState, StateChanged and Ready.");

        // Action<State> needs the exact enum type, which is only available when Blueprinter is loaded.
        var callback = typeof(BlueprinterIntegration)
            .GetMethod(nameof(OnStateChanged), BindingFlags.Instance | BindingFlags.NonPublic)
            .MakeGenericMethod(current.PropertyType);
        handler = callback.CreateDelegate(stateChanged.EventHandlerType, this);
        stateChanged.AddEventHandler(null, handler);
        try
        {
            // A late subscription may have missed the initial Ready event.
            if (current.GetValue(null).ToString() == "Ready") onReady();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Forwards Ready notifications to the subscriber on the publisher’s thread.</summary>
    private void OnStateChanged<TState>(TState state) where TState : struct, Enum
    {
        if (state.ToString() == "Ready") onReady();
    }

    /// <summary>Stops forwarding state changes.</summary>
    public void Dispose() => stateChanged.RemoveEventHandler(null, handler);
}
