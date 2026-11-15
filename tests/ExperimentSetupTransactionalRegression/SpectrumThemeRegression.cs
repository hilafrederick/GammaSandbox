using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using ScottPlot;
using ScottPlot.Avalonia;

namespace ExperimentSetupTransactionalRegression;

internal static class SpectrumThemeRegression
{
    private static readonly SpectrumThemePreset[] VisualCheckPresets =
    {
        SpectrumThemePreset.CleanWhite,
        SpectrumThemePreset.DarkObsidian,
        SpectrumThemePreset.DeepNavyBlueprint,
        SpectrumThemePreset.PureBlackClassic
    };

    internal static void Run()
    {
        string artifacts = Path.Combine(AppContext.BaseDirectory, "artifacts", "spectrum-themes");
        Directory.CreateDirectory(artifacts);

        VerifyPresetCompletenessCustomPromotionAndClone();
        VerifyContrastAcrossAllPresets();
        VerifyWorkingCopyIsolationAndCommit();
        VerifyPickerControlGroupedPresetsAndBindings();
        VerifyLiveWindowThemeSwitchingAndVisualExports(artifacts);

        Console.WriteLine($"SpectrumThemeRegression passed (artifacts saved to {artifacts}).");
    }

    private static void VerifyPresetCompletenessCustomPromotionAndClone()
    {
        var allPresets = Enum.GetValues<SpectrumThemePreset>();
        Require(allPresets.Length == SpectrumColorSettings.PresetOptions.Count,
            $"PresetOptions count ({SpectrumColorSettings.PresetOptions.Count}) must match enum count ({allPresets.Length})");

        var settings = new SpectrumColorSettings();
        Require(settings.Preset == SpectrumThemePreset.CleanWhite, "Default spectrum theme must be CleanWhite");
        Require(settings.SelectedPresetIndex == 0, "Default SelectedPresetIndex must be 0");

        // Verify dark vs light preset canvas classification
        var darkPresets = new[]
        {
            SpectrumThemePreset.DarkObsidian,
            SpectrumThemePreset.DeepNavyBlueprint,
            SpectrumThemePreset.PureBlackClassic,
            SpectrumThemePreset.CyberSlate,
            SpectrumThemePreset.ColorblindSafeDark
        };
        foreach (var preset in darkPresets)
        {
            settings.ApplyPreset(preset);
            Require(!settings.IsLightCanvas, $"{preset} must report IsLightCanvas == false");
            Require(!settings.IsLightFigure, $"{preset} must report IsLightFigure == false");
        }

        var lightPresets = new[]
        {
            SpectrumThemePreset.CleanWhite,
            SpectrumThemePreset.PaperJournal,
            SpectrumThemePreset.CoolLabSlate,
            SpectrumThemePreset.MonochromePrint,
            SpectrumThemePreset.ColorblindSafeLight
        };
        foreach (var preset in lightPresets)
        {
            settings.ApplyPreset(preset);
            Require(settings.IsLightCanvas, $"{preset} must report IsLightCanvas == true");
            Require(settings.IsLightFigure, $"{preset} must report IsLightFigure == true");
        }

        settings.ApplyPreset(SpectrumThemePreset.MonochromePrint);
        Require(settings.IsMonochrome, "MonochromePrint must set IsMonochrome == true");

        // Auto-promote to Custom on color / slider / toggle edits
        settings.ApplyPreset(SpectrumThemePreset.DeepNavyBlueprint);
        settings.BroadenedStrokeColorHex = "#F472B6";
        Require(settings.Preset == SpectrumThemePreset.Custom, "Editing BroadenedStrokeColorHex must promote Preset to Custom");

        settings.ApplyPreset(SpectrumThemePreset.DarkObsidian);
        settings.ShowGridlines = false;
        Require(settings.Preset == SpectrumThemePreset.Custom, "Toggling ShowGridlines must promote Preset to Custom");

        settings.ApplyPreset(SpectrumThemePreset.PaperJournal);
        settings.BroadenedLineWidth = 3.2;
        settings.OverlayMinContrast = 5.4;
        Require(settings.Preset == SpectrumThemePreset.Custom, "Adjusting sliders must promote Preset to Custom");

        // Clone preserves independent values, ResetToDefaults restores CleanWhite
        var cloned = settings.Clone();
        Require(cloned.Preset == SpectrumThemePreset.Custom, "Clone must retain Custom preset");
        Require(Math.Abs(cloned.BroadenedLineWidth - 3.2) < 0.01, "Clone must preserve custom BroadenedLineWidth");
        Require(Math.Abs(cloned.OverlayMinContrast - 5.4) < 0.01, "Clone must preserve custom OverlayMinContrast");

        cloned.FigureBackgroundColorHex = "#101820";
        Require(settings.FigureBackgroundColorHex != "#101820", "Mutating Clone must not affect original settings");

        settings.ResetToDefaults();
        Require(settings.Preset == SpectrumThemePreset.CleanWhite, "ResetToDefaults must restore CleanWhite");
        Require(settings.ShowGridlines, "ResetToDefaults must restore ShowGridlines = true");
    }

    private static void VerifyContrastAcrossAllPresets()
    {
        var sc = new SpectrumColorSettings();
        var sampleOverlayHexes = new[]
        {
            "#1E3A8A", // dark royal blue (fails on black/navy unless lifted)
            "#BAE6FD", // pale sky cyan (fails on white/paper unless darkened)
            "#059669", // emerald
            "#D97706", // amber
            "#7C3AED", // violet
            "#E11D48"  // crimson
        };

        foreach (var preset in Enum.GetValues<SpectrumThemePreset>())
        {
            if (preset == SpectrumThemePreset.Custom) continue;
            sc.ApplyPreset(preset);

            double axisTextContrast = SpectrumColorSettings.ContrastRatio(sc.AxisTextColor, sc.FigureBackgroundColor);
            Require(axisTextContrast >= 4.5,
                $"{preset}: AxisTextColor {sc.AxisTextColorHex} vs FigureBackground {sc.FigureBackgroundColorHex} contrast {axisTextContrast:F2}:1 < 4.5:1");

            double legendTextContrast = SpectrumColorSettings.ContrastRatio(sc.LegendTextColor, sc.LegendBackgroundColor);
            Require(legendTextContrast >= 4.5,
                $"{preset}: LegendTextColor {sc.LegendTextColorHex} vs LegendBg {sc.LegendBackgroundColorHex} contrast {legendTextContrast:F2}:1 < 4.5:1");

            double broadenedContrast = SpectrumColorSettings.ContrastRatio(sc.BroadenedStrokeColor, sc.DataBackgroundColor);
            Require(broadenedContrast >= 4.2,
                $"{preset}: BroadenedStroke {sc.BroadenedStrokeColorHex} vs DataBg {sc.DataBackgroundColorHex} contrast {broadenedContrast:F2}:1 < 4.2:1");

            double cursorContrast = SpectrumColorSettings.ContrastRatio(sc.CursorColor, sc.DataBackgroundColor);
            Require(cursorContrast >= 4.0,
                $"{preset}: CursorColor {sc.CursorColorHex} vs DataBg {sc.DataBackgroundColorHex} contrast {cursorContrast:F2}:1 < 4.0:1");

            var resolvedBadgeText = sc.EnsureContrast(sc.ExpectedBadgeTextColor, sc.ExpectedBadgeBackgroundColor, sc.OverlayMinContrast);
            double badgeContrast = SpectrumColorSettings.ContrastRatio(resolvedBadgeText, sc.ExpectedBadgeBackgroundColor);
            Require(badgeContrast >= sc.OverlayMinContrast - 0.1,
                $"{preset}: Expected badge contrast {badgeContrast:F2}:1 < {sc.OverlayMinContrast:F1}:1");

            foreach (var rawHex in sampleOverlayHexes)
            {
                var safeOverlay = sc.EnsureReadableAgainstData(Avalonia.Media.Color.Parse(rawHex));
                double overlayContrast = SpectrumColorSettings.ContrastRatio(safeOverlay, sc.DataBackgroundColor);
                Require(overlayContrast >= sc.OverlayMinContrast - 0.05,
                    $"{preset}: Adjusted overlay for {rawHex} has contrast {overlayContrast:F2}:1 < {sc.OverlayMinContrast:F1}:1 against {sc.DataBackgroundColorHex}");
            }
        }
    }

    private static void VerifyWorkingCopyIsolationAndCommit()
    {
        var liveVm = new MainViewModel();
        var mockSpectrum = BuildRichSyntheticSpectrum();
        SetCurrentSpectrum(liveVm, mockSpectrum);

        int themeEvents = 0;
        liveVm.SpectrumThemeChanged += () => themeEvents++;

        var working = liveVm.CreateConfigurationWorkingCopy();
        working.SpectrumColors.ApplyPreset(SpectrumThemePreset.DeepNavyBlueprint);
        working.SpectrumColors.BroadenedStrokeColorHex = "#38BDF8";

        Require(liveVm.SpectrumColors.Preset == SpectrumThemePreset.CleanWhite,
            "Mutating workingCopy.SpectrumColors must not affect liveVm.SpectrumColors");
        Require(ReferenceEquals(liveVm.CurrentSpectrum, mockSpectrum),
            "Appearance edits must never clear or replace CurrentSpectrum");

        liveVm.CommitConfigurationFromWorkingCopy(working);
        Require(liveVm.SpectrumColors.BroadenedStrokeColorHex == "#38BDF8",
            "Commit must apply workingCopy.SpectrumColors to liveVm");
        Require(themeEvents >= 1,
            "Commit must notify SpectrumThemeChanged so live spectrum plot refreshes immediately");
        Require(ReferenceEquals(liveVm.CurrentSpectrum, mockSpectrum),
            "Committing SpectrumColors must preserve CurrentSpectrum without requiring re-simulation");
    }

    private static void VerifyPickerControlGroupedPresetsAndBindings()
    {
        var vm = new MainViewModel();
        var picker = new SpectrumThemePickerControl { DataContext = vm };
        var combo = picker.FindControl<ComboBox>("PresetComboBox")
            ?? throw new InvalidOperationException("SpectrumThemePickerControl must define PresetComboBox");

        var headers = combo.Items
            .OfType<ComboBoxItem>()
            .Where(i => !i.IsEnabled)
            .Select(i => i.Content?.ToString())
            .ToList();
        Require(headers.Contains("LIGHT THEMES") && headers.Contains("DARK THEMES") && headers.Contains("CUSTOM"),
            $"PresetComboBox must group items under Light / Dark / Custom headers; found [{string.Join(", ", headers)}]");

        var presetItems = combo.Items
            .OfType<ComboBoxItem>()
            .Where(i => i.Tag is SpectrumThemePreset)
            .ToList();
        Require(presetItems.Count == Enum.GetValues<SpectrumThemePreset>().Length,
            "Every SpectrumThemePreset must appear as a selectable item in PresetComboBox");

        // Selecting a ComboBoxItem updates ViewModel.SpectrumColors.Preset
        var navyItem = presetItems.First(i => (SpectrumThemePreset)i.Tag! == SpectrumThemePreset.DeepNavyBlueprint);
        combo.SelectedItem = navyItem;
        Require(vm.SpectrumColors.Preset == SpectrumThemePreset.DeepNavyBlueprint,
            "Selecting DeepNavyBlueprint in PresetComboBox must update vm.SpectrumColors.Preset");

        // Promoting to Custom via VM syncs PresetComboBox selection back to Custom
        vm.SpectrumColors.CursorColorHex = "#FACC15";
        Require(combo.SelectedItem is ComboBoxItem sel && sel.Tag is SpectrumThemePreset.Custom,
            "Promoting SpectrumColors to Custom must sync PresetComboBox back to Custom Palette");
    }

    private static void VerifyLiveWindowThemeSwitchingAndVisualExports(string artifacts)
    {
        var window = new MainWindow();
        var vm = window.DataContext as MainViewModel
            ?? throw new InvalidOperationException("MainWindow DataContext must be MainViewModel");

        var plotContainer = window.FindControl<Grid>("McaPlotContainer")
            ?? throw new InvalidOperationException("Tab 1 must define McaPlotContainer");
        var plotSurface = window.FindControl<Grid>("McaPlotSurface")
            ?? throw new InvalidOperationException("Tab 1 must define McaPlotSurface");
        var toolbar = window.FindControl<Border>("McaPlotToolbar")
            ?? throw new InvalidOperationException("Tab 1 must define McaPlotToolbar");
        var themeBtn = window.FindControl<Button>("BtnSpectrumThemeColors")
            ?? throw new InvalidOperationException("Tab 1 toolbar must include BtnSpectrumThemeColors");
        var cursorReadout = window.FindControl<Border>("McaCursorReadout")
            ?? throw new InvalidOperationException("Tab 1 must define McaCursorReadout");
        var plotControl = window.FindControl<AvaPlot>("PlotControl")
            ?? throw new InvalidOperationException("Tab 1 must define PlotControl");

        Require(themeBtn.Flyout is Flyout fly && fly.Placement == PlacementMode.BottomEdgeAlignedRight && fly.Content is SpectrumThemePickerControl,
            "BtnSpectrumThemeColors must host SpectrumThemePickerControl in a BottomEdgeAlignedRight Flyout");

        // Seed realistic active spectrum, ROIs with Gaussian fit params, Expected Lines, and Marker
        SeedActiveSpectrumScene(vm);
        Dispatcher.UIThread.RunJobs();

        // Trigger initial spectrum render if CurrentSpectrum reflection bypassed event
        window.ApplySpectrumThemeNow();
        typeof(MainWindow).GetMethod("RenderSpectrum", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
        Dispatcher.UIThread.RunJobs();

        var initialSpectrumRef = vm.CurrentSpectrum;
        int initialRoiCount = vm.Rois.Count;
        Require(initialSpectrumRef != null && initialRoiCount >= 3,
            $"Expected rich synthetic scene with >= 3 ROIs, got {initialRoiCount}");

        // Zoom X axis intentionally to verify live theme switching NEVER resets user zoom or clears data
        lock (plotControl.Plot.Sync)
        {
            plotControl.Plot.Axes.SetLimitsX(350, 1550);
        }

        foreach (var preset in Enum.GetValues<SpectrumThemePreset>())
        {
            if (preset == SpectrumThemePreset.Custom) continue;

            vm.SpectrumColors.ApplyPreset(preset);
            Dispatcher.UIThread.RunJobs();

            // 1. Live spectrum, ROIs, and user X zoom must be completely preserved
            Require(ReferenceEquals(vm.CurrentSpectrum, initialSpectrumRef),
                $"{preset}: Switching theme must not clear CurrentSpectrum");
            Require(vm.Rois.Count == initialRoiCount,
                $"{preset}: Switching theme must preserve all ROIs");

            var limits = plotControl.Plot.Axes.GetLimits();
            Require(Math.Abs(limits.Left - 350) < 5.0 && Math.Abs(limits.Right - 1550) < 5.0,
                $"{preset}: Switching theme must preserve user zoom limits [350..1550], got [{limits.Left:F1}..{limits.Right:F1}]");

            // 2. ScottPlot internal figure, data canvas, axis & legend colors match preset
            var figSc = SpectrumColorSettings.ToScottPlot(vm.SpectrumColors.FigureBackgroundColor);
            var dataSc = SpectrumColorSettings.ToScottPlot(vm.SpectrumColors.DataBackgroundColor);
            Require(plotControl.Plot.FigureBackground.Color == figSc,
                $"{preset}: Plot.FigureBackground.Color did not update to {vm.SpectrumColors.FigureBackgroundColorHex}");
            Require(plotControl.Plot.DataBackground.Color == dataSc,
                $"{preset}: Plot.DataBackground.Color did not update to {vm.SpectrumColors.DataBackgroundColorHex}");
            Require(plotControl.Plot.Grid.IsVisible == vm.SpectrumColors.ShowGridlines,
                $"{preset}: Plot.Grid.IsVisible must match SpectrumColors.ShowGridlines");

            var legendBgAv = ToAvalonia(plotControl.Plot.Legend.BackgroundColor);
            var legendFgAv = ToAvalonia(plotControl.Plot.Legend.FontColor
                ?? throw new InvalidOperationException($"{preset}: Legend.FontColor must be set"));
            Require(SpectrumColorSettings.ContrastRatio(legendFgAv, legendBgAv) >= 4.5,
                $"{preset}: Live Legend font vs background contrast below 4.5:1");

            // 3. Surrounding Avalonia UI chrome (McaPlotSurface, McaPlotToolbar, McaCursorReadout) adapts cleanly
            var surfaceBrush = plotSurface.Background as SolidColorBrush
                ?? throw new InvalidOperationException("McaPlotSurface.Background must be SolidColorBrush");
            Require(surfaceBrush.Color == vm.SpectrumColors.FigureBackgroundColor,
                $"{preset}: McaPlotSurface.Background must match FigureBackgroundColor");

            var toolbarSurface = GetToolbarResourceColor(toolbar, "McaToolbarSurfaceBrush");
            var toolbarFg = GetToolbarResourceColor(toolbar, "McaToolbarForegroundBrush");
            Require(SpectrumColorSettings.ContrastRatio(toolbarFg, MakeOpaque(toolbarSurface, surfaceBrush.Color)) >= 4.5,
                $"{preset}: McaPlotToolbar text contrast must be >= 4.5:1 over pill surface");

            if (!vm.SpectrumColors.IsLightFigure)
            {
                Require(!SpectrumColorSettings.IsLightColor(toolbarSurface),
                    $"{preset}: McaPlotToolbar must NOT remain light/white on dark theme");
                var cursorBg = (cursorReadout.Background as SolidColorBrush)?.Color ?? Avalonia.Media.Colors.White;
                Require(!SpectrumColorSettings.IsLightColor(cursorBg),
                    $"{preset}: McaCursorReadout must NOT remain blinding white pill on dark theme ({cursorBg})");
            }

            var cursorTitleFg = (window.FindControl<TextBlock>("CursorTitleLabel")!.Foreground as SolidColorBrush)!.Color;
            var cursorActualBg = (cursorReadout.Background as SolidColorBrush)!.Color;
            Require(SpectrumColorSettings.ContrastRatio(cursorTitleFg, cursorActualBg) >= 4.5,
                $"{preset}: McaCursorReadout text contrast below 4.5:1");
        }

        // Verify custom live override + grid toggle works live without clearing spectrum
        vm.SpectrumColors.ApplyPreset(SpectrumThemePreset.PureBlackClassic);
        vm.SpectrumColors.BroadenedStrokeColorHex = "#FB7185";
        vm.SpectrumColors.ShowGridlines = false;
        vm.SpectrumColors.BroadenedLineWidth = 2.6;
        Dispatcher.UIThread.RunJobs();
        Require(vm.SpectrumColors.Preset == SpectrumThemePreset.Custom, "Custom live tweak must set Preset=Custom");
        Require(!plotControl.Plot.Grid.IsVisible, "ShowGridlines=false must apply live to Plot.Grid.IsVisible");
        Require(ReferenceEquals(vm.CurrentSpectrum, initialSpectrumRef), "Custom live tweak must keep CurrentSpectrum");

        // Restore full spectrum energy range before exporting visual verification PNGs
        lock (plotControl.Plot.Sync)
        {
            plotControl.Plot.Axes.SetLimitsX(0, 2048);
        }

        foreach (var preset in VisualCheckPresets)
        {
            vm.SpectrumColors.ApplyPreset(preset);
            Dispatcher.UIThread.RunJobs();

            string plotPng = Path.Combine(artifacts, $"spectrum_plot_{preset}.png");
            lock (plotControl.Plot.Sync)
            {
                MainWindow.ApplySpectrumPlotThemeCore(plotControl.Plot, vm.SpectrumColors);
                plotControl.Plot.SavePng(plotPng, 1280, 720);
            }
            Require(File.Exists(plotPng) && new FileInfo(plotPng).Length > 10_000,
                $"{preset}: SavePng export {plotPng} must produce non-empty image");

            string uiPng = Path.Combine(artifacts, $"spectrum_container_{preset}.png");
            RenderControlSnapshot(plotContainer, new Size(1220, 620), uiPng);
            Require(File.Exists(uiPng) && new FileInfo(uiPng).Length > 10_000,
                $"{preset}: Composite UI snapshot {uiPng} must produce non-empty image");
        }
    }

    private static void SeedActiveSpectrumScene(MainViewModel vm)
    {
        var mockSpectrum = BuildRichSyntheticSpectrum();
        SetCurrentSpectrum(vm, mockSpectrum);

        vm.ShowBroadenedSpectrum = true;
        vm.ShowRawOverlay = true;
        vm.ShowRoiWindows = true;
        vm.ShowGaussianFits = true;
        vm.ShowExpectedLines = true;
        vm.ShowInteractiveMarker = true;

        vm.Rois.Clear();
        vm.Rois.Add(new RoiRecord
        {
            Id = 1,
            Label = "Cs-137 661.7 keV",
            LowerChannel = 320,
            UpperChannel = 342,
            LowerEnergyKeV = 640.0,
            UpperEnergyKeV = 684.0,
            LeftBackgroundStartChannel = 310,
            LeftBackgroundEndChannel = 317,
            RightBackgroundStartChannel = 345,
            RightBackgroundEndChannel = 352,
            LibraryLineEnergies = new[] { 661.657 },
            DetectedLibraryEnergies = new[] { 661.657 },
            HasDetectedPeak = true,
            LeftBaselineCounts = 620,
            RightBaselineCounts = 410,
            NetCounts = 84210,
            CentroidEnergyKeV = 661.66,
            FitAmplitude = 5400,
            FitMeanEnergyKeV = 661.66,
            FitSigmaKeV = 6.2,
            ColorHex = "#1E40AF" // Intentionally deep dark blue to verify automatic contrast elevation on dark/black/navy
        });
        vm.Rois.Add(new RoiRecord
        {
            Id = 2,
            Label = "Co-60 1173.2 keV",
            LowerChannel = 574,
            UpperChannel = 598,
            LowerEnergyKeV = 1148.0,
            UpperEnergyKeV = 1196.0,
            LeftBackgroundStartChannel = 564,
            LeftBackgroundEndChannel = 571,
            RightBackgroundStartChannel = 601,
            RightBackgroundEndChannel = 608,
            LibraryLineEnergies = new[] { 1173.228 },
            DetectedLibraryEnergies = new[] { 1173.228 },
            HasDetectedPeak = true,
            LeftBaselineCounts = 240,
            RightBaselineCounts = 175,
            NetCounts = 41650,
            CentroidEnergyKeV = 1173.23,
            FitAmplitude = 2850,
            FitMeanEnergyKeV = 1173.23,
            FitSigmaKeV = 7.4,
            ColorHex = "#059669"
        });
        vm.Rois.Add(new RoiRecord
        {
            Id = 3,
            Label = "Co-60 1332.5 keV",
            LowerChannel = 652,
            UpperChannel = 680,
            LowerEnergyKeV = 1304.0,
            UpperEnergyKeV = 1360.0,
            LeftBackgroundStartChannel = 642,
            LeftBackgroundEndChannel = 649,
            RightBackgroundStartChannel = 683,
            RightBackgroundEndChannel = 690,
            LibraryLineEnergies = new[] { 1332.492 },
            DetectedLibraryEnergies = new[] { 1332.492 },
            HasDetectedPeak = true,
            LeftBaselineCounts = 120,
            RightBaselineCounts = 85,
            NetCounts = 38920,
            CentroidEnergyKeV = 1332.49,
            FitAmplitude = 2620,
            FitMeanEnergyKeV = 1332.49,
            FitSigmaKeV = 7.8,
            ColorHex = "#D97706"
        });

        vm.ExpectedEmissionLines.Clear();
        vm.ExpectedEmissionLines.Add(new ExpectedEmissionLineItem
        {
            Id = 101,
            NuclideId = "Ba-137m",
            EnergyKeV = 32.19,
            Label = "Ba K-XRay",
            TransitionType = "X-Ray",
            YieldPercent = 5.6
        });
        var annihilation = new ExpectedEmissionLineItem
        {
            Id = 102,
            NuclideId = "Na-22",
            EnergyKeV = 511.00,
            Label = "511 keV Annihilation",
            TransitionType = "Annihilation",
            YieldPercent = 180.0
        };
        vm.ExpectedEmissionLines.Add(annihilation);
        vm.ExpectedEmissionLines.Add(new ExpectedEmissionLineItem
        {
            Id = 103,
            NuclideId = "Cs-137",
            EnergyKeV = 661.66,
            Label = "Cs-137 Photopeak",
            TransitionType = "Photopeak",
            YieldPercent = 85.1
        });
        vm.ExpectedEmissionLines.Add(new ExpectedEmissionLineItem
        {
            Id = 104,
            NuclideId = "Co-60",
            EnergyKeV = 1173.23,
            Label = "Co-60 Peak 1",
            TransitionType = "Photopeak",
            YieldPercent = 99.85
        });
        vm.ExpectedEmissionLines.Add(new ExpectedEmissionLineItem
        {
            Id = 105,
            NuclideId = "Co-60",
            EnergyKeV = 1332.49,
            Label = "Co-60 Peak 2",
            TransitionType = "Photopeak",
            YieldPercent = 99.98
        });
        vm.SelectedExpectedLine = annihilation;
        vm.SetMarkerChannel(331);
    }

    private static McaSpectrum BuildRichSyntheticSpectrum()
    {
        const int channels = 1024;
        const double maxEnergyKeV = 2048.0; // 2.0 keV / channel
        var raw = new long[channels];
        var smeared = new long[channels];

        for (int ch = 0; ch < channels; ch++)
        {
            double e = ch * 2.0;
            double compton = e < 478.0 ? 850.0 * Math.Exp(-e / 750.0) : e < 1120.0 ? 360.0 * Math.Exp(-(e - 450.0) / 700.0) : 90.0 * Math.Exp(-(e - 1100.0) / 500.0);
            double g662 = 5400.0 * Math.Exp(-0.5 * Math.Pow((e - 661.66) / 6.2, 2));
            double g1173 = 2850.0 * Math.Exp(-0.5 * Math.Pow((e - 1173.23) / 7.4, 2));
            double g1332 = 2620.0 * Math.Exp(-0.5 * Math.Pow((e - 1332.49) / 7.8, 2));
            smeared[ch] = (long)Math.Round(compton + g662 + g1173 + g1332);

            double rawDelta = (Math.Abs(e - 661.66) < 2.1 ? 36000 : 0)
                            + (Math.Abs(e - 1173.23) < 2.1 ? 21000 : 0)
                            + (Math.Abs(e - 1332.49) < 2.1 ? 19500 : 0)
                            + compton * 0.85;
            raw[ch] = (long)Math.Round(rawDelta);
        }

        return new McaSpectrum(new SimulationResult
        {
            Metadata = new SpectrumMetadata
            {
                Channels = channels,
                MaxEnergyKeV = maxEnergyKeV,
                TotalEvents = 500_000,
                ElapsedSeconds = 12.5,
                Source = "Cs-137 + Co-60",
                Detector = "Coaxial HPGe"
            },
            EdepRaw = raw,
            EdepSmeared = smeared
        }, 0.001, 0.002, 0);
    }

    private static void SetCurrentSpectrum(MainViewModel vm, McaSpectrum spectrum)
    {
        typeof(MainViewModel)
            .GetProperty(nameof(MainViewModel.CurrentSpectrum))!
            .SetValue(vm, spectrum);
    }

    private static Avalonia.Media.Color GetToolbarResourceColor(Border toolbar, string key)
    {
        Require(toolbar.Resources.TryGetValue(key, out var val) && val is SolidColorBrush brush,
            $"Toolbar resource {key} must be a SolidColorBrush");
        return ((SolidColorBrush)val!).Color;
    }

    private static Avalonia.Media.Color MakeOpaque(Avalonia.Media.Color fg, Avalonia.Media.Color bg)
    {
        double a = fg.A / 255.0;
        return Avalonia.Media.Color.FromRgb(
            (byte)Math.Round(fg.R * a + bg.R * (1.0 - a)),
            (byte)Math.Round(fg.G * a + bg.G * (1.0 - a)),
            (byte)Math.Round(fg.B * a + bg.B * (1.0 - a)));
    }

    private static Avalonia.Media.Color ToAvalonia(ScottPlot.Color c) =>
        Avalonia.Media.Color.FromArgb(c.Alpha, c.Red, c.Green, c.Blue);

    private static void RenderControlSnapshot(Control control, Size size, string outputPng)
    {
        control.Measure(size);
        control.Arrange(new Rect(size));
        control.UpdateLayout();

        var pixelSize = new Avalonia.PixelSize((int)size.Width, (int)size.Height);
        using var rtb = new RenderTargetBitmap(pixelSize, new Vector(96, 96));
        rtb.Render(control);
        rtb.Save(outputPng);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"[SpectrumThemeRegression] {message}");
        }
    }
}
