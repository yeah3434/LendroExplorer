using LendroExplorer.Core.Paths;
using LendroExplorer.Settings;

namespace LendroExplorer.Services;

public sealed class PinService
{
    private readonly ConfigStore _config;

    public PinService(ConfigStore config)
    {
        _config = config;
    }

    public event EventHandler? Changed;

    public IReadOnlyList<string> Pins => [.. _config.Current.Pins];

    public bool IsPinned(string path)
    {
        var normalized = PathText.Normalize(path);
        return _config.Current.Pins.Any(pin => string.Equals(PathText.Normalize(pin), normalized, StringComparison.OrdinalIgnoreCase));
    }

    public void Pin(string path, int index = -1)
    {
        var normalized = PathText.Normalize(path);
        _config.Update(config =>
        {
            config.Pins.RemoveAll(pin => string.Equals(PathText.Normalize(pin), normalized, StringComparison.OrdinalIgnoreCase));
            if (index < 0 || index > config.Pins.Count)
            {
                config.Pins.Add(normalized);
            }
            else
            {
                config.Pins.Insert(index, normalized);
            }
        });
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Unpin(string path)
    {
        var normalized = PathText.Normalize(path);
        _config.Update(config => config.Pins.RemoveAll(pin => string.Equals(PathText.Normalize(pin), normalized, StringComparison.OrdinalIgnoreCase)));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Move(string path, int newIndex)
    {
        if (!IsPinned(path))
        {
            return;
        }

        Pin(path, newIndex);
    }

    public void Replace(string oldPath, string newPath)
    {
        var normalized = PathText.Normalize(oldPath);
        var changed = false;
        _config.Update(config =>
        {
            for (var index = 0; index < config.Pins.Count; index++)
            {
                if (string.Equals(PathText.Normalize(config.Pins[index]), normalized, StringComparison.OrdinalIgnoreCase))
                {
                    config.Pins[index] = PathText.Normalize(newPath);
                    changed = true;
                }
            }
        });

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
