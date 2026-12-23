using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia;
using GammaSandbox.Services;

namespace GammaSandbox.Views;

internal static class GpuViewportPreference
{
    private static readonly object s_gate = new();
    private static ViewportPreferences s_saved = new();
    private static Preferred3DBackend s_active3D = Preferred3DBackend.Compatibility;
    private static Preferred2DBackend s_active2D = Preferred2DBackend.Classic;
    private static string? s_activeAdapter;
    private static string s_active3DSource = "default";
    private static string s_active2DSource = "default";
    private static bool s_simulateNoFrameWatchdog;
    private static bool s_sentinelWritten;
    private static bool s_initialized;
    private static string? s_startupRecoveryMessage;
    private static string s_compositorRequest = "Default platform compositor";
    private static string? s_requestedAdapter;
    private static string? s_lastGlInfo;
    private static string? s_lastAdapterWarning;
    private static readonly List<string> s_adapterCandidates = [];

    static GpuViewportPreference()
    {
        InitializeFromEnvironmentAndPreferences();
    }

    internal static void InitializeFromEnvironmentAndPreferences()
    {
        lock (s_gate)
        {
            s_saved = ViewportPreferencesService.Load();
            s_startupRecoveryMessage = null;
            s_lastAdapterWarning = null;
            s_adapterCandidates.Clear();
            s_sentinelWritten = false;
            s_simulateNoFrameWatchdog = string.Equals(
                Environment.GetEnvironmentVariable("GS_3D_TEST_NO_FRAME"), "1", StringComparison.OrdinalIgnoreCase);

            string? env3D = Environment.GetEnvironmentVariable("GS_3D_BACKEND")?.Trim();
            if (!string.IsNullOrEmpty(env3D))
            {
                if (string.Equals(env3D, "software-watchdog", StringComparison.OrdinalIgnoreCase))
                {
                    s_active3D = Preferred3DBackend.Auto;
                    s_simulateNoFrameWatchdog = true;
                    s_active3DSource = "environment (GS_3D_BACKEND=software-watchdog)";
                }
                else if (ViewportPreferencesService.TryParse3DBackend(env3D, out var parsed3D))
                {
                    s_active3D = parsed3D;
                    s_active3DSource = $"environment (GS_3D_BACKEND={env3D})";
                }
                else
                {
                    s_active3D = Preferred3DBackend.Software;
                    s_active3DSource = $"environment fallback (unknown GS_3D_BACKEND='{env3D}')";
                    Log($"Unknown GS_3D_BACKEND '{env3D}'; using safe Software 3D mode.");
                }
            }
            else
            {
                s_active3D = s_saved.ThreeDBackend;
                s_active3DSource = FileBackedLabel();
            }

            string? env2D = Environment.GetEnvironmentVariable("GS_2D_BACKEND")?.Trim();
            if (!string.IsNullOrEmpty(env2D) && ViewportPreferencesService.TryParse2DBackend(env2D, out var parsed2D))
            {
                s_active2D = parsed2D;
                s_active2DSource = $"environment (GS_2D_BACKEND={env2D})";
            }
            else
            {
                s_active2D = s_saved.TwoDBackend;
                s_active2DSource = FileBackedLabel();
            }

            string? envAdapter = Environment.GetEnvironmentVariable("GS_3D_ADAPTER")?.Trim();
            s_activeAdapter = !string.IsNullOrWhiteSpace(envAdapter)
                ? envAdapter
                : (!string.IsNullOrWhiteSpace(s_saved.PreferredAdapter) ? s_saved.PreferredAdapter.Trim() : null);

            // Startup-safe recovery: if a prior GPU startup exited/crashed before finishing initialization,
            // force Software 3D for this launch while preserving the user's saved preference for inspection/retry.
            if (OperatingSystem.IsWindows() &&
                s_active3D is Preferred3DBackend.Auto or Preferred3DBackend.Gpu &&
                !s_simulateNoFrameWatchdog &&
                ViewportPreferencesService.HasPendingGpuStartupSentinel(out var priorInfo))
            {
                s_active3D = Preferred3DBackend.Software;
                s_active3DSource = "startup-safe recovery";
                s_startupRecoveryMessage =
                    "A previous GPU startup did not finish cleanly. GammaSandbox started in Software 3D compatibility mode. " +
                    "Open View → Appearance → Renderer preferences to retry GPU or save Software/Compatibility mode.";
                Log(s_startupRecoveryMessage + (string.IsNullOrWhiteSpace(priorInfo) ? "" : $" Prior attempt: {priorInfo}"));
            }

            s_initialized = true;
        }
    }

    private static string FileBackedLabel() =>
        System.IO.File.Exists(ViewportPreferencesService.GetPreferencesFilePath())
            ? "saved preference"
            : "default";

    internal static ViewportPreferences SavedPreferences { get { lock (s_gate) return s_saved; } }
    internal static Preferred3DBackend Active3DBackend { get { lock (s_gate) return s_active3D; } }
    internal static Preferred2DBackend Active2DBackend { get { lock (s_gate) return s_active2D; } }
    internal static string? ActiveAdapterPreference { get { lock (s_gate) return s_activeAdapter; } }
    internal static string Active3DSource { get { lock (s_gate) return s_active3DSource; } }
    internal static string Active2DSource { get { lock (s_gate) return s_active2DSource; } }
    internal static string? StartupRecoveryMessage { get { lock (s_gate) return s_startupRecoveryMessage; } }
    internal static string? LastGlInfo { get { lock (s_gate) return s_lastGlInfo; } }
    internal static string? LastAdapterWarning { get { lock (s_gate) return s_lastAdapterWarning; } }
    internal static string CompositorRequest { get { lock (s_gate) return s_compositorRequest; } }
    internal static string? RequestedAdapter { get { lock (s_gate) return s_requestedAdapter; } }
    internal static IReadOnlyList<string> AdapterCandidates { get { lock (s_gate) return s_adapterCandidates.ToArray(); } }

    /// <summary>True when native scene loading/rendering is enabled for 3D (GPU, Auto, or Software 3D).</summary>
    internal static bool Requested
    {
        get
        {
            lock (s_gate)
            {
                return s_active3D is Preferred3DBackend.Auto or Preferred3DBackend.Gpu or Preferred3DBackend.Software;
            }
        }
    }

    /// <summary>True when the OpenGL ES / ANGLE path should be attempted on Windows.</summary>
    internal static bool GlAttemptAllowed
    {
        get
        {
            lock (s_gate)
            {
                return OperatingSystem.IsWindows() &&
                    s_active3D is Preferred3DBackend.Auto or Preferred3DBackend.Gpu;
            }
        }
    }

    internal static bool ForceSoftwareCompositor
    {
        get
        {
            lock (s_gate)
            {
                return s_active3D == Preferred3DBackend.Software || s_simulateNoFrameWatchdog;
            }
        }
    }

    internal static bool ForceNativeSoftware3D
    {
        get
        {
            lock (s_gate)
            {
                return s_active3D == Preferred3DBackend.Software && !s_simulateNoFrameWatchdog;
            }
        }
    }

    internal static bool DefaultVector2D
    {
        get
        {
            lock (s_gate)
            {
                return s_active2D == Preferred2DBackend.Vector;
            }
        }
    }

    internal static void ReloadSavedPreferences()
    {
        lock (s_gate)
        {
            s_saved = ViewportPreferencesService.Load();
        }
    }

    internal static bool IsRestartRequired(ViewportPreferences candidate)
    {
        lock (s_gate)
        {
            string? candidateAdapter = string.IsNullOrWhiteSpace(candidate.PreferredAdapter)
                ? null
                : candidate.PreferredAdapter.Trim();
            return candidate.ThreeDBackend != s_active3D ||
                   !string.Equals(candidateAdapter, s_activeAdapter, StringComparison.OrdinalIgnoreCase);
        }
    }

    internal static bool TrySaveOpacityPreferences(int particleTrackOpacityPercent, int surfaceFillOpacityPercent, out string? error)
    {
        ViewportPreferences candidate;
        lock (s_gate)
        {
            candidate = s_saved with
            {
                ParticleTrackOpacityPercent = Math.Clamp(particleTrackOpacityPercent, 0, 100),
                SurfaceFillOpacityPercent = Math.Clamp(surfaceFillOpacityPercent, 0, 100)
            };
        }
        if (!ViewportPreferencesService.Save(candidate, out error)) return false;
        lock (s_gate) s_saved = candidate;
        return true;
    }

    internal static bool TrySavePreferences(ViewportPreferences candidate, out string? error)
    {
        if (!ViewportPreferencesService.Save(candidate, out error)) return false;
        lock (s_gate)
        {
            s_saved = candidate;
            // Clear any startup recovery notice after user saves an explicit choice.
            if (candidate.ThreeDBackend != Preferred3DBackend.Auto &&
                candidate.ThreeDBackend != Preferred3DBackend.Gpu)
            {
                ViewportPreferencesService.ClearGpuStartupSentinel();
            }
        }
        return true;
    }

    internal static AppBuilder Configure(AppBuilder builder)
    {
        if (!s_initialized) InitializeFromEnvironmentAndPreferences();

        bool requested;
        bool forceSoftwareCompositor;
        string? adapter;
        Preferred3DBackend mode;
        lock (s_gate)
        {
            requested = OperatingSystem.IsWindows() &&
                s_active3D is Preferred3DBackend.Auto or Preferred3DBackend.Gpu or Preferred3DBackend.Software;
            forceSoftwareCompositor = s_active3D == Preferred3DBackend.Software || s_simulateNoFrameWatchdog;
            adapter = s_activeAdapter;
            mode = s_active3D;
        }

        if (!requested)
        {
            lock (s_gate) s_compositorRequest = "Default platform compositor (Classic compatibility)";
            return builder;
        }

        if (!forceSoftwareCompositor && mode is Preferred3DBackend.Auto or Preferred3DBackend.Gpu)
        {
            ViewportPreferencesService.WriteGpuStartupSentinel(mode.ToString(), adapter);
            lock (s_gate) s_sentinelWritten = true;
        }

        string modeLabel = forceSoftwareCompositor ? "Software" : "AngleEgl with Software fallback";
        lock (s_gate)
        {
            s_compositorRequest = modeLabel;
            s_requestedAdapter = adapter ?? "default";
        }
        Log($"Requested backend {modeLabel} ({mode}, {Active3DSource}), adapter {adapter ?? "default"}");

        var options = new Win32PlatformOptions
        {
            RenderingMode = forceSoftwareCompositor
                ? [Win32RenderingMode.Software]
                : [Win32RenderingMode.AngleEgl, Win32RenderingMode.Software]
        };

        if (!string.IsNullOrWhiteSpace(adapter))
        {
            options.GraphicsAdapterSelectionCallback = adapters =>
            {
                int? selected = null;
                bool ambiguous = false;
                int fallback = 0;
                lock (s_gate) s_adapterCandidates.Clear();
                for (int i = 0; i < adapters.Count; i++)
                {
                    string? description = adapters[i].Description;
                    lock (s_gate) s_adapterCandidates.Add(description ?? $"Adapter #{i}");
                    Log($"Compositor adapter candidate [{i}] {description}");
                    if (string.Compare(description, adapters[fallback].Description, StringComparison.OrdinalIgnoreCase) > 0)
                        fallback = i;
                    if (description?.Contains(adapter, StringComparison.OrdinalIgnoreCase) != true) continue;
                    ambiguous |= selected.HasValue;
                    selected = i;
                }
                if (selected is int match && !ambiguous)
                {
                    string chosen = adapters[match].Description ?? $"Adapter #{match}";
                    lock (s_gate)
                    {
                        s_requestedAdapter = chosen;
                        s_lastAdapterWarning = null;
                    }
                    Log($"Compositor requested {chosen}");
                    return match;
                }
                string fallbackDesc = adapters.Count > 0 ? adapters[fallback].Description ?? $"Adapter #{fallback}" : "none";
                string warning = $"Could not resolve a unique adapter for '{adapter}'. Falling back to {fallbackDesc}.";
                lock (s_gate)
                {
                    s_requestedAdapter = fallbackDesc;
                    s_lastAdapterWarning = warning;
                }
                Log(warning);
                return fallback;
            };
        }
        return builder.With(options);
    }

    internal static void MarkStartupSucceeded()
    {
        bool shouldClear;
        lock (s_gate)
        {
            shouldClear = s_sentinelWritten;
            s_sentinelWritten = false;
        }
        if (shouldClear) ViewportPreferencesService.ClearGpuStartupSentinel();
    }

    internal static void RecordGlInfo(string info)
    {
        lock (s_gate) s_lastGlInfo = info;
    }

    internal static void Log(string message)
    {
        Trace.WriteLine(message, "GammaSandbox 3D");
        Console.Error.WriteLine($"GammaSandbox 3D | {message}");
    }

    internal static string BuildDiagnosticsReport()
    {
        lock (s_gate)
        {
            var lines = new List<string>
            {
                $"Preferences file   {ViewportPreferencesService.GetPreferencesFilePath()}",
                $"Saved 3D default   {ViewportPreferencesService.Describe3DBackend(s_saved.ThreeDBackend)}",
                $"Active 3D mode     {ViewportPreferencesService.Describe3DBackend(s_active3D)} ({s_active3DSource})",
                $"Saved 2D default   {ViewportPreferencesService.Describe2DBackend(s_saved.TwoDBackend)}",
                $"Active 2D default  {ViewportPreferencesService.Describe2DBackend(s_active2D)} ({s_active2DSource})",
                $"Preferred adapter  {(string.IsNullOrWhiteSpace(s_activeAdapter) ? "System default" : s_activeAdapter)}",
                $"Compositor request {s_compositorRequest} · adapter {s_requestedAdapter ?? "default"}",
                $"OpenGL context     {s_lastGlInfo ?? "not initialized"}"
            };
            if (s_adapterCandidates.Count > 0)
                lines.Add($"Detected adapters  {string.Join(" | ", s_adapterCandidates)}");
            if (s_lastAdapterWarning is not null)
                lines.Add($"Adapter notice     {s_lastAdapterWarning}");
            if (ViewportPreferencesService.LastLoadWarning is not null)
                lines.Add($"Preferences notice {ViewportPreferencesService.LastLoadWarning}");
            if (s_startupRecoveryMessage is not null)
                lines.Add($"Startup recovery   {s_startupRecoveryMessage}");
            if (s_simulateNoFrameWatchdog)
                lines.Add("Diagnostic flag    No-frame GL watchdog simulation active");
            return string.Join(Environment.NewLine, lines);
        }
    }
}
