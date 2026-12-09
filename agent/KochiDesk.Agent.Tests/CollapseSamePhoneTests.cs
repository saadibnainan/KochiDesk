using KochiDesk.Agent;
using Xunit;

public sealed class CollapseSamePhoneTests
{
    private static readonly Dictionary<string, string?> Ids = new()
    {
        ["634a71bb"] = "634a71bb", ["192.168.0.172:39565"] = "634a71bb", ["192.168.0.172:5555"] = "634a71bb",
        ["other"] = "zzz", ["10.0.0.9:5555"] = null,
    };

    [Fact]
    public void OnePhoneOnUsbAndTwoWifiLinksIsKeptOnceOnUsb() =>
        Assert.Equal(["634a71bb"], AdbReverse.CollapseSamePhone(["192.168.0.172:39565", "634a71bb", "192.168.0.172:5555"], d => Ids[d]));

    [Fact]
    public void TwoWifiLinksKeepTheFirst() =>
        Assert.Equal(["192.168.0.172:39565"], AdbReverse.CollapseSamePhone(["192.168.0.172:39565", "192.168.0.172:5555"], d => Ids[d]));

    [Fact]
    public void DifferentPhonesAndUnknownLinksStayInOrder() =>
        Assert.Equal(["10.0.0.9:5555", "634a71bb", "other"], AdbReverse.CollapseSamePhone(["10.0.0.9:5555", "634a71bb", "other"], d => Ids[d]));
}

public class WirelessAdbTests
{
    [Xunit.Theory]
    [Xunit.InlineData("192.168.0.166:5555", true)]
    [Xunit.InlineData("adb-634a71bb-AbCd._adb-tls-connect._tcp", true)]
    [Xunit.InlineData("634a71bb", false)]
    public void TellsWirelessFromUsb(string serial, bool wireless) =>
        Xunit.Assert.Equal(wireless, KochiDesk.Agent.AdbReverse.IsWirelessAdb(serial));
}
