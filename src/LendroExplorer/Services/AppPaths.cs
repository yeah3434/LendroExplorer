using System.IO;
using LendroExplorer.Shell;

namespace LendroExplorer.Services;

public static class AppPaths
{
    public const string ProductName = "LendroExplorer";
    public const string ExecutableName = "LendroExplorer.exe";

    public static string CurrentExecutable { get; } = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, ExecutableName);

    public static string RoamingAppData => KnownFolders.GetPath(KnownFolders.RoamingAppData) ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    public static string LocalAppData => KnownFolders.GetPath(KnownFolders.LocalAppData) ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string UserPrograms => KnownFolders.GetPath(KnownFolders.UserProgramFiles) ?? Path.Combine(LocalAppData, "Programs");

    public static string InstallDirectory => Path.Combine(UserPrograms, ProductName);

    public static string InstalledExecutable => Path.Combine(InstallDirectory, ExecutableName);

    public static string ConfigDirectory => Path.Combine(RoamingAppData, ProductName);

    public static string ConfigFile => Path.Combine(ConfigDirectory, "config.json");

    public static string ViewStateFile => Path.Combine(ConfigDirectory, "folders.json");

    public static string SessionFile => Path.Combine(ConfigDirectory, "session.json");

    public static string DataDirectory => Path.Combine(LocalAppData, ProductName);

    public static string IndexDatabase => Path.Combine(DataDirectory, "index.db");

    public static string LogDirectory => Path.Combine(DataDirectory, "logs");

    public static string TempDirectory => Path.Combine(Path.GetTempPath(), ProductName);

    public static string Version { get; } = typeof(AppPaths).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
}
