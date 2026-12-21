using System.Text.Json;
using LendroExplorer.Core.Settings;
using LendroExplorer.Services;

namespace LendroExplorer.Settings;

public sealed class SessionStore
{
    public bool PersistenceEnabled { get; set; } = true;

    public SessionState? Load()
    {
        var json = AtomicFile.TryReadAllText(AppPaths.SessionFile);
        if (json is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(json, CoreJsonContext.Default.SessionState);
        }
        catch (JsonException exception)
        {
            AppLog.Warn("Sesión anterior ilegible", exception);
            return null;
        }
    }

    public void Save(SessionState state)
    {
        if (!PersistenceEnabled)
        {
            return;
        }

        AtomicFile.WriteAllText(AppPaths.SessionFile, JsonSerializer.Serialize(state, CoreJsonContext.Default.SessionState));
    }
}
