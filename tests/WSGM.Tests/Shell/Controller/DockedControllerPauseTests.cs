using WSGM.Core;
using WSGM.Input;
using WSGM.Shell;

namespace WSGM.Tests.Shell;

public sealed class DockedControllerPauseTests
{
    private static readonly IReadOnlySet<uint> Own = ManagedUiPad.OwnDevices(ManagedControllerTarget.Xbox360, []);

    [Fact]
    public void AnIdentifiedForeignPadIsAnExternalController()
    {
        Assert.True(DockedControllerPause.IsExternalController(ManagedUiPad.DeviceKey(0x045E, 0x0B13), Own));
    }

    [Fact]
    public void WsgmsOwnSteamsVirtualAndUnidentifiedPadsAreNot()
    {
        Assert.False(DockedControllerPause.IsExternalController(ManagedUiPad.DeviceKey(0x045E, 0x028E), Own));
        Assert.False(DockedControllerPause.IsExternalController(ManagedUiPad.DeviceKey(0x28DE, 0x11FF), Own));
        Assert.False(DockedControllerPause.IsExternalController(0, Own));
    }

    [Theory]
    [InlineData(0x80000000u, false)]
    [InlineData(11u, false)]
    [InlineData(13u, false)]
    [InlineData(5u, true)]
    [InlineData(10u, true)]
    [InlineData(15u, true)]
    public void OnlyABuiltInPanelIsNotAnExternalDisplay(uint outputTechnology, bool external)
    {
        Assert.Equal(external, DockedControllerPause.IsExternalDisplay(outputTechnology));
    }
}
