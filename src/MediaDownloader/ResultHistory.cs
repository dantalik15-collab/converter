using System.Collections.ObjectModel;
using System.ComponentModel;

namespace MediaDownloader;

// The history owns only session entries. Removing one never touches the file or the queue.
public sealed class ResultHistory : INotifyPropertyChanged
{
    private const int RecentLimit = 3;
    private readonly List<Result> entries = [];
    private readonly ObservableCollection<Result> visible = [];
    public ReadOnlyObservableCollection<Result> Visible { get; }
    public ResultHistory() => Visible = new(visible);
    public int Completed { get; private set; }
    public bool Any => entries.Count > 0;
    public bool CanExpand => entries.Count > RecentLimit;
    public bool Expanded { get; private set; }
    public string ToggleLabel => Expanded ? "Свернуть  ↑" : $"Вся история ({entries.Count})  ↓";
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed() => PropertyChanged?.Invoke(this, new(null));

    public void Add(Result result)
    {
        entries.Insert(0, result);
        if (!result.Failed) Completed++;
        if (!Expanded && visible.Count == RecentLimit) visible.RemoveAt(RecentLimit - 1);
        visible.Insert(0, result);
        Changed();
    }

    public void Remove(Result result)
    {
        int index = entries.IndexOf(result);
        if (index < 0) return;
        entries.RemoveAt(index);
        if (!result.Failed) Completed--;
        if (index < visible.Count) visible.RemoveAt(index);
        if (!CanExpand) Expanded = false;
        if (!Expanded && visible.Count < Math.Min(RecentLimit, entries.Count))
            visible.Add(entries[visible.Count]);
        Changed();
    }

    public void Clear()
    {
        entries.Clear();
        visible.Clear();
        Completed = 0;
        Expanded = false;
        Changed();
    }

    public void Toggle()
    {
        if (!CanExpand) return;
        Expanded = !Expanded;
        if (Expanded)
            foreach (var row in entries.Skip(RecentLimit)) visible.Add(row);
        else
            while (visible.Count > RecentLimit) visible.RemoveAt(visible.Count - 1);
        Changed();
    }
}
