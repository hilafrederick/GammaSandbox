using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using GammaSandbox.Models;
using GammaSandbox.Views;

namespace GammaSandbox;

public partial class MainWindow
{
    private MenuItem[] _workspaceMenus = [];

    private void PopulateView()
    {
        var vm = _viewModel;
        var workspace = Group(ViewMenu, "Workspace");
        string[] labels = ["MCA Spectrum", "3D Events & Geometry", "2D Schematic", "Worker Logs"];
        foreach (int i in Enumerable.Range(0, labels.Length))
            Add(workspace, new("Workspace." + i, labels[i], Do(() => MainTabControl.SelectedIndex = i),
                Selected: () => MainTabControl.SelectedIndex == i));

        var mca = Group(ViewMenu, "MCA");
        var events = Group(ViewMenu, "3D");
        var schematic = Group(ViewMenu, "2D");
        var logs = Group(ViewMenu, "Logs");
        _workspaceMenus = [mca, events, schematic, logs];

        void Toggle(MenuItem group, string id, string label, Func<bool> get, Action<bool> set) =>
            Add(group, new(id, label, Do(() => set(!get())), Selected: get));
        Add(mca, new("Fit", "Fit", Do(() => OnResetViewClicked(this, new()))));
        Toggle(mca, "LogY", "Log Y", () => vm.IsLogScale, b => vm.IsLogScale = b);
        mca.Items.Add(new Separator());
        Toggle(mca, "Broadened", "MC spectrum (broadened)", () => vm.ShowBroadenedSpectrum, b => vm.ShowBroadenedSpectrum = b);
        Toggle(mca, "Raw", "Raw (unbroadened)", () => vm.ShowRawOverlay, b => vm.ShowRawOverlay = b);
        Toggle(mca, "Rois", "ROIs", () => vm.ShowRoiWindows, b => vm.ShowRoiWindows = b);
        Toggle(mca, "Fits", "Gaussian fits", () => vm.ShowGaussianFits, b => vm.ShowGaussianFits = b);
        Toggle(mca, "Expected", "Expected lines", () => vm.ShowExpectedLines, b => vm.ShowExpectedLines = b);
        Toggle(mca, "Cursor", "Cursor", () => vm.ShowInteractiveMarker, b => vm.ShowInteractiveMarker = b);
        mca.Items.Add(new Separator());
        Add(mca, new("Analysis", "Analysis pane", Do(ToggleBottomPane), Selected: () => !_isBottomPaneMinimized));

        Add(mca, new("SelectPeak", "Select peak", Do(() => SetPeakMode(SelectPeakButton.IsChecked != true)),
            () => vm.HasSpectrum ? null : "needs a spectrum", Selected: () => SelectPeakButton.IsChecked == true));
        var columns = Group(mca, "Columns");
        Add(columns, new("Compact", "Compact", Do(() => SetColumns(false)), Selected: () => !AnalysisColumns));
        Add(columns, new("Full", "Analysis", Do(() => SetColumns(true)), Selected: () => AnalysisColumns));

        Share(CompactDisplayButton, "Rois", "Fits", "Expected");
        Share(ColumnPresetButton, "Compact", "Full");
        void Share(Button button, params string[] ids)
        {
            var menu = (MenuFlyout)button.Flyout!;
            foreach (var id in ids)
            {
                var item = new MenuItem();
                Present(item, _commands[id]);
                menu.Items.Add(item);
            }
            menu.Opening += (_, _) => RefreshCommands();
        }

        Add(events, new("Projection", "Orthographic projection", Do(() => On3DProjectionToggleClicked(this, EventArgs.Empty)),
            Selected: () => EventDisplay3D.IsOrthographic));
        var cameras = Group(events, "Camera presets");
        foreach (string preset in new[] { "Isometric", "Top", "Bottom", "Side", "Front" })
            Add(cameras, new("Camera." + preset, preset, Do(() => On3DCameraPresetSelected(this, preset))));
        var particles = Group(events, "Particle filters");
        Toggle(particles, "Gamma", "Photons (gamma / X-ray)", () => vm.ShowGammas, b => vm.ShowGammas = b);
        Toggle(particles, "Electron", "Electrons", () => vm.ShowElectrons, b => vm.ShowElectrons = b);
        Toggle(particles, "Positron", "Positrons", () => vm.ShowPositrons, b => vm.ShowPositrons = b);
        Toggle(particles, "Alpha", "Alpha particles and recoil ions", () => vm.ShowAlphas, b => vm.ShowAlphas = b);
        Toggle(particles, "Hits", "Hit markers", () => vm.ShowHits, b => vm.ShowHits = b);
        Toggle(particles, "Origins", "Source points", () => vm.ShowSourcePoints, b => vm.ShowSourcePoints = b);
        Share(ParticleFilters, "Gamma", "Electron", "Positron", "Alpha", "Hits", "Origins");
        Toggle(events, "Interacting", "Interacting only", () => vm.FilterInteractingOnly, b => vm.FilterInteractingOnly = b);
        Toggle(events, "Shield", "Show environment", () => vm.ShowShieldEnclosure, b => vm.ShowShieldEnclosure = b);
        Add(events, new("ResetEventFilters", "Reset filters", Do(vm.ResetEventFilters)));
        Toggle(events, "EventDetails", "Event details", () => vm.EventDetailsOpen, b => vm.EventDetailsOpen = b);
        var style3D = Group(events, "Geometry style");
        EventDisplay3D.InitializeOpacityFromPreferences(
            GpuViewportPreference.SavedPreferences.ParticleTrackOpacityPercent,
            GpuViewportPreference.SavedPreferences.SurfaceFillOpacityPercent);
        ViewportDock3D.ConnectGeometryStyle(EventDisplay3D);
        foreach (var option in NativeGeometryStyles.Supported)
        {
            var style = option.Style;
            Add(style3D, new("Style3D." + style, option.Label,
                Do(() => EventDisplay3D.SetGeometryStyle(style)),
                () => !GpuViewportPreference.Requested ? "Compatibility mode"
                    : EventDisplay3D.PresentationState == Viewport3DPresentationState.WaitingForNativeGeometry ? "waiting for native geometry"
                    : EventDisplay3D.ActiveNativeScene is null ? "native geometry unavailable"
                    : null,
                Selected: () => GpuViewportPreference.Requested && EventDisplay3D.GeometryStyle == style));
        }
        style3D.SubmenuOpened += (_, _) => RefreshGeometryStyleMenu();
        EventDisplay3D.GpuStatusChanged += OnEventDisplay3DStatusChanged;
        EventDisplay3D.OpacityChanged += OnEventDisplay3DOpacityChanged;
        Closed += (_, _) =>
        {
            EventDisplay3D.GpuStatusChanged -= OnEventDisplay3DStatusChanged;
            EventDisplay3D.OpacityChanged -= OnEventDisplay3DOpacityChanged;
            FlushOpacityPreferencesSave();
        };
        events.Items.Add(new Separator());
        Add(events, new("Reset3D", "Reset view", Do(() => On3DResetClicked(this, EventArgs.Empty))));
        SchematicInspector.Connect(DetectorSchematic, vm, target =>
            _ = OpenSetupAtAsync(target.Section, SetupDestination.Section, target));
        ViewportDock2D.SchematicControls.IsVisible = true;
        foreach (var (target, label) in DetectorSchematicControl.FitOptions)
            Add(schematic, new("Fit2D." + target, label, Do(() => DetectorSchematic.Fit(target)),
                () => target == SchematicFit.Selected ? DetectorSchematic.FitUnavailable : null));
        var layers = Group(schematic, "Layers");
        foreach (var (layer, label) in DetectorSchematicControl.LayerOptions)
            Add(layers, new("Layer2D." + layer, label, Do(() => DetectorSchematic.ToggleLayer(layer)),
                Selected: () => DetectorSchematic.Shows(layer)));
        Share(ViewportDock2D.BtnFit, DetectorSchematicControl.FitOptions.Select(o => "Fit2D." + o.Target).ToArray());
        Share(ViewportDock2D.BtnLayers, DetectorSchematicControl.LayerOptions.Select(o => "Layer2D." + o.Layer).ToArray());
        Add(schematic, new("Parts2D", "Parts", Do(SchematicInspector.FocusParts)));
        schematic.Items.Add(new Separator());
        Toggle(schematic, "Vector2D", "Vector schematic", () => DetectorSchematic.UseVectorRenderer,
            b => VectorSchematicToggle.IsChecked = b);
        Toggle(schematic, "CompareMesh2D", "Compare with Geant4 mesh", () => MeshOverlay2D.IsEnabled,
            b => CompareMesh2DToggle.IsChecked = b);
        Add(schematic, new("SectionPlane2D", "Section plane…",
            Do(() => CompareMesh2DPlaneButton.Flyout?.ShowAt(CompareMesh2DPlaneButton))));
        Add(schematic, new("Reset2D", "Reset view", Do(() => On2DResetClicked(this, EventArgs.Empty))));

        Add(logs, new("Find", "Find in logs", Do(() => { LogSearch.Focus(); LogSearch.SelectAll(); }),
            Gesture: new(Key.F, KeyModifiers.Control)));
        Toggle(logs, "Wrap", "Wrap", () => _wrapLogs, SetLogWrap);
        Toggle(logs, "Follow", "Follow latest", () => _pausedLogs == null, SetLogFollow);
        Toggle(logs, "Console", "Fixed dark console", () => LogRows.Classes.Contains("console"), value =>
        {
            LogRows.Classes.Set("console", value);
            LogTextBox.Classes.Set("console", value);
            LogEmpty.Classes.Set("console", value);
        });
        InitializeLogs();

        ViewMenu.Items.Add(new Separator());
        var appearance = Group(ViewMenu, "Appearance");
        var app = Group(appearance, "Application");
        foreach (var mode in Enum.GetValues<AppAppearanceMode>())
            Add(app, new("Appearance." + mode, mode == AppAppearanceMode.FollowSpectrum ? "Follow spectrum" : mode.ToString(),
                Do(() => vm.AppearanceMode = mode), Selected: () => vm.AppearanceMode == mode));
        Add(appearance, new("SpectrumColors", "Spectrum colors…", Do(() => ShowPalette(true))));
        Add(appearance, new("GeometryColors", "Geometry colors…", Do(() => ShowPalette(false))));
        appearance.Items.Add(new Separator());
        Add(appearance, new("RendererPreferences", "Renderer preferences…", OpenRendererPreferencesAsync));
        Add(ViewMenu, new("Layout", "Restore layout", Do(RestoreLayout)));
    }

    private void RefreshViewMenu()
    {
        for (int i = 0; i < _workspaceMenus.Length; ++i)
            _workspaceMenus[i].IsVisible = i == MainTabControl.SelectedIndex;
        _detectorGroup.Header = _viewModel.SelectedDetectorPresetId == "custom" ? "Presets · Custom" : "Presets";
        // F5 means Trace in 3D. F6 only works on MCA.
        foreach (var (item, command) in _presenters)
            if (command.Id is "Run" or "Continuous")
                item.InputGesture = MainTabControl.SelectedIndex == 0 ? command.Gesture : null;
    }

    private void OnEventDisplay3DStatusChanged()
    {
        if (!_closed) RefreshGeometryStyleMenu();
    }

    private Avalonia.Threading.DispatcherTimer? _opacitySaveTimer;
    private bool _opacitySavePending;

    private void OnEventDisplay3DOpacityChanged()
    {
        if (_closed) return;
        _opacitySavePending = true;
        if (_opacitySaveTimer is null)
        {
            _opacitySaveTimer = new Avalonia.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            _opacitySaveTimer.Tick += (_, _) => FlushOpacityPreferencesSave();
        }
        _opacitySaveTimer.Stop();
        _opacitySaveTimer.Start();
    }

    private void FlushOpacityPreferencesSave()
    {
        _opacitySaveTimer?.Stop();
        if (!_opacitySavePending) return;
        _opacitySavePending = false;
        GpuViewportPreference.TrySaveOpacityPreferences(
            EventDisplay3D.ParticleTrackOpacityPercent,
            EventDisplay3D.SurfaceFillOpacityPercent,
            out _);
    }

    private void RefreshGeometryStyleMenu()
    {
        foreach (var (item, command) in _presenters)
        {
            if (!command.Id.StartsWith("Style3D.", StringComparison.Ordinal)) continue;
            string? reason = command.Unavailable?.Invoke();
            item.Header = reason == null ? command.Label : $"{command.Label} · {reason}";
            item.IsEnabled = reason == null;
            if (command.Selected != null) item.IsChecked = command.Selected();
        }
    }

    private void ShowPalette(bool spectrum)
    {
        // Reuse the same pickers, including ownership of custom color dialogs, from any tab.
        _palette ??= new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        if (spectrum)
        {
            _palette.Content = new SpectrumThemePickerControl { DataContext = _viewModel };
        }
        else
        {
            _geometryPalettePicker ??= new ColorThemePickerControl();
            _geometryPalettePicker.DataContext = _viewModel;
            _geometryPalettePicker.SetGeometryViewport(EventDisplay3D);
            _palette.Content = _geometryPalettePicker;
        }
        _palette.ShowAt(SetupButton);
    }

    private Flyout? _palette;
    private ColorThemePickerControl? _geometryPalettePicker;

    private void RestoreLayout()
    {
        _viewModel.EventDetailsOpen = false;
        RestoreBottomPane();
        McaPlotRow.Height = _savedPlotRowHeight = new GridLength(3, GridUnitType.Star);
        McaBottomRow.Height = _savedBottomRowHeight = new GridLength(2, GridUnitType.Star);
        ShellScroll.Offset = default;
    }

    private void AdaptWorkspace()
    {
        // A smaller work area still gets a reachable, scrollable workspace. At normal sizes
        // keep the tab content constrained so the plot, lists and splitters can measure it.
        var size = ShellScroll.Bounds.Size;
        int minimumWidth = MainTabControl.SelectedIndex == 1 && _viewModel.EventDetailsOpen ? 900 : 860;
        EventDetails.Width = Math.Clamp(size.Width - 590, 300, 380);
        var narrow = size.Width < minimumWidth;
        var compact = size.Width < 1060;
        var minimumHeight = size.Width < 1150 ? 660 : 620;
        var shortArea = size.Height < minimumHeight;
        ShellScroll.Margin = compact ? new Thickness(0, 44, 0, 0) : default;
        bool wrap = size.Width < 1150;
        Grid.SetColumn(CpuSelectorPanel, wrap ? 0 : 2);
        Grid.SetRow(CpuSelectorPanel, wrap ? 1 : 0);
        Grid.SetRow(McaWorkProgress, wrap ? 1 : 0);
        Grid.SetColumn(McaWorkProgress, wrap ? 1 : 3);
        Grid.SetColumnSpan(McaWorkProgress, wrap ? 3 : 1);
        ShellScroll.HorizontalScrollBarVisibility = narrow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        ShellScroll.VerticalScrollBarVisibility = shortArea ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        InlineOverlays.IsVisible = !compact;
        CompactDisplayButton.IsVisible = compact;
        IncrementEquivalent.IsVisible = !compact;
        RoiNote.Text = compact ? "σstat covers counting only." : "σstat covers counting only. Press Enter for normalization and overlap details.";
        TraceActionStatus.MaxWidth = compact ? 160 : 360;
        Grid.SetColumnSpan(TraceCommands, wrap ? 3 : 1);
        Grid.SetRow(TraceFeedback, wrap ? 1 : 0);
        Grid.SetColumn(TraceFeedback, wrap ? 0 : 1);
        Grid.SetColumnSpan(TraceFeedback, wrap ? 2 : 1);
        Grid.SetRow(TrajectoryStatusBadge, wrap ? 1 : 0);
        WorkspaceHost.Width = narrow ? minimumWidth : double.NaN;
        WorkspaceHost.Height = shortArea ? minimumHeight : double.NaN;
        CommittedTotals.IsVisible = size.Width >= 880;
    }
}
