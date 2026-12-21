using System.IO;
using System.Text;

namespace LendroExplorer.Services;

public static class AtomicFile
{
    public static bool WriteAllText(string path, string content)
    {
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temporary = path + ".tmp";
            File.WriteAllText(temporary, content, new UTF8Encoding(false));
            File.Move(temporary, path, true);
            return true;
        }
        catch (IOException exception)
        {
            AppLog.Warn($"No se pudo escribir {path}", exception);
            return false;
        }
        catch (UnauthorizedAccessException exception)
        {
            AppLog.Warn($"Acceso denegado al escribir {path}", exception);
            return false;
        }
    }

    public static string? TryReadAllText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
