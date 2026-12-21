namespace LendroExplorer.Core.Startup;

public enum StartupMode
{
    Setup,
    Explorer,
    Maintenance,
    Reconfigure,
    Repair,
    Uninstall,
    Background
}

public sealed record StartupRequest(StartupMode Mode, string? Path);

public static class StartupModeResolver
{
    public const string SetupFlag = "--setup";
    public const string ReconfigureFlag = "--reconfigure";
    public const string RepairFlag = "--repair";
    public const string UninstallFlag = "--uninstall";
    public const string BackgroundFlag = "--background";

    public static StartupRequest Resolve(IReadOnlyList<string> args, bool isInstalled, string currentExecutable, string? installedExecutable)
    {
        string? path = null;
        foreach (var arg in args)
        {
            var trimmed = arg.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            switch (trimmed.ToLowerInvariant())
            {
                case SetupFlag:
                    return new StartupRequest(StartupMode.Setup, null);
                case ReconfigureFlag:
                    return new StartupRequest(isInstalled ? StartupMode.Reconfigure : StartupMode.Setup, null);
                case RepairFlag:
                    return new StartupRequest(isInstalled ? StartupMode.Repair : StartupMode.Setup, null);
                case UninstallFlag:
                    return new StartupRequest(isInstalled ? StartupMode.Uninstall : StartupMode.Maintenance, null);
                case BackgroundFlag:
                    return new StartupRequest(isInstalled ? StartupMode.Background : StartupMode.Setup, null);
            }

            if (!trimmed.StartsWith("--", StringComparison.Ordinal))
            {
                path ??= NormalizePathArgument(trimmed);
            }
        }

        if (path is not null)
        {
            return new StartupRequest(StartupMode.Explorer, path);
        }

        if (!isInstalled)
        {
            return new StartupRequest(StartupMode.Setup, null);
        }

        return IsSameExecutable(currentExecutable, installedExecutable)
            ? new StartupRequest(StartupMode.Explorer, null)
            : new StartupRequest(StartupMode.Maintenance, null);
    }

    public static string NormalizePathArgument(string argument)
    {
        var path = argument.Trim().Trim('"').Trim();
        return path.Length == 2 && path[1] == ':' && char.IsAsciiLetter(path[0]) ? path + "\\" : path;
    }

    public static bool IsSameExecutable(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second))
        {
            return false;
        }

        try
        {
            return string.Equals(
                System.IO.Path.GetFullPath(first).TrimEnd('\\'),
                System.IO.Path.GetFullPath(second).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
