using LendroExplorer.Core.Startup;

namespace LendroExplorer.Core.Tests;

public sealed class StartupModeResolverTests
{
    private const string Installed = @"C:\Users\Ana\AppData\Local\Programs\LendroExplorer\LendroExplorer.exe";
    private const string Dist = @"E:\Python proyectos\lendroexplorer\dist\LendroExplorer.exe";

    [Fact]
    public void FirstRunOpensSetup()
    {
        Assert.Equal(StartupMode.Setup, StartupModeResolver.Resolve([], false, Dist, null).Mode);
    }

    [Fact]
    public void InstalledCopyOpensExplorer()
    {
        Assert.Equal(StartupMode.Explorer, StartupModeResolver.Resolve([], true, Installed.ToUpperInvariant(), Installed).Mode);
    }

    [Fact]
    public void OtherCopyOpensMaintenance()
    {
        Assert.Equal(StartupMode.Maintenance, StartupModeResolver.Resolve([], true, Dist, Installed).Mode);
    }

    [Theory]
    [InlineData("--setup", true, StartupMode.Setup)]
    [InlineData("--reconfigure", true, StartupMode.Reconfigure)]
    [InlineData("--reconfigure", false, StartupMode.Setup)]
    [InlineData("--repair", true, StartupMode.Repair)]
    [InlineData("--UNINSTALL", true, StartupMode.Uninstall)]
    [InlineData("--uninstall", false, StartupMode.Maintenance)]
    [InlineData("--background", true, StartupMode.Background)]
    [InlineData("--background", false, StartupMode.Setup)]
    public void HonorsFlags(string flag, bool installed, StartupMode expected)
    {
        Assert.Equal(expected, StartupModeResolver.Resolve([flag], installed, Dist, installed ? Installed : null).Mode);
    }

    [Fact]
    public void PathArgumentOpensExplorer()
    {
        var request = StartupModeResolver.Resolve(["\"E:\\Python proyectos\""], false, Dist, null);
        Assert.Equal(StartupMode.Explorer, request.Mode);
        Assert.Equal(@"E:\Python proyectos", request.Path);
    }

    [Fact]
    public void ComparesExecutablesSafely()
    {
        Assert.True(StartupModeResolver.IsSameExecutable(Installed, Installed.ToLowerInvariant()));
        Assert.False(StartupModeResolver.IsSameExecutable(Installed, Dist));
        Assert.False(StartupModeResolver.IsSameExecutable(null, Installed));
    }

    [Theory]
    [InlineData("C:\"", @"C:\")]
    [InlineData("\"D:\\\"", @"D:\")]
    [InlineData("e:", @"e:\")]
    [InlineData(@"C:\Users\Ana", @"C:\Users\Ana")]
    [InlineData("\"E:\\Python proyectos\"", @"E:\Python proyectos")]
    public void NormalizesShellPathArguments(string argument, string expected)
    {
        var request = StartupModeResolver.Resolve([argument], true, Installed, Installed);

        Assert.Equal(StartupMode.Explorer, request.Mode);
        Assert.Equal(expected, request.Path);
    }
}
