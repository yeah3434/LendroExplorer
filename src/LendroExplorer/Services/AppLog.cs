using System.Globalization;
using System.IO;
using System.Text;

namespace LendroExplorer.Services;

public enum LogLevel
{
    Information,
    Warning,
    Error
}

public static class AppLog
{
    private const long MaxFileBytes = 1024 * 1024;
    private const int MaxFiles = 5;
    private const string BaseName = "lendro";
    private static readonly Lock Gate = new();

    public static LogLevel MinimumLevel { get; set; } = LogLevel.Information;

    public static bool Enabled { get; set; } = true;

    public static string Directory { get; set; } = Path.Combine(AppPaths.TempDirectory, "logs");

    public static void Info(string message) => Write(LogLevel.Information, message, null);

    public static void Warn(string message, Exception? exception = null) => Write(LogLevel.Warning, message, exception);

    public static void Error(string message, Exception? exception = null) => Write(LogLevel.Error, message, exception);

    public static void Write(LogLevel level, string message, Exception? exception)
    {
        if (!Enabled || level < MinimumLevel)
        {
            return;
        }

        var builder = new StringBuilder()
            .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
            .Append(" [").Append(level switch { LogLevel.Error => "ERROR", LogLevel.Warning => "WARN ", _ => "INFO " }).Append("] ")
            .Append('[').Append(Environment.CurrentManagedThreadId).Append("] ")
            .Append(message);

        if (exception is not null)
        {
            builder.AppendLine().Append(exception);
        }

        builder.AppendLine();

        lock (Gate)
        {
            try
            {
                System.IO.Directory.CreateDirectory(Directory);
                var current = Path.Combine(Directory, BaseName + ".log");
                RollIfNeeded(current);
                File.AppendAllText(current, builder.ToString(), Encoding.UTF8);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static void RollIfNeeded(string current)
    {
        var info = new FileInfo(current);
        if (!info.Exists || info.Length < MaxFileBytes)
        {
            return;
        }

        var oldest = Path.Combine(Directory, $"{BaseName}.{MaxFiles - 1}.log");
        if (File.Exists(oldest))
        {
            File.Delete(oldest);
        }

        for (var index = MaxFiles - 2; index >= 1; index--)
        {
            var source = Path.Combine(Directory, $"{BaseName}.{index}.log");
            if (File.Exists(source))
            {
                File.Move(source, Path.Combine(Directory, $"{BaseName}.{index + 1}.log"));
            }
        }

        File.Move(current, Path.Combine(Directory, $"{BaseName}.1.log"));
    }
}
