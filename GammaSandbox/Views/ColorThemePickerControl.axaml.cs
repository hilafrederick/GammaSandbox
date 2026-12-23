using System;
using System.ComponentModel;
using Avalonia.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class ColorThemePickerControl : UserControl
{
    public ColorThemePickerControl()
    {
        InitializeComponent();
        foreach (string style in EventDisplay3DControl.GeometryStyleLabels)
            GeometryStyleSelector.Items.Add(new ComboBoxItem { Content = style });
        AddSection("Dark themes");
        foreach (var preset in new[] { DisplayThemePreset.Geant4Classic, DisplayThemePreset.CyberSlate,
            DisplayThemePreset.HighContrastLab, DisplayThemePreset.ColorblindSafe, DisplayThemePreset.SynthwaveNeon,
            DisplayThemePreset.TechnicalBlueprint, DisplayThemePreset.DarkObsidian, DisplayThemePreset.GraphitePrecision })
            AddPreset(preset);
        AddSection("Light themes");
        foreach (var preset in new[] { DisplayThemePreset.LightPublication, DisplayThemePreset.PaperJournal,
            DisplayThemePreset.NordFrost, DisplayThemePreset.LightBlueprint, DisplayThemePreset.IvoryTechnical, DisplayThemePreset.LightLaboratory })
            AddPreset(preset);
        AddSection("Custom");
        AddPreset(DisplayThemePreset.Custom);
    }

    private MainViewModel? _viewModel;
    private EventDisplayColorSettings? _settings;
    private bool _synchronizingPreset;
    private EventDisplay3DControl? _geometryViewport;
    private bool _synchronizingGeometryStyle;

    internal void SetGeometryViewport(EventDisplay3DControl? viewport)
    {
        if (ReferenceEquals(_geometryViewport, viewport)) return;
        if (_geometryViewport is not null) _geometryViewport.GpuStatusChanged -= RefreshGeometryStyle;
        _geometryViewport = viewport;
        if (viewport is not null) viewport.GpuStatusChanged += RefreshGeometryStyle;
        RefreshGeometryStyle();
    }

    private void RefreshGeometryStyle()
    {
        GeometryStyleRow.IsVisible = _geometryViewport?.CanSelectGeometryStyle == true;
        if (!GeometryStyleRow.IsVisible) return;

        bool hasNativeScene = _geometryViewport!.ActiveNativeScene is not null;
        for (int i = 0; i < GeometryStyleSelector.Items.Count - 1; i++)
            ((ComboBoxItem)GeometryStyleSelector.Items[i]!).IsEnabled = hasNativeScene;

        _synchronizingGeometryStyle = true;
        try { GeometryStyleSelector.SelectedIndex = _geometryViewport.StyleSelectionIndex; }
        finally { _synchronizingGeometryStyle = false; }
    }

    private void OnGeometryStyleChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_synchronizingGeometryStyle && GeometryStyleSelector.SelectedItem is ComboBoxItem { IsEnabled: true })
            _geometryViewport?.SetStyleSelectionIndex(GeometryStyleSelector.SelectedIndex);
    }

    private void AddSection(string title)
    {
        var header = new ComboBoxItem { Content = title, IsEnabled = false, Focusable = false, IsHitTestVisible = false };
        header.Classes.Add("theme-section");
        ThemePresetSelector.Items.Add(header);
    }

    private void AddPreset(DisplayThemePreset preset) => ThemePresetSelector.Items.Add(
        new ComboBoxItem { Content = EventDisplayColorSettings.PresetOptions[(int)preset], Tag = preset });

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
        Unsubscribe();
    }

    private void Unsubscribe()
    {
        if (_viewModel != null) _viewModel.GeometryChanged -= OnGeometryChanged;
        if (_settings != null) _settings.PropertyChanged -= OnSettingsChanged;
        _viewModel = null;
        _settings = null;
    }

    private void ObserveContext()
    {
        Unsubscribe();
        _viewModel = DataContext as MainViewModel;
        _settings = _viewModel?.ColorSettings;
        if (_viewModel != null) _viewModel.GeometryChanged += OnGeometryChanged;
        if (_settings != null) _settings.PropertyChanged += OnSettingsChanged;
        RefreshContext();
    }

    private void OnGeometryChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (_viewModel?.ColorSettings != _settings) ObserveContext();
        else RefreshContext();
    });

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EventDisplayColorSettings.Preset) or null or "") RefreshContext();
    }

    private void RefreshContext()
    {
        if (ThemePresetSelector == null) return;
        _synchronizingPreset = true;
        try
        {
            foreach (var item in ThemePresetSelector.Items)
                if (item is ComboBoxItem { Tag: DisplayThemePreset preset } && preset == _settings?.Preset)
                    ThemePresetSelector.SelectedItem = item;
        }
        finally { _synchronizingPreset = false; }

        var vm = _viewModel;
        if (vm == null) return;
        CryostatColorHexRow.IsVisible = vm.IsCoaxial;
        HousingColorHexRow.IsVisible = !vm.IsCoaxial && vm.CasingThicknessMm > 0;
        ShieldLeadColorHexRow.IsVisible = vm.IsShieldEnclosure && vm.EnvironmentLeadThicknessMm > 0;
        ShieldCopperColorHexRow.IsVisible = vm.IsCoaxial || (vm.IsShieldEnclosure && vm.EnvironmentCopperThicknessMm > 0);
        ShieldTinColorHexRow.IsVisible = vm.IsShieldEnclosure && vm.EnvironmentTinThicknessMm > 0;
        SourceContainerColorHexRow.IsVisible = !vm.IsCompositeFoilSource && (vm.SourceGeometry != "point_disk" || vm.EncapsulationEnabled);
        WellCavityColorHexRow.IsVisible = vm.IsWellType;
    }

    private void OnPresetSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_synchronizingPreset && _settings != null &&
            ThemePresetSelector.SelectedItem is ComboBoxItem { Tag: DisplayThemePreset preset })
            _settings.Preset = preset;
    }

    private async void OnOpenGradientMapClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.CommandParameter is string targetProperty)
        {
            var vm = DataContext as MainViewModel;
            var settings = vm?.ColorSettings;
            if (settings == null) return;

            var prop = settings.GetType().GetProperty(targetProperty);
            if (prop == null) return;

            var originalPreset = settings.Preset;
            string currentHex = prop.GetValue(settings) as string ?? EventDisplayColorSettings.DefaultCrystalHex;
            string displayName = btn.Tag as string ?? targetProperty;

            Window? parentWindow = null;
            if (TopLevel.GetTopLevel(this) is Window win)
            {
                parentWindow = win;
            }
            else if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            {
                parentWindow = desktop.MainWindow;
            }

            var dialog = new ColorPickerDialog(displayName, currentHex, hex =>
            {
                prop.SetValue(settings, hex);
            });

            if (parentWindow != null)
            {
                await dialog.ShowDialog(parentWindow);
                if (!dialog.IsApplied && originalPreset != DisplayThemePreset.Custom)
                    settings.Preset = originalPreset;
            }
            else
            {
                dialog.Closed += (_, _) =>
                {
                    if (!dialog.IsApplied && originalPreset != DisplayThemePreset.Custom)
                        settings.Preset = originalPreset;
                };
                dialog.Show();
            }
        }
    }

    private void OnResetToDefaultsClicked(object? sender, RoutedEventArgs e)
    {
        var vm = DataContext as MainViewModel;
        vm?.ColorSettings.ResetToDefaults();
    }
}
