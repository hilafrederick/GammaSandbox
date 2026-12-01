using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class SpectrumThemePickerControl : UserControl
{
    private readonly Dictionary<SpectrumThemePreset, ComboBoxItem> _presetItems = new();
    private SpectrumColorSettings? _subscribedColors;
    private MainViewModel? _subscribedVm;
    private bool _syncingPreset;

    private static readonly (string? GroupHeader, SpectrumThemePreset? Preset)[] GroupedPresets =
    {
        ("Solid-Fill MCA & CRT", null),
        (null, SpectrumThemePreset.SolidMcaLight),
        (null, SpectrumThemePreset.SolidMcaNavy),
        (null, SpectrumThemePreset.ClassicNimCrtGreen),
        (null, SpectrumThemePreset.ClassicNimCrtAmber),
        ("Light Themes", null),
        (null, SpectrumThemePreset.StudioIndigo),
        (null, SpectrumThemePreset.CleanWhite),
        (null, SpectrumThemePreset.PaperJournal),
        (null, SpectrumThemePreset.CoolLabSlate),
        (null, SpectrumThemePreset.CleanOutlineTechnical),
        (null, SpectrumThemePreset.MonochromePrint),
        (null, SpectrumThemePreset.ColorblindSafeLight),
        ("Dark Themes", null),
        (null, SpectrumThemePreset.DarkObsidian),
        (null, SpectrumThemePreset.DeepNavyBlueprint),
        (null, SpectrumThemePreset.PureBlackClassic),
        (null, SpectrumThemePreset.CyberSlate),
        (null, SpectrumThemePreset.ColorblindSafeDark),
        ("Custom", null),
        (null, SpectrumThemePreset.Custom)
    };

    private static readonly Dictionary<string, (Func<SpectrumColorSettings, string> Get, Action<SpectrumColorSettings, string> Set)> ColorPropertyMap =
        new(StringComparer.Ordinal)
        {
            [nameof(SpectrumColorSettings.FigureBackgroundColorHex)] = (c => c.FigureBackgroundColorHex, (c, v) => c.FigureBackgroundColorHex = v),
            [nameof(SpectrumColorSettings.DataBackgroundColorHex)] = (c => c.DataBackgroundColorHex, (c, v) => c.DataBackgroundColorHex = v),
            [nameof(SpectrumColorSettings.AxisColorHex)] = (c => c.AxisColorHex, (c, v) => c.AxisColorHex = v),
            [nameof(SpectrumColorSettings.AxisTextColorHex)] = (c => c.AxisTextColorHex, (c, v) => c.AxisTextColorHex = v),
            [nameof(SpectrumColorSettings.GridColorHex)] = (c => c.GridColorHex, (c, v) => c.GridColorHex = v),
            [nameof(SpectrumColorSettings.LegendBackgroundColorHex)] = (c => c.LegendBackgroundColorHex, (c, v) => c.LegendBackgroundColorHex = v),
            [nameof(SpectrumColorSettings.LegendBorderColorHex)] = (c => c.LegendBorderColorHex, (c, v) => c.LegendBorderColorHex = v),
            [nameof(SpectrumColorSettings.LegendTextColorHex)] = (c => c.LegendTextColorHex, (c, v) => c.LegendTextColorHex = v),
            [nameof(SpectrumColorSettings.BroadenedStrokeColorHex)] = (c => c.BroadenedStrokeColorHex, (c, v) => c.BroadenedStrokeColorHex = v),
            [nameof(SpectrumColorSettings.BroadenedFillColorHex)] = (c => c.BroadenedFillColorHex, (c, v) => c.BroadenedFillColorHex = v),
            [nameof(SpectrumColorSettings.RawStrokeColorHex)] = (c => c.RawStrokeColorHex, (c, v) => c.RawStrokeColorHex = v),
            [nameof(SpectrumColorSettings.CursorColorHex)] = (c => c.CursorColorHex, (c, v) => c.CursorColorHex = v),
            [nameof(SpectrumColorSettings.RoiPeakColorHex)] = (c => c.RoiPeakColorHex, (c, v) => c.RoiPeakColorHex = v),
            [nameof(SpectrumColorSettings.RoiLabelTextColorHex)] = (c => c.RoiLabelTextColorHex, (c, v) => c.RoiLabelTextColorHex = v),
            [nameof(SpectrumColorSettings.ExpectedLineColorHex)] = (c => c.ExpectedLineColorHex, (c, v) => c.ExpectedLineColorHex = v),
            [nameof(SpectrumColorSettings.ExpectedBadgeBackgroundColorHex)] = (c => c.ExpectedBadgeBackgroundColorHex, (c, v) => c.ExpectedBadgeBackgroundColorHex = v),
            [nameof(SpectrumColorSettings.ExpectedBadgeTextColorHex)] = (c => c.ExpectedBadgeTextColorHex, (c, v) => c.ExpectedBadgeTextColorHex = v),
        };

    public SpectrumThemePickerControl()
    {
        InitializeComponent();
        PopulateGroupedPresets();
    }

    private void PopulateGroupedPresets()
    {
        PresetComboBox.Items.Clear();
        _presetItems.Clear();

        foreach (var (groupHeader, preset) in GroupedPresets)
        {
            if (groupHeader is not null)
            {
                var header = new ComboBoxItem
                {
                    Content = groupHeader.ToUpperInvariant(),
                    IsEnabled = false,
                    Focusable = false
                };
                header.Classes.Add("preset-group-header");
                PresetComboBox.Items.Add(header);
            }
            else if (preset is { } p)
            {
                int idx = (int)p;
                string label = idx >= 0 && idx < SpectrumColorSettings.PresetOptions.Count
                    ? SpectrumColorSettings.PresetOptions[idx]
                    : p.ToString();
                var item = new ComboBoxItem
                {
                    Content = label,
                    Tag = p
                };
                _presetItems[p] = item;
                PresetComboBox.Items.Add(item);
            }
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ObserveContext();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        ObserveContext();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DetachSubscriptions();
    }

    private void ObserveContext()
    {
        DetachSubscriptions();
        if (DataContext is MainViewModel vm)
        {
            _subscribedVm = vm;
            _subscribedVm.PropertyChanged += OnViewModelPropertyChanged;
            AttachColors(vm.SpectrumColors);
        }
    }

    private void DetachSubscriptions()
    {
        if (_subscribedColors is not null)
        {
            _subscribedColors.PropertyChanged -= OnColorsPropertyChanged;
            _subscribedColors = null;
        }
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribedVm = null;
        }
    }

    private void AttachColors(SpectrumColorSettings? colors)
    {
        if (_subscribedColors is not null)
        {
            _subscribedColors.PropertyChanged -= OnColorsPropertyChanged;
        }
        _subscribedColors = colors;
        if (_subscribedColors is not null)
        {
            _subscribedColors.PropertyChanged += OnColorsPropertyChanged;
            SyncComboSelection(_subscribedColors.Preset);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.SpectrumColors) && _subscribedVm is not null)
        {
            AttachColors(_subscribedVm.SpectrumColors);
        }
    }

    private void OnColorsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_subscribedColors is null) return;
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(SpectrumColorSettings.Preset))
        {
            SyncComboSelection(_subscribedColors.Preset);
        }
    }

    private void SyncComboSelection(SpectrumThemePreset preset)
    {
        if (!_presetItems.TryGetValue(preset, out var targetItem)) return;
        if (ReferenceEquals(PresetComboBox.SelectedItem, targetItem)) return;
        _syncingPreset = true;
        try
        {
            PresetComboBox.SelectedItem = targetItem;
        }
        finally
        {
            _syncingPreset = false;
        }
    }

    private void OnPresetSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingPreset) return;
        if (DataContext is not MainViewModel vm) return;
        if (PresetComboBox.SelectedItem is ComboBoxItem { Tag: SpectrumThemePreset preset })
        {
            vm.SpectrumColors.Preset = preset;
        }
    }

    internal Window? ResolveOwnerWindow()
    {
        if (TopLevel.GetTopLevel(this) is Window topWin)
        {
            return topWin;
        }

        if (this.FindLogicalAncestorOfType<Popup>() is { PlacementTarget: { } placementTarget }
            && TopLevel.GetTopLevel(placementTarget) is Window placementWin)
        {
            return placementWin;
        }

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            return desktop.Windows.FirstOrDefault(w => w.IsActive && w.IsVisible)
                ?? (desktop.MainWindow is { IsVisible: true } mainVisible ? mainVisible : null)
                ?? desktop.Windows.FirstOrDefault(w => w.IsVisible)
                ?? desktop.MainWindow;
        }

        return null;
    }

    private async void OnColorSwatchClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        if (sender is not Button { Tag: string tag }) return;

        string[] parts = tag.Split('|', 2);
        string propName = parts[0];
        string label = parts.Length > 1 ? parts[1] : propName;
        if (!ColorPropertyMap.TryGetValue(propName, out var accessor)) return;

        SpectrumColorSettings colors = vm.SpectrumColors;
        SpectrumThemePreset prevPreset = colors.Preset;
        string originalHex = accessor.Get(colors);

        var dialog = new ColorPickerDialog(
            label,
            originalHex,
            liveHex => accessor.Set(colors, liveHex));

        Window? owner = ResolveOwnerWindow();
        if (owner is not null && owner.IsVisible)
        {
            await dialog.ShowDialog(owner);
            ApplyColorPickerResult(dialog, colors, accessor, originalHex, prevPreset);
        }
        else
        {
            dialog.Closed += (_, _) => ApplyColorPickerResult(dialog, colors, accessor, originalHex, prevPreset);
            dialog.Show();
        }
    }

    private static void ApplyColorPickerResult(
        ColorPickerDialog dialog,
        SpectrumColorSettings colors,
        (Func<SpectrumColorSettings, string> Get, Action<SpectrumColorSettings, string> Set) accessor,
        string originalHex,
        SpectrumThemePreset prevPreset)
    {
        if (dialog.IsApplied)
        {
            accessor.Set(colors, dialog.ResultHex);
        }
        else
        {
            accessor.Set(colors, originalHex);
            if (prevPreset != SpectrumThemePreset.Custom)
            {
                colors.ApplyPreset(prevPreset);
            }
        }
    }

    private void OnResetDefaultsClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.SpectrumColors.ResetToDefaults();
        }
    }
}
