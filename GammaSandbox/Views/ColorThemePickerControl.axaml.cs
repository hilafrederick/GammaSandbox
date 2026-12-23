using System;
using System.ComponentModel;
using Avalonia.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class ColorThemePickerControl : UserControl
{
    public ColorThemePickerControl()
    {
        InitializeComponent();
        ToolTip.SetTip(ParticleTrackOpacityResetButton, $"Reset particle track opacity to {ViewportPreferencesService.DefaultParticleTrackOpacityPercent}%");
        foreach (var option in NativeGeometryStyles.Supported)
            GeometryStyleSelector.Items.Add(new ComboBoxItem { Content = option.Label, Tag = option.Style });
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
    private bool _viewportSubscribed;
    private bool _synchronizingGeometryStyle;
    private bool _synchronizingOpacity;

    internal void SetGeometryViewport(EventDisplay3DControl? viewport)
    {
        if (ReferenceEquals(_geometryViewport, viewport))
        {
            RefreshGeometryStyle();
            RefreshOpacityControls();
            return;
        }
        UnsubscribeViewport();
        _geometryViewport = viewport;
        SubscribeViewport();
        RefreshGeometryStyle();
        RefreshOpacityControls();
    }

    private void SubscribeViewport()
    {
        if (_geometryViewport is null || _viewportSubscribed) return;
        _geometryViewport.GpuStatusChanged += OnViewportStatusChanged;
        _geometryViewport.OpacityChanged += RefreshOpacityControls;
        _viewportSubscribed = true;
    }

    private void UnsubscribeViewport()
    {
        if (_geometryViewport is null || !_viewportSubscribed) return;
        _geometryViewport.GpuStatusChanged -= OnViewportStatusChanged;
        _geometryViewport.OpacityChanged -= RefreshOpacityControls;
        _viewportSubscribed = false;
    }

    private void OnViewportStatusChanged()
    {
        RefreshGeometryStyle();
        RefreshOpacityControls();
    }

    private const string SurfaceFillDefaultHint =
        "This setting is saved per style. Lower values reveal source points and tracks inside the geometry.";
    private const string SurfaceFillSolidHint =
        "Below 100%, solid parts become translucent. Lower values reveal more of the tracks and geometry inside.";
    private const string SurfaceFillWireframeHint =
        "No fill to adjust in Wireframe mode. Switch to Lit, Scientific, or Solid shaded to change surface fill opacity.";

    private void RefreshOpacityControls()
    {
        bool showTrackOpacity = _geometryViewport is { IsPureGeometryPreview: false } && GpuViewportPreference.Requested;
        ParticleTrackOpacityRow.IsVisible = showTrackOpacity;
        bool showSurfaceOpacity = _geometryViewport?.CanSelectGeometryStyle == true;
        SurfaceFillOpacityRow.IsVisible = showSurfaceOpacity;

        _synchronizingOpacity = true;
        try
        {
            if (showTrackOpacity)
            {
                int trackPercent = _geometryViewport!.ParticleTrackOpacityPercent;
                ParticleTrackOpacitySlider.Value = trackPercent;
                ParticleTrackOpacityValue.Text = $"{trackPercent}%";
                ParticleTrackOpacityResetButton.IsEnabled = trackPercent != ViewportPreferencesService.DefaultParticleTrackOpacityPercent;
            }
            if (showSurfaceOpacity)
            {
                int fillPercent = _geometryViewport!.SurfaceFillOpacityPercent;
                int defaultFillPercent = _geometryViewport.DefaultSurfaceFillOpacityPercent;
                bool wireframe = _geometryViewport.GeometryStyle == NativeGeometryStyle.Wireframe;
                SurfaceFillOpacitySlider.Value = fillPercent;
                SurfaceFillOpacityValue.Text = wireframe ? "—" : $"{fillPercent}%";
                SurfaceFillOpacitySlider.IsEnabled = !wireframe;
                SurfaceFillOpacityResetButton.IsEnabled = !wireframe && fillPercent != defaultFillPercent;
                SurfaceFillOpacityHint.Text = _geometryViewport.GeometryStyle switch
                {
                    NativeGeometryStyle.Wireframe => SurfaceFillWireframeHint,
                    NativeGeometryStyle.SolidShaded => SurfaceFillSolidHint,
                    _ => SurfaceFillDefaultHint
                };
                string sliderTip = wireframe
                    ? SurfaceFillWireframeHint
                    : "Scale surface fill opacity for the selected 3D style (0%–100%)";
                ToolTip.SetTip(SurfaceFillOpacitySlider, sliderTip);
                ToolTip.SetTip(SurfaceFillOpacityResetButton, wireframe ? SurfaceFillWireframeHint
                    : $"Reset {NativeGeometryStyles.GetLabel(_geometryViewport.GeometryStyle)} fill opacity to {defaultFillPercent}%");
            }
        }
        finally { _synchronizingOpacity = false; }
    }

    private void OnParticleTrackOpacitySliderChanged(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_synchronizingOpacity || _geometryViewport is null) return;
        int percent = Math.Clamp((int)Math.Round(e.NewValue), 0, 100);
        ParticleTrackOpacityValue.Text = $"{percent}%";
        ParticleTrackOpacityResetButton.IsEnabled = percent != ViewportPreferencesService.DefaultParticleTrackOpacityPercent;
        _geometryViewport.SetParticleTrackOpacityPercent(percent);
    }

    private void OnResetParticleTrackOpacityClicked(object? sender, RoutedEventArgs e)
    {
        _geometryViewport?.SetParticleTrackOpacityPercent(ViewportPreferencesService.DefaultParticleTrackOpacityPercent);
    }

    private void OnSurfaceFillOpacitySliderChanged(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_synchronizingOpacity || _geometryViewport is null) return;
        _geometryViewport.SetSurfaceFillOpacityPercent((int)Math.Round(e.NewValue));
    }

    private void OnResetSurfaceFillOpacityClicked(object? sender, RoutedEventArgs e)
    {
        if (_geometryViewport is { } view)
            view.SetSurfaceFillOpacityPercent(view.DefaultSurfaceFillOpacityPercent);
    }

    private void RefreshGeometryStyle()
    {
        GeometryStyleRow.IsVisible = _geometryViewport?.CanSelectGeometryStyle == true;
        if (!GeometryStyleRow.IsVisible) return;

        var currentStyle = _geometryViewport!.GeometryStyle;
        bool hasNativeScene = _geometryViewport.ActiveNativeScene is not null;
        ComboBoxItem? match = null;
        foreach (var rawItem in GeometryStyleSelector.Items)
        {
            if (rawItem is not ComboBoxItem item) continue;
            item.IsEnabled = hasNativeScene;
            if (item.Tag is NativeGeometryStyle style && style == currentStyle)
                match = item;
        }

        _synchronizingGeometryStyle = true;
        try { GeometryStyleSelector.SelectedItem = match; }
        finally { _synchronizingGeometryStyle = false; }
    }

    private void OnGeometryStyleChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_synchronizingGeometryStyle &&
            GeometryStyleSelector.SelectedItem is ComboBoxItem { IsEnabled: true, Tag: NativeGeometryStyle style })
            _geometryViewport?.SetGeometryStyle(style);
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
        SubscribeViewport();
        RefreshGeometryStyle();
        RefreshOpacityControls();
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
        UnsubscribeViewport();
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
