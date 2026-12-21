using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace LendroExplorer.ViewModels;

public sealed class RangeObservableCollection<T> : ObservableCollection<T>
    where T : class
{
    private const int MaximumIncrementalEdits = 256;

    public void ReplaceAll(IEnumerable<T> items)
    {
        CheckReentrancy();
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }

        RaiseReset();
    }

    public void ApplyOrdered(IReadOnlyList<T> target)
    {
        if (Count == 0 || target.Count == 0)
        {
            ReplaceAll(target);
            return;
        }

        var targetSet = new HashSet<T>(target, ReferenceEqualityComparer.Instance);
        var removals = 0;
        for (var index = 0; index < Count; index++)
        {
            if (!targetSet.Contains(this[index]))
            {
                removals++;
            }
        }

        var insertions = target.Count - (Count - removals);
        if (removals + Math.Max(0, insertions) > MaximumIncrementalEdits || !IsOrderedSubsequence(target, targetSet))
        {
            ReplaceAll(target);
            return;
        }

        for (var index = Count - 1; index >= 0; index--)
        {
            if (!targetSet.Contains(this[index]))
            {
                RemoveAt(index);
            }
        }

        for (var index = 0; index < target.Count; index++)
        {
            if (index < Count && ReferenceEquals(this[index], target[index]))
            {
                continue;
            }

            Insert(index, target[index]);
        }

        while (Count > target.Count)
        {
            RemoveAt(Count - 1);
        }
    }

    private bool IsOrderedSubsequence(IReadOnlyList<T> target, HashSet<T> targetSet)
    {
        var cursor = 0;
        foreach (var item in Items)
        {
            if (!targetSet.Contains(item))
            {
                continue;
            }

            while (cursor < target.Count && !ReferenceEquals(target[cursor], item))
            {
                cursor++;
            }

            if (cursor == target.Count)
            {
                return false;
            }

            cursor++;
        }

        return true;
    }

    private void RaiseReset()
    {
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
