using System.Text.Json;
using LendroExplorer.Core.Settings;
using LendroExplorer.Services;

namespace LendroExplorer.Settings;

public sealed class ViewStateStore
{
    private const int MaxEntries = 4000;
    private readonly Lock _gate = new();
    private readonly DebouncedAction _save;
    private Dictionary<string, FolderViewState> _states = new(StringComparer.OrdinalIgnoreCase);
    private bool _loaded;

    public ViewStateStore()
    {
        _save = new DebouncedAction(TimeSpan.FromSeconds(1), SaveNow);
    }

    public bool PersistenceEnabled { get; set; } = true;

    public FolderViewState? Get(string key)
    {
        EnsureLoaded();
        lock (_gate)
        {
            return _states.TryGetValue(key, out var state) ? Copy(state) : null;
        }
    }

    public void Set(string key, FolderViewState state)
    {
        EnsureLoaded();
        lock (_gate)
        {
            _states.Remove(key);
            _states[key] = Copy(state);
            if (_states.Count > MaxEntries)
            {
                foreach (var stale in _states.Keys.Take(_states.Count - MaxEntries).ToList())
                {
                    _states.Remove(stale);
                }
            }
        }

        _save.Trigger();
    }

    public void Clear()
    {
        lock (_gate)
        {
            _states.Clear();
        }

        _save.Trigger();
    }

    public void Flush()
    {
        _save.Cancel();
        SaveNow();
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        lock (_gate)
        {
            if (_loaded)
            {
                return;
            }

            var json = AtomicFile.TryReadAllText(AppPaths.ViewStateFile);
            if (json is not null)
            {
                try
                {
                    var loaded = JsonSerializer.Deserialize(json, CoreJsonContext.Default.DictionaryStringFolderViewState);
                    if (loaded is not null)
                    {
                        _states = new Dictionary<string, FolderViewState>(loaded, StringComparer.OrdinalIgnoreCase);
                    }
                }
                catch (JsonException exception)
                {
                    AppLog.Warn("Estado de vistas por carpeta ilegible; se reinicia", exception);
                }
            }

            _loaded = true;
        }
    }

    private void SaveNow()
    {
        if (!PersistenceEnabled || !_loaded)
        {
            return;
        }

        string json;
        lock (_gate)
        {
            json = JsonSerializer.Serialize(_states, CoreJsonContext.Default.DictionaryStringFolderViewState);
        }

        AtomicFile.WriteAllText(AppPaths.ViewStateFile, json);
    }

    private static FolderViewState Copy(FolderViewState state)
    {
        return new FolderViewState
        {
            View = state.View,
            Sort = state.Sort,
            Descending = state.Descending,
            Group = state.Group
        };
    }
}
