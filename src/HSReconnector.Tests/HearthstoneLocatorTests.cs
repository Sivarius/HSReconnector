using HSReconnector.Core;

namespace HSReconnector.Tests;

public class HearthstoneLocatorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "hsreconnector-tests-" + Guid.NewGuid().ToString("N"));

    private string CreateFakeInstall()
    {
        var install = Path.Combine(_root, "Hearthstone");
        var sessionA = Path.Combine(install, "Logs", "Hearthstone_2026_12_04_10_00_00");
        var sessionB = Path.Combine(install, "Logs", "Hearthstone_2026_12_05_18_43_25");
        Directory.CreateDirectory(sessionA);
        Directory.CreateDirectory(sessionB);
        File.WriteAllText(Path.Combine(sessionB, HearthstoneLocator.HearthstoneLogFileName), "I line");
        File.WriteAllText(Path.Combine(sessionB, HearthstoneLocator.LoadingScreenLogFileName), "D line");

        Directory.SetCreationTimeUtc(sessionA, DateTime.UtcNow.AddHours(-6));
        Directory.SetCreationTimeUtc(sessionB, DateTime.UtcNow);
        return install;
    }

    [Fact]
    public void IsValidInstallDirectory_RequiresLogsSubfolder()
    {
        var install = CreateFakeInstall();
        var noLogs = Path.Combine(_root, "NotHearthstone");
        Directory.CreateDirectory(noLogs);

        Assert.True(HearthstoneLocator.IsValidInstallDirectory(install));
        Assert.False(HearthstoneLocator.IsValidInstallDirectory(noLogs));
        Assert.False(HearthstoneLocator.IsValidInstallDirectory(null));
        Assert.False(HearthstoneLocator.IsValidInstallDirectory(string.Empty));
    }

    [Fact]
    public void FindNewestSessionDirectory_PicksNewestByCreationTime()
    {
        var install = CreateFakeInstall();

        var newest = HearthstoneLocator.FindNewestSessionDirectory(install);

        Assert.NotNull(newest);
        Assert.EndsWith("Hearthstone_2026_12_05_18_43_25", newest);
    }

    [Fact]
    public void FindSessionLogFile_ReturnsPathOnlyWhenFileExists()
    {
        var install = CreateFakeInstall();
        var session = HearthstoneLocator.FindNewestSessionDirectory(install)!;

        var log = HearthstoneLocator.FindSessionLogFile(session, HearthstoneLocator.HearthstoneLogFileName);
        Assert.NotNull(log);
        Assert.True(File.Exists(log));

        Assert.Null(HearthstoneLocator.FindSessionLogFile(session, "Power.log"));
        Assert.Null(HearthstoneLocator.FindSessionLogFile(null, HearthstoneLocator.HearthstoneLogFileName));
    }

    [Fact]
    public void FindNewestSessionDirectory_IgnoresNonSessionFolders()
    {
        var install = CreateFakeInstall();
        Directory.CreateDirectory(Path.Combine(install, "Logs", "SomethingElse"));

        var newest = HearthstoneLocator.FindNewestSessionDirectory(install);

        Assert.NotNull(newest);
        Assert.StartsWith(HearthstoneLocator.SessionPrefix, Path.GetFileName(newest!));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Temp cleanup is best-effort.
        }
    }
}
