using System.IO;
using Microsoft.Win32;

namespace LendroExplorer.Services;

public sealed record ShellNewEntry(string Extension, string FriendlyName, string? TemplatePath, byte[]? Data);

public sealed class ShellNewProvider
{
    private const string CacheKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Discardable\PostSetup\ShellNew";
    private readonly Lock _gate = new();
    private IReadOnlyList<ShellNewEntry>? _entries;

    public IReadOnlyList<ShellNewEntry> GetEntries()
    {
        lock (_gate)
        {
            if (_entries is not null)
            {
                return _entries;
            }
        }

        var entries = Load();
        lock (_gate)
        {
            _entries = entries;
        }

        return entries;
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _entries = null;
        }
    }

    public static string? MaterializeTemplate(ShellNewEntry entry)
    {
        if (entry.TemplatePath is not null)
        {
            return entry.TemplatePath;
        }

        if (entry.Data is null)
        {
            return null;
        }

        try
        {
            var folder = Path.Combine(AppPaths.TempDirectory, "shellnew");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "template" + entry.Extension);
            File.WriteAllBytes(path, entry.Data);
            return path;
        }
        catch (IOException exception)
        {
            AppLog.Warn("No se pudo preparar la plantilla", exception);
            return null;
        }
        catch (UnauthorizedAccessException exception)
        {
            AppLog.Warn("No se pudo preparar la plantilla", exception);
            return null;
        }
    }

    private static List<ShellNewEntry> Load()
    {
        var extensions = ReadCachedExtensions();
        if (extensions.Count == 0)
        {
            extensions = [".txt", ".rtf", ".zip", ".bmp", ".docx", ".xlsx", ".pptx"];
        }

        var result = new List<ShellNewEntry>();
        foreach (var extension in extensions)
        {
            if (!extension.StartsWith('.') || extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || extension.Equals(".library-ms", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var entry = TryRead(extension);
            if (entry is not null)
            {
                result.Add(entry);
            }
        }

        return result
            .GroupBy(entry => entry.Extension, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(entry => entry.FriendlyName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static List<string> ReadCachedExtensions()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(CacheKey);
            if (key?.GetValue("Classes") is string[] classes)
            {
                return [.. classes];
            }
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            AppLog.Info("No se pudo leer la caché de ShellNew: " + exception.Message);
        }

        return [];
    }

    private static ShellNewEntry? TryRead(string extension)
    {
        try
        {
            using var extensionKey = Registry.ClassesRoot.OpenSubKey(extension);
            if (extensionKey is null)
            {
                return null;
            }

            var progId = extensionKey.GetValue(null) as string;
            using var shellNew = FindShellNew(extensionKey, progId);
            if (shellNew is null)
            {
                return null;
            }

            var friendly = ReadFriendlyName(progId, extension);
            if (shellNew.GetValue("NullFile") is not null)
            {
                return new ShellNewEntry(extension, friendly, null, null);
            }

            if (shellNew.GetValue("FileName") is string fileName && fileName.Length > 0)
            {
                var template = ResolveTemplate(Environment.ExpandEnvironmentVariables(fileName));
                return template is null ? null : new ShellNewEntry(extension, friendly, template, null);
            }

            if (shellNew.GetValue("Data") is byte[] data)
            {
                return new ShellNewEntry(extension, friendly, null, data);
            }

            if (shellNew.GetValue("Data") is string text)
            {
                return new ShellNewEntry(extension, friendly, null, System.Text.Encoding.Unicode.GetBytes(text));
            }
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            AppLog.Info($"Entrada ShellNew ilegible para {extension}: {exception.Message}");
        }

        return null;
    }

    private static RegistryKey? FindShellNew(RegistryKey extensionKey, string? progId)
    {
        if (progId is not null)
        {
            var nested = extensionKey.OpenSubKey(progId + @"\ShellNew");
            if (nested is not null)
            {
                return nested;
            }
        }

        return extensionKey.OpenSubKey("ShellNew");
    }

    private static string ReadFriendlyName(string? progId, string extension)
    {
        if (progId is not null)
        {
            using var progKey = Registry.ClassesRoot.OpenSubKey(progId);
            if (progKey?.GetValue(null) is string name && name.Length > 0)
            {
                return name;
            }
        }

        return extension.TrimStart('.').ToUpperInvariant();
    }

    private static string? ResolveTemplate(string fileName)
    {
        if (Path.IsPathRooted(fileName))
        {
            return File.Exists(fileName) ? fileName : null;
        }

        var candidates = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Templates),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonTemplates),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "ShellNew")
        };

        foreach (var folder in candidates)
        {
            if (folder.Length == 0)
            {
                continue;
            }

            var path = Path.Combine(folder, fileName);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }
}
