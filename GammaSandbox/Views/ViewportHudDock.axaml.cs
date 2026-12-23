using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

/// <summary>
/// Shared Fusion 360-style floating bottom-center HUD capsule used in both
/// the 3D Event Display and 2D Geometry Schematic viewports.
/// </summary>
public partial class ViewportHudDock : UserControl
{
    public const double DockBottomMargin = 14.0;
    public const double EstimatedDockHeight = 40.0;
    public const double Estimated2DDockWidth = 284.0;
    public const double Estimated3DDockWidth = 536.0;
    public const double HorizontalClearanceGap = 16.0;

    public static readonly StyledProperty<bool> ShowCameraControlsProperty =
        AvaloniaProperty.Register<ViewportHudDock, bool>(nameof(ShowCameraControls), defaultValue: false);

    public static readonly StyledProperty<bool> IsOrthographicProperty =
        AvaloniaProperty.Register<ViewportHudDock, bool>(nameof(IsOrthographic), defaultValue: false);

    private MainViewModel? _vm;
    private EventDisplayColorSettings? _colorSettings;

    public ViewportHudDock()
    {
        InitializeComponent();
        UpdateCameraControlsVisibility();
        UpdateProjectionVisuals();
        ApplyThemeForColorSettings(null);
    }

    public bool ShowCameraControls
    {
        get => GetValue(ShowCameraControlsProperty);
        set => SetValue(ShowCameraControlsProperty, value);
    }

    public bool IsOrthographic
    {
        get => GetValue(IsOrthographicProperty);
        set => SetValue(IsOrthographicProperty, value);
    }

    internal bool HasOpenFlyout => BtnThemeColors.Flyout?.IsOpen == true || BtnCameraViews.Flyout?.IsOpen == true ||
        BtnFit.Flyout?.IsOpen == true || BtnLayers.Flyout?.IsOpen == true;

    public bool IsLightCanvasTheme { get; private set; }
    public Color EffectiveBackgroundColor { get; private set; }
    public Color EffectiveForegroundColor { get; private set; }
    public Color EffectiveBorderColor { get; private set; }

    public event EventHandler? ResetViewRequested;
    public event EventHandler? ProjectionToggled;
    public event EventHandler<string>? CameraPresetSelected;

    /// <summary>
    /// Computes the safe horizontal right edge (canvas X coordinate) for bottom-left
    /// overlays so they remain clear of this centered bottom dock.
    /// </summary>
    public static double GetLeftZoneMaxX(double viewportWidth, bool showCameraControls)
    {
        double dockHalfW = (showCameraControls ? Estimated3DDockWidth : Estimated2DDockWidth) * 0.5;
        return Math.Max(220.0, viewportWidth * 0.5 - dockHalfW - HorizontalClearanceGap);
    }

    /// <summary>
    /// Computes the safe horizontal left edge (canvas X coordinate) for bottom-right
    /// overlays so they remain clear of this centered bottom dock.
    /// </summary>
    public static double GetRightZoneMinX(double viewportWidth, bool showCameraControls)
    {
        double dockHalfW = (showCameraControls ? Estimated3DDockWidth : Estimated2DDockWidth) * 0.5;
        return viewportWidth * 0.5 + dockHalfW + HorizontalClearanceGap;
    }

    public void RefreshThemeAppearance() => ApplyThemeForColorSettings(_colorSettings);

    internal void ConnectGeometryStyle(EventDisplay3DControl viewport)
    {
        AppearancePicker.SetGeometryViewport(viewport);
        ToolTip.SetTip(BtnThemeColors, "Geometry style, theme and colors");
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShowCameraControlsProperty)
        {
            UpdateCameraControlsVisibility();
        }
        else if (change.Property == IsOrthographicProperty)
        {
            UpdateProjectionVisuals();
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        AttachDataContext(DataContext as MainViewModel);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachDataContext(DataContext as MainViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DetachListeners();
    }

    private void AttachDataContext(MainViewModel? vm)
    {
        DetachListeners();
        _vm = vm;
        _colorSettings = vm?.ColorSettings;
        if (_vm != null)
        {
            _vm.PropertyChanged += OnViewModelPropertyChanged;
        }
        if (_colorSettings != null)
        {
            _colorSettings.PropertyChanged += OnColorSettingsChanged;
        }
        ApplyThemeForColorSettings(_colorSettings);
    }

    private void DetachListeners()
    {
        if (_vm != null)
        {
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
            _vm = null;
        }
        if (_colorSettings != null)
        {
            _colorSettings.PropertyChanged -= OnColorSettingsChanged;
            _colorSettings = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(MainViewModel.ColorSettings))
        {
            AttachDataContext(_vm);
        }
    }

    private void OnColorSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        ApplyThemeForColorSettings(_colorSettings);
    }

    private void UpdateCameraControlsVisibility()
    {
        if (CameraControlsGroup != null)
        {
            CameraControlsGroup.IsVisible = ShowCameraControls;
        }
    }

    private void UpdateProjectionVisuals()
    {
        if (ProjectionLabel != null)
        {
            ProjectionLabel.Text = IsOrthographic ? "Orthographic" : "Perspective";
        }
        if (BtnProjectionToggle != null)
        {
            ToolTip.SetTip(BtnProjectionToggle, IsOrthographic
                ? "Current: Orthographic (CAD parallel) — click to switch to Perspective"
                : "Current: 3D Perspective — click to switch to Orthographic (CAD parallel)");
        }
        if (ProjectionIconPath != null)
        {
            // Distinct crisp vector icon for perspective vs parallel orthographic projection
            ProjectionIconPath.Data = Geometry.Parse(IsOrthographic
                ? "M 2,2.5 L 12,2.5 L 12,11.5 L 2,11.5 Z M 2,6.5 L 12,6.5 M 7,2.5 L 7,11.5"
                : "M 7,1.5 L 12.5,4.2 L 12.5,9.8 L 7,12.5 L 1.5,9.8 L 1.5,4.2 Z M 7,1.5 L 7,7 M 7,7 L 12.5,4.2 M 7,7 L 1.5,4.2");
        }
    }

    private void ApplyThemeForColorSettings(EventDisplayColorSettings? settings)
    {
        Color canvasBg = settings?.BackgroundColor ?? Color.Parse(EventDisplayColorSettings.DefaultBackgroundHex);
        double luma = canvasBg.R * 0.299 + canvasBg.G * 0.587 + canvasBg.B * 0.114;
        bool isLight = luma > 130.0;
        bool isMonochrome = settings?.IsMonochrome ?? false;
        bool isWarmPaper = settings?.UsesWarmPaper ?? false;

        IsLightCanvasTheme = isLight;

        Color surface;
        Color border;
        Color foreground;
        Color hover;
        Color pressed;
        Color divider;
        Color swatchRing;
        string shadowSpec;

        if (isLight)
        {
            if (isMonochrome)
            {
                surface = Color.FromArgb(242, 245, 245, 245);
                border = Color.FromArgb(220, 163, 163, 163);
                foreground = Color.Parse("#171717");
                hover = Color.FromArgb(28, 23, 23, 23);
                pressed = Color.FromArgb(46, 23, 23, 23);
                divider = Color.FromArgb(90, 115, 115, 115);
                swatchRing = Color.Parse("#525252");
            }
            else if (isWarmPaper)
            {
                surface = Color.FromArgb(242, 250, 246, 238);
                border = Color.FromArgb(216, 168, 152, 128);
                foreground = Color.Parse("#2B2118");
                hover = Color.FromArgb(26, 43, 33, 24);
                pressed = Color.FromArgb(44, 43, 33, 24);
                divider = Color.FromArgb(88, 130, 110, 88);
                swatchRing = Color.Parse("#655247");
            }
            else
            {
                surface = Color.FromArgb(240, 248, 250, 252);
                border = Color.FromArgb(220, 148, 163, 184);
                foreground = Color.Parse("#0F172A");
                hover = Color.FromArgb(26, 15, 23, 42);
                pressed = Color.FromArgb(46, 15, 23, 42);
                divider = Color.FromArgb(85, 100, 116, 139);
                swatchRing = Color.Parse("#64748B");
            }
            shadowSpec = "0 4 16 0 #240F172A, 0 1 3 0 #180F172A";
        }
        else
        {
            // Dark canvas (black, navy, obsidian, slate): elevated dark translucent slate pill
            // guarantees clear separation from #000000, #020617, #0B192C, and #121113.
            if (isMonochrome)
            {
                surface = Color.FromArgb(236, 30, 30, 32);
                border = Color.FromArgb(160, 163, 163, 163);
                foreground = Color.Parse("#F5F5F5");
                hover = Color.FromArgb(38, 245, 245, 245);
                pressed = Color.FromArgb(58, 245, 245, 245);
                divider = Color.FromArgb(95, 163, 163, 163);
                swatchRing = Color.Parse("#D4D4D4");
            }
            else
            {
                surface = Color.FromArgb(234, 24, 32, 46);
                border = Color.FromArgb(145, 148, 163, 184);
                foreground = Color.Parse("#F1F5F9");
                hover = Color.FromArgb(38, 248, 250, 252);
                pressed = Color.FromArgb(58, 248, 250, 252);
                divider = Color.FromArgb(95, 148, 163, 184);
                swatchRing = Color.Parse("#CBD5E1");
            }
            shadowSpec = "0 6 20 0 #66000000, 0 1 4 0 #44000000";
        }

        Color swatch = settings?.CrystalColor ?? Color.Parse("#38BDF8");

        EffectiveBackgroundColor = surface;
        EffectiveForegroundColor = foreground;
        EffectiveBorderColor = border;

        UpdateBrushResource("DockSurfaceBrush", surface);
        UpdateBrushResource("DockBorderBrush", border);
        UpdateBrushResource("DockForegroundBrush", foreground);
        UpdateBrushResource("DockHoverBrush", hover);
        UpdateBrushResource("DockPressedBrush", pressed);
        UpdateBrushResource("DockDividerBrush", divider);
        UpdateBrushResource("DockSwatchBrush", swatch);
        UpdateBrushResource("DockSwatchRingBrush", swatchRing);

        if (DockCapsule != null)
        {
            DockCapsule.BoxShadow = BoxShadows.Parse(shadowSpec);
        }
    }

    private void UpdateBrushResource(string key, Color color)
    {
        if (Resources.TryGetValue(key, out var existing) && existing is SolidColorBrush brush)
        {
            brush.Color = color;
        }
        else
        {
            Resources[key] = new SolidColorBrush(color);
        }
    }

    private void OnResetClick(object? sender, RoutedEventArgs e)
    {
        ResetViewRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnProjectionClick(object? sender, RoutedEventArgs e)
    {
        ProjectionToggled?.Invoke(this, EventArgs.Empty);
    }

    private void OnIsometricClick(object? sender, RoutedEventArgs e) => CameraPresetSelected?.Invoke(this, "Isometric");
    private void OnTopClick(object? sender, RoutedEventArgs e) => CameraPresetSelected?.Invoke(this, "Top");
    private void OnBottomClick(object? sender, RoutedEventArgs e) => CameraPresetSelected?.Invoke(this, "Bottom");
    private void OnSideClick(object? sender, RoutedEventArgs e) => CameraPresetSelected?.Invoke(this, "Side");
    private void OnFrontClick(object? sender, RoutedEventArgs e) => CameraPresetSelected?.Invoke(this, "Front");
}
