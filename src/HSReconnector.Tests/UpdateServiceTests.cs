using HSReconnector.Core;

namespace HSReconnector.Tests;

public class UpdateServiceTests
{
    [Theory]
    [InlineData("v1.0.2", "1.0.2")]
    [InlineData("V1.2.0", "1.2.0")]
    [InlineData("1.0.1", "1.0.1")]   // no leading "v" tolerated
    [InlineData("v2.0.0-beta1", null)] // suffix is not a plain version
    [InlineData("garbage", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void TryParseTag_ResolvesReleaseTags(string? tag, string? expected)
    {
        var parsed = UpdateService.TryParseTag(tag);
        Assert.Equal(expected, parsed?.ToString());
    }

    [Fact]
    public void IsNewer_OnlyForStrictlyGreaterVersions()
    {
        var current = new Version(1, 0, 1);

        Assert.True(UpdateService.IsNewer(current, new Version(1, 0, 2)));
        Assert.True(UpdateService.IsNewer(current, new Version(2, 0, 0)));
        Assert.False(UpdateService.IsNewer(current, new Version(1, 0, 1))); // same
        Assert.False(UpdateService.IsNewer(current, new Version(1, 0, 0)));  // older
        Assert.False(UpdateService.IsNewer(current, new Version(0, 9, 9)));
    }

    [Fact]
    public void Constructor_UsesProvidedCurrentVersion()
    {
        var service = new UpdateService(new Version(3, 7, 1));
        Assert.Equal(new Version(3, 7, 1), service.CurrentVersion);
    }
}
