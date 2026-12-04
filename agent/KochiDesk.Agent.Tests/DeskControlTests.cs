using KochiDesk.Agent;
using Xunit;

/// <summary>Desk Control reads the desktop's own tools' output; these pin the formats it understands.</summary>
public sealed class DeskControlTests
{
    [Fact]
    public void ReadsPairedDevices()
    {
        var list = DeskControl.ParseDevices("Device 10:BF:67:51:34:B7 Echo Dot-GN8\nDevice d4:bd:ee:e7:e7:eb MX Master 3S\ngarbage line\n").ToList();
        Assert.Equal([("10:BF:67:51:34:B7", "Echo Dot-GN8"), ("D4:BD:EE:E7:E7:EB", "MX Master 3S")], list);
    }

    [Fact]
    public void ReadsADevicesConnectionBatteryAndIcon()
    {
        var d = DeskControl.ParseInfo("74:77:86:47:46:C8", "AirPods", """
            Device 74:77:86:47:46:C8 (public)
            	Name: AirPods Pro
            	Alias: SAAD's AirPods Pro
            	Icon: audio-headphones
            	Connected: yes
            	Battery Percentage: 0x55 (85)
            """);
        Assert.True(d.Connected);
        Assert.Equal(85, d.Battery);
        Assert.Equal("SAAD's AirPods Pro", d.Name);
        Assert.Equal("audio-headphones", d.Icon);
    }

    [Fact]
    public void ADeviceWithoutInfoIsDisconnectedWithItsListedName()
    {
        var d = DeskControl.ParseInfo("D4:BD:EE:E7:E7:EB", "MX Master 3S", "");
        Assert.False(d.Connected);
        Assert.Null(d.Battery);
        Assert.Equal("MX Master 3S", d.Name);
    }

    [Fact]
    public void FindsTheActiveWifiConnection()
    {
        Assert.Equal("KOCHI_5G", DeskControl.ParseWifiName("KOCHI_5G:802-11-wireless\nlo:loopback\n"));
        Assert.Equal("Cafe:Guest", DeskControl.ParseWifiName("Cafe\\:Guest:802-11-wireless\n"));
        Assert.Null(DeskControl.ParseWifiName("Wired:802-3-ethernet\n"));
    }

    [Fact]
    public void ReadsPowerProfilesSaverFirst()
    {
        var (current, all) = DeskControl.ParsePowerProfiles("""
            * performance:
                CpuDriver:	amd_pstate
                Degraded:   no

              balanced:
                CpuDriver:	amd_pstate

              power-saver:
                CpuDriver:	amd_pstate
            """);
        Assert.Equal("performance", current);
        Assert.Equal(["power-saver", "balanced", "performance"], all);
    }

    [Theory]
    [InlineData("10:BF:67:51:34:B7", true)]
    [InlineData("10:bf:67:51:34:b7", true)]
    [InlineData("10:BF:67:51:34", false)]
    [InlineData("x;rm -rf ~", false)]
    [InlineData(null, false)]
    public void OnlyRealAddressesReachBluetoothctl(string? mac, bool ok) => Assert.Equal(ok, DeskControl.IsMac(mac));
}

public sealed class DeskControlAudioTests
{
    [Theory]
    [InlineData("Volume: 0.62", 62, false)]
    [InlineData("Volume: 1.00 [MUTED]", 100, true)]
    [InlineData("garbage", null, false)]
    public void ReadsWpctlVolume(string text, int? level, bool muted) => Assert.Equal((level, muted), DeskControl.ParseWpctlVolume(text));

    [Fact]
    public void ReadsWpctlDescription() =>
        Assert.Equal("Echo Dot-GN8", DeskControl.ParseWpctlProp("id 52, type PipeWire:Interface:Node\n  * node.description = \"Echo Dot-GN8\"\n    node.name = \"bluez\"\n", "node.description"));
}
