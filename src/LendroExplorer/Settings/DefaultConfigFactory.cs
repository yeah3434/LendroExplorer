using System.IO;
using System.Globalization;
using LendroExplorer.Core.Settings;
using LendroExplorer.Shell;

namespace LendroExplorer.Settings;

public static class DefaultConfigFactory
{
    public static AppConfig Create()
    {
        var config = new AppConfig
        {
            Language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "es"
        };

        config.Search.Roots = DefaultRoots();
        config.Search.Exclusions = DefaultExclusions();
        config.Pins = DefaultPins();
        return config;
    }

    public static List<string> DefaultRoots()
    {
        var roots = new List<string>();
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile))
        {
            roots.Add(profile);
        }

        foreach (var drive in DriveInfoSafe.GetFixedDrives())
        {
            roots.Add(drive);
        }

        return roots;
    }

    public static List<string> DefaultPins()
    {
        return KnownFolders.QuickAccessFolders
            .Select(KnownFolders.GetPath)
            .OfType<string>()
            .ToList();
    }

    public static List<string> DefaultExclusions()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var exclusions = new List<string>();
        if (!string.IsNullOrEmpty(windows))
        {
            exclusions.Add(windows);
        }

        exclusions.Add(@"*\AppData\Local\Temp");
        exclusions.Add(@"*\AppData\Local\Packages\*\AC");
        exclusions.Add(".git");
        exclusions.Add(Path.Combine(KnownFolders.GetPath(KnownFolders.LocalAppData) ?? string.Empty, "LendroExplorer"));
        return exclusions.Where(value => value.Length > 0).ToList();
    }
}
