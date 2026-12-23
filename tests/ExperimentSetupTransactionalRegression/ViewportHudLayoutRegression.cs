using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

internal static class ViewportHudLayoutRegression
{
    internal static void Run()
    {
        string artifacts = Path.Combine(AppContext.BaseDirectory, "artifacts", "viewport-hud");
        Directory.CreateDirectory(artifacts);

        VerifyMainWindowDockStructureAndSync();
        VerifyDockContrastAcrossAllPresets();
        Verify2DDynamicCardsAndZeroOverlap(artifacts);
        Verify3DHudZeroOverlap(artifacts);
        VerifyGeometryClashWarnings(artifacts);

        Console.WriteLine($"ViewportHudLayoutRegression passed (artifacts saved to {artifacts}).");
    }

    private static void VerifyMainWindowDockStructureAndSync()
    {
        var window = new MainWindow();
        var vm = window.DataContext as MainViewModel
            ?? throw new InvalidOperationException("MainWindow DataContext must be MainViewModel");

        Require(window.FindControl<Border>("GeometryCameraToolbar") == null,
            "Redundant GeometryCameraToolbar row must be removed from Tab 2");

        var dock3D = window.FindControl<ViewportHudDock>("ViewportDock3D")
            ?? throw new InvalidOperationException("Tab 2 must host ViewportDock3D");
        var dock2D = window.FindControl<ViewportHudDock>("ViewportDock2D")
            ?? throw new InvalidOperationException("Tab 3 must host ViewportDock2D");
        var eventDisplay = window.FindControl<EventDisplay3DControl>("EventDisplay3D")
            ?? throw new InvalidOperationException("Tab 2 must host EventDisplay3D");
        var schematic = window.FindControl<DetectorSchematicControl>("DetectorSchematic")
            ?? throw new InvalidOperationException("Tab 3 must host DetectorSchematic");

        Require(dock3D.ShowCameraControls, "3D viewport dock must show camera controls");
        Require(!dock2D.ShowCameraControls, "2D viewport dock must hide 3D camera controls");
        Require(dock3D.HorizontalAlignment == HorizontalAlignment.Center && dock3D.VerticalAlignment == VerticalAlignment.Bottom,
            "3D viewport dock must be centered at the bottom");
        Require(dock2D.HorizontalAlignment == HorizontalAlignment.Center && dock2D.VerticalAlignment == VerticalAlignment.Bottom,
            "2D viewport dock must be centered at the bottom");

        // Verify Reset view and Theme & colors occupy the exact same relative slot order in both docks
        AssertSharedButtonSlotOrder(dock3D, "3D dock");
        AssertSharedButtonSlotOrder(dock2D, "2D dock");

        // Verify upward-opening flyouts (Placement=Top)
        var cameraViewsBtn = dock3D.FindControl<Button>("BtnCameraViews")!;
        var theme3DBtn = dock3D.FindControl<Button>("BtnThemeColors")!;
        var theme2DBtn = dock2D.FindControl<Button>("BtnThemeColors")!;
        Require(cameraViewsBtn.Flyout is MenuFlyout mf && mf.Placement == PlacementMode.Top,
            "3D Camera views MenuFlyout must use Placement=Top");
        Require(theme3DBtn.Flyout is PopupFlyoutBase tf3 && tf3.Placement == PlacementMode.Top,
            "3D Theme & colors Flyout must use Placement=Top");
        Require(theme2DBtn.Flyout is PopupFlyoutBase tf2 && tf2.Placement == PlacementMode.Top,
            "2D Theme & colors Flyout must use Placement=Top");

        // Verify projection toggle synchronization between dock and 3D canvas
        var projBtn = dock3D.FindControl<Button>("BtnProjectionToggle")!;
        var projLabel = dock3D.FindControl<TextBlock>("ProjectionLabel")!;
        Require(!eventDisplay.IsOrthographic && !dock3D.IsOrthographic && projLabel.Text == "Perspective",
            "3D dock must initialize in Perspective mode");
        projBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(eventDisplay.IsOrthographic && dock3D.IsOrthographic && projLabel.Text == "Orthographic",
            "Clicking dock projection toggle must switch EventDisplay3D and dock label to Orthographic");
        projBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(!eventDisplay.IsOrthographic && !dock3D.IsOrthographic && projLabel.Text == "Perspective",
            "Second click on dock projection toggle must return to Perspective");

        // Verify ExperimentSetupDialog previews remain clean & overlay-free
        var setup = new ExperimentSetupDialog(vm);
        Require(!setup.FindControl<DetectorSchematicControl>("DialogSchematicPreview")!.ShowOverlays,
            "ExperimentSetupDialog 2D preview must keep ShowOverlays=false");
        Require(setup.FindControl<EventDisplay3DControl>("Dialog3DPreview")!.IsPureGeometryPreview,
            "ExperimentSetupDialog 3D preview must keep IsPureGeometryPreview=true");
        Require(setup.FindControl<ViewportHudDock>("ViewportDock3D") == null &&
                setup.FindControl<ViewportHudDock>("ViewportDock2D") == null,
            "ExperimentSetupDialog must not be cluttered with main-tab HUD docks");
    }

    private static void AssertSharedButtonSlotOrder(ViewportHudDock dock, string label)
    {
        var resetBtn = dock.FindControl<Button>("BtnResetView")
            ?? throw new InvalidOperationException($"{label} missing BtnResetView");
        var divider = dock.FindControl<Border>("CoreDivider")
            ?? throw new InvalidOperationException($"{label} missing CoreDivider");
        var themeBtn = dock.FindControl<Button>("BtnThemeColors")
            ?? throw new InvalidOperationException($"{label} missing BtnThemeColors");

        var parent = resetBtn.Parent as StackPanel
            ?? throw new InvalidOperationException($"{label} core actions must share horizontal container");
        int idxReset = parent.Children.IndexOf(resetBtn);
        int idxDiv = parent.Children.IndexOf(divider);
        int idxTheme = parent.Children.IndexOf(themeBtn);
        Require(idxReset >= 0 && idxDiv == idxReset + 1 && idxTheme == idxDiv + 1 && idxTheme == parent.Children.Count - 1,
            $"{label} must place Reset view -> Divider -> Theme & colors in the trailing shared slots");
    }

    private static void VerifyDockContrastAcrossAllPresets()
    {
        var vm = new MainViewModel();
        var dock2D = new ViewportHudDock { DataContext = vm, ShowCameraControls = false };
        var dock3D = new ViewportHudDock { DataContext = vm, ShowCameraControls = true };

        foreach (var preset in Enum.GetValues<DisplayThemePreset>())
        {
            vm.ColorSettings.ApplyPreset(preset);
            Color canvasBg = vm.ColorSettings.BackgroundColor;

            foreach (var (name, dock) in new[] { ("2D", dock2D), ("3D", dock3D) })
            {
                double fgContrast = Contrast(dock.EffectiveBackgroundColor, dock.EffectiveForegroundColor);
                Require(fgContrast >= 4.5,
                    $"{preset} ({name} dock): foreground contrast {fgContrast:F2}:1 below 4.5:1");

                // Measure composite appearance of translucent dock surface over canvas background
                Color compositedSurface = CompositeOver(dock.EffectiveBackgroundColor, canvasBg);
                double compositedTextContrast = Contrast(compositedSurface, dock.EffectiveForegroundColor);
                Require(compositedTextContrast >= 4.5,
                    $"{preset} ({name} dock): composited contrast {compositedTextContrast:F2}:1 below 4.5:1");

                // Ensure the capsule edge border separates clearly from every canvas background
                Color compositedBorder = CompositeOver(dock.EffectiveBorderColor, canvasBg);
                double borderSep = Contrast(canvasBg, compositedBorder);
                Require(borderSep >= 1.35,
                    $"{preset} ({name} dock): border separation {borderSep:F2}:1 too weak against canvas {canvasBg}");
            }
        }
    }

    private static void Verify2DDynamicCardsAndZeroOverlap(string artifacts)
    {
        // Window sizes tested: MinWindow (1200x700 -> viewport ~1176x580) & default Window (1400x880 -> ~1376x760)
        var viewportSizes = new[]
        {
            (Tag: "1200x700", Size: new Size(1176, 580)),
            (Tag: "1400x880", Size: new Size(1376, 760)),
        };

        // Case A: Extremely long detector/material/environment strings + dark & light themes
        foreach (var preset in new[]
        {
            DisplayThemePreset.CyberSlate,
            DisplayThemePreset.Geant4Classic,
            DisplayThemePreset.LightPublication,
            DisplayThemePreset.PaperJournal,
            DisplayThemePreset.DarkObsidian
        })
        {
            foreach (var vp in viewportSizes)
            {
                var vm = new MainViewModel();
                vm.ColorSettings.ApplyPreset(preset);
                vm.SelectedPresetIndex = vm.DetectorPresets.ToList()
                    .FindIndex(p => p.Name.StartsWith("Closed-End Coaxial HPGe", StringComparison.Ordinal));
                Require(vm.IsCoaxial, "Expected coaxial detector preset for maximum badge wrapping test");
                vm.SourceGeometry = "point";
                vm.EncapsulationEnabled = true;
                vm.SelectedEnvironmentPresetIndex = 1; // Lead Shield Castle (Graded Pb / Sn / Cu)
                vm.IsGradedShieldEnabled = true;

                var schematic = new DetectorSchematicControl { DataContext = vm, ShowOverlays = true };
                schematic.SetVectorRenderer(false); // This fixture protects the Classic info card and legend.
                var dock = new ViewportHudDock
                {
                    DataContext = vm,
                    ShowCameraControls = false,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 0, ViewportHudDock.DockBottomMargin)
                };

                var host = CreateViewportHost(schematic, dock);
                string? savePath = (vp.Tag == "1400x880" && (preset == DisplayThemePreset.CyberSlate || preset == DisplayThemePreset.LightPublication)) ||
                                   (vp.Tag == "1200x700" && (preset == DisplayThemePreset.Geant4Classic || preset == DisplayThemePreset.PaperJournal))
                    ? Path.Combine(artifacts, $"tab3-2d-{vp.Tag}-{preset}.png")
                    : null;

                RenderComposite(host, vp.Size, savePath);

                Require(dock.Bounds.Width <= ViewportHudDock.Estimated2DDockWidth,
                    $"2D dock width {dock.Bounds.Width:F1} exceeded reserved estimate {ViewportHudDock.Estimated2DDockWidth:F1}");

                AssertRectInsideViewport(schematic.LastInfoCardBounds, vp.Size, "2D InfoCard", preset.ToString());
                AssertRectInsideViewport(schematic.LastLegendBounds, vp.Size, "2D Legend", preset.ToString());
                AssertRectInsideViewport(schematic.LastNavigationHudBounds, vp.Size, "2D NavHud", preset.ToString());
                AssertRectInsideViewport(dock.Bounds, vp.Size, "2D Dock", preset.ToString());

                // Info card must grow beyond old hardcoded 310x150 when enlarged typography requires it
                Require(schematic.LastInfoCardBounds.Width >= 310.0 && schematic.LastInfoCardBounds.Height > 150.0,
                    $"2D InfoCard should size dynamically for enlarged fonts, got {schematic.LastInfoCardBounds}");

                // Strict pairwise non-overlap across all 2D HUD regions
                AssertNoOverlap(dock.Bounds, schematic.LastLegendBounds, $"{preset} {vp.Tag}: 2D Dock vs Legend");
                AssertNoOverlap(dock.Bounds, schematic.LastNavigationHudBounds, $"{preset} {vp.Tag}: 2D Dock vs ScaleHUD");
                AssertNoOverlap(dock.Bounds, schematic.LastInfoCardBounds, $"{preset} {vp.Tag}: 2D Dock vs InfoCard");
                AssertNoOverlap(schematic.LastLegendBounds, schematic.LastNavigationHudBounds, $"{preset} {vp.Tag}: Legend vs ScaleHUD");
                AssertNoOverlap(schematic.LastInfoCardBounds, schematic.LastLegendBounds, $"{preset} {vp.Tag}: InfoCard vs Legend");

                // Legend horizontal clearance from centered dock
                double expectedMaxRight = ViewportHudDock.GetLeftZoneMaxX(vp.Size.Width, false);
                foreach (var row in schematic.LastLegendRowBounds)
                {
                    Require(row.Right <= dock.Bounds.Left - 8.0 || row.Bottom <= dock.Bounds.Top - 4.0,
                        $"{preset} {vp.Tag}: Legend row {row} encroaches on 2D dock {dock.Bounds}");
                }
            }
        }

        // Case B: Explicitly verify dynamic info card auto-expansion for long material / environment names & foil micro-zoom HUD
        {
            var longVm = new MainViewModel();
            longVm.ColorSettings.ApplyPreset(DisplayThemePreset.LightPublication);
            longVm.SelectedEnvironmentPresetIndex = 2; // Counting room
            var schematic = new DetectorSchematicControl { DataContext = longVm, ShowOverlays = true };
            schematic.SetVectorRenderer(false);
            var dock = new ViewportHudDock
            {
                DataContext = longVm,
                ShowCameraControls = false,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, ViewportHudDock.DockBottomMargin)
            };
            var probeHost = CreateViewportHost(schematic, dock);
            RenderComposite(probeHost, new Size(1176, 580), null);
            double standardCardW = schematic.LastInfoCardBounds.Width;

            // Long material & long environment preset must dynamically expand InfoCard beyond standard/310px
            longVm.DetectorMaterial = "G4_BISMUTH_GERMANATE_HIGH_RESOLUTION_SCINTILLATOR_ARRAY";
            string expectedMatLine = $"Material: {longVm.DetectorMaterial} (ρ = {longVm.DetectorDensityGcm3:F2} g/cm³)";
            double measuredLineW = new FormattedText(
                expectedMatLine,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold),
                DetectorSchematicControl.InfoDetailFontSize,
                Brushes.Black).Width;
            RenderComposite(probeHost, new Size(1176, 580), null);
            Require(schematic.LastInfoCardBounds.Width > 310.0 && schematic.LastInfoCardBounds.Width >= standardCardW,
                $"2D InfoCard failed to dynamically expand for long material string: {schematic.LastInfoCardBounds.Width:F1}");
            Require(schematic.LastInfoCardBounds.Width >= Math.Min(1148.0, measuredLineW + 26.0),
                $"InfoCard width {schematic.LastInfoCardBounds.Width:F1} clipped long text width {measuredLineW:F1}");
            AssertNoOverlap(schematic.LastInfoCardBounds, dock.Bounds, "Long InfoCard vs 2D Dock");
            AssertNoOverlap(schematic.LastInfoCardBounds, schematic.LastLegendBounds, "Long InfoCard vs Legend");

            // Type M foil micro-zoom HUD check at 1200x700 proportions
            longVm.SelectedPresetIndex = 0; // NaI(Tl) 3x3
            longVm.SelectedEnvironmentPresetIndex = 0;
            longVm.SourceGeometry = "point";
            longVm.SelectedEncapsulationPresetIndex = longVm.EncapsulationPresets.ToList()
                .FindIndex(p => p.Id == TypeMFoilDisk.PresetId);
            var foilSize = new Size(1176, 580);
            RenderComposite(probeHost, foilSize, null);
            var priv = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            double lastCx = (double)typeof(DetectorSchematicControl).GetField("_lastCx", priv)!.GetValue(schematic)!;
            double lastCy = (double)typeof(DetectorSchematicControl).GetField("_lastCy", priv)!.GetValue(schematic)!;
            double lastScale = (double)typeof(DetectorSchematicControl).GetField("_lastScale", priv)!.GetValue(schematic)!;
            var oldPan = (Point)typeof(DetectorSchematicControl).GetField("_panOffset", priv)!.GetValue(schematic)!;
            double frontZ = longVm.CrystalAxialLengthMm / 2 + longVm.ReflectorThicknessMm + longVm.WindowThicknessMm + longVm.StandoffDistanceMm;
            double foilMidZ = frontZ + 0.254 + 0.0254 / 2;
            var foilScreen = new Point(lastCx, lastCy - foilMidZ * lastScale);
            var centerCursor = new Point(foilSize.Width * 0.5, foilSize.Height * 0.5);
            typeof(DetectorSchematicControl).GetField("_panOffset", priv)!.SetValue(
                schematic,
                new Point(oldPan.X + centerCursor.X - foilScreen.X, oldPan.Y + centerCursor.Y - foilScreen.Y));
            RenderComposite(probeHost, foilSize, null);
            schematic.ZoomAt(centerCursor, 5000.0);
            RenderComposite(probeHost, foilSize, Path.Combine(artifacts, "tab3-2d-1200x700-foil-micro.png"));
            Require(schematic.LastFoilCardBounds.Width >= 294.0 && schematic.LastFoilCardBounds.Height > 60.0,
                $"Foil measurement card must render cleanly at micro zoom, got {schematic.LastFoilCardBounds}");
            AssertNoOverlap(schematic.LastFoilCardBounds, dock.Bounds, "Micro-zoom Foil Card vs 2D Dock");
            AssertNoOverlap(schematic.LastFoilCardBounds, schematic.LastNavigationHudBounds, "Micro-zoom Foil Card vs Scale HUD");
            AssertNoOverlap(dock.Bounds, schematic.LastNavigationHudBounds, "Micro-zoom 2D Dock vs Scale HUD");
        }
    }

    private static void Verify3DHudZeroOverlap(string artifacts)
    {
        var viewportSizes = new[]
        {
            (Tag: "1200x700", Size: new Size(1176, 492)),
            (Tag: "1400x880", Size: new Size(1376, 672)),
        };

        foreach (var preset in new[]
        {
            DisplayThemePreset.CyberSlate,
            DisplayThemePreset.Geant4Classic,
            DisplayThemePreset.LightPublication,
            DisplayThemePreset.PaperJournal,
            DisplayThemePreset.DarkObsidian
        })
        {
            foreach (var vp in viewportSizes)
            {
                var vm = new MainViewModel();
                vm.ColorSettings.ApplyPreset(preset);
                vm.SelectedPresetIndex = vm.DetectorPresets.ToList()
                    .FindIndex(p => p.Name.StartsWith("Closed-End Coaxial HPGe", StringComparison.Ordinal));
                vm.SelectedEnvironmentPresetIndex = 1; // Lead Shield Castle

                var display3D = new EventDisplay3DControl { DataContext = vm, IsPureGeometryPreview = false };
                var dock3D = new ViewportHudDock
                {
                    DataContext = vm,
                    ShowCameraControls = true,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 0, ViewportHudDock.DockBottomMargin)
                };

                var host = CreateViewportHost(display3D, dock3D);
                string? savePath = (vp.Tag == "1400x880" && (preset == DisplayThemePreset.CyberSlate || preset == DisplayThemePreset.LightPublication)) ||
                                   (vp.Tag == "1200x700" && (preset == DisplayThemePreset.Geant4Classic || preset == DisplayThemePreset.PaperJournal))
                    ? Path.Combine(artifacts, $"tab2-3d-{vp.Tag}-{preset}.png")
                    : null;

                RenderComposite(host, vp.Size, savePath);

                Require(dock3D.Bounds.Width <= ViewportHudDock.Estimated3DDockWidth,
                    $"3D dock width {dock3D.Bounds.Width:F1} exceeded reserved estimate {ViewportHudDock.Estimated3DDockWidth:F1}");

                // Verify Orthographic label also fits cleanly within Estimated3DDockWidth without overlap
                dock3D.IsOrthographic = true;
                display3D.IsOrthographic = true;
                RenderComposite(host, vp.Size, null);
                Require(dock3D.Bounds.Width <= ViewportHudDock.Estimated3DDockWidth,
                    $"3D Orthographic dock width {dock3D.Bounds.Width:F1} exceeded reserved estimate {ViewportHudDock.Estimated3DDockWidth:F1}");
                AssertNoOverlap(dock3D.Bounds, display3D.LastMouseGuideBounds, $"{preset} {vp.Tag} (Ortho): 3D Dock vs MouseGuide");
                AssertNoOverlap(dock3D.Bounds, display3D.LastAxisGizmoBounds, $"{preset} {vp.Tag} (Ortho): 3D Dock vs AxisGizmo");
                dock3D.IsOrthographic = false;
                display3D.IsOrthographic = false;

                AssertRectInsideViewport(dock3D.Bounds, vp.Size, "3D Dock", preset.ToString());
                AssertRectInsideViewport(display3D.LastAxisGizmoBounds, vp.Size, "3D AxisGizmo", preset.ToString());
                AssertRectInsideViewport(display3D.LastMouseGuideBounds, vp.Size, "3D MouseGuide", preset.ToString());

                // Verify strict non-overlap with generous horizontal margin
                AssertNoOverlap(dock3D.Bounds, display3D.LastAxisGizmoBounds, $"{preset} {vp.Tag}: 3D Dock vs AxisGizmo");
                AssertNoOverlap(dock3D.Bounds, display3D.LastMouseGuideBounds, $"{preset} {vp.Tag}: 3D Dock vs MouseGuide");
                AssertNoOverlap(display3D.LastAxisGizmoBounds, display3D.LastMouseGuideBounds, $"{preset} {vp.Tag}: AxisGizmo vs MouseGuide");

                Require(display3D.LastAxisGizmoBounds.Right + 16.0 <= dock3D.Bounds.Left,
                    $"{preset} {vp.Tag}: AxisGizmo right {display3D.LastAxisGizmoBounds.Right:F1} too close to 3D dock left {dock3D.Bounds.Left:F1}");
                Require(dock3D.Bounds.Right + 16.0 <= display3D.LastMouseGuideBounds.Left,
                    $"{preset} {vp.Tag}: 3D dock right {dock3D.Bounds.Right:F1} too close to MouseGuide left {display3D.LastMouseGuideBounds.Left:F1}");
            }
        }
    }

    private static Grid CreateViewportHost(Control canvas, ViewportHudDock dock)
    {
        var grid = new Grid { DataContext = canvas.DataContext, ClipToBounds = true };
        grid.Children.Add(canvas);
        grid.Children.Add(dock);
        return grid;
    }

    private static void RenderComposite(Control host, Size size, string? savePath)
    {
        var window = new Window
        {
            Content = host,
            Width = size.Width,
            Height = size.Height,
            ShowActivated = false,
            ShowInTaskbar = false,
            SystemDecorations = SystemDecorations.None,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = new PixelPoint(-32000, -32000)
        };
        try
        {
            window.Show();
            host.Measure(size);
            host.Arrange(new Rect(size));
            window.UpdateLayout();
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
            bitmap.Render(host);
            if (!string.IsNullOrEmpty(savePath))
            {
                bitmap.Save(savePath);
            }
        }
        finally
        {
            window.Content = null;
            window.Close();
        }
    }

    private static void VerifyGeometryClashWarnings(string artifacts)
    {
        var window = new MainWindow();
        try
        {
            var vm = (MainViewModel)window.DataContext!;
            vm.StopEngineWarmupAsync().GetAwaiter().GetResult();
            GuiBaselineCapture.ShowOffscreen(window, new Size(1200, 700));
            var footerBadge = window.FindControl<Button>("FooterGeometryWarningBadge")!;
            var mcaBadge = window.FindControl<Button>("McaGeometryWarningBadge")!;
            var traceBadge = window.FindControl<Button>("TrajectoryGeometryWarningBadge")!;
            Require(!vm.HasGeometryWarning && !footerBadge.IsVisible && !mcaBadge.IsVisible && !traceBadge.IsVisible,
                "Clean baseline must keep geometry clash badges hidden");

            var accessoryMenu = window.FindControl<MenuItem>("EnvironmentAccessoriesMenuItem")!;
            var plateItem = accessoryMenu.Items.OfType<MenuItem>()
                .Single(m => m.Tag is EnvironmentAccessoryOption { Id: "attenuation-plate" });
            plateItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            if (window.OwnedWindows.Any()) ResultReviewRegression.Respond(window, true);
            Require(vm.IsAttenuationPlateSelected, "Failed to fit attenuation plate. " + vm.StatusText);
            var sourceMenuItems = window.GetLogicalDescendants().OfType<MenuItem>()
                .Where(m => Equals(m.Tag, "marinelli") || Equals(m.Tag, "point_disk")).ToArray();
            var marinelliItem = sourceMenuItems.First(m => Equals(m.Tag, "marinelli") && (m.Header?.ToString()?.Contains("Marinelli", StringComparison.Ordinal) == true));
            marinelliItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            var warning = vm.GetGeometryWarningSummary();
            Require(vm.HasGeometryWarning && warning.OverlappingCustomObjects.Count == 1
                    && vm.StatusText.Contains("Geometry clash", StringComparison.OrdinalIgnoreCase)
                    && footerBadge.IsVisible && mcaBadge.IsVisible && traceBadge.IsVisible,
                $"Switching to Marinelli over an active attenuation plate must surface clash alerts everywhere (status='{vm.StatusText}')");

            foreach (var preset in new[] { DisplayThemePreset.CyberSlate, DisplayThemePreset.LightPublication })
            {
                vm.ColorSettings.ApplyPreset(preset);
                var sz2d = new Size(1176, 580);
                var schematic = new DetectorSchematicControl { DataContext = vm, ShowOverlays = true };
                schematic.SetVectorRenderer(false);
                var dock2d = new ViewportHudDock
                {
                    DataContext = vm,
                    ShowCameraControls = false,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 0, ViewportHudDock.DockBottomMargin)
                };
                var host2d = CreateViewportHost(schematic, dock2d);
                RenderComposite(host2d, sz2d, Path.Combine(artifacts, $"clash-2d-{preset}.png"));
                AssertRectInsideViewport(schematic.LastWarningBadgeBounds, sz2d, "2D Clash Banner", preset.ToString());
                AssertNoOverlap(schematic.LastWarningBadgeBounds, schematic.LastInfoCardBounds, $"{preset}: 2D Clash vs InfoCard");
                AssertNoOverlap(schematic.LastWarningBadgeBounds, schematic.LastLegendBounds, $"{preset}: 2D Clash vs Legend");
                AssertNoOverlap(schematic.LastWarningBadgeBounds, schematic.LastNavigationHudBounds, $"{preset}: 2D Clash vs NavHud");
                AssertNoOverlap(schematic.LastWarningBadgeBounds, dock2d.Bounds, $"{preset}: 2D Clash vs Dock");

                var preview2d = new DetectorSchematicControl { DataContext = vm, ShowOverlays = false };
                preview2d.SetVectorRenderer(false);
                RenderComposite(preview2d, new Size(460, 320), null);
                Require(preview2d.LastWarningBadgeBounds == default, "Setup dialog 2D preview must keep HUD warning banner hidden");

                var sz3d = new Size(1176, 492);
                var display3d = new EventDisplay3DControl { DataContext = vm, IsPureGeometryPreview = false };
                var dock3d = new ViewportHudDock
                {
                    DataContext = vm,
                    ShowCameraControls = true,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 0, ViewportHudDock.DockBottomMargin)
                };
                var host3d = CreateViewportHost(display3d, dock3d);
                RenderComposite(host3d, sz3d, Path.Combine(artifacts, $"clash-3d-{preset}.png"));
                AssertRectInsideViewport(display3d.LastWarningBadgeBounds, sz3d, "3D Clash Banner", preset.ToString());
                AssertNoOverlap(display3d.LastWarningBadgeBounds, display3d.LastAxisGizmoBounds, $"{preset}: 3D Clash vs AxisGizmo");
                AssertNoOverlap(display3d.LastWarningBadgeBounds, display3d.LastMouseGuideBounds, $"{preset}: 3D Clash vs MouseGuide");
                AssertNoOverlap(display3d.LastWarningBadgeBounds, dock3d.Bounds, $"{preset}: 3D Clash vs Dock");
                var legendCardBounds = new Rect(sz3d.Width - 225 - 14, 14, 225, 176);
                AssertNoOverlap(display3d.LastWarningBadgeBounds, legendCardBounds, $"{preset}: 3D Clash vs ParticleLegend");

                var preview3d = new EventDisplay3DControl { DataContext = vm, IsPureGeometryPreview = true };
                RenderComposite(preview3d, new Size(460, 320), null);
                Require(preview3d.LastWarningBadgeBounds == default, "Setup dialog 3D preview must keep HUD warning banner hidden");
            }

            var diskItem = sourceMenuItems.First(m => Equals(m.Tag, "point_disk") && (m.Header?.ToString()?.Contains("Disk", StringComparison.Ordinal) == true));
            diskItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Require(!vm.HasGeometryWarning && vm.GetGeometryWarningSummary().OverlappingCustomObjects.Count == 0
                    && !footerBadge.IsVisible && !mcaBadge.IsVisible && !traceBadge.IsVisible,
                "Returning to Point/Disk must clear geometry clash badges");

            // Reverse order: Marinelli Beaker first, then Attenuation Plate via Menu Bar -> live red clash without modal popup
            var noneItem = accessoryMenu.Items.OfType<MenuItem>()
                .Single(m => m.Tag is EnvironmentAccessoryOption { Id: "none" });
            noneItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            vm.StandoffDistanceMm = 5.0;
            marinelliItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            plateItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Require(vm.HasGeometryWarning && Math.Abs(vm.StandoffDistanceMm - 5.0) < 1e-6
                    && vm.GetGeometryWarningSummary().OverlappingCustomObjects.Count == 1
                    && vm.StatusText.Contains("Geometry clash", StringComparison.OrdinalIgnoreCase)
                    && footerBadge.IsVisible && mcaBadge.IsVisible && traceBadge.IsVisible,
                $"Selecting Plate over active Marinelli must surface red clash UI cleanly without shifting Marinelli standoff (status='{vm.StatusText}')");

            // Also verify in ExperimentSetupDialog: Marinelli first, then Low-Energy Filter disables Save and flags red banner after fit review
            noneItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var setupDlg = new ExperimentSetupDialog(vm, SetupSection.Environment);
            try
            {
                GuiBaselineCapture.ShowOffscreen(setupDlg, new Size(1280, 840));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var accBox = setupDlg.FindControl<ComboBox>("EnvironmentAccessoryComboBox")!;
                int filterIdx = vm.EnvironmentAccessories.ToList().FindIndex(a => a.Id == "low-energy-filter");
                accBox.SelectedIndex = filterIdx;
                var fit = ResultReviewRegression.Review(setupDlg);
                Require(fit.FindControl<TextBlock>("Details")!.Text!.Contains("geometry issues"),
                    "A clashing fit must disclose issues before modifying the draft");
                ResultReviewRegression.Respond(setupDlg, true);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Require(setupDlg.WorkingViewModel.HasGeometryWarning
                        && !setupDlg.FindControl<Button>("SaveButton")!.IsEnabled
                        && setupDlg.FindControl<Border>("CustomObjectsValidationBanner")!.IsVisible,
                    "Selecting Filter over Marinelli in ExperimentSetupDialog must display red validation clash and disable Save after review");
            }
            finally
            {
                setupDlg.FindControl<Button>("CancelButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertRectInsideViewport(Rect rect, Size viewport, string name, string tag)
    {
        Require(rect.Width > 0 && rect.Height > 0, $"{tag}: {name} bounds must be non-empty, got {rect}");
        Require(rect.Left >= 0 && rect.Top >= 0 && rect.Right <= viewport.Width + 0.5 && rect.Bottom <= viewport.Height + 0.5,
            $"{tag}: {name} {rect} clipped outside viewport {viewport}");
    }

    private static void AssertNoOverlap(Rect a, Rect b, string description)
    {
        Require(!a.Intersects(b), $"{description}: unexpected intersection between {a} and {b}");
    }

    private static Color CompositeOver(Color fg, Color bg)
    {
        double a = fg.A / 255.0;
        byte r = (byte)Math.Round(fg.R * a + bg.R * (1.0 - a));
        byte g = (byte)Math.Round(fg.G * a + bg.G * (1.0 - a));
        byte b = (byte)Math.Round(fg.B * a + bg.B * (1.0 - a));
        return Color.FromArgb(255, r, g, b);
    }

    private static double Contrast(Color a, Color b)
    {
        double Channel(byte value)
        {
            double s = value / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        double Luminance(Color c) => 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        double l1 = Luminance(a);
        double l2 = Luminance(b);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
