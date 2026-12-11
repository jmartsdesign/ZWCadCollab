using NetOffice.ZwcadApi;

namespace ZWCollab.Controller;

// External COM controller: hooks ZWCAD's SelectionChanged and locks/unlocks
// handles on the relay as entities are selected/deselected.
public class SelectionLockController : IDisposable
{
    private readonly ZwcadApplication _app;
    private readonly HashSet<string> _selected = new();
    private AcadDocument? _doc;

    public SelectionLockController()
    {
        _app = new ZwcadApplication();
    }

    public void Start(Action<string> tryLock, Action<string> unlock, Action<string, string> onDenied, Action<string> onLost)
    {
        _doc = _app.ActiveDocument;
        _doc.SelectionChanged += (sender) => OnSelectionChanged(tryLock, unlock);
    }

    private void OnSelectionChanged(Action<string> tryLock, Action<string> unlock)
    {
        var sel = _doc!.Selection;
        var current = new HashSet<string>();
        for (int i = 0; i < sel.Count; i++)
            current.Add(sel.Item(i).Handle);

        foreach (var h in current.Except(_selected)) tryLock(h);
        foreach (var h in _selected.Except(current)) unlock(h);

        _selected.Clear();
        foreach (var h in current) _selected.Add(h);
    }

    public void Dispose()
    {
        if (_doc != null) _doc.SelectionChanged -= null;
        _app.Quit();
    }
}
