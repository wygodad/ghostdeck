namespace GhostDeck;

/// <summary>
/// The "Monitor" list of the gaming overlay and of the crosshair: the connected monitors, and the
/// chosen one marked "(not connected)" while it is away (<see cref="MonitorPlacement.Choices"/>).
/// </summary>
public sealed class MonitorPicker
{
    private readonly Func<IReadOnlyList<MonitorSpot>, (List<(string Label, MonitorSpot? Spot)> Items, int Selected)> _read;
    private List<(string Label, MonitorSpot? Spot)> _items = new();
    private bool _filling;   // the list is being filled, not picked from

    public ThemedComboBox Field { get; } = new();

    /// <summary>The items changed, so the field may need another width.</summary>
    public event Action? Changed;

    public MonitorPicker(Func<IReadOnlyList<MonitorSpot>, (List<(string, MonitorSpot?)>, int)> read, Action<MonitorSpot> pick)
    {
        _read = read;
        Field.SelectedIndexChanged += (_, _) =>
        {
            if (_filling || Field.SelectedIndex < 0 || Field.SelectedIndex >= _items.Count) return;
            if (_items[Field.SelectedIndex].Spot is { } to) pick(to);
            Sync();   // a monitor that is not connected leaves the list once another one is picked
        };
        Sync();
    }

    /// <summary>
    /// The list as the monitors are now. Touches the field only when something changed: this runs on
    /// every live refresh of the page. An open list is left alone; the next refresh catches up.
    /// </summary>
    public void Sync()
    {
        if (Field.IsDisposed || Field.DroppedDown) return;
        var (items, at) = _read(MonitorPlacement.Monitors());
        bool same = items.SequenceEqual(_items);
        if (same && Field.SelectedIndex == at) return;
        _filling = true;
        Field.BeginUpdate();
        if (!same)
        {
            _items = items;
            Field.Items.Clear();
            Field.Items.AddRange(items.Select(i => (object)i.Label).ToArray());
        }
        Field.SelectedIndex = at;
        Field.EndUpdate();
        _filling = false;
        if (!same) Changed?.Invoke();
    }
}
