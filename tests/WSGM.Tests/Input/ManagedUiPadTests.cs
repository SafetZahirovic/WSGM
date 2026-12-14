using WSGM.Core;
using WSGM.Input;
using WSGM.Shell;
using CanonicalButtons = LibHandheld.Contracts.CanonicalButtons;
using CanonicalControllerSample = LibHandheld.Contracts.CanonicalControllerSample;
using PhysicalDeviceIdentity = LibHandheld.Contracts.PhysicalDeviceIdentity;

namespace WSGM.Tests.Input;

public sealed class ManagedUiPadTests
{
    [Fact]
    public void ThePadReportsTheNewestButtonsInTheUiVocabulary()
    {
        ManagedUiPad pad = new();
        pad.SetActive(true);

        pad.Publish(Sample(CanonicalButtons.A | CanonicalButtons.Guide));
        Assert.Equal(GamepadButtons.A | GamepadButtons.Steam, pad.Buttons);

        pad.Publish(Sample(CanonicalButtons.None));
        Assert.Equal((GamepadButtons)0, pad.Buttons);
    }

    [Fact]
    public void TheManagedPadReachesControlsSdlCannotSee()
    {
        var held = ManagedUiPad.Translate(Sample(
            CanonicalButtons.RearPaddle1 | CanonicalButtons.QuickAccess | CanonicalButtons.RightPadClick));

        Assert.Equal(GamepadButtons.L4 | GamepadButtons.QuickAccess | GamepadButtons.RightPadPress, held);
    }

    [Fact]
    public void TriggersCountAsPressedFromHalfway()
    {
        var held = ManagedUiPad.Translate(Sample(CanonicalButtons.None) with
        {
            LeftTrigger = 0.49f,
            RightTrigger = 0.5f
        });

        Assert.Equal(GamepadButtons.RightTrigger, held);
    }

    [Fact]
    public void TheLeftStickNavigatesLikeTheDPadPastTheDeadzone()
    {
        var held = ManagedUiPad.Translate(Sample(CanonicalButtons.None) with
        {
            LeftStickX = -0.6f,
            LeftStickY = 0.6f
        });
        var resting = ManagedUiPad.Translate(Sample(CanonicalButtons.None) with
        {
            LeftStickX = 0.4f,
            LeftStickY = -0.4f
        });

        Assert.Equal(GamepadButtons.DPadLeft | GamepadButtons.DPadUp, held);
        Assert.Equal((GamepadButtons)0, resting);
    }

    [Fact]
    public void DeactivatingHandsTheUiBackToSdlWithNothingHeld()
    {
        ManagedUiPad pad = new();
        pad.SetActive(true);
        pad.Publish(Sample(CanonicalButtons.A));

        pad.SetActive(false);

        Assert.False(pad.IsActive);
        Assert.Equal((GamepadButtons)0, pad.Buttons);
    }

    [Fact]
    public void AnExternalControllerIsNotOneOfWsgmsOwnPads()
    {
        ManagedUiPad pad = new();
        PhysicalDeviceIdentity builtIn = new()
        {
            InstancePath = @"HID\VID_0502&PID_F901\1",
            VendorId = "0502",
            ProductId = "F901"
        };

        pad.SetActive(true, ManagedUiPad.OwnDevices(ManagedControllerTarget.Xbox360, [builtIn]));

        Assert.True(pad.IsOwnDevice(ManagedUiPad.DeviceKey(0x045E, 0x028E)));
        Assert.True(pad.IsOwnDevice(ManagedUiPad.DeviceKey(0x0502, 0xF901)));
        Assert.False(pad.IsOwnDevice(ManagedUiPad.DeviceKey(0x045E, 0x0B13)));
    }

    [Fact]
    public void AnUnidentifiedSdlPadCountsAsWsgmsOwn()
    {
        ManagedUiPad pad = new();

        pad.SetActive(true, ManagedUiPad.OwnDevices(ManagedControllerTarget.SteamDeckComposite, []));

        Assert.True(pad.IsOwnDevice(0));
        Assert.True(pad.IsOwnDevice(ManagedUiPad.DeviceKey(0x28DE, 0x1205)));
    }

    [Fact]
    public void APhysicalNodeWithoutUsbIdsAddsNoKey()
    {
        PhysicalDeviceIdentity unnamed = new() { InstancePath = @"ACPI\PNP0C50\0" };

        Assert.Empty(ManagedUiPad.OwnDevices(null, [unnamed]));
    }

    [Fact]
    public void ReleasingAnUnknownSurfaceDoesNotReportCaptureEnded()
    {
        UiCaptureState capture = new();

        Assert.False(capture.Release("overlay"));
    }

    [Fact]
    public void NestedSurfacesKeepCaptureUntilTheLastKnownClaimCloses()
    {
        UiCaptureState capture = new();
        capture.Claim("overlay", CanonicalButtons.Guide);
        capture.Claim("settings", CanonicalButtons.None);

        Assert.False(capture.Release("overlay"));
        Assert.True(capture.IsCaptured);
        Assert.True(capture.Release("settings"));
        Assert.False(capture.IsCaptured);
    }

    [Fact]
    public void AControlStillHeldWhenCaptureClosesCannotLeakIntoTheGame()
    {
        UiCaptureState capture = new();
        capture.Claim("overlay", CanonicalButtons.None);
        Assert.True(capture.Withholds(CanonicalButtons.A));

        Assert.True(capture.Release("overlay"));
        Assert.True(capture.Withholds(CanonicalButtons.A));
        Assert.False(capture.Withholds(CanonicalButtons.None));
        Assert.False(capture.Withholds(CanonicalButtons.A));
    }

    private static CanonicalControllerSample Sample(CanonicalButtons buttons)
    {
        return new CanonicalControllerSample
        {
            Timestamp = DateTimeOffset.UtcNow,
            Buttons = buttons
        };
    }
}
