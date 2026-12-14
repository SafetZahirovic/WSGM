using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using WSGM.Core;
using CanonicalButtons = LibHandheld.Contracts.CanonicalButtons;
using CanonicalControllerSample = LibHandheld.Contracts.CanonicalControllerSample;
using PhysicalDeviceIdentity = LibHandheld.Contracts.PhysicalDeviceIdentity;

namespace WSGM.Input;

/// <summary>The managed controller as WSGM's own UI reads it: its latest buttons, polled like an SDL pad.</summary>
/// <remarks>
///     The plugin's sample path writes the newest physical buttons and <see cref="GamepadService" /> reads
///     them on its UI-thread tick, as HC reads the controller state on a timer. Edges, direction
///     auto-repeat and chords therefore behave exactly as they do for an SDL pad, and a control already
///     held when a surface opens produces no press. While the pad is active it replaces WSGM's own
///     controllers in SDL's list, because SDL sees the same hands through the virtual target and, with
///     WSGM on HidHide's allowlist, through the hidden physical pad. Any other SDL pad, such as an
///     external controller, still drives the UI.
/// </remarks>
internal sealed class ManagedUiPad
{
    /// <summary>The canonical-to-UI button map, in canonical order.</summary>
    private static readonly (CanonicalButtons Canonical, GamepadButtons Ui)[] Map =
    [
        (CanonicalButtons.DPadUp, GamepadButtons.DPadUp),
        (CanonicalButtons.DPadDown, GamepadButtons.DPadDown),
        (CanonicalButtons.DPadLeft, GamepadButtons.DPadLeft),
        (CanonicalButtons.DPadRight, GamepadButtons.DPadRight),
        (CanonicalButtons.Menu, GamepadButtons.Start),
        (CanonicalButtons.View, GamepadButtons.Back),
        (CanonicalButtons.LeftStick, GamepadButtons.LeftThumb),
        (CanonicalButtons.RightStick, GamepadButtons.RightThumb),
        (CanonicalButtons.LeftShoulder, GamepadButtons.LeftShoulder),
        (CanonicalButtons.RightShoulder, GamepadButtons.RightShoulder),
        (CanonicalButtons.A, GamepadButtons.A),
        (CanonicalButtons.B, GamepadButtons.B),
        (CanonicalButtons.X, GamepadButtons.X),
        (CanonicalButtons.Y, GamepadButtons.Y),
        (CanonicalButtons.RearPaddle1, GamepadButtons.L4),
        (CanonicalButtons.RearPaddle2, GamepadButtons.R4),
        (CanonicalButtons.RearPaddle3, GamepadButtons.L5),
        (CanonicalButtons.RearPaddle4, GamepadButtons.R5),
        (CanonicalButtons.Guide, GamepadButtons.Steam),
        (CanonicalButtons.QuickAccess, GamepadButtons.QuickAccess),
        (CanonicalButtons.LeftPadClick, GamepadButtons.LeftPadPress),
        (CanonicalButtons.RightPadClick, GamepadButtons.RightPadPress)
    ];

    /// <summary>No controllers of WSGM's own, for an inactive pad.</summary>
    internal static readonly IReadOnlySet<uint> NoDevices = new HashSet<uint>();

    private volatile bool _active;
    private uint _buttons;
    private volatile IReadOnlySet<uint> _ownDevices = NoDevices;

    /// <summary>Whether controller management is active, so this pad replaces SDL for the UI.</summary>
    internal bool IsActive => _active;

    /// <summary>The newest buttons, in the UI vocabulary.</summary>
    internal GamepadButtons Buttons => (GamepadButtons)Volatile.Read(ref _buttons);

    /// <summary>Records one physical sample. Allocation-free; called for every sample.</summary>
    /// <param name="sample">Validated physical sample from any producer thread; only its latest UI button state is retained.</param>
    internal void Publish(CanonicalControllerSample sample)
    {
        Volatile.Write(ref _buttons, (uint)Translate(sample));
    }

    /// <summary>Makes the pad the UI's source, or hands the UI back to SDL with nothing held.</summary>
    /// <param name="active">False clears held buttons before handing UI polling back to SDL; true enables this source.</param>
    internal void SetActive(bool active)
    {
        SetActive(active, NoDevices);
    }

    /// <summary>Makes the pad the UI's source in place of WSGM's own SDL pads, or hands the UI back to SDL.</summary>
    /// <param name="active">False clears held buttons before handing UI polling back to SDL; true enables this source.</param>
    /// <param name="ownDevices">Device keys of WSGM's own controllers, from <see cref="OwnDevices" />.</param>
    internal void SetActive(bool active, IReadOnlySet<uint> ownDevices)
    {
        ArgumentNullException.ThrowIfNull(ownDevices);
        if (!active)
        {
            Volatile.Write(ref _buttons, 0);
        }

        _ownDevices = ownDevices;
        _active = active;
    }

    /// <summary>Whether an SDL pad is one of WSGM's own controllers, which this pad replaces while active.</summary>
    /// <param name="deviceKey">The pad's <see cref="DeviceKey" />, or 0 when SDL could not read it.</param>
    /// <returns>True for the virtual target, the hidden physical pad, or a pad SDL could not identify.</returns>
    /// <remarks>An unidentified pad counts as WSGM's own, so it cannot double the managed pad's presses.</remarks>
    internal bool IsOwnDevice(uint deviceKey)
    {
        return deviceKey == 0 || _ownDevices.Contains(deviceKey);
    }

    /// <summary>Packs a USB vendor and product id into one key.</summary>
    /// <param name="vendor">USB vendor id.</param>
    /// <param name="product">USB product id.</param>
    /// <returns>The key; 0 only when both ids are unknown.</returns>
    internal static uint DeviceKey(ushort vendor, ushort product)
    {
        return ((uint)vendor << 16) | product;
    }

    /// <summary>The device keys of WSGM's own controllers while management is active.</summary>
    /// <param name="target">The virtual target in effect, or null.</param>
    /// <param name="physicalDevices">The physical pad's nodes WSGM hides.</param>
    /// <returns>The virtual target's USB identity and every physical node that reports one.</returns>
    internal static IReadOnlySet<uint> OwnDevices(ManagedControllerTarget? target,
        IReadOnlyList<PhysicalDeviceIdentity> physicalDevices)
    {
        ArgumentNullException.ThrowIfNull(physicalDevices);
        HashSet<uint> keys = [];
        if (target is { } kind && TargetDevice(kind) is var targetKey and not 0)
        {
            keys.Add(targetKey);
        }

        foreach (var device in physicalDevices)
        {
            if (ushort.TryParse(device.VendorId, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture,
                    out var vendor)
                && ushort.TryParse(device.ProductId, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture,
                    out var product))
            {
                keys.Add(DeviceKey(vendor, product));
            }
        }

        return keys;
    }

    /// <summary>The USB identity VIIPER gives each virtual target (external/viiper, device/*).</summary>
    /// <param name="target">The virtual target kind.</param>
    /// <returns>Its device key, or 0 for a kind without a known identity.</returns>
    internal static uint TargetDevice(ManagedControllerTarget target)
    {
        return target switch
        {
            ManagedControllerTarget.SteamDeckComposite => DeviceKey(0x28DE, 0x1205),
            ManagedControllerTarget.Xbox360 => DeviceKey(0x045E, 0x028E),
            ManagedControllerTarget.DualShock4 => DeviceKey(0x054C, 0x09CC),
            ManagedControllerTarget.DualSense => DeviceKey(0x054C, 0x0CE6),
            ManagedControllerTarget.DualSenseEdge => DeviceKey(0x054C, 0x0DF2),
            _ => 0
        };
    }

    /// <summary>Translates one canonical sample into the UI button vocabulary.</summary>
    /// <param name="sample">Canonical buttons, left stick and triggers.</param>
    /// <returns>UI button mask including synthesized stick directions and trigger presses.</returns>
    internal static GamepadButtons Translate(CanonicalControllerSample sample)
    {
        GamepadButtons held = 0;
        foreach (var (canonical, ui) in Map)
        {
            if ((sample.Buttons & canonical) != 0)
            {
                held |= ui;
            }
        }

        held |= UiPadAxes.Stick(sample.LeftStickX, sample.LeftStickY);
        held |= UiPadAxes.Triggers(sample.LeftTrigger, sample.RightTrigger);
        return held;
    }
}
