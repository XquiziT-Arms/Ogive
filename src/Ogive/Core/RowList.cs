using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Ogive.Core;

/// <summary>A list of rows that can be filled anew in one step. A plain <see cref="ObservableCollection{T}"/>
/// tells the screen once per row (a Clear, then an Add for each), and a list on screen answers each one; this tells it once
/// (a Reset), so a sort or a search over many rows is one change, and a virtualizing list makes only the rows in view.</summary>
public sealed class RowList<T> : ObservableCollection<T>
{
    /// <summary>Puts <paramref name="rows"/> in place of what is there, with one change told.</summary>
    public void ReplaceAll(IEnumerable<T> rows)
    {
        CheckReentrancy();
        Items.Clear();
        foreach (var r in rows) Items.Add(r);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
