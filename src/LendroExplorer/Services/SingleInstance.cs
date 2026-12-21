using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using LendroExplorer.Shell.Interop;

namespace LendroExplorer.Services;

public sealed record InstanceMessage(string Command, string? Argument);

public sealed class SingleInstance : IDisposable
{
    public const string OpenCommand = "open";
    public const string ExitCommand = "exit";
    public const string ActivateCommand = "activate";
    public const string ReloadCommand = "reload";

    private static readonly string Identity = BuildIdentity();
    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _cancellation = new();
    private Thread? _server;

    private SingleInstance(Mutex mutex)
    {
        _mutex = mutex;
    }

    public event EventHandler<InstanceMessage>? MessageReceived;

    public static string PipeName => "LendroExplorer." + Identity;

    private static string MutexName => @"Local\LendroExplorer." + Identity;

    public static SingleInstance? TryAcquire()
    {
        var mutex = new Mutex(true, MutexName, out var created);
        if (created)
        {
            return new SingleInstance(mutex);
        }

        try
        {
            if (mutex.WaitOne(0))
            {
                return new SingleInstance(mutex);
            }
        }
        catch (AbandonedMutexException)
        {
            return new SingleInstance(mutex);
        }

        mutex.Dispose();
        return null;
    }

    public static bool IsRunning()
    {
        if (Mutex.TryOpenExisting(MutexName, out var existing))
        {
            existing.Dispose();
            return true;
        }

        return false;
    }

    public static bool Send(InstanceMessage message, int timeoutMilliseconds = 3000)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(timeoutMilliseconds);
            if (NativeMethods.GetNamedPipeServerProcessId(client.SafePipeHandle, out var serverProcessId))
            {
                NativeMethods.AllowSetForegroundWindow((int)serverProcessId);
            }

            using var writer = new StreamWriter(client, new UTF8Encoding(false));
            writer.Write(message.Command);
            writer.Write('\t');
            writer.Write(message.Argument ?? string.Empty);
            writer.Flush();
            return true;
        }
        catch (Exception exception) when (exception is IOException or TimeoutException or UnauthorizedAccessException)
        {
            AppLog.Warn("No se pudo contactar con la instancia en ejecución", exception);
            return false;
        }
    }

    public static bool RequestExitAndWait(TimeSpan timeout)
    {
        if (!IsRunning())
        {
            return true;
        }

        Send(new InstanceMessage(ExitCommand, null), 1500);
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (!IsRunning())
            {
                return true;
            }

            Thread.Sleep(150);
        }

        return !IsRunning();
    }

    public void StartListening()
    {
        if (_server is not null)
        {
            return;
        }

        _server = new Thread(Listen) { IsBackground = true, Name = "LendroExplorer.Pipe" };
        _server.Start();
    }

    public void Dispose()
    {
        _cancellation.Cancel();
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
        }

        _mutex.Dispose();
    }

    private static string BuildIdentity()
    {
        var sid = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sid + "|" + Environment.UserDomainName));
        return Convert.ToHexString(hash, 0, 12);
    }

    private void Listen()
    {
        var token = _cancellation.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                server.WaitForConnectionAsync(token).GetAwaiter().GetResult();
                using var reader = new StreamReader(server, Encoding.UTF8);
                var text = ReadLimited(reader, 64 * 1024);
                var separator = text.IndexOf('\t');
                var command = separator < 0 ? text : text[..separator];
                var argument = separator < 0 ? null : text[(separator + 1)..];
                if (command is OpenCommand or ExitCommand or ActivateCommand or ReloadCommand)
                {
                    MessageReceived?.Invoke(this, new InstanceMessage(command, string.IsNullOrWhiteSpace(argument) ? null : argument));
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (IOException exception)
            {
                AppLog.Warn("Error en el canal de instancia única", exception);
                Thread.Sleep(200);
            }
            catch (UnauthorizedAccessException exception)
            {
                AppLog.Error("Acceso denegado al canal de instancia única", exception);
                return;
            }
        }
    }

    private static string ReadLimited(StreamReader reader, int limit)
    {
        var buffer = new char[4096];
        var builder = new StringBuilder();
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            builder.Append(buffer, 0, read);
            if (builder.Length > limit)
            {
                break;
            }
        }

        return builder.ToString();
    }
}
