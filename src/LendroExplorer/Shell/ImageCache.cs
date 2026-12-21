using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LendroExplorer.Shell;

public sealed class ImageCache
{
    private readonly long _budgetBytes;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, LinkedListNode<Entry>> _map = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<Entry> _order = new();
    private long _usedBytes;

    public ImageCache(long budgetBytes)
    {
        _budgetBytes = budgetBytes;
    }

    public bool TryGet(string key, out ImageSource? image)
    {
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                image = node.Value.Image;
                return true;
            }
        }

        image = null;
        return false;
    }

    public void Set(string key, ImageSource? image)
    {
        var cost = Cost(image);
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var existing))
            {
                _usedBytes -= existing.Value.Cost;
                _order.Remove(existing);
                _map.Remove(key);
            }

            var node = _order.AddFirst(new Entry(key, image, cost));
            _map[key] = node;
            _usedBytes += cost;

            while (_usedBytes > _budgetBytes && _order.Last is { } last && last != node)
            {
                _order.RemoveLast();
                _map.Remove(last.Value.Key);
                _usedBytes -= last.Value.Cost;
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _map.Clear();
            _order.Clear();
            _usedBytes = 0;
        }
    }

    private static long Cost(ImageSource? image)
    {
        return image is BitmapSource bitmap ? (long)bitmap.PixelWidth * bitmap.PixelHeight * 4 + 128 : 128;
    }

    private sealed record Entry(string Key, ImageSource? Image, long Cost);
}
