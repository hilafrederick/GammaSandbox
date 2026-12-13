using Avalonia;
using Avalonia.Controls;

namespace GammaSandbox.Views;

// Both fixed headers and virtualized rows inherit the pane's session preference.
// Keep the same controls so a column change cannot recreate a selection or edit.
public sealed class SpectrumTableGrid : Grid
{
    public static readonly AttachedProperty<bool> AnalysisProperty =
        AvaloniaProperty.RegisterAttached<SpectrumTableGrid, Control, bool>("Analysis", inherits: true);

    public static readonly StyledProperty<bool> ShowMeasurementsProperty =
        AvaloniaProperty.Register<SpectrumTableGrid, bool>(nameof(ShowMeasurements), true);

    public bool ShowMeasurements
    {
        get => GetValue(ShowMeasurementsProperty);
        set => SetValue(ShowMeasurementsProperty, value);
    }

    public bool Expected { get; set; }

    protected override void OnInitialized()
    {
        base.OnInitialized();
        ApplyColumns();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (IsInitialized && (change.Property == AnalysisProperty || change.Property == ShowMeasurementsProperty)) ApplyColumns();
    }

    private void ApplyColumns()
    {
        var analysis = GetValue(AnalysisProperty);
        // The status column takes the remaining space, with a minimum for readable wrapping.
        string widths = (Expected, analysis) switch
        {
            (false, false) => "40,160,162,0,0,0,0,142,0,0,190,108,*,36",
            (false, true) => "40,188,162,108,98,80,112,152,162,132,190,108,*,36",
            (true, false) => "40,96,104,172,0,0,0,0,142,190,108,*",
            (true, true) => "40,104,104,208,120,108,132,172,152,190,108,*"
        };
        ColumnDefinitions = ColumnDefinitions.Parse(widths);
        double minimum = 180;
        foreach (var column in ColumnDefinitions)
            if (column.Width.IsAbsolute) minimum += column.Width.Value;
        MinWidth = minimum;
        foreach (var child in Children)
        {
            int index = GetColumn(child);
            // A window can be seeded before any counts exist. Blank its measurement cells.
            child.IsVisible = ColumnDefinitions[index].Width.Value > 0 && (ShowMeasurements || index is < 3 or > 9);
        }
    }
}
