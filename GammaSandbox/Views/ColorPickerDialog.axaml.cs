using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace GammaSandbox.Views;

public partial class ColorPickerDialog : Window
{
    private readonly string _initialHex;
    private readonly Action<string>? _liveCallback;
    private bool _isApplied = false;

    public bool IsApplied => _isApplied;

    public string ResultHex { get; private set; }

    public ColorPickerDialog() : this("Select Color", "#7C3AED", null)
    {
    }

    public ColorPickerDialog(string targetName, string initialHex, Action<string>? liveCallback = null)
    {
        InitializeComponent();
        _initialHex = string.IsNullOrWhiteSpace(initialHex) ? "#7C3AED" : initialHex.Trim();
        ResultHex = _initialHex;
        _liveCallback = liveCallback;

        TargetTitleText.Text = $"Choose Color: {targetName}";
        var origColor = ParseColorSafe(_initialHex);
        OriginalBadge.Background = new SolidColorBrush(origColor);
        NewBadge.Background = new SolidColorBrush(origColor);

        PickerColorView.Color = origColor;
        PickerColorView.PropertyChanged += (sender, e) =>
        {
            if (e.Property == ColorView.ColorProperty)
            {
                var curColor = PickerColorView.Color;
                NewBadge.Background = new SolidColorBrush(curColor);
                string hex = $"#{curColor.R:X2}{curColor.G:X2}{curColor.B:X2}";
                ResultHex = hex;
                if (_liveCallback != null)
                {
                    _liveCallback(hex);
                }
            }
        };
    }

    private void OnApplyClicked(object? sender, RoutedEventArgs e)
    {
        _isApplied = true;
        var c = PickerColorView.Color;
        ResultHex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        _liveCallback?.Invoke(ResultHex);
        Close(ResultHex);
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        Close(null);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (!_isApplied && _liveCallback != null)
        {
            _liveCallback(_initialHex);
        }
    }

    private static Color ParseColorSafe(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return Colors.White;
        if (!hex.StartsWith('#')) hex = "#" + hex;
        try
        {
            return Color.Parse(hex);
        }
        catch
        {
            return Colors.Gray;
        }
    }
}
