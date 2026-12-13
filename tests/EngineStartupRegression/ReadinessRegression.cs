using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using Spinner = Avalonia.Controls.Shapes.Path;

internal static partial class Program
{
    // Drive the same notifications as the worker without depending on native startup speed.
    private static void CaptureReadiness(string output)
    {
        if (Directory.Exists(output)) throw new IOException("Choose a fresh directory for startup captures.");
        Directory.CreateDirectory(output);
        foreach (var theme in new[] { AppAppearanceMode.Light, AppAppearanceMode.Dark })
        foreach (var size in new[] { new Size(1200, 700), new Size(1400, 880), new Size(960, 660) })
        foreach (string mode in new[] { "IsRunning", "IsTracingTrajectories", "IsContinuousAcquiring" })
        {
            bool trace = mode == "IsTracingTrajectories";
            bool batch = mode == "IsRunning";
            var window = new MainWindow
            {
                ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
                WindowState = WindowState.Normal, Position = new PixelPoint(-32000, -32000),
                Width = Math.Max(1200, size.Width), Height = Math.Max(700, size.Height)
            };
            var vm = (MainViewModel)window.DataContext!;
            vm.StopEngineWarmupAsync().GetAwaiter().GetResult();
            vm.AppearanceMode = theme;
            T Get<T>(string name) where T : Control => window.FindControl<T>(name)!;
            var tabs = Get<TabControl>("MainTabControl");
            var title = Get<TextBlock>(trace ? "TraceEngineText" : "PlotNoticeTitle");
            var spinner = Get<Spinner>(trace ? "TraceEngineSpinner" : "PlotEngineSpinner");
            var action = Get<Button>(trace ? "TraceButton" : "PlotAction");
            string id = $"{(trace ? "trace" : batch ? "mca" : "continuous")}-{theme}-{size.Width}x{size.Height}";
            void Pump()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            void Warmup(EngineWarmupState state)
            {
                Invoke(vm, "OnWarmupStatusChanged", new EngineWarmupStatus(state,
                    state == EngineWarmupState.Failed ? "Test data unavailable" : null));
                Pump();
            }
            void Capture(string state)
            {
                var content = (Control)window.Content!;
                using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(content.Bounds.Size, 1), new Vector(96, 96));
                bitmap.Render(content);
                bitmap.Save(Path.Combine(output, $"{state}-{id}.png"));
            }
            try
            {
                window.Show();
                Pump();
                if (size.Width < window.MinWidth)
                {
                    window.MinWidth = 840;
                    window.MinHeight = 500;
                    window.Width = size.Width;
                    window.Height = size.Height;
                    Pump();
                }
                tabs.SelectedIndex = trace ? 1 : 0;
                Warmup(EngineWarmupState.Warming);
                Require(window.ClientSize == size, $"{id} actual client size {window.ClientSize}");
                Require(action.IsEffectivelyEnabled && action.IsEffectivelyVisible &&
                    spinner.IsEffectivelyVisible && title.Text!.StartsWith("Preparing Geant4") &&
                    vm.CanTraceTrajectories && vm.CanRun && Get<Button>("RunButton").IsEnabled && Get<Button>("ContinuousButton").IsEnabled,
                    $"{id} warm-up blocked a request or missed the local indicator");
                if (batch || trace)
                {
                    Require(trace ? Get<Button>("AppendTracksButton").IsEnabled :
                        Get<TextBlock>("PlotEngineHint").Text!.Contains("request a simulation now"), id + " missing early request");
                    var start = spinner.RenderTransform?.Value;
                    var timer = Stopwatch.StartNew();
                    while (spinner.RenderTransform?.Value == start && timer.ElapsedMilliseconds < 2000)
                    {
                        Thread.Sleep(16);
                        Pump();
                    }
                    Require(spinner.RenderTransform?.Value != start, id + " spinner did not rotate");
                    Capture("warming");
                    var viewport = Get<Control>("EventDisplay3D");
                    var originalBounds = viewport.Bounds;
                    if (trace) Require(title.TranslatePoint(new Point(0, title.Bounds.Height), viewport)!.Value.Y <= 0,
                        id + " startup obstructed the viewport");
                    foreach (var outcome in new[] { EngineWarmupState.Ready, EngineWarmupState.Cancelled, EngineWarmupState.Failed })
                    {
                        Warmup(outcome);
                        string expected = outcome == EngineWarmupState.Ready ? (trace ? "Geant4 ready" : "Ready to acquire")
                            : outcome == EngineWarmupState.Cancelled ? "cancelled" : "failed";
                        Require(title.Text!.Contains(expected) && !spinner.IsVisible && action.IsEffectivelyEnabled &&
                            !vm.IsStatusBusy && !vm.IsStatusIndeterminate, $"{id} stale state after {outcome}");
                        if (trace) Require(viewport.Bounds == originalBounds, id + " startup resized the viewport");
                        Capture(outcome.ToString().ToLowerInvariant());
                        Warmup(EngineWarmupState.Warming);
                    }
                    if (batch)
                    {
                        vm.ActivityKBq = 0;
                        Pump();
                        Require(!spinner.IsVisible && title.Text!.Contains("positive activity") &&
                            action.Content?.ToString() == "Review settings…", "Warm-up covered the settings blocker");
                        vm.ActivityKBq = 37;
                    }
                }

                var active = typeof(MainViewModel).GetProperty(mode)!;
                active.SetValue(vm, true);
                if (vm.IsContinuousAcquiring) vm.IsContinuousInitializing = true;
                Invoke(vm, "OnEngineInitializationChanged", true);
                Warmup(EngineWarmupState.Cancelled);
                Warmup(EngineWarmupState.Ready);
                Require(spinner.IsEffectivelyVisible && title.Text!.StartsWith("Initializing") && !action.IsVisible &&
                    Get<Button>(trace ? "StopTrajectoryButton" : "StopButton").IsEffectivelyEnabled &&
                    vm.StatusText.Contains("Initializing"), id + " late warm-up replaced the foreground request");
                Capture("initializing");
                Invoke(vm, "OnProgressChanged", 0.0, 0.0);
                Pump();
                Require(!spinner.IsVisible && (trace ? Get<TextBlock>("TraceActionStatus").IsEffectivelyVisible :
                    title.Text!.Contains(batch ? "first committed chunk" : "first playback batch")), id + " first progress");
                if (vm.IsContinuousAcquiring) vm.IsContinuousInitializing = false;
                active.SetValue(vm, false);
                Warmup(EngineWarmupState.Failed);
                Require(!spinner.IsVisible && action.IsEffectivelyEnabled &&
                    (trace ? !title.IsVisible : title.Text == "Ready to acquire"), id + " late warm-up failure replaced idle state");

                // Stop before the first chunk. Late initialization/progress must not promise a start.
                using var cts = new CancellationTokenSource();
                var token = typeof(MainViewModel).GetField(trace ? "_trajectoryCts" : batch ? "_cts" : "_continuousCts", PrivateInstance)!;
                token.SetValue(vm, cts);
                active.SetValue(vm, true);
                if (vm.IsContinuousAcquiring) vm.IsContinuousInitializing = true;
                Invoke(vm, "OnEngineInitializationChanged", true);
                vm.StopSimulation();
                Invoke(vm, "OnEngineInitializationChanged", true);
                Invoke(vm, "OnProgressChanged", 0.0, 0.0);
                Pump();
                Require(cts.IsCancellationRequested && title.Text!.StartsWith("Stopping") && !spinner.IsVisible &&
                    vm.StatusText.StartsWith("Stopping") && Get<TextBlock>("EngineState").Text == "Stopping",
                    id + " initialization overrode Stop");
                Capture("stopping");
                Invoke(vm, "OnEngineInitializationChanged", false);
                active.SetValue(vm, false);
                token.SetValue(vm, null);
                Pump();
                Require(!vm.IsStatusBusy && !spinner.IsVisible && action.IsEffectivelyEnabled &&
                    (trace ? !title.IsVisible : title.Text == "Ready to acquire"), id + " stuck after Stop");
                Console.WriteLine($"PASS {id} startup and foreground handoff");
            }
            finally { window.Close(); }
        }
    }
}
