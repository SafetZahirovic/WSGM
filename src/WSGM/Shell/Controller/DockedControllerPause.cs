using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using WindowsDeviceControl;
using WSGM.Core;
using WSGM.Input;

namespace WSGM.Shell;

/// <summary>
///     Hides the built-in controller from games while the handheld is docked: the setting is on, and an
///     external display and an external controller are both connected.
/// </summary>
/// <remarks>
///     It holds the virtual target unplugged through <see cref="DeviceCoordinator.SetDockedControllerPausedAsync" />,
///     the same unplug Modern Standby uses, while the physical pad stays hidden; WSGM's own surfaces keep
///     reading both pads. The check runs once a second on the UI thread, which owns SDL, and reads the display
///     topology only while an external controller is present. A change must hold for two checks in a row, so a
///     controller reconnecting or a display mode change does not flap the target.
/// </remarks>
internal sealed class DockedControllerPause : IDisposable
{
    /// <summary>Valve's USB vendor id: Steam Input's own virtual gamepads are never an external controller.</summary>
    private const ushort ValveVendorId = 0x28DE;

    // DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY values of a panel built into the device.
    private const uint OutputInternal = 0x80000000;
    private const uint OutputDisplayPortEmbedded = 11;
    private const uint OutputUdiEmbedded = 13;

    private readonly Func<AppConfig> _config;
    private readonly DeviceCoordinator _coordinator;
    private readonly DispatcherTimer _timer;
    private bool _applied;
    private bool _busy;
    private bool? _candidate;
    private bool _disposed;
    private bool _loggedTopologyFailure;

    /// <summary>Creates the monitor; <see cref="Start" /> begins checking.</summary>
    /// <param name="coordinator">The device coordinator that owns the controller.</param>
    /// <param name="config">Reads the live configuration.</param>
    internal DockedControllerPause(DeviceCoordinator coordinator, Func<AppConfig> config)
    {
        _coordinator = coordinator;
        _config = config;
        // The callback constructor starts the timer by itself; this one waits for Start.
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Check();
    }

    /// <summary>Stops checking. A pause already applied is left to the controller release at shutdown.</summary>
    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
    }

    /// <summary>Begins the once-a-second check on the UI thread.</summary>
    internal void Start()
    {
        SdlGamepads.EnsureInitialized();
        _timer.Start();
    }

    /// <summary>Whether an SDL pad is an external controller rather than one of WSGM's or Steam's own.</summary>
    /// <param name="deviceKey">The pad's USB identity (<see cref="ManagedUiPad.DeviceKey" />), or 0 when unknown.</param>
    /// <param name="ownDevices">WSGM's own controllers (<see cref="ControllerManager.OwnDeviceKeys" />).</param>
    /// <returns>True for an identified pad that is neither WSGM's own nor a Valve virtual gamepad.</returns>
    internal static bool IsExternalController(uint deviceKey, IReadOnlySet<uint> ownDevices)
    {
        return deviceKey != 0 && deviceKey >> 16 != ValveVendorId && !ownDevices.Contains(deviceKey);
    }

    /// <summary>Whether an active display path leads to a display outside the device.</summary>
    /// <param name="outputTechnology">The path's raw DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY value.</param>
    /// <returns>False for a built-in panel, true for anything connected to the device.</returns>
    internal static bool IsExternalDisplay(uint outputTechnology)
    {
        return outputTechnology is not (OutputInternal or OutputDisplayPortEmbedded or OutputUdiEmbedded);
    }

    private void Check()
    {
        if (_disposed || _busy)
        {
            return;
        }

        var wanted = Wanted();
        if (wanted == _applied)
        {
            _candidate = null;
            return;
        }

        if (_candidate != wanted)
        {
            // First sighting: apply only if the next check agrees.
            _candidate = wanted;
            return;
        }

        _candidate = null;
        _applied = wanted;
        _busy = true;
        Log.Info(wanted
            ? "Docked with an external controller: hiding the built-in controller from games."
            : "No longer docked with an external controller: showing the built-in controller to games.");
        Log.Observe(ApplyAsync(wanted), "Docked controller pause", true);
    }

    private bool Wanted()
    {
        if (!_config().DeviceIntegration.HideBuiltInControllerWhenDocked)
        {
            return false;
        }

        var own = _coordinator.Controllers.OwnDeviceKeys;
        var externalController = false;
        foreach (var pad in SdlGamepads.Update())
        {
            if (IsExternalController(pad.DeviceKey, own))
            {
                externalController = true;
                break;
            }
        }

        if (!externalController)
        {
            return false;
        }

        try
        {
            var external = DisplayTopology.CaptureActive().Paths.Any(path => IsExternalDisplay(path.OutputTechnology));
            _loggedTopologyFailure = false;
            return external;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!_loggedTopologyFailure)
            {
                _loggedTopologyFailure = true;
                Log.Warn($"Docked controller pause could not read the displays: {ex.Message}");
            }

            return _applied;
        }
    }

    private async Task ApplyAsync(bool paused)
    {
        try
        {
            await _coordinator.SetDockedControllerPausedAsync(paused).ConfigureAwait(false);
        }
        finally
        {
            Dispatcher.UIThread.Post(() => _busy = false);
        }
    }
}
