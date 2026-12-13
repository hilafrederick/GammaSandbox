using System;
using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace GammaSandbox.Services;

/// <summary>
/// Persistent state model for desktop window dimensions, coordinates, and maximization.
/// </summary>
public sealed class WindowSettings
{
    public double? Width { get; set; }
    public double? Height { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    public bool IsMaximized { get; set; }
}

/// <summary>
/// Service to manage desktop window state persistence, restoring maximized or windowed mode
/// (with exact dimensions and position) across application sessions.
/// </summary>
public static class WindowSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    /// <summary>
    /// Gets the full path to the window settings JSON file.
    /// Prefers a local "config" directory if running portably; otherwise defaults to standard %APPDATA%\GammaSandbox.
    /// </summary>
    public static string GetSettingsFilePath()
    {
        try
        {
            string localConfigDir = Path.Combine(AppContext.BaseDirectory, "config");
            if (Directory.Exists(localConfigDir))
            {
                return Path.Combine(localConfigDir, "window_state.json");
            }
        }
        catch
        {
            // Ignore filesystem errors probing local directory
        }

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string baseDir = string.IsNullOrWhiteSpace(appData)
            ? Path.Combine(AppContext.BaseDirectory, "config")
            : Path.Combine(appData, "GammaSandbox");

        return Path.Combine(baseDir, "window_state.json");
    }

    /// <summary>
    /// Reads saved window settings from disk, returning null if the file does not exist or cannot be parsed.
    /// </summary>
    public static WindowSettings? Load()
    {
        try
        {
            string path = GetSettingsFilePath();
            if (!File.Exists(path))
            {
                return null;
            }

            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            return JsonSerializer.Deserialize<WindowSettings>(json);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WindowSettingsService] Failed to load window settings: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Persists window settings to disk as formatted JSON.
    /// </summary>
    public static void Save(WindowSettings settings)
    {
        try
        {
            string path = GetSettingsFilePath();
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(path, json);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WindowSettingsService] Failed to save window settings: {ex.Message}");
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    private static bool IsWindowMaximizedOrZoomed(Window window)
    {
        if (window.WindowState == WindowState.Maximized)
        {
            return true;
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                var handle = window.TryGetPlatformHandle()?.Handle;
                if (handle.HasValue && handle.Value != IntPtr.Zero)
                {
                    if (IsZoomed(handle.Value))
                    {
                        return true;
                    }
                }
            }
            catch
            {
                // Fallback to Avalonia managed state
            }
        }

        return false;
    }

    private static bool IsWindowMinimizedOrIconic(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
        {
            return true;
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                var handle = window.TryGetPlatformHandle()?.Handle;
                if (handle.HasValue && handle.Value != IntPtr.Zero)
                {
                    if (IsIconic(handle.Value))
                    {
                        return true;
                    }
                }
            }
            catch
            {
                // Fallback to Avalonia managed state
            }
        }

        return false;
    }

    // Positions are monitor pixels. Client sizes and minimums are DIPs. Reserve the frame
    // and title bar before choosing a compact client size on a scaled or reduced work area.
    internal static (Size Size, PixelPoint Position, Size Minimum) FitToArea(
        PixelRect area, double scale, Size requested, PixelPoint position, Size minimum)
    {
        double maxWidth = Math.Max(1, Math.Floor(area.Width / scale) - 16);
        double maxHeight = Math.Max(1, Math.Floor(area.Height / scale) - 40);
        var fit = new Size(Math.Min(minimum.Width, maxWidth), Math.Min(minimum.Height, maxHeight));
        var size = new Size(Math.Clamp(requested.Width, fit.Width, maxWidth), Math.Clamp(requested.Height, fit.Height, maxHeight));
        int x = Math.Clamp(position.X, area.X, Math.Max(area.X, area.Right - (int)Math.Ceiling((size.Width + 16) * scale)));
        int y = Math.Clamp(position.Y, area.Y, Math.Max(area.Y, area.Bottom - (int)Math.Ceiling((size.Height + 40) * scale)));
        return (size, new PixelPoint(x, y), fit);
    }

    // Fit once per working area, not on each drag. A monitor can change usable
    // dimensions without a DPI change, for example when a display disconnects.
    internal static void TrackWorkingArea(Window window)
    {
        var minimum = new Size(window.MinWidth, window.MinHeight);
        double heightLimit = window.MaxHeight;
        (PixelRect Area, double Scale)? previous = null;
        window.Opened += (_, _) =>
        {
            var screens = window.Screens;
            screens.Changed += Update;
            window.ScalingChanged += Update;
            window.PositionChanged += Update;
            window.Closed += (_, _) =>
            {
                screens.Changed -= Update;
                window.ScalingChanged -= Update;
                window.PositionChanged -= Update;
            };
            Update(null, EventArgs.Empty);
        };

        void Update(object? sender, EventArgs args)
        {
            var screens = window.Screens;
            var screen = previous == null && window.WindowStartupLocation == WindowStartupLocation.CenterOwner
                && window.Owner is Window owner ? screens.ScreenFromWindow(owner) : screens.ScreenFromWindow(window);
            // A manually positioned window may intentionally start offscreen.
            if (screen == null && previous == null && window.WindowStartupLocation == WindowStartupLocation.Manual)
                return;
            screen ??= screens.Primary;
            if (screen is not { WorkingArea.Width: > 0, WorkingArea.Height: > 0, Scaling: > 0 } ||
                previous == (screen.WorkingArea, screen.Scaling)) return;
            previous = (screen.WorkingArea, screen.Scaling);
            FitWindow(window, screen.WorkingArea, screen.Scaling, minimum, heightLimit);
        }
    }

    internal static void FitWindow(Window window, PixelRect area, double scale, Size minimum, double heightLimit)
    {
        var fit = FitToArea(area, scale, window.ClientSize, window.Position, minimum);
        window.MinWidth = fit.Minimum.Width;
        window.MinHeight = fit.Minimum.Height;
        if (window.SizeToContent.HasFlag(SizeToContent.Height))
            window.MaxHeight = Math.Min(heightLimit, Math.Max(1, Math.Floor(area.Height / scale) - 40));
        if (window.WindowState != WindowState.Normal) return;
        if (fit.Size.Width != window.ClientSize.Width) window.Width = fit.Size.Width;
        if (!window.SizeToContent.HasFlag(SizeToContent.Height) && fit.Size.Height != window.ClientSize.Height)
            window.Height = fit.Size.Height;
        if (window.Position != fit.Position) window.Position = fit.Position;
    }

    /// <summary>
    /// Restores the window's previous size, position, and maximized state, and hooks into lifecycle
    /// events to ensure un-maximized bounds and window state are saved on exit.
    /// </summary>
    public static void Manage(Window window)
    {
        TrackWorkingArea(window);
        var settings = Load();

        double defaultWidth = window.Width > 0 ? window.Width : 1400;
        double defaultHeight = window.Height > 0 ? window.Height : 880;
        double normalWidth = defaultWidth;
        double normalHeight = defaultHeight;
        PixelPoint normalPosition = window.Position;
        bool hasNormalPosition = false;
        WindowState lastNonMinimizedState = WindowState.Normal;

        if (settings != null)
        {
            // Detect if previously saved settings were corrupted with maximized screen dimensions or border offsets
            bool isCorruptedMaximizedMetrics = false;

            if (settings.X.HasValue && settings.Y.HasValue && (settings.X.Value < 0 || settings.Y.Value < 0))
            {
                if (window.Screens != null && window.Screens.All.Count > 0)
                {
                    var primary = window.Screens.Primary ?? window.Screens.All[0];
                    if (primary.WorkingArea.X == 0 && primary.WorkingArea.Y == 0 && settings.X.Value >= -30 && settings.Y.Value >= -30)
                    {
                        isCorruptedMaximizedMetrics = true;
                    }
                }
                else
                {
                    isCorruptedMaximizedMetrics = true;
                }
            }

            if (!isCorruptedMaximizedMetrics && settings.Width.HasValue && settings.Height.HasValue && window.Screens != null && window.Screens.All.Count > 0)
            {
                var primary = window.Screens.Primary ?? window.Screens.All[0];
                double screenWorkW = primary.WorkingArea.Width / primary.Scaling;
                double screenWorkH = primary.WorkingArea.Height / primary.Scaling;
                if (Math.Abs(settings.Width.Value - screenWorkW) <= 5 && Math.Abs(settings.Height.Value - screenWorkH) <= 5)
                {
                    isCorruptedMaximizedMetrics = true;
                }
            }

            if (isCorruptedMaximizedMetrics)
            {
                // Discard corrupted screen-filling metrics and reset restored dimensions to defaults
                normalWidth = defaultWidth;
                normalHeight = defaultHeight;
                window.Width = defaultWidth;
                window.Height = defaultHeight;
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

                if (settings.IsMaximized)
                {
                    lastNonMinimizedState = WindowState.Maximized;
                    window.WindowState = WindowState.Maximized;
                }
                else
                {
                    lastNonMinimizedState = WindowState.Normal;
                    window.WindowState = WindowState.Normal;
                }
            }
            else
            {
                if (settings.Width.HasValue &&
                    !double.IsNaN(settings.Width.Value) &&
                    !double.IsInfinity(settings.Width.Value) &&
                    settings.Width.Value >= window.MinWidth)
                {
                    window.Width = settings.Width.Value;
                    normalWidth = settings.Width.Value;
                }

                if (settings.Height.HasValue &&
                    !double.IsNaN(settings.Height.Value) &&
                    !double.IsInfinity(settings.Height.Value) &&
                    settings.Height.Value >= window.MinHeight)
                {
                    window.Height = settings.Height.Value;
                    normalHeight = settings.Height.Value;
                }

                if (settings.X.HasValue && settings.Y.HasValue)
                {
                    var targetPos = new PixelPoint(settings.X.Value, settings.Y.Value);
                    if (IsPositionOnScreen(window, targetPos, normalWidth, normalHeight))
                    {
                        window.WindowStartupLocation = WindowStartupLocation.Manual;
                        window.Position = targetPos;
                        normalPosition = targetPos;
                        hasNormalPosition = true;
                    }
                    else
                    {
                        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                    }
                }

                if (settings.IsMaximized)
                {
                    lastNonMinimizedState = WindowState.Maximized;
                    window.WindowState = WindowState.Maximized;
                }
                else
                {
                    lastNonMinimizedState = WindowState.Normal;
                    window.WindowState = WindowState.Normal;
                }
            }
        }

        var screen = (hasNormalPosition ? window.Screens?.ScreenFromPoint(normalPosition) : null) ?? window.Screens?.Primary;
        if (screen is { WorkingArea.Width: > 0, WorkingArea.Height: > 0, Scaling: > 0 })
        {
            var fit = FitToArea(screen.WorkingArea, screen.Scaling, new Size(normalWidth, normalHeight),
                normalPosition, new Size(window.MinWidth, window.MinHeight));
            window.MinWidth = fit.Minimum.Width;
            window.MinHeight = fit.Minimum.Height;
            window.Width = normalWidth = fit.Size.Width;
            window.Height = normalHeight = fit.Size.Height;
            if (hasNormalPosition) window.Position = normalPosition = fit.Position;
        }

        // Track state transitions (Normal vs Maximized vs Minimized) and explicit dimension changes
        window.PropertyChanged += (s, e) =>
        {
            if (e.Property == Window.WindowStateProperty)
            {
                var cur = window.WindowState;
                if (cur != WindowState.Minimized)
                {
                    lastNonMinimizedState = cur;
                }

                if (cur == WindowState.Normal)
                {
                    // Restored back to Normal mode: synchronize unmaximized dimensions and position
                    if (window.Bounds.Width >= window.MinWidth)
                    {
                        normalWidth = window.Bounds.Width;
                    }
                    if (window.Bounds.Height >= window.MinHeight)
                    {
                        normalHeight = window.Bounds.Height;
                    }
                    if (hasNormalPosition || window.Position.X != 0 || window.Position.Y != 0)
                    {
                        normalPosition = window.Position;
                        hasNormalPosition = true;
                    }
                }
            }
            else if (window.WindowState == WindowState.Normal && !IsWindowMaximizedOrZoomed(window) && !IsWindowMinimizedOrIconic(window))
            {
                if (e.Property == Window.WidthProperty && window.Width >= window.MinWidth && !double.IsNaN(window.Width) && !double.IsInfinity(window.Width))
                {
                    normalWidth = window.Width;
                }
                else if (e.Property == Window.HeightProperty && window.Height >= window.MinHeight && !double.IsNaN(window.Height) && !double.IsInfinity(window.Height))
                {
                    normalHeight = window.Height;
                }
            }
        };

        // Track normal window coordinates when not maximized/minimized
        window.PositionChanged += (s, e) =>
        {
            if (window.WindowState == WindowState.Normal && !IsWindowMaximizedOrZoomed(window) && !IsWindowMinimizedOrIconic(window))
            {
                normalPosition = e.Point;
                hasNormalPosition = true;
            }
        };

        // Track normal window size when not maximized/minimized
        window.SizeChanged += (s, e) =>
        {
            if (window.WindowState == WindowState.Normal && !IsWindowMaximizedOrZoomed(window) && !IsWindowMinimizedOrIconic(window))
            {
                if (e.NewSize.Width >= window.MinWidth)
                {
                    normalWidth = e.NewSize.Width;
                }
                if (e.NewSize.Height >= window.MinHeight)
                {
                    normalHeight = e.NewSize.Height;
                }
            }
        };

        // Persist final window bounds and maximized state on exit
        window.Closing += (s, e) =>
        {
            SaveWindowState();
        };

        void SaveWindowState()
        {
            try
            {
                bool isMaximized = IsWindowMaximizedOrZoomed(window) ||
                                  (window.WindowState == WindowState.Minimized && lastNonMinimizedState == WindowState.Maximized);

                double saveWidth = normalWidth;
                double saveHeight = normalHeight;
                int? saveX = hasNormalPosition ? normalPosition.X : null;
                int? saveY = hasNormalPosition ? normalPosition.Y : null;

                if (window.WindowState == WindowState.Normal && !IsWindowMaximizedOrZoomed(window) && !IsWindowMinimizedOrIconic(window))
                {
                    if (window.Bounds.Width >= window.MinWidth)
                    {
                        saveWidth = window.Bounds.Width;
                    }
                    else if (window.Width >= window.MinWidth && !double.IsNaN(window.Width) && !double.IsInfinity(window.Width))
                    {
                        saveWidth = window.Width;
                    }

                    if (window.Bounds.Height >= window.MinHeight)
                    {
                        saveHeight = window.Bounds.Height;
                    }
                    else if (window.Height >= window.MinHeight && !double.IsNaN(window.Height) && !double.IsInfinity(window.Height))
                    {
                        saveHeight = window.Height;
                    }

                    saveX = window.Position.X;
                    saveY = window.Position.Y;
                }

                Save(new WindowSettings
                {
                    Width = Math.Round(saveWidth, 1),
                    Height = Math.Round(saveHeight, 1),
                    X = saveX,
                    Y = saveY,
                    IsMaximized = isMaximized
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[WindowSettingsService] Error saving window state: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Validates that the window position intersects the working area of an active connected screen.
    /// Prevents windows from launching off-screen when monitors are disconnected.
    /// </summary>
    private static bool IsPositionOnScreen(Window window, PixelPoint pos, double width, double height)
    {
        var screens = window.Screens;
        if (screens == null || screens.All.Count == 0)
        {
            return true;
        }

        foreach (var screen in screens.All)
        {
            var workArea = screen.WorkingArea;

            // Reject negative maximized border offsets on a screen whose working area begins at (0, 0)
            if (workArea.X == 0 && workArea.Y == 0 && (pos.X < 0 || pos.Y < 0))
            {
                continue;
            }

            // Test title bar grab region (~50px from left, 20px from top)
            int testX = pos.X + 50;
            int testY = pos.Y + 20;

            if (testX >= workArea.X && testX < workArea.X + workArea.Width &&
                testY >= workArea.Y && testY < workArea.Y + workArea.Height)
            {
                return true;
            }

            // Test window area intersection
            var windowRect = new PixelRect(pos.X, pos.Y, Math.Max(100, (int)width), Math.Max(50, (int)height));
            var intersection = workArea.Intersect(windowRect);
            if (intersection.Width >= 100 && intersection.Height >= 50)
            {
                return true;
            }
        }

        return false;
    }
}
