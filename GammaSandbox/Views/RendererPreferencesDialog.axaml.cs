using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using GammaSandbox.Services;

namespace GammaSandbox.Views;

public partial class RendererPreferencesDialog : Window
{
    private readonly Func<string> _diagnosticsProvider;
    private readonly Action<bool>? _onSaved;
    private readonly List<string> _adapterValues = [];

    private static readonly Preferred3DBackend[] ThreeDModes =
    [
        Preferred3DBackend.Compatibility,
        Preferred3DBackend.Auto,
        Preferred3DBackend.Gpu,
        Preferred3DBackend.Software
    ];

    private static readonly Preferred2DBackend[] TwoDModes =
    [
        Preferred2DBackend.Classic,
        Preferred2DBackend.Vector
    ];

    public RendererPreferencesDialog() : this(() => GpuViewportPreference.BuildDiagnosticsReport(), null)
    {
    }

    public RendererPreferencesDialog(Func<string> diagnosticsProvider, Action<bool>? onSaved = null)
    {
        InitializeComponent();
        _diagnosticsProvider = diagnosticsProvider;
        _onSaved = onSaved;

        ThreeDBackendCombo.ItemsSource = ThreeDModes.Select(ViewportPreferencesService.Describe3DBackend).ToArray();
        TwoDBackendCombo.ItemsSource = TwoDModes.Select(ViewportPreferencesService.Describe2DBackend).ToArray();

        PopulateAdapters(GpuViewportPreference.SavedPreferences.PreferredAdapter);
        LoadIntoControls(GpuViewportPreference.SavedPreferences);

        ThreeDBackendCombo.SelectionChanged += (_, _) => UpdateSelectionGuidance();
        AdapterCombo.SelectionChanged += (_, _) => UpdateSelectionGuidance();
        TwoDBackendCombo.SelectionChanged += (_, _) => UpdateSelectionGuidance();

        ResetDefaultsButton.Click += OnResetDefaultsClicked;
        SaveButton.Click += OnSaveClicked;
        CloseButton.Click += (_, _) => Close();
        CopyDiagnosticsButton.Click += OnCopyDiagnosticsClicked;

        if (GpuViewportPreference.StartupRecoveryMessage is { } recovery)
        {
            RecoveryBanner.IsVisible = true;
            RecoveryBannerText.Text = recovery;
        }
        RefreshDiagnostics();
        UpdateSelectionGuidance();
    }

    private void PopulateAdapters(string savedAdapter)
    {
        _adapterValues.Clear();
        var labels = new List<string>();
        void Add(string value, string label)
        {
            if (_adapterValues.Any(v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase))) return;
            _adapterValues.Add(value);
            labels.Add(label);
        }

        Add("", "System default");
        foreach (var candidate in GpuViewportPreference.AdapterCandidates)
            Add(candidate, candidate);
        Add("Intel", "Intel (first matching adapter)");
        Add("NVIDIA", "NVIDIA (first matching adapter)");
        if (!string.IsNullOrWhiteSpace(savedAdapter))
            Add(savedAdapter.Trim(), $"{savedAdapter.Trim()} (saved preference)");
        AdapterCombo.ItemsSource = labels;
    }

    private void LoadIntoControls(ViewportPreferences prefs)
    {
        int i3 = Array.IndexOf(ThreeDModes, prefs.ThreeDBackend);
        ThreeDBackendCombo.SelectedIndex = i3 >= 0 ? i3 : 0;
        int i2 = Array.IndexOf(TwoDModes, prefs.TwoDBackend);
        TwoDBackendCombo.SelectedIndex = i2 >= 0 ? i2 : 0;
        int ia = _adapterValues.FindIndex(v => string.Equals(v, prefs.PreferredAdapter ?? "", StringComparison.OrdinalIgnoreCase));
        AdapterCombo.SelectedIndex = ia >= 0 ? ia : 0;
    }

    private ViewportPreferences ReadSelectedPreferences()
    {
        var m3 = ThreeDModes[Math.Clamp(ThreeDBackendCombo.SelectedIndex, 0, ThreeDModes.Length - 1)];
        var m2 = TwoDModes[Math.Clamp(TwoDBackendCombo.SelectedIndex, 0, TwoDModes.Length - 1)];
        string adapter = AdapterCombo.SelectedIndex >= 0 && AdapterCombo.SelectedIndex < _adapterValues.Count
            ? _adapterValues[AdapterCombo.SelectedIndex]
            : "";
        var saved = GpuViewportPreference.SavedPreferences;
        return new ViewportPreferences(1, m3, m2, adapter, saved.ParticleTrackOpacityPercent, saved.SurfaceFillOpacityPercent);
    }

    private void UpdateSelectionGuidance()
    {
        var selected = ReadSelectedPreferences();
        bool usesGpu = selected.ThreeDBackend is Preferred3DBackend.Auto or Preferred3DBackend.Gpu;
        AdapterCombo.IsEnabled = usesGpu;
        ThreeDBackendHint.Text = selected.ThreeDBackend switch
        {
            Preferred3DBackend.Compatibility => "Uses the existing Classic Skia 3D viewer. Recorded event overlays remain suppressed because Classic has no constructed-world identity.",
            Preferred3DBackend.Auto => "Tries OpenGL ES / ANGLE. With a valid native export, it can fall back to Native Software 3D. A missing or invalid export shows an unavailable message.",
            Preferred3DBackend.Gpu => "Requests OpenGL ES / ANGLE hardware rendering. With a valid native export, failures fall back to Native Software 3D.",
            Preferred3DBackend.Software => "Forces Native Software 3D on CPU using the same Geant4 meshes, placements, markers and matched event buffers as GPU.",
            _ => ""
        };
        RestartBanner.IsVisible = GpuViewportPreference.IsRestartRequired(selected);
    }

    private void RefreshDiagnostics()
    {
        DiagnosticsBox.Text = _diagnosticsProvider();
    }

    private void OnResetDefaultsClicked(object? sender, RoutedEventArgs e)
    {
        var saved = GpuViewportPreference.SavedPreferences;
        LoadIntoControls(ViewportPreferencesService.CompatibilityDefaults with
        {
            ParticleTrackOpacityPercent = saved.ParticleTrackOpacityPercent,
            SurfaceFillOpacityPercent = saved.SurfaceFillOpacityPercent
        });
        UpdateSelectionGuidance();
        SaveStatusText.Text = "Compatibility defaults loaded. Click Save preferences to apply them.";
        SaveStatusText.IsVisible = true;
    }

    private void OnSaveClicked(object? sender, RoutedEventArgs e)
    {
        var prefs = ReadSelectedPreferences();
        if (!GpuViewportPreference.TrySavePreferences(prefs, out var error))
        {
            SaveStatusText.Text = $"Could not save preferences: {error}";
            SaveStatusText.IsVisible = true;
            return;
        }
        bool restart = GpuViewportPreference.IsRestartRequired(prefs);
        SaveStatusText.Text = restart
            ? "Preferences saved locally. Restart GammaSandbox to apply the new 3D compositor or adapter preference."
            : "Preferences saved locally.";
        SaveStatusText.IsVisible = true;
        _onSaved?.Invoke(restart);
        RefreshDiagnostics();
        UpdateSelectionGuidance();
    }

    private async void OnCopyDiagnosticsClicked(object? sender, RoutedEventArgs e)
    {
        try
        {
            string text = _diagnosticsProvider();
            DiagnosticsBox.Text = text;
            if (Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(text);
                SaveStatusText.Text = "Renderer diagnostics copied to clipboard.";
                SaveStatusText.IsVisible = true;
            }
        }
        catch (Exception ex)
        {
            SaveStatusText.Text = $"Could not copy diagnostics: {ex.Message}";
            SaveStatusText.IsVisible = true;
        }
    }
}
