using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace RedMonitor.App.Helpers;

/// <summary>
/// Minimal INotifyPropertyChanged base class for UI list item models.
/// </summary>
internal abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }
}

/// <summary>
/// Synchronizes an ObservableCollection in-place by key so ListView containers
/// are reused and only changed properties/positions update smoothly.
/// </summary>
internal static class ObservableCollectionSync
{
    public static void SyncByKey<TItem, TDto, TKey>(
        ObservableCollection<TItem> target,
        IReadOnlyList<TDto> source,
        Func<TItem, TKey> itemKey,
        Func<TDto, TKey> dtoKey,
        Action<TItem, TDto> updateItem,
        Func<TDto, TItem> createItem)
        where TKey : notnull
    {
        if (source.Count == 0)
        {
            if (target.Count > 0)
            {
                target.Clear();
            }

            return;
        }

        HashSet<TKey> sourceKeys = new(source.Count);
        for (int i = 0; i < source.Count; i++)
        {
            sourceKeys.Add(dtoKey(source[i]));
        }

        for (int i = target.Count - 1; i >= 0; i--)
        {
            if (!sourceKeys.Contains(itemKey(target[i])))
            {
                target.RemoveAt(i);
            }
        }

        EqualityComparer<TKey> comparer = EqualityComparer<TKey>.Default;
        for (int i = 0; i < source.Count; i++)
        {
            TDto dto = source[i];
            TKey key = dtoKey(dto);

            int existingIndex = -1;
            for (int j = i; j < target.Count; j++)
            {
                if (comparer.Equals(itemKey(target[j]), key))
                {
                    existingIndex = j;
                    break;
                }
            }

            if (existingIndex >= 0)
            {
                updateItem(target[existingIndex], dto);
                if (existingIndex != i)
                {
                    target.Move(existingIndex, i);
                }
            }
            else
            {
                target.Insert(i, createItem(dto));
            }
        }
    }
}
