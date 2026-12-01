using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
        SpectrumThemePreset.StudioIndigo,
        SpectrumThemePreset.ColorblindSafeLight,
        SpectrumThemePreset.PaperJournal,
        SpectrumThemePreset.CoolLabSlate,
        SpectrumThemePreset.DarkObsidian,
        SpectrumThemePreset.DeepNavyBlueprint,
        SpectrumThemePreset.PureBlackClassic,
        SpectrumThemePreset.SolidMcaLight,
        SpectrumThemePreset.SolidMcaNavy,
        SpectrumThemePreset.ClassicNimCrtGreen,
        SpectrumThemePreset.ClassicNimCrtAmber,
        SpectrumThemePreset.CleanOutlineTechnical
    };

    internal static void Run()
    {
        string artifacts = Path.Combine(AppContext.BaseDirectory, "artifacts", "spectrum-themes");
        Directory.CreateDirectory(artifacts);

        VerifyPresetCompletenessCustomPromotionAndClone();
        VerifyContrastAcrossAllPresets();
        VerifyWorkingCopyIsolationAndCommit();
        VerifyPickerControlGroupedPresetsAndBindings();
        VerifySwatchColorPickerAndOwnerResolution();
        VerifyLiveWindowThemeSwitchingAndVisualExports(artifacts);
        VerifyAppWindowThemeCoordinationAndVisualExports(artifacts);

        Console.WriteLine($"SpectrumThemeRegression passed (artifacts saved to {artifacts}).");
    }

    private static void VerifyPresetCompletenessCustomPromotionAndClone()
    {
        var allPresets = Enum.GetValues<SpectrumThemePreset>();
        Require(allPresets.Length == SpectrumColorSettings.PresetOptions.Count,
            $"PresetOptions count ({SpectrumColorSettings.PresetOptions.Count}) must match enum count ({allPresets.Length})");

        // Verify legacy preset enum IDs 0..10 remain stable when new presets are appended
        Require((int)SpectrumThemePreset.CleanWhite == 0, "CleanWhite enum index must remain 0");
        Require((int)SpectrumThemePreset.Custom == 10, "Custom enum index must remain 10");

        var settings = new SpectrumColorSettings();
        Require(settings.Preset == SpectrumThemePreset.StudioIndigo, "Default spectrum theme must be StudioIndigo (Modern Light)");
        Require(settings.SelectedPresetIndex == (int)SpectrumThemePreset.StudioIndigo, "Default SelectedPresetIndex must match StudioIndigo");
        Require(Math.Abs(settings.BroadenedLineWidth - 1.8) < 0.001, "StudioIndigo must start with a 1.8 px broadened stroke");

        // Verify dark vs light preset canvas classification
        var darkPresets = new[]
        {
            SpectrumThemePreset.DarkObsidian,
            SpectrumThemePreset.DeepNavyBlueprint,
            SpectrumThemePreset.PureBlackClassic,
            SpectrumThemePreset.CyberSlate,
            SpectrumThemePreset.ColorblindSafeDark,
            SpectrumThemePreset.SolidMcaNavy,
            SpectrumThemePreset.ClassicNimCrtGreen,
            SpectrumThemePreset.ClassicNimCrtAmber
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
            SpectrumThemePreset.ColorblindSafeLight,
            SpectrumThemePreset.CleanOutlineTechnical,
            SpectrumThemePreset.SolidMcaLight,
            SpectrumThemePreset.StudioIndigo
        };
        foreach (var preset in lightPresets)
        {
            settings.ApplyPreset(preset);
            Require(settings.IsLightCanvas, $"{preset} must report IsLightCanvas == true");
            Require(settings.IsLightFigure, $"{preset} must report IsLightFigure == true");
        }

        settings.ApplyPreset(SpectrumThemePreset.MonochromePrint);
        Require(settings.IsMonochrome, "MonochromePrint must set IsMonochrome == true");

        // Verify solid-fill MCA & CRT / borderless / outline-only preset defaults
        settings.ApplyPreset(SpectrumThemePreset.SolidMcaLight);
        Require(settings.IsLightCanvas && settings.IsLightFigure, "SolidMcaLight must use light canvas and figure backgrounds");
        Require(Math.Abs(settings.BroadenedFillOpacity - 1.0) < 0.001, "SolidMcaLight must use 100% solid fill (1.0)");
        Require(Math.Abs(settings.BroadenedLineWidth - 0.0) < 0.001, "SolidMcaLight must use 0.0 px borderless outline");
        Require(settings.UseUniformRoiColor, "SolidMcaLight must enable UseUniformRoiColor");
        Require(SpectrumColorSettings.ContrastRatio(settings.RoiPeakColor, settings.DataBackgroundColor) >= 4.5,
            "SolidMcaLight RoiPeakColor must achieve >= 4.5:1 contrast against white DataBackgroundColor");

        settings.ApplyPreset(SpectrumThemePreset.SolidMcaNavy);
        Require(Math.Abs(settings.BroadenedFillOpacity - 1.0) < 0.001, "SolidMcaNavy must use 100% solid fill (1.0)");
        Require(Math.Abs(settings.BroadenedLineWidth - 0.0) < 0.001, "SolidMcaNavy must use 0.0 px borderless outline");
        Require(settings.UseUniformRoiColor, "SolidMcaNavy must enable UseUniformRoiColor");
        Require(settings.RoiPeakColorHex == "#FF3344", "SolidMcaNavy must set vibrant red RoiPeakColorHex #FF3344");
        Require(SpectrumColorSettings.ContrastRatio(settings.RoiPeakColor, settings.DataBackgroundColor) >= 4.5,
            "SolidMcaNavy RoiPeakColor must achieve >= 4.5:1 contrast against navy DataBackgroundColor");

        settings.ApplyPreset(SpectrumThemePreset.ClassicNimCrtGreen);
        Require(settings.DataBackgroundColorHex == "#000000", "ClassicNimCrtGreen must use pure black data canvas");
        Require(Math.Abs(settings.BroadenedFillOpacity - 1.0) < 0.001, "ClassicNimCrtGreen must use 100% solid fill");
        Require(Math.Abs(settings.BroadenedLineWidth - 0.0) < 0.001, "ClassicNimCrtGreen must use 0.0 px borderless outline");
        Require(settings.UseUniformRoiColor, "ClassicNimCrtGreen must enable UseUniformRoiColor");

        settings.ApplyPreset(SpectrumThemePreset.ClassicNimCrtAmber);
        Require(settings.DataBackgroundColorHex == "#000000", "ClassicNimCrtAmber must use pure black data canvas");
        Require(Math.Abs(settings.BroadenedFillOpacity - 1.0) < 0.001, "ClassicNimCrtAmber must use 100% solid fill");
        Require(Math.Abs(settings.BroadenedLineWidth - 0.0) < 0.001, "ClassicNimCrtAmber must use 0.0 px borderless outline");
        Require(settings.UseUniformRoiColor, "ClassicNimCrtAmber must enable UseUniformRoiColor");

        settings.ApplyPreset(SpectrumThemePreset.CleanOutlineTechnical);
        Require(Math.Abs(settings.BroadenedFillOpacity - 0.0) < 0.001, "CleanOutlineTechnical must use 0% fill opacity");
        Require(settings.BroadenedLineWidth >= 1.5, "CleanOutlineTechnical must use crisp visible outline");

        settings.ApplyPreset(SpectrumThemePreset.CleanWhite);
        Require(Math.Abs(settings.BroadenedLineWidth - 1.0) < 0.001, "CleanWhite must use a 1.0 px broadened stroke");

        // Verify extended slider bounds (0.0..1.0 fill opacity, 0.0..5.0 line width)
        settings.ApplyPreset(SpectrumThemePreset.CleanWhite);
        settings.BroadenedFillOpacity = 1.0;
        Require(Math.Abs(settings.BroadenedFillOpacity - 1.0) < 0.001, "BroadenedFillOpacity must allow up to 1.0 (100% opaque)");
        settings.BroadenedLineWidth = 0.0;
        Require(Math.Abs(settings.BroadenedLineWidth - 0.0) < 0.001, "BroadenedLineWidth must allow down to 0.0 px");

        // Auto-promote to Custom on color / slider / toggle edits (including new uniform ROI controls)
        settings.ApplyPreset(SpectrumThemePreset.DeepNavyBlueprint);
        settings.BroadenedStrokeColorHex = "#F472B6";
        Require(settings.Preset == SpectrumThemePreset.Custom, "Editing BroadenedStrokeColorHex must promote Preset to Custom");

        settings.ApplyPreset(SpectrumThemePreset.DarkObsidian);
        settings.ShowGridlines = true;
        Require(settings.Preset == SpectrumThemePreset.Custom, "Toggling ShowGridlines must promote Preset to Custom");

        settings.ApplyPreset(SpectrumThemePreset.DeepNavyBlueprint);
        settings.UseUniformRoiColor = true;
        Require(settings.Preset == SpectrumThemePreset.Custom, "Toggling UseUniformRoiColor must promote Preset to Custom");
        settings.ApplyPreset(SpectrumThemePreset.DeepNavyBlueprint);
        settings.RoiPeakColorHex = "#FF2255";
        Require(settings.Preset == SpectrumThemePreset.Custom, "Editing RoiPeakColorHex must promote Preset to Custom");

        settings.ApplyPreset(SpectrumThemePreset.PaperJournal);
        settings.BroadenedLineWidth = 3.2;
        settings.BroadenedFillOpacity = 0.85;
        settings.OverlayMinContrast = 5.4;
        settings.UseUniformRoiColor = true;
        settings.RoiPeakColorHex = "#E11D48";
        Require(settings.Preset == SpectrumThemePreset.Custom, "Adjusting sliders must promote Preset to Custom");

        // Clone preserves independent values, ResetToDefaults restores CleanWhite
        var cloned = settings.Clone();
        Require(cloned.Preset == SpectrumThemePreset.Custom, "Clone must retain Custom preset");
        Require(Math.Abs(cloned.BroadenedLineWidth - 3.2) < 0.01, "Clone must preserve custom BroadenedLineWidth");
        Require(Math.Abs(cloned.BroadenedFillOpacity - 0.85) < 0.01, "Clone must preserve custom BroadenedFillOpacity");
        Require(Math.Abs(cloned.OverlayMinContrast - 5.4) < 0.01, "Clone must preserve custom OverlayMinContrast");
        Require(cloned.UseUniformRoiColor, "Clone must preserve UseUniformRoiColor");
        Require(cloned.RoiPeakColorHex == "#E11D48", "Clone must preserve RoiPeakColorHex");

        cloned.FigureBackgroundColorHex = "#101820";
        Require(settings.FigureBackgroundColorHex != "#101820", "Mutating Clone must not affect original settings");

        settings.ResetToDefaults();
        Require(settings.Preset == SpectrumThemePreset.StudioIndigo, "ResetToDefaults must restore StudioIndigo (Modern Light)");
        Require(Math.Abs(settings.BroadenedLineWidth - 1.8) < 0.001, "ResetToDefaults must restore the 1.8 px broadened stroke");
        Require(!settings.ShowGridlines, "ResetToDefaults must restore ShowGridlines = false");
        Require(!settings.UseUniformRoiColor, "ResetToDefaults must restore UseUniformRoiColor = false");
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

        Require(liveVm.SpectrumColors.Preset == SpectrumThemePreset.StudioIndigo,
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
        Require(combo.SelectedItem is ComboBoxItem initItem
                && initItem.Tag is SpectrumThemePreset.StudioIndigo
                && Equals(initItem.Content, "Modern Light (Indigo / Teal)"),
            $"Initial PresetComboBox selection must be 'Modern Light (Indigo / Teal)', got {combo.SelectedItem}");

        // Selecting a ComboBoxItem updates ViewModel.SpectrumColors.Preset
        var navyItem = presetItems.First(i => (SpectrumThemePreset)i.Tag! == SpectrumThemePreset.DeepNavyBlueprint);
        combo.SelectedItem = navyItem;
        Require(vm.SpectrumColors.Preset == SpectrumThemePreset.DeepNavyBlueprint,
            "Selecting DeepNavyBlueprint in PresetComboBox must update vm.SpectrumColors.Preset");

        // Promoting to Custom via VM syncs PresetComboBox selection back to Custom
        vm.SpectrumColors.CursorColorHex = "#FACC15";
        Require(combo.SelectedItem is ComboBoxItem sel && sel.Tag is SpectrumThemePreset.Custom,
            "Promoting SpectrumColors to Custom must sync PresetComboBox back to Custom Palette");

        Require(headers.Contains("SOLID-FILL MCA & CRT"),
            $"PresetComboBox must include Solid-Fill MCA & CRT header; found [{string.Join(", ", headers)}]");
        Require(presetItems.Any(i => (SpectrumThemePreset)i.Tag! == SpectrumThemePreset.SolidMcaLight),
            "PresetComboBox must include SolidMcaLight");
        Require(SpectrumColorSettings.PresetOptions.All(opt => !opt.Contains("Commercial", StringComparison.OrdinalIgnoreCase)),
            "PresetOptions must not contain 'Commercial' branding wording");
        Require(headers.All(h => h == null || !h.Contains("Commercial", StringComparison.OrdinalIgnoreCase)),
            "PresetComboBox group headers must not contain 'Commercial' branding wording");
    }

    private static void VerifySwatchColorPickerAndOwnerResolution()
    {
        var window = new MainWindow
        {
            ShowActivated = false,
            ShowInTaskbar = false,
            SystemDecorations = SystemDecorations.None,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = new PixelPoint(-32000, -32000),
            Width = 960,
            Height = 640
        };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var vm = (MainViewModel)window.DataContext!;
            var themeBtn = window.FindControl<Button>("BtnSpectrumThemeColors")!;
            var flyout = (Flyout)themeBtn.Flyout!;
            var picker = (SpectrumThemePickerControl)flyout.Content!;

            flyout.ShowAt(themeBtn);
            Dispatcher.UIThread.RunJobs();

            // Inside a Flyout, TopLevel is PopupRoot (NOT Window), yet ResolveOwnerWindow must find MainWindow.
            var topLevel = TopLevel.GetTopLevel(picker);
            Require(topLevel != null && topLevel is not Window,
                $"Inside a Flyout, TopLevel.GetTopLevel must be PopupRoot, got {topLevel?.GetType().Name}");
            Require(ReferenceEquals(picker.ResolveOwnerWindow(), window),
                "ResolveOwnerWindow must fall back to MainWindow when hosted in a Flyout PopupRoot");

            static Button FindSwatchButton(SpectrumThemePickerControl control, string propertyName)
            {
                return control.GetVisualDescendants()
                    .OfType<Button>()
                    .FirstOrDefault(b => b.Tag is string t && t.StartsWith(propertyName + "|", StringComparison.Ordinal))
                    ?? throw new InvalidOperationException($"Missing swatch button for {propertyName}");
            }

            static void SelectTab(SpectrumThemePickerControl control, int tabIndex)
            {
                var tabs = control.GetVisualDescendants().OfType<TabControl>().FirstOrDefault()
                    ?? throw new InvalidOperationException("SpectrumThemePickerControl must contain a TabControl");
                tabs.SelectedIndex = tabIndex;
                control.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
            }

            // Tab 0 ("Canvas & Axes") swatch button is present immediately when Flyout opens.
            _ = FindSwatchButton(picker, nameof(SpectrumColorSettings.FigureBackgroundColorHex));

            // 1. Preset -> Switch to Tab 1 ("Series & Overlays") -> Swatch click -> Live preview -> Cancel -> Rollback hex & preset
            vm.SpectrumColors.ApplyPreset(SpectrumThemePreset.SolidMcaNavy);
            SelectTab(picker, 1);

            var broadFillBtn = FindSwatchButton(picker, nameof(SpectrumColorSettings.BroadenedFillColorHex));
            bool cancelDialogSeen = false;
            string cancelPreviewHex = string.Empty;

            Dispatcher.UIThread.Post(() =>
            {
                var dlg = window.OwnedWindows.OfType<ColorPickerDialog>().FirstOrDefault();
                if (dlg != null)
                {
                    cancelDialogSeen = true;
                    dlg.FindControl<ColorView>("PickerColorView")!.Color = Avalonia.Media.Colors.Magenta;
                    cancelPreviewHex = vm.SpectrumColors.BroadenedFillColorHex;
                    typeof(ColorPickerDialog).GetMethod("OnCancelClicked", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(dlg, new object?[] { null, null });
                }
            }, DispatcherPriority.Background);

            broadFillBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Require(cancelDialogSeen, "Clicking BroadenedFillColorHex swatch inside Flyout must open ColorPickerDialog");
            Require(cancelPreviewHex == "#FF00FF", $"Live preview during dialog must update BroadenedFillColorHex to #FF00FF, got {cancelPreviewHex}");
            Require(vm.SpectrumColors.BroadenedFillColorHex == "#00E5FF",
                $"Cancel rollback must restore BroadenedFillColorHex to #00E5FF, got {vm.SpectrumColors.BroadenedFillColorHex}");
            Require(vm.SpectrumColors.Preset == SpectrumThemePreset.SolidMcaNavy,
                $"Cancel rollback must restore Preset to SolidMcaNavy, got {vm.SpectrumColors.Preset}");

            // 2. Re-open Flyout -> Swatch click -> Live preview -> Apply -> Commit edit without losing custom state
            flyout.ShowAt(themeBtn);
            Dispatcher.UIThread.RunJobs();
            var combo = picker.FindControl<ComboBox>("PresetComboBox")!;
            Require(combo.SelectedItem is ComboBoxItem selSolidNavy && selSolidNavy.Tag is SpectrumThemePreset.SolidMcaNavy,
                "Re-opening Flyout must re-attach and sync PresetComboBox to SolidMcaNavy");

            SelectTab(picker, 1);
            broadFillBtn = FindSwatchButton(picker, nameof(SpectrumColorSettings.BroadenedFillColorHex));
            bool applyDialogSeen = false;
            Dispatcher.UIThread.Post(() =>
            {
                var dlg = window.OwnedWindows.OfType<ColorPickerDialog>().FirstOrDefault();
                if (dlg != null)
                {
                    applyDialogSeen = true;
                    dlg.FindControl<ColorView>("PickerColorView")!.Color = Avalonia.Media.Color.Parse("#00FFCC");
                    typeof(ColorPickerDialog).GetMethod("OnApplyClicked", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(dlg, new object?[] { null, null });
                }
            }, DispatcherPriority.Background);

            broadFillBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Require(applyDialogSeen, "Apply test must open ColorPickerDialog");
            Require(vm.SpectrumColors.BroadenedFillColorHex == "#00FFCC",
                $"Apply must commit BroadenedFillColorHex #00FFCC, got {vm.SpectrumColors.BroadenedFillColorHex}");
            Require(vm.SpectrumColors.Preset == SpectrumThemePreset.Custom,
                "Applying custom swatch edit must promote Preset to Custom");

            // 3. While Preset == Custom with earlier edits, open another swatch (RoiPeakColorHex) and Cancel -> preserve prior edits!
            flyout.ShowAt(themeBtn);
            Dispatcher.UIThread.RunJobs();
            combo = picker.FindControl<ComboBox>("PresetComboBox")!;
            Require(combo.SelectedItem is ComboBoxItem selCustom && selCustom.Tag is SpectrumThemePreset.Custom,
                "Re-opening Flyout after Apply must display Custom Palette");

            SelectTab(picker, 1);
            var roiPeakBtn = FindSwatchButton(picker, nameof(SpectrumColorSettings.RoiPeakColorHex));
            bool roiDialogSeen = false;
            string roiPreviewHex = string.Empty;
            Dispatcher.UIThread.Post(() =>
            {
                var dlg = window.OwnedWindows.OfType<ColorPickerDialog>().FirstOrDefault();
                if (dlg != null)
                {
                    roiDialogSeen = true;
                    dlg.FindControl<ColorView>("PickerColorView")!.Color = Avalonia.Media.Colors.Lime;
                    roiPreviewHex = vm.SpectrumColors.RoiPeakColorHex;
                    typeof(ColorPickerDialog).GetMethod("OnCancelClicked", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(dlg, new object?[] { null, null });
                }
            }, DispatcherPriority.Background);

            roiPeakBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Require(roiDialogSeen, "Clicking RoiPeakColorHex swatch must open ColorPickerDialog");
            Require(roiPreviewHex == "#00FF00", $"Live preview on RoiPeakColorHex expected #00FF00, got {roiPreviewHex}");
            Require(vm.SpectrumColors.RoiPeakColorHex == "#FF3344", "Cancel must roll back RoiPeakColorHex to #FF3344");
            Require(vm.SpectrumColors.BroadenedFillColorHex == "#00FFCC",
                "Cancelling one swatch in Custom mode must NOT lose prior BroadenedFillColorHex edit");
            Require(vm.SpectrumColors.Preset == SpectrumThemePreset.Custom,
                "Cancelling one swatch in Custom mode must keep Preset == Custom");

            flyout.Hide();
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }

        // 4. Non-modal fallback check when no visible owner window exists
        var isolatedVm = new MainViewModel();
        isolatedVm.SpectrumColors.ApplyPreset(SpectrumThemePreset.DeepNavyBlueprint);
        var standalonePicker = new SpectrumThemePickerControl { DataContext = isolatedVm };
        Require(standalonePicker.ResolveOwnerWindow() == null,
            "Detached SpectrumThemePickerControl must resolve owner to null when no window is open");
        var cursorBtn = standalonePicker.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(b => b.Tag is string t && t.StartsWith(nameof(SpectrumColorSettings.CursorColorHex) + "|", StringComparison.Ordinal));
        if (cursorBtn != null)
        {
            string prevCursor = isolatedVm.SpectrumColors.CursorColorHex;
            cursorBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            // Even without an owner, non-modal fallback does not crash; clean up any opened dialog if lifetime tracked it.
            Require(isolatedVm.SpectrumColors.CursorColorHex == prevCursor,
                "Opening swatch picker must not mutate color before user interaction");
        }
    }

    private static void VerifyLiveWindowThemeSwitchingAndVisualExports(string artifacts)
    {
        var window = new MainWindow();
        var vm = window.DataContext as MainViewModel
            ?? throw new InvalidOperationException("MainWindow DataContext must be MainViewModel");

        var plotContainer = window.FindControl<Grid>("McaPlotContainer")
            ?? throw new InvalidOperationException("Tab 1 must define McaPlotContainer");
        var plotCard = window.FindControl<Border>("McaPlotCard")
            ?? throw new InvalidOperationException("Tab 1 must define McaPlotCard");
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
            Require(plotControl.Plot.Grid.XAxisStyle.IsVisible == vm.SpectrumColors.ShowGridlines,
                $"{preset}: Plot.Grid.XAxisStyle.IsVisible must match SpectrumColors.ShowGridlines");
            Require(plotControl.Plot.Grid.YAxisStyle.IsVisible == vm.SpectrumColors.ShowGridlines,
                $"{preset}: Plot.Grid.YAxisStyle.IsVisible must match SpectrumColors.ShowGridlines");

            var legendBgAv = ToAvalonia(plotControl.Plot.Legend.BackgroundColor);
            var legendFgAv = ToAvalonia(plotControl.Plot.Legend.FontColor
                ?? throw new InvalidOperationException($"{preset}: Legend.FontColor must be set"));
            Require(SpectrumColorSettings.ContrastRatio(legendFgAv, legendBgAv) >= 4.5,
                $"{preset}: Live Legend font vs background contrast below 4.5:1");

            // 3. Surrounding Avalonia UI chrome (McaPlotCard, McaPlotSurface, McaPlotToolbar, McaCursorReadout) adapts cleanly
            Require(plotCard.CornerRadius == new CornerRadius(6) && plotCard.ClipToBounds,
                $"{preset}: McaPlotCard must retain CornerRadius=6 and ClipToBounds=true");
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

        // Verify custom live override + grid toggle (on & off) + 100% solid fill + 0px borderless works live without clearing spectrum
        vm.SpectrumColors.ApplyPreset(SpectrumThemePreset.PureBlackClassic);
        vm.SpectrumColors.BroadenedStrokeColorHex = "#FB7185";
        vm.SpectrumColors.ShowGridlines = true;
        vm.SpectrumColors.BroadenedLineWidth = 2.6;
        Dispatcher.UIThread.RunJobs();
        Require(vm.SpectrumColors.Preset == SpectrumThemePreset.Custom, "Custom live tweak must set Preset=Custom");
        Require(plotControl.Plot.Grid.IsVisible, "ShowGridlines=true must apply live to Plot.Grid.IsVisible");
        Require(plotControl.Plot.Grid.XAxisStyle.IsVisible && plotControl.Plot.Grid.YAxisStyle.IsVisible,
            "ShowGridlines=true must apply live to Grid XAxisStyle and YAxisStyle");
        vm.SpectrumColors.ShowGridlines = false;
        Dispatcher.UIThread.RunJobs();
        Require(!plotControl.Plot.Grid.IsVisible, "ShowGridlines=false must apply live to Plot.Grid.IsVisible");
        Require(!plotControl.Plot.Grid.XAxisStyle.IsVisible && !plotControl.Plot.Grid.YAxisStyle.IsVisible,
            "ShowGridlines=false must apply live to Grid XAxisStyle and YAxisStyle");
        Require(ReferenceEquals(vm.CurrentSpectrum, initialSpectrumRef), "Custom live tweak must keep CurrentSpectrum");

        var broadenedField = typeof(MainWindow).GetField("_broadenedPlottable", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var rawField = typeof(MainWindow).GetField("_rawPlottable", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var roiField = typeof(MainWindow).GetField("_roiPlottables", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var fitField = typeof(MainWindow).GetField("_gaussianFitPlottables", BindingFlags.Instance | BindingFlags.NonPublic)!;

        // Verify 100% fillOpacity + 0.0 lineWidth disables LineStyle.IsVisible and sets opaque FillYColor
        vm.SpectrumColors.BroadenedFillOpacity = 1.0;
        vm.SpectrumColors.BroadenedLineWidth = 0.0;
        Dispatcher.UIThread.RunJobs();
        var broadenedScatter = (ScottPlot.Plottables.Scatter)broadenedField.GetValue(window)!;
        var rawScatter = (ScottPlot.Plottables.Scatter)rawField.GetValue(window)!;
        Require(!broadenedScatter.LineStyle.IsVisible, "BroadenedLineWidth == 0.0 must set _broadenedPlottable.LineStyle.IsVisible = false");
        Require(broadenedScatter.LineWidth == 0f, "BroadenedLineWidth == 0.0 must set _broadenedPlottable.LineWidth = 0");
        Require(broadenedScatter.FillYColor.Alpha == 255, "BroadenedFillOpacity == 1.0 must set FillYColor alpha = 255");
        Require(plotControl.Plot.Legend.ManualItems.Count == 1, "Borderless solid spectrum must populate a filled Legend swatch");

        // Re-enabling line width restores LineStyle.IsVisible = true
        vm.SpectrumColors.BroadenedLineWidth = 2.0;
        Dispatcher.UIThread.RunJobs();
        Require(broadenedScatter.LineStyle.IsVisible, "BroadenedLineWidth > 0.01 must restore _broadenedPlottable.LineStyle.IsVisible = true");
        Require(Math.Abs(broadenedScatter.LineWidth - 2.0f) < 0.01f, "BroadenedLineWidth 2.0 must set LineWidth = 2.0");
        Require(plotControl.Plot.Legend.ManualItems.Count == 0, "Stroked spectrum must clear ManualItems legend fallback");

        // Verify Solid-Fill MCA and Classic NIM CRT presets: 0px outline, 100% solid fill, raw overlay z-order, uniform ROI peaks
        foreach (var solidPreset in new[]
        {
            SpectrumThemePreset.SolidMcaLight,
            SpectrumThemePreset.SolidMcaNavy,
            SpectrumThemePreset.ClassicNimCrtGreen,
            SpectrumThemePreset.ClassicNimCrtAmber
        })
        {
            vm.SpectrumColors.ApplyPreset(solidPreset);
            Dispatcher.UIThread.RunJobs();

            broadenedScatter = (ScottPlot.Plottables.Scatter)broadenedField.GetValue(window)!;
            rawScatter = (ScottPlot.Plottables.Scatter)rawField.GetValue(window)!;
            Require(!broadenedScatter.LineStyle.IsVisible, $"{solidPreset}: LineStyle.IsVisible must be false for borderless solid fill");
            Require(broadenedScatter.FillYColor.Alpha == 255, $"{solidPreset}: FillYColor must be 100% opaque");

            int broadenedIdx = plotControl.Plot.PlottableList.IndexOf(broadenedScatter);
            int rawIdx = plotControl.Plot.PlottableList.IndexOf(rawScatter);
            Require(broadenedIdx >= 0 && rawIdx > broadenedIdx,
                $"{solidPreset}: _rawPlottable (idx {rawIdx}) must render above _broadenedPlottable (idx {broadenedIdx})");

            var expectedRoiColor = SpectrumColorSettings.ToScottPlot(
                vm.SpectrumColors.EnsureReadableAgainstData(vm.SpectrumColors.RoiPeakColor),
                vm.SpectrumColors.GaussianFitOpacity);
            var fitPlottables = ((List<IPlottable>)fitField.GetValue(window)!)
                .OfType<ScottPlot.Plottables.Scatter>()
                .Where(s => !string.IsNullOrEmpty(s.LegendText))
                .ToList();
            Require(fitPlottables.Count == initialRoiCount,
                $"{solidPreset}: expected {initialRoiCount} Gaussian fit curves, got {fitPlottables.Count}");
            foreach (var fit in fitPlottables)
            {
                Require(fit.Color == expectedRoiColor,
                    $"{solidPreset}: Gaussian fit curve must use uniform RoiPeakColor {vm.SpectrumColors.RoiPeakColorHex}");
            }

            var roiPolys = ((List<IPlottable>)roiField.GetValue(window)!)
                .OfType<ScottPlot.Plottables.Polygon>()
                .ToList();
            // Each ROI produces a peak polygon + a background trapezoid polygon
            Require(roiPolys.Count >= initialRoiCount * 2,
                $"{solidPreset}: expected prominent ROI peak polygons + trapezoids, got {roiPolys.Count}");
        }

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

        // Also export SolidMcaNavy and SolidMcaLight without Raw overlay and fitted Y scale so broadened peaks & red ROI highlights fill the vertical scale cleanly
        vm.ShowRawOverlay = false;
        foreach (var broadenedOnlyPreset in new[] { SpectrumThemePreset.SolidMcaNavy, SpectrumThemePreset.SolidMcaLight })
        {
            vm.SpectrumColors.ApplyPreset(broadenedOnlyPreset);
            Dispatcher.UIThread.RunJobs();
            string broadenedOnlyPng = Path.Combine(artifacts, $"spectrum_plot_{broadenedOnlyPreset}_broadenedOnly.png");
            lock (plotControl.Plot.Sync)
            {
                plotControl.Plot.Axes.SetLimits(0, 2048, 0, 6800);
                MainWindow.ApplySpectrumPlotThemeCore(plotControl.Plot, vm.SpectrumColors);
                plotControl.Plot.SavePng(broadenedOnlyPng, 1280, 720);
            }
            Require(File.Exists(broadenedOnlyPng) && new FileInfo(broadenedOnlyPng).Length > 10_000,
                $"{broadenedOnlyPreset} broadened-only export must produce non-empty image");
        }
        vm.ShowRawOverlay = true;
    }

    private static void VerifyAppWindowThemeCoordinationAndVisualExports(string artifacts)
    {
        string appArtifacts = Path.GetFullPath(Path.Combine(artifacts, "..", "app-themes"));
        Directory.CreateDirectory(appArtifacts);

        var app = Application.Current
            ?? throw new InvalidOperationException("Application.Current must be initialized");

        // 1. Verify semantic ThemeDictionaries resolve with >= 4.5:1 body text contrast in Light and Dark
        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            AssertSemanticContrast(app, variant, "AppTextPrimary", "AppWindowBackground", 7.0);
            AssertSemanticContrast(app, variant, "AppTextPrimary", "AppDialogBackground", 7.0);
            AssertSemanticContrast(app, variant, "AppTextPrimary", "CardBackground", 7.0);
            AssertSemanticContrast(app, variant, "AppTextPrimary", "SectionCardBackground", 7.0);
            AssertSemanticContrast(app, variant, "AppTextPrimary", "DialogSectionBackground", 7.0);
            AssertSemanticContrast(app, variant, "AppTextPrimary", "MenuBarBackground", 7.0);
            AssertSemanticContrast(app, variant, "AppTextPrimary", "StatusBarBackground", 7.0);
            AssertSemanticContrast(app, variant, "AppTextPrimary", "InputBackground", 7.0);
            AssertSemanticContrast(app, variant, "AppTextSecondary", "CardBackground", 4.5);
            AssertSemanticContrast(app, variant, "AppTextMuted", "AppWindowBackground", 4.5);
            AssertSemanticContrast(app, variant, "AppTextMuted", "CardBackground", 4.5);
            AssertSemanticContrast(app, variant, "AppTextMuted", "SectionCardBackground", 4.5);
            AssertSemanticContrast(app, variant, "AppTextMuted", "TableRowHoverBackground", 4.5);
            AssertSemanticContrast(app, variant, "InputReadOnlyForeground", "InputReadOnlyBackground", 4.5);
            AssertSemanticContrast(app, variant, "WarningBannerForeground", "WarningBannerBackground", 4.5);
            AssertSemanticContrast(app, variant, "ErrorBannerForeground", "ErrorBannerBackground", 4.5);
            AssertSemanticContrast(app, variant, "InfoBannerForeground", "InfoBannerBackground", 4.5);
            AssertSemanticContrast(app, variant, "StatusBadgeForeground", "StatusBadgeBackground", 4.5);
            AssertSemanticContrast(app, variant, "SubtleBadgeForeground", "SubtleBadgeBackground", 4.5);
            AssertSemanticContrast(app, variant, "AppAccentTextBrush", "CardBackground", 4.5);
            AssertSemanticContrast(app, variant, "AppSuccessTextBrush", "CardBackground", 4.5);
            AssertSemanticContrast(app, variant, "AppDangerTextBrush", "DialogSectionBackground", 4.5);
            AssertSemanticContrast(app, variant, "ViewportToolbarForeground", "ViewportToolbarBackground", 7.0);
        }

        // 2. Verify MainWindow FollowSpectrum coordination, manual override independence, and 3D/2D canvas strict independence
        var window = new MainWindow();
        var vm = window.DataContext as MainViewModel
            ?? throw new InvalidOperationException("MainWindow DataContext must be MainViewModel");

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            // Record initial 3D/2D viewport color settings BEFORE app chrome changes
            var initial3DPreset = vm.ColorSettings.Preset;
            string initial3DBg = vm.ColorSettings.BackgroundColorHex;
            string initialCrystal = vm.ColorSettings.CrystalColorHex;
            string initialGamma = vm.ColorSettings.GammaTrackColorHex;
            var display3D = window.FindControl<EventDisplay3DControl>("EventDisplay3D")
                ?? throw new InvalidOperationException("EventDisplay3D must exist on Tab 2");
            var schematic2D = window.FindControl<DetectorSchematicControl>("DetectorSchematic")
                ?? throw new InvalidOperationException("DetectorSchematic must exist on Tab 3");
            var mainTabs = window.FindControl<TabControl>("MainTabControl")
                ?? throw new InvalidOperationException("MainTabControl must exist");
            Require(display3D != null && schematic2D != null, "3D & 2D viewport controls must be mounted");

            // Default state: FollowSpectrum + StudioIndigo (Modern Light) -> Light
            Require(vm.AppearanceMode == AppAppearanceMode.FollowSpectrum,
                "Default AppearanceMode must be FollowSpectrum");
            Require(vm.SpectrumColors.Preset == SpectrumThemePreset.StudioIndigo,
                $"Default spectrum preset must be StudioIndigo, got {vm.SpectrumColors.Preset}");
            Require(Equals(app.RequestedThemeVariant, ThemeVariant.Light),
                $"Default RequestedThemeVariant for StudioIndigo must be Light, got {app.RequestedThemeVariant}");
            Require(Equals(window.ActualThemeVariant, ThemeVariant.Light),
                $"MainWindow.ActualThemeVariant must match Light, got {window.ActualThemeVariant}");

            // Dark/Navy/Black MCA presets automatically switch app chrome to Dark
            foreach (var darkPreset in new[]
            {
                SpectrumThemePreset.SolidMcaNavy,
                SpectrumThemePreset.DarkObsidian,
                SpectrumThemePreset.PureBlackClassic,
                SpectrumThemePreset.ClassicNimCrtGreen
            })
            {
                vm.SpectrumColors.ApplyPreset(darkPreset);
                Dispatcher.UIThread.RunJobs();
                Require(Equals(app.RequestedThemeVariant, ThemeVariant.Dark),
                    $"{darkPreset}: FollowSpectrum must switch RequestedThemeVariant to Dark");
                Require(Equals(window.ActualThemeVariant, ThemeVariant.Dark),
                    $"{darkPreset}: MainWindow.ActualThemeVariant must follow Dark");
            }

            // Light MCA presets switch app chrome back to Light
            foreach (var lightPreset in new[]
            {
                SpectrumThemePreset.StudioIndigo,
                SpectrumThemePreset.CleanWhite,
                SpectrumThemePreset.PaperJournal,
                SpectrumThemePreset.CleanOutlineTechnical,
                SpectrumThemePreset.SolidMcaLight
            })
            {
                vm.SpectrumColors.ApplyPreset(lightPreset);
                Dispatcher.UIThread.RunJobs();
                Require(Equals(app.RequestedThemeVariant, ThemeVariant.Light),
                    $"{lightPreset}: FollowSpectrum must switch RequestedThemeVariant to Light");
                Require(Equals(window.ActualThemeVariant, ThemeVariant.Light),
                    $"{lightPreset}: MainWindow.ActualThemeVariant must follow Light");
            }

            // Manual Light override stays Light even when selecting Dark/Navy spectrum
            vm.AppearanceMode = AppAppearanceMode.Light;
            vm.SpectrumColors.ApplyPreset(SpectrumThemePreset.SolidMcaNavy);
            Dispatcher.UIThread.RunJobs();
            Require(Equals(app.RequestedThemeVariant, ThemeVariant.Light),
                "AppAppearanceMode.Light override must keep window Light despite SolidMcaNavy spectrum");

            // Manual Dark override stays Dark even when selecting default light spectrum
            vm.AppearanceMode = AppAppearanceMode.Dark;
            vm.SpectrumColors.ApplyPreset(SpectrumThemePreset.StudioIndigo);
            Dispatcher.UIThread.RunJobs();
            Require(Equals(app.RequestedThemeVariant, ThemeVariant.Dark),
                "AppAppearanceMode.Dark override must keep window Dark despite StudioIndigo spectrum");

            // Manual System override resolves to ThemeVariant.Default
            vm.AppearanceMode = AppAppearanceMode.System;
            Dispatcher.UIThread.RunJobs();
            Require(Equals(app.RequestedThemeVariant, ThemeVariant.Default),
                "AppAppearanceMode.System must set RequestedThemeVariant to Default");

            // Verify 3D/2D ColorSettings were NEVER touched by any app theme / spectrum theme transitions
            Require(vm.ColorSettings.Preset == initial3DPreset,
                $"3D/2D ColorSettings.Preset must stay {initial3DPreset} across app theme switches, got {vm.ColorSettings.Preset}");
            Require(vm.ColorSettings.BackgroundColorHex == initial3DBg,
                "3D/2D BackgroundColorHex must remain strictly independent of app chrome theme");
            Require(vm.ColorSettings.CrystalColorHex == initialCrystal,
                "3D/2D CrystalColorHex must remain strictly independent of app chrome theme");
            Require(vm.ColorSettings.GammaTrackColorHex == initialGamma,
                "3D/2D GammaTrackColorHex must remain strictly independent of app chrome theme");

            // Switching 3D/2D ColorSettings to LightPublication must NOT alter RequestedThemeVariant
            vm.AppearanceMode = AppAppearanceMode.Dark;
            Dispatcher.UIThread.RunJobs();
            vm.ColorSettings.ApplyPreset(DisplayThemePreset.LightPublication);
            Dispatcher.UIThread.RunJobs();
            Require(Equals(app.RequestedThemeVariant, ThemeVariant.Dark),
                "Changing 3D/2D ColorSettings must NOT change Application.Current.RequestedThemeVariant");

            // Restore 3D/2D default CyberSlate & FollowSpectrum for authentic visual comparison exports
            vm.ColorSettings.ResetToDefaults();
            vm.AppearanceMode = AppAppearanceMode.FollowSpectrum;
            SeedActiveSpectrumScene(vm);
            Dispatcher.UIThread.RunJobs();

            // Capture full MainWindow (Tabs 1, 2, 3) & ExperimentSetupDialog in Light (Modern Light / StudioIndigo) and Dark (SolidMcaNavy)
            foreach (var modePreset in new[] { SpectrumThemePreset.StudioIndigo, SpectrumThemePreset.SolidMcaNavy })
            {
                string tag = modePreset == SpectrumThemePreset.StudioIndigo ? "light_ModernLight" : "dark_SolidMcaNavy";
                vm.SpectrumColors.ApplyPreset(modePreset);
                window.ApplySpectrumThemeNow();
                typeof(MainWindow).GetMethod("RenderSpectrum", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
                Dispatcher.UIThread.RunJobs();

                var expectedVariant = modePreset == SpectrumThemePreset.StudioIndigo ? ThemeVariant.Light : ThemeVariant.Dark;
                Require(Equals(window.ActualThemeVariant, expectedVariant),
                    $"{tag}: MainWindow.ActualThemeVariant expected {expectedVariant}");

                for (int tabIndex = 0; tabIndex <= 2; tabIndex++)
                {
                    mainTabs.SelectedIndex = tabIndex;
                    Dispatcher.UIThread.RunJobs();
                    string tabPng = Path.Combine(appArtifacts, $"mainwindow_tab{tabIndex + 1}_{tag}.png");
                    RenderControlSnapshot(window, new Size(1360, 860), tabPng);
                    Require(File.Exists(tabPng) && new FileInfo(tabPng).Length > 15_000,
                        $"Snapshot {tabPng} must produce non-empty image");
                }

                // Also test ExperimentSetupDialog in active Light/Dark theme (no XAML/binding errors + clean render)
                var setupDialog = new ExperimentSetupDialog(vm, initialTabIndex: 0);
                try
                {
                    setupDialog.Show();
                    Dispatcher.UIThread.RunJobs();
                    Require(Equals(setupDialog.ActualThemeVariant, expectedVariant),
                        $"{tag}: ExperimentSetupDialog.ActualThemeVariant expected {expectedVariant}");
                    string dlgPng = Path.Combine(appArtifacts, $"experiment_setup_{tag}.png");
                    RenderControlSnapshot(setupDialog, new Size(1280, 840), dlgPng);
                    Require(File.Exists(dlgPng) && new FileInfo(dlgPng).Length > 15_000,
                        $"ExperimentSetupDialog snapshot {dlgPng} must produce non-empty image");
                }
                finally
                {
                    setupDialog.Close();
                    Dispatcher.UIThread.RunJobs();
                }
            }
        }
        finally
        {
            vm.AppearanceMode = AppAppearanceMode.FollowSpectrum;
            vm.SpectrumColors.ResetToDefaults();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void AssertSemanticContrast(
        Application app,
        ThemeVariant variant,
        string fgKey,
        string bgKey,
        double minRatio)
    {
        bool foundFg = app.TryFindResource(fgKey, variant, out var fgObj);
        if (!foundFg || fgObj is not ISolidColorBrush fgBrush)
        {
            throw new InvalidOperationException($"[SpectrumThemeRegression] Resource '{fgKey}' must resolve to ISolidColorBrush in {variant} (found={foundFg}, type={fgObj?.GetType().Name ?? "null"})");
        }
        bool foundBg = app.TryFindResource(bgKey, variant, out var bgObj);
        if (!foundBg || bgObj is not ISolidColorBrush bgBrush)
        {
            throw new InvalidOperationException($"[SpectrumThemeRegression] Resource '{bgKey}' must resolve to ISolidColorBrush in {variant} (found={foundBg}, type={bgObj?.GetType().Name ?? "null"})");
        }
        double ratio = SpectrumColorSettings.ContrastRatio(fgBrush.Color, bgBrush.Color);
        Require(ratio >= minRatio,
            $"Semantic contrast {fgKey} ({fgBrush.Color}) on {bgKey} ({bgBrush.Color}) in {variant} is {ratio:F2}:1 (< {minRatio:F1}:1)");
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
