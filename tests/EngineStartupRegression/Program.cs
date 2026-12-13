using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

internal static partial class Program
{
    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type WarmupType = typeof(Geant4SimulationService).Assembly.GetType("GammaSandbox.Services.EngineWarmup")!;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            await CheckCoordination();
            CheckTrajectorySelection();
            await CheckStopResponsiveness();
            if (!args.Contains("--native-only")) CheckUiState(args is ["--gui-stage7-1", var output] ? output : null);
            if (args.Contains("--native") || args.Contains("--native-only")) await CheckNativeWorker();
            Console.WriteLine("Engine startup regression checks passed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void CheckTrajectorySelection()
    {
        var vm = new MainViewModel();
        var firstEvent = new EventTrajectory { EventId = 0, TotalEdepKeV = 10 };
        var secondEvent = new EventTrajectory { EventId = 1 };
        vm.PopulateTrajectories(new List<EventTrajectory> { firstEvent, secondEvent });
        Require(vm.Trajectories.Count(t => t.DisplayName == "All Events (Overlaid)") == 1,
            "Event zero duplicated the All Events overlay option");
        Require(firstEvent.DisplayName.StartsWith("Event #0 (") && !firstEvent.IsAllEvents,
            "The first recorded event must retain its own label and identity");
        Require(vm.ShowAllTrajectories && vm.Trajectories.Count(t => !t.IsAllEvents) == 2,
            "Overlay must include every recorded event, including event zero");
        vm.SelectNextTrajectory();
        Require(ReferenceEquals(vm.SelectedTrajectoryEvent, firstEvent) && !vm.ShowAllTrajectories,
            "Selecting event zero must display that event alone");
        vm.SelectPreviousTrajectory();
        Require(vm.ShowAllTrajectories, "Previous from event zero must return to the overlay option");
        vm.AppendTrajectories(new List<EventTrajectory> { new EventTrajectory { EventId = 0 } });
        Require(vm.Trajectories.Count(t => t.IsAllEvents) == 1 && vm.RawTrajectories.Count == 3,
            "Appending tracks must retain one overlay option and all recorded events");
        vm.FilterInteractingOnly = true;
        Require(vm.Trajectories.Count == 2 && vm.Trajectories.Contains(firstEvent),
            "Interacting filter must retain event zero alongside the overlay option");
        Console.WriteLine("Passed zero-based event labels, overlay selection, navigation, append, and filtering checks.");
    }

    private static async Task CheckStopResponsiveness()
    {
        using (var processingCancellation = new CancellationTokenSource())
        {
            var raw = new long[64];
            raw[20] = 1_000_000_000;
            processingCancellation.CancelAfter(20);
            var timer = Stopwatch.StartNew();
            try
            {
                McaSpectrum.SampleResolution(raw, 10, 0, 0.07, 0,
                    cancellationToken: processingCancellation.Token);
                throw new Exception("Resolution sampling ignored cancellation");
            }
            catch (OperationCanceledException) { }
            Require(timer.ElapsedMilliseconds < 2000, "Large spectrum postprocessing delayed Stop");
        }
        foreach (var mode in new[] {
            (State: "IsRunning", Token: "_cts", Completion: "_batchCancellationTask"),
            (State: "IsContinuousAcquiring", Token: "_continuousCts", Completion: "_continuousCancellationTask"),
            (State: "IsTracingTrajectories", Token: "_trajectoryCts", Completion: "_trajectoryCancellationTask") })
        {
            var vm = new MainViewModel();
            using var cts = new CancellationTokenSource();
            using var releaseCallback = new ManualResetEventSlim();
            using var releaseLock = new ManualResetEventSlim();
            var lockEntered = Signal();
            var sync = typeof(MainViewModel).GetField("_continuousSyncLock", PrivateInstance)!.GetValue(vm)!;
            // Model a consumer doing expensive spectrum work when Stop is clicked.
            var consumer = Task.Run(() =>
            {
                lock (sync)
                {
                    lockEntered.SetResult();
                    releaseLock.Wait(TimeSpan.FromSeconds(5));
                }
            });
            await lockEntered.Task;
            using var registration = cts.Token.Register(() => releaseCallback.Wait(TimeSpan.FromSeconds(5)));
            typeof(MainViewModel).GetField(mode.Token, PrivateInstance)!.SetValue(vm, cts);
            typeof(MainViewModel).GetProperty(mode.State)!.SetValue(vm, true);
            try
            {
                var timer = Stopwatch.StartNew();
                vm.StopSimulation();
                vm.StopSimulation(); // Repeated Esc must be harmless.
                timer.Stop();
                Require(timer.ElapsedMilliseconds < 500,
                    $"{mode.State}: Stop blocked on a worker callback or spectrum lock ({timer.ElapsedMilliseconds} ms)");
                Require(cts.IsCancellationRequested && vm.IsSimulationBusy && !vm.CanRun,
                    $"{mode.State}: cancellation must be immediate while acquisition stays busy until cleanup");
                Console.WriteLine($"{mode.State}: Stop returned in {timer.ElapsedMilliseconds} ms with blocked cancellation and spectrum work.");
            }
            finally
            {
                releaseCallback.Set();
                releaseLock.Set();
                await consumer;
                await ((Task)typeof(MainViewModel).GetField(mode.Completion, PrivateInstance)!.GetValue(vm)!);
            }
        }
    }

    private static async Task CheckCoordination()
    {
        int starts = 0;
        var entered = Signal();
        var cancelled = Signal();
        var cleanup = Signal();
        var warmup = CreateWarmup(async token =>
        {
            Interlocked.Increment(ref starts);
            entered.SetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            catch (OperationCanceledException) { cancelled.SetResult(); }
            await cleanup.Task;
        });
        var states = new ConcurrentQueue<EngineWarmupStatus>();
        Watch(warmup, states.Enqueue);
        var completion = Start(warmup);
        Require(states.Single().State == EngineWarmupState.Warming, "Warm-up did not announce startup immediately");
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Require(ReferenceEquals(completion, Start(warmup)) && starts == 1, "Loaded started duplicate warm-ups");
        var foreground = Stop(warmup);
        var secondForeground = Stop(warmup);
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Require(!foreground.IsCompleted && !secondForeground.IsCompleted, "Foreground did not wait for worker cleanup");
        cleanup.SetResult();
        await Task.WhenAll(foreground, secondForeground).WaitAsync(TimeSpan.FromSeconds(5));
        Require(states.Select(s => s.State).SequenceEqual(new[] { EngineWarmupState.Warming, EngineWarmupState.Cancelled }),
            "Cancelled warm-up reported the wrong lifecycle");
        await Start(warmup);
        Require(starts == 1, "Warm-up restarted after foreground work");

        var beforeLoaded = CreateWarmup(_ => { starts++; return Task.CompletedTask; });
        await Stop(beforeLoaded);
        await Start(beforeLoaded);
        Require(starts == 1, "Warm-up started after an earlier foreground request");
        var failed = CreateWarmup(_ => throw new IOException("Expected missing engine"));
        var failures = new ConcurrentQueue<EngineWarmupStatus>();
        Watch(failed, failures.Enqueue);
        await Start(failed);
        await Stop(failed); // An optional startup failure must never fail a user request.
        Require(failures.Last().State == EngineWarmupState.Failed && failures.Last().Error == "Expected missing engine",
            "Warm-up hid its failure reason");
        var succeeded = CreateWarmup(_ => Task.CompletedTask);
        var success = new ConcurrentQueue<EngineWarmupStatus>();
        Watch(succeeded, success.Enqueue);
        await Start(succeeded);
        Require(success.Select(s => s.State).SequenceEqual(new[] { EngineWarmupState.Warming, EngineWarmupState.Ready }),
            "Warm-up did not announce completion");
        Console.WriteLine("Passed non-blocking start, duplicate Loaded, cancellation ordering, early foreground, and warm-up failure checks.");
    }

    private static void CheckUiState(string? output)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "config"));
                AppBuilder.Configure<GammaSandbox.App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
                if (output != null) CaptureReadiness(output);
                CheckFirstUseMessages();
                foreach (string mode in new[] { "IsRunning", "IsTracingTrajectories", "IsContinuousAcquiring" })
                {
                    var vm = new MainViewModel();
                    Invoke(vm, "OnWarmupStatusChanged", new EngineWarmupStatus(EngineWarmupState.Warming));
                    Require(vm.IsEngineWarmingUp && vm.IsStatusBusy && vm.IsStatusIndeterminate && vm.CanRun && vm.CanTraceTrajectories,
                        "Warm-up feedback disabled user controls or omitted busy state");
                    typeof(MainViewModel).GetProperty(mode)!.SetValue(vm, true);
                    Require(!vm.IsEngineWarmingUp, $"{mode}: warm-up indicator did not yield to user run");
                    if (mode == "IsContinuousAcquiring") vm.IsContinuousInitializing = true;
                    Invoke(vm, "OnEngineInitializationChanged", true);
                    Require(vm.IsSimulationBusy && vm.IsEngineInitializing && vm.StatusText.Contains("physics tables"),
                        $"{mode}: missing initialization feedback");
                    Invoke(vm, "OnProgressChanged", 0.0, 0.0);
                    Dispatcher.UIThread.RunJobs();
                    Require(!vm.IsEngineInitializing && vm.ProgressValue == 0,
                        $"{mode}: first PROGRESS:0 must end indeterminate mode");
                    Invoke(vm, "OnEngineInitializationChanged", true);
                    Invoke(vm, "OnEngineInitializationChanged", false);
                    Require(!vm.IsEngineInitializing, $"{mode}: failure/cancellation did not reset busy state");
                    typeof(MainViewModel).GetProperty(mode)!.SetValue(vm, false);
                    vm.StatusText = "Completed";
                    Invoke(vm, "OnWarmupStatusChanged", new EngineWarmupStatus(EngineWarmupState.Ready));
                    Invoke(vm, "OnProgressChanged", 100.0, 1.0);
                    Dispatcher.UIThread.RunJobs();
                    Require(!vm.IsSimulationBusy && vm.StatusText == "Completed", "Late progress overwrote final status");
                }
                var window = new GammaSandbox.MainWindow();
                var windowVm = (MainViewModel)window.DataContext!;
                var runButton = window.FindControl<Button>("RunButton")!;
                var continuousButton = window.FindControl<Button>("ContinuousButton")!;
                var summary = window.FindControl<TextBlock>("AcquisitionSummary")!;
                Require(summary.Text == windowVm.AcquisitionSummary && summary.Text.Contains("Run +"),
                    "Fresh MCA destination is missing");
                var stopButton = window.FindControl<Button>("StopButton")!;
                Require(runButton.IsVisible && continuousButton.IsVisible && !stopButton.IsVisible,
                    "Idle action bar must show Run and Continuous only");
                var plot = window.FindControl<ScottPlot.Avalonia.AvaPlot>("PlotControl")!;
                Require(plot.Plot.Axes.Rules.Count == 2, "Chart is missing its axis boundary rules");
                var chartOverlay = (Grid)plot.Parent!;
                var navigation = window.FindControl<Border>("McaPlotToolbar")!;
                var chartButtons = ((StackPanel)navigation.Child!).Children;
                chartOverlay.Measure(new Size(1200, 400));
                Require(navigation.HorizontalAlignment == Avalonia.Layout.HorizontalAlignment.Right &&
                    navigation.VerticalAlignment == Avalonia.Layout.VerticalAlignment.Top &&
                    navigation.Parent == chartOverlay &&
                    chartButtons is [Button { Content: "⟲ Fit" }, Button { Content: "+" }, Button { Content: "−" },
                        ToggleButton, Border, Button { Name: "BtnSpectrumThemeColors" }],
                    "Expected Fit, zoom in/out, scale, divider and theme picker in the top-right plot toolbar");
                Require(navigation.CornerRadius.TopLeft == 17 &&
                    chartButtons.OfType<Button>().All(button => button.Height == 25),
                    "Chart overlay lost its compact pill styling");
                Invoke(window, "OnWindowKeyDown", null!, new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.L, Source = plot });
                Require(windowVm.IsLogScale && windowVm.LogScaleButtonText == "Log", "L did not toggle logarithmic counts");
                windowVm.IsLogScale = false;
                plot.Plot.Axes.SetLimits(600, 750, -10, 60);
                Invoke(window, "ZoomX", 1.25);
                foreach (var rule in plot.Plot.Axes.Rules) rule.Apply(default!, true);
                var limits = plot.Plot.Axes.GetLimits();
                Require(Math.Abs(limits.Left - 615) < 1e-9 && Math.Abs(limits.Right - 735) < 1e-9 &&
                    limits.Bottom == 0 && limits.Top == 60, "Linear baseline or free energy interval was lost");
                plot.Plot.Axes.SetLimitsY(20, 80);
                foreach (var rule in plot.Plot.Axes.Rules) rule.Apply(default!, false);
                Require(plot.Plot.Axes.GetLimits().Bottom == 0, "Linear panning raised the baseline above zero");
                windowVm.IsLogScale = true;
                plot.Plot.Axes.SetLimitsY(-2, 3);
                foreach (var rule in plot.Plot.Axes.Rules) rule.Apply(default!, true);
                Require(plot.Plot.Axes.GetLimits().Bottom == 0 && plot.Plot.Axes.GetLimits().Top == 3,
                    "Logarithmic axis rule did not clamp y_min to zero baseline");
                windowVm.IsLogScale = false;
                var raw = new long[64];
                raw[42] = 100;
                var spectrum = new McaSpectrum(new SimulationResult {
                    Metadata = new SpectrumMetadata { Channels = 64, MaxEnergyKeV = 1000,
                        TotalEvents = 1000, ScoredEvents = 100, Source = "Cs-137" },
                    EdepRaw = raw, EdepSmeared = (long[])raw.Clone()
                }, 0, 0, 0);
                typeof(MainViewModel).GetProperty("CurrentSpectrum")!.SetValue(windowVm, spectrum);
                Invoke(window, "OnResetViewClicked", null!, null!);
                limits = plot.Plot.Axes.GetLimits();
                Require(limits.Left == 0 && limits.Right == 1000 && limits.Bottom == 0 &&
                    Math.Abs(limits.Top - 115) < 1e-9, "Autoscale did not restore the full physical-count range");

                // Verify Enhancement 1: Legend Alignment UpperRight
                Require(plot.Plot.Legend.Alignment == ScottPlot.Alignment.UpperRight,
                    "ScottPlot legend alignment must be UpperRight");

                // Verify Enhancement 2: Log-scale clamping y_min >= 0 on autoscale and pan
                windowVm.IsLogScale = true;
                Invoke(window, "OnResetViewClicked", null!, null!);
                foreach (var rule in plot.Plot.Axes.Rules) rule.Apply(default!, true);
                var logLimits = plot.Plot.Axes.GetLimits();
                Require(logLimits.Bottom >= 0, "Log scale autoscale must clamp y_min >= 0");
                plot.Plot.Axes.SetLimitsY(-10, 5);
                foreach (var rule in plot.Plot.Axes.Rules) rule.Apply(default!, true);
                Require(plot.Plot.Axes.GetLimits().Bottom == 0, "Log scale axis rule must clamp negative y_min to 0");
                windowVm.IsLogScale = false;

                // Verify Enhancement 3: Interactive Vertical Marker (Channel Cursor)
                Require(windowVm.ShowInteractiveMarker, "Interactive marker should be enabled by default");
                Require(windowVm.IsMarkerReadoutVisible, "Marker readout badge must be visible when spectrum is loaded");
                Require(windowVm.MarkerChannel >= 0 && windowVm.MarkerChannel < 64, "Marker must snap to a valid channel");
                Require(windowVm.MarkerCountsDisplay == "100", "Marker counts display must reflect peak channel counts");

                int initialCh = windowVm.MarkerChannel;
                // Nudge right +1
                Invoke(window, "OnWindowKeyDown", null!, new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.Right, Source = plot });
                Require(windowVm.MarkerChannel == initialCh + 1, "Right arrow must nudge channel by +1");

                // Nudge left -1
                Invoke(window, "OnWindowKeyDown", null!, new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.Left, Source = plot });
                Require(windowVm.MarkerChannel == initialCh, "Left arrow must nudge channel by -1");

                // Nudge with Shift +10
                Invoke(window, "OnWindowKeyDown", null!, new Avalonia.Input.KeyEventArgs {
                    Source = plot,
                    Key = Avalonia.Input.Key.Right,
                    KeyModifiers = Avalonia.Input.KeyModifiers.Shift
                });
                Require(windowVm.MarkerChannel == Math.Min(63, initialCh + 10), "Shift+Right arrow must nudge channel by +10");

                // Snap to energy
                windowVm.SnapMarkerToEnergy(500.0);
                Require(windowVm.MarkerChannel == 32, "Snapping to 500 keV with 64 ch / 1000 keV must snap to ch 32");

                // Ensure hotkeys do not interfere with textboxes or ListBox
                var tb = new TextBox { Text = "test" };
                var tbArgs = new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.Right, Source = tb };
                Invoke(window, "OnWindowKeyDown", tb, tbArgs);
                Require(!tbArgs.Handled, "Arrow keys inside textboxes must not be intercepted");

                var lb = new ListBox();
                var lbArgs = new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.Left, Source = lb };
                Invoke(window, "OnWindowKeyDown", lb, lbArgs);
                Require(!lbArgs.Handled, "Arrow keys inside ListBox must not be intercepted");

                // Show/hide toggle
                windowVm.ShowInteractiveMarker = false;
                Require(!windowVm.IsMarkerReadoutVisible, "Toggling off Interactive Marker must hide readout badge");
                int lockedCh = windowVm.MarkerChannel;
                Invoke(window, "OnWindowKeyDown", null!, new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.Right, Source = plot });
                Require(windowVm.MarkerChannel == lockedCh, "Nudge must be inactive when marker is toggled off");
                windowVm.ShowInteractiveMarker = true;

                windowVm.ClearSpectrum();
                var bar = window.FindControl<ProgressBar>("EngineStatusProgress")!;
                var label = window.FindControl<TextBlock>("EngineStatusText")!;
                var title = window.FindControl<TextBlock>("PlotNoticeTitle")!;
                var spinner = window.FindControl<Avalonia.Controls.Shapes.Path>("PlotEngineSpinner")!;
                Invoke(windowVm, "OnWarmupStatusChanged", new EngineWarmupStatus(EngineWarmupState.Warming));
                Require(bar.IsVisible && bar.IsIndeterminate && label.Text!.Contains("Warming up") &&
                    spinner.IsVisible && title.Text == "Preparing Geant4 engine…" && runButton.IsEnabled,
                    "Actual window does not show background warm-up");
                var content = (Control)window.Content!;
                content.Measure(new Size(1400, 840));
                content.Arrange(new Rect(0, 0, 1400, 840));
                using (var warmupImage = new RenderTargetBitmap(new PixelSize(1400, 840), new Vector(96, 96)))
                {
                    warmupImage.Render(content);
                    warmupImage.Save(Path.Combine(AppContext.BaseDirectory, "warming-up.png"));
                }
                Invoke(windowVm, "OnWarmupStatusChanged", new EngineWarmupStatus(EngineWarmupState.Ready));
                Require(!bar.IsVisible && !bar.IsIndeterminate && label.Text!.Contains("completed") &&
                    !spinner.IsVisible && title.Text == "Ready to acquire",
                    "Actual window did not show successful warm-up");
                Invoke(windowVm, "OnWarmupStatusChanged", new EngineWarmupStatus(EngineWarmupState.Cancelled));
                Require(!spinner.IsVisible && title.Text!.Contains("cancelled") && windowVm.CanRun && windowVm.CanTraceTrajectories,
                    "Cancelled warm-up claimed readiness or disabled requests");
                Invoke(windowVm, "OnWarmupStatusChanged", new EngineWarmupStatus(EngineWarmupState.Failed, "Expected data-table error"));
                Dispatcher.UIThread.RunJobs();
                Require(!bar.IsVisible && !spinner.IsVisible && title.Text!.Contains("failed") &&
                    label.Text!.Contains("failed") && windowVm.WorkerLog.Records.Any(r =>
                    r.Severity == WorkerLogSeverity.Error && r.Text.Contains("Expected data-table error")),
                    "Actual window did not show warm-up failure or its diagnostic log");
                windowVm.IsTracingTrajectories = true;
                Invoke(windowVm, "OnEngineInitializationChanged", true);
                Require(bar.IsVisible && bar.IsIndeterminate && label.Text!.Contains("physics tables"),
                    "Actual window bindings do not expose initialization feedback");
                content.Measure(new Size(1400, 840));
                content.Arrange(new Rect(0, 0, 1400, 840));
                using var image = new RenderTargetBitmap(new PixelSize(1400, 840), new Vector(96, 96));
                image.Render(content);
                image.Save(Path.Combine(AppContext.BaseDirectory, "initializing.png"));
                Invoke(windowVm, "OnProgressChanged", 0.0, 0.0);
                Dispatcher.UIThread.RunJobs();
                Require(bar.IsVisible && !bar.IsIndeterminate, "Actual progress bar did not switch to determinate mode");
                windowVm.IsTracingTrajectories = false;
                typeof(MainViewModel).GetProperty("IsRunning")!.SetValue(windowVm, true);
                Require(!runButton.IsVisible && !continuousButton.IsVisible && stopButton.IsVisible && stopButton.IsEnabled &&
                    summary.Text!.Contains("current chunk") && ToolTip.GetTip(stopButton)!.ToString()!.Contains("zero"),
                    "Batch acquisition must replace Run and Continuous with Stop");
                typeof(MainViewModel).GetProperty("IsRunning")!.SetValue(windowVm, false);
                Require(runButton.IsVisible && continuousButton.IsVisible && !stopButton.IsVisible,
                    "Completed batch did not restore idle action buttons");
                typeof(MainViewModel).GetProperty("IsContinuousAcquiring")!.SetValue(windowVm, true);
                Require(window.FindControl<Button>("StopButton")!.IsEnabled, "Stop is disabled during continuous streaming");
                Require(!runButton.IsVisible && !continuousButton.IsVisible && stopButton.IsVisible &&
                    !windowVm.ContinuousButtonText.Contains("Stop"),
                    "Continuous acquisition must use the dedicated Stop button");
                var escape = new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.Escape, Source = new TextBox() };
                Invoke(window, "OnWindowKeyDown", null!, escape);
                Require(!windowVm.IsContinuousAcquiring && escape.Handled, "Esc did not stop continuous streaming while editing a field");
                Require(runButton.IsVisible && continuousButton.IsVisible && !stopButton.IsVisible,
                    "Stopped acquisition did not restore idle action buttons");

                var mainTabs = window.FindControl<TabControl>("MainTabControl")!;
                // Use the existing preview state to exercise the toggle without a worker.
                foreach (int workspace in new[] { 1, 2, 3, 0 })
                {
                    mainTabs.SelectedIndex = workspace;
                    windowVm.IsContinuousAcquiring = true;
                    var globalStop = window.FindControl<Button>("GlobalStopButton")!;
                    var menuStop = window.FindControl<MenuItem>("AcquisitionMenu")!.Items.OfType<MenuItem>()
                        .Single(item => item.InputGesture?.Key == Avalonia.Input.Key.Escape);
                    Require(globalStop.IsVisible && globalStop.IsEnabled && menuStop.IsEffectivelyEnabled &&
                            !window.FindControl<Button>("SetupButton")!.IsEnabled,
                        $"Stop or Setup lock lost on workspace {workspace}");
                    var toggle = new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.F6, Source = mainTabs };
                    Invoke(window, "OnWindowKeyDown", mainTabs, toggle);
                    Require(toggle.Handled == (workspace == 0) && windowVm.IsContinuousAcquiring == (workspace != 0),
                        $"F6 affected the wrong workspace {workspace}");
                    if (workspace != 0)
                    {
                        var stop = new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.Escape, Source = new TextBox() };
                        Invoke(window, "OnWindowKeyDown", null!, stop);
                        Require(stop.Handled && !windowVm.IsContinuousAcquiring, $"Global Stop failed on {workspace}");
                    }
                }
                Require(!window.FindControl<Button>("GlobalStopButton")!.IsVisible &&
                    window.FindControl<Button>("SetupButton")!.IsEnabled, "Stop remained after the job ended");
                var traceButton = window.FindControl<Button>("TraceButton")!;
                var appendTracksButton = window.FindControl<Button>("AppendTracksButton")!;
                var stopTrajectoryButton = window.FindControl<Button>("StopTrajectoryButton")!;
                var trajectoryBadge = window.FindControl<Border>("TrajectoryStatusBadge")!;
                var eventDisplay3D = window.FindControl<GammaSandbox.Views.EventDisplay3DControl>("EventDisplay3D")!;

                Require(traceButton.Content?.ToString() == "Trace new (F5)" &&
                    ToolTip.GetTip(traceButton)?.ToString()?.Contains("Trace new (F5) replaces") == true &&
                    appendTracksButton.Content?.ToString() == "Append" &&
                    window.FindControl<TextBlock>("TraceEffect")!.Text == "Independent of MCA",
                    "Trace must explain independent replacement, Append must stay separate");
                Require(trajectoryBadge.Classes.Contains("HeaderBadge"),
                    "3D trajectory status must use Border.HeaderBadge styling");
                Require(traceButton.IsVisible && appendTracksButton.IsVisible && !stopTrajectoryButton.IsVisible,
                    "Idle 3D action bar must show Trace and Append buttons and hide Stop");

                var mcaTabContent = (Control)((TabItem)mainTabs.Items[0]!).Content!;
                mcaTabContent.DataContext = windowVm;
                mcaTabContent.Measure(new Size(1400, 840));
                mcaTabContent.Arrange(new Rect(0, 0, 1400, 840));
                // Compare positions in each tab's coordinates; the MCA plot is nested
                // inside a grid that also holds its separate cursor readout.
                double mcaCanvasTop = chartOverlay.TranslatePoint(new Point(), mcaTabContent)!.Value.Y;

                var view3dTabContent = (Control)((TabItem)mainTabs.Items[1]!).Content!;
                view3dTabContent.DataContext = windowVm;
                view3dTabContent.Measure(new Size(1400, 840));
                view3dTabContent.Arrange(new Rect(0, 0, 1400, 840));
                double view3dCanvasTop = eventDisplay3D.TranslatePoint(new Point(), view3dTabContent)!.Value.Y;
                var traceInput = window.FindControl<NumericUpDown>("HistoriesToTraceInputBox")!;
                traceInput.Text = "1.12E3";
                Dispatcher.UIThread.RunJobs();
                Require(windowVm.HistoriesToTrace == 1120 && windowVm.HistoriesToTraceInput == "1120",
                    "3D numeric input did not preserve scientific notation or synchronize the simulation count");
                traceInput.Value += traceInput.Increment;
                Dispatcher.UIThread.RunJobs();
                Require(windowVm.HistoriesToTrace == 1121,
                    "3D numeric input increment did not update the simulation count");
                traceInput.Text = "200000";
                Dispatcher.UIThread.RunJobs();
                Require(windowVm.HistoriesToTrace == 100000,
                    "3D numeric input did not enforce the trajectory history limit");
                windowVm.HistoriesToTrace = 25;
                Dispatcher.UIThread.RunJobs();
                Require(traceInput.Value == 25, "3D numeric input did not receive the bound history count");
                view3dTabContent.Measure(new Size(1400, 840));
                view3dTabContent.Arrange(new Rect(0, 0, 1400, 840));
                // The camera controls float over the canvas in the dock's own name scope.
                // MCA now has its own acquisition readout. Check the actual space for both canvases independently.
                Require(mcaCanvasTop is > 0 and < 150 && chartOverlay.Bounds.Height >= 300 &&
                    summary.Bounds.Width > 0 && summary.Bounds.Height > 0, $"MCA readout displaced the plot (top={mcaCanvasTop})");
                Require(view3dCanvasTop is > 0 and < 150 && eventDisplay3D.Bounds.Height >= 600,
                    $"3D toolbar bands must leave at least 600 px for geometry at 1400×840 (top={view3dCanvasTop})");
                view3dTabContent.Measure(new Size(1200, 840));
                view3dTabContent.Arrange(new Rect(0, 0, 1200, 840));
                var dock = window.FindControl<GammaSandbox.Views.ViewportHudDock>("ViewportDock3D")!;
                var projectionButton = dock.FindControl<Button>("BtnProjectionToggle")!;
                var projectionOrigin = projectionButton.TranslatePoint(new Point(), dock)!.Value;
                Require(dock.ShowCameraControls && dock.Parent == eventDisplay3D.Parent &&
                    eventDisplay3D.Bounds.Contains(dock.Bounds) && projectionButton.Bounds.Width > 0 &&
                    new Rect(dock.Bounds.Size).Contains(new Rect(projectionOrigin, projectionButton.Bounds.Size)),
                    "Camera dock and projection button must fit inside the 3D viewport at the minimum width");
                view3dTabContent.Measure(new Size(1400, 840));
                view3dTabContent.Arrange(new Rect(0, 0, 1400, 840));

                using (var tab3dImage = new RenderTargetBitmap(new PixelSize(1400, 840), new Vector(96, 96)))
                {
                    tab3dImage.Render(view3dTabContent);
                    tab3dImage.Save(Path.Combine(AppContext.BaseDirectory, "tab-3d.png"));
                }

                windowVm.IsTracingTrajectories = true;
                Dispatcher.UIThread.RunJobs();
                Require(!traceButton.IsVisible && !appendTracksButton.IsVisible && stopTrajectoryButton.IsVisible && stopTrajectoryButton.IsEnabled,
                    "3D trajectory tracing must hide Trace and Append buttons and show Stop in their place");
                var escape3d = new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.Escape, Source = new TextBox() };
                Invoke(window, "OnWindowKeyDown", null!, escape3d);
                Require(!windowVm.IsTracingTrajectories && escape3d.Handled,
                    "Esc did not stop active 3D trajectory tracing");
                Require(traceButton.IsVisible && appendTracksButton.IsVisible && !stopTrajectoryButton.IsVisible,
                    "Stopping 3D trajectory tracing did not restore Trace and Append buttons");
                mainTabs.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();

                var setupVm = new MainViewModel { SelectedEmissionMode = SourceEmissionMode.DiscreteLines,
                    EffectiveEmissionRate = 10000, BatchLiveTimeSeconds = 1.5 };
                var increment = window.FindControl<GammaSandbox.Views.IncrementEditor>("LiveIncrement")!;
                var timeInput = increment.FindControl<NumericUpDown>("BatchIncrementInput")!;
                var modeSelector = increment.FindControl<ComboBox>("BatchIncrementModeSelector")!;
                Require(timeInput.Width >= 180, "Batch increment input leaves too little room beside the spinner arrows");
                modeSelector.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();
                timeInput.Value = 0.002m;
                Dispatcher.UIThread.RunJobs();
                Require(windowVm.TotalEvents == (long)Math.Round(0.002 * windowVm.AcquisitionEmissionRate),
                    "Action bar time edit did not update the batch history increment");
                windowVm.TotalEvents = 370;
                Dispatcher.UIThread.RunJobs();
                Require(timeInput.Value == 370 && modeSelector.SelectedIndex == 0 &&
                    windowVm.BatchIncrementEquivalent.Contains("live time"),
                    "Action bar history edit did not update the single increment field and equivalent");
                modeSelector.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();
                Require(Math.Abs((double)timeInput.Value! - windowVm.BatchLiveTimeSeconds) < 1e-9,
                    "Switching units did not preserve the equivalent batch increment");
                int logUpdates = 0;
                windowVm.WorkerLog.Changed += _ => logUpdates++;
                for (int i = 0; i < 1000; i++) windowVm.WorkerLog.Receive($"Worker burst {i}");
                bool inputHandledFirst = false;
                Dispatcher.UIThread.Post(() => inputHandledFirst = logUpdates == 0, DispatcherPriority.Input);
                Dispatcher.UIThread.RunJobs();
                Require(inputHandledFirst && logUpdates == 5 && windowVm.WorkerLog.Records.Last().Text == "Worker burst 999",
                    "Worker logging starved input or failed to deliver five batches of 200");
                Console.WriteLine($"Input handled first, 1,000 records delivered in {logUpdates} updates.");
                var setup = new GammaSandbox.Views.ExperimentSetupDialog(setupVm, 4);
                var setupTabs = setup.FindControl<TabControl>("SetupTabControl")!;
                var setupContent = (Control)((TabItem)setupTabs.Items[4]!).Content!;
                setupContent.DataContext = setupVm;
                setupContent.Measure(new Size(900, 720));
                setupContent.Arrange(new Rect(0, 0, 900, 720));
                Require(setupVm.BatchIncrementModeIndex == 1 && setupVm.BatchIncrementValue == 1.5m,
                    "Opening Acquisition Setup changed the selected live-time increment");
                setupVm.Channels = 12345;
                Dispatcher.UIThread.RunJobs();
                Require(setupVm.Channels == 12345, "Channel preset binding overwrote a custom channel count");
                Require(setupContent.GetLogicalDescendants().OfType<NumericUpDown>().Any(n =>
                    n.Minimum == 64 && n.Maximum == 32768 && n.Value == 12345),
                    "Custom channel editor did not receive its bound value");

                // Verify ThreadsComboBox in MCA action bar
                var threadsCombo = window.FindControl<ComboBox>("ThreadsComboBox");
                Require(threadsCombo != null && threadsCombo.ItemCount == windowVm.MaxProcessors,
                    "ThreadsComboBox must exist and provide every available CPU thread option");
                var maxOption = windowVm.AvailableThreads[^1];
                Require(maxOption.IsMaxLoad && maxOption.BadgeText.Contains("100%"),
                    "Maximum thread option must be marked as Max Load warning");
                int targetTestThreads = Math.Min(4, windowVm.MaxProcessors);
                threadsCombo!.SelectedItem = windowVm.AvailableThreads[targetTestThreads - 1];
                Dispatcher.UIThread.RunJobs();
                Require(windowVm.Threads == targetTestThreads,
                    "Changing ThreadsComboBox selection did not update ViewModel Threads");

                // Verify X-axis bounds [0, maxEnergy]
                var initialLimits = plot.Plot.Axes.GetLimits();
                Require(initialLimits.Left >= -1e-9 && initialLimits.Right <= windowVm.MaxEnergyKeV + 1e-6,
                    $"Initial plot X limits must be bounded by [0, MaxEnergyKeV] (got [{initialLimits.Left}, {initialLimits.Right}])");
                plot.Plot.Axes.SetLimitsX(-500, windowVm.MaxEnergyKeV + 2000);
                plot.Plot.GetImage(800, 600);
                var boundedLimits = plot.Plot.Axes.GetLimits();
                Require(boundedLimits.Left >= -1e-9 && boundedLimits.Right <= windowVm.MaxEnergyKeV + 1e-6,
                    $"Plot X limits after out-of-bounds pan/zoom must be clamped to [0, MaxEnergyKeV] (got [{boundedLimits.Left}, {boundedLimits.Right}])");
            }
            catch (Exception ex) { failure = ex; }
        });
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Exception("UI startup state regression", failure);
        Console.WriteLine("Passed batch, trajectory, and continuous initialization/progress/error state checks.");
    }

    private static async Task CheckNativeWorker()
    {
        var vm = new MainViewModel();
        var service = (Geant4SimulationService)typeof(MainViewModel).GetField("_simulationService", PrivateInstance)!.GetValue(vm)!;
        var checkpoint = (string)typeof(MainViewModel).GetField("_sharedEngineStatusPath", PrivateInstance)!.GetValue(vm)!;
        byte[]? previous = File.Exists(checkpoint) ? await File.ReadAllBytesAsync(checkpoint) : null;
        var sentinel = new byte[] { 7, 42, 19 };
        string originalStatus = vm.StatusText;
        long originalLog = vm.WorkerLog.LastSequence;
        int progress = 0, logs = 0, initialization = 0;
        service.ProgressChanged += (_, _) => Interlocked.Increment(ref progress);
        service.LogReceived += _ => Interlocked.Increment(ref logs);
        service.InitializationChanged += _ => Interlocked.Increment(ref initialization);
        try
        {
            await File.WriteAllBytesAsync(checkpoint, sentinel);
            // Call the actual warm-up directly so failures cannot be swallowed by its best-effort coordinator.
            var timer = Stopwatch.StartNew();
            await ((Task)Invoke(service, "WarmUpCoreAsync", CancellationToken.None)!).WaitAsync(TimeSpan.FromSeconds(60));
            Require(vm.CurrentSpectrum == null && vm.RawTrajectories.Count == 0 &&
                vm.StatusText == originalStatus && vm.WorkerLog.LastSequence == originalLog,
                "Warm-up modified user state");
            Require(progress == 0 && logs == 0 && initialization == 0, "Warm-up emitted foreground notifications");
            Require((await File.ReadAllBytesAsync(checkpoint)).SequenceEqual(sentinel), "Warm-up modified user checkpoint");
            var warmedDaemon = (Process?)typeof(Geant4SimulationService).GetField("_daemonProcess", PrivateInstance)!.GetValue(service);
            Require(warmedDaemon != null && !warmedDaemon.HasExited, "Warm-up did not leave resident daemon initialized");
            int warmedPid = warmedDaemon!.Id;
            var compatibleRun = await service.RunSimulationAsync(new SimulationConfig { TotalEvents = 200, Seed = 42 })
                .WaitAsync(TimeSpan.FromSeconds(60));
            var reusedDaemon = (Process?)typeof(Geant4SimulationService).GetField("_daemonProcess", PrivateInstance)!.GetValue(service);
            Require(reusedDaemon != null && reusedDaemon.Id == warmedPid, "Compatible foreground run did not reuse warmed resident daemon");
            Require(compatibleRun.Metadata.TotalEvents == 200, "Compatible reused run failed");
            using (var coldService = new Geant4SimulationService())
            {
                var coldRun = await coldService.RunSimulationAsync(new SimulationConfig { TotalEvents = 200, Seed = 42 })
                    .WaitAsync(TimeSpan.FromSeconds(60));
                Require(compatibleRun.RawCounts.SequenceEqual(coldRun.RawCounts) &&
                    compatibleRun.ConvolvedCounts.SequenceEqual(coldRun.ConvolvedCounts),
                    "Warmed resident daemon run differed from cold run at identical seed and config");
            }
            Console.WriteLine($"Real resident daemon warm-up + reuse + exact seed equality completed in {timer.Elapsed.TotalSeconds:F2}s (PID {warmedPid}).");

            using var cancelService = new Geant4SimulationService();
            int cancelProgress = 0;
            bool initializing = false;
            var cancelCoordinator = typeof(Geant4SimulationService).GetField("_warmup", PrivateInstance)!.GetValue(cancelService)!;
            var oldWorkers = WorkerIds();
            cancelService.StartBackgroundWarmup(new SimulationConfig { TotalEvents = 1, Threads = 2 });
            var warmupTask = (Task)WarmupType.GetField("_completion", PrivateInstance)!.GetValue(cancelCoordinator)!;
            int? warmupPid = null;
            for (int i = 0; i < 500 && !warmupTask.IsCompleted; i++)
            {
                warmupPid = WorkerIds().Except(oldWorkers).Select(id => (int?)id).FirstOrDefault();
                if (warmupPid.HasValue) break;
                await Task.Delay(10);
            }
            cancelService.InitializationChanged += value => initializing = value;
            cancelService.ProgressChanged += (_, _) =>
            {
                Interlocked.Increment(ref cancelProgress);
                Require(!initializing, "Progress arrived before busy state cleared");
            };
            cancelService.LogReceived += _ => Require(warmupTask.IsCompleted, "Foreground launch raced warm-up exit");
            var result = await cancelService.RunSimulationAsync(new SimulationConfig { TotalEvents = 1, Threads = 1 })
                .WaitAsync(TimeSpan.FromSeconds(60));
            Require(result.Metadata.TotalEvents == 1 && !initializing && cancelProgress > 0, "Foreground run/progress failed");
            if (warmupPid.HasValue)
            {
                try
                {
                    using var oldWorker = Process.GetProcessById(warmupPid.Value);
                    Require(oldWorker.HasExited, "Incompatible foreground run did not replace warm-up worker");
                }
                catch (ArgumentException) { /* Old warmup process already exited. */ }
            }
            Require(cancelService.HasCompletedInitialization,
                "Successful foreground run did not record completed initialization");
            Require(warmupTask.IsCompleted, "Foreground did not join warm-up");
            Require((await File.ReadAllBytesAsync(checkpoint)).SequenceEqual(sentinel), "Run without checkpoint paths changed user checkpoint");
            using var cancelledRun = new CancellationTokenSource();
            cancelledRun.Cancel();
            try
            {
                await cancelService.RunSimulationAsync(new SimulationConfig(), cancelledRun.Token);
                throw new Exception("Already-cancelled user run unexpectedly started");
            }
            catch (OperationCanceledException) { }
            Require(!initializing, "Cancellation left initialization busy state set");
            Console.WriteLine("Passed resident daemon warm-up reuse, incompatible cancellation/join, progress ordering, and checkpoint isolation checks.");
        }
        finally
        {
            await service.StopBackgroundWarmupAsync();
            service.Dispose();
            if (previous != null) await File.WriteAllBytesAsync(checkpoint, previous);
            else File.Delete(checkpoint);
        }
    }

    private static void CheckFirstUseMessages()
    {
        foreach (string mode in new[] { "IsRunning", "IsTracingTrajectories", "IsContinuousAcquiring" })
        {
            var vm = new MainViewModel();
            var service = (Geant4SimulationService)typeof(MainViewModel).GetField("_simulationService", PrivateInstance)!.GetValue(vm)!;
            typeof(MainViewModel).GetProperty(mode)!.SetValue(vm, true);
            if (mode == "IsContinuousAcquiring") vm.IsContinuousInitializing = true;
            Invoke(vm, "OnEngineInitializationChanged", true);
            Require(vm.StatusText.Contains("First use"), $"{mode}: cold startup lost its first-use note");
            foreach (var state in new[] { EngineWarmupState.Failed, EngineWarmupState.Cancelled })
            {
                Invoke(service, "OnWarmupStatusChanged", new EngineWarmupStatus(state, "Expected test failure"));
                Invoke(vm, "OnEngineInitializationChanged", true);
                Require(!service.HasCompletedInitialization && vm.StatusText.Contains("First use"),
                    $"{mode}: failed/cancelled warm-up incorrectly marked the engine ready");
            }
            // Even a late warm-up success, whose status text is suppressed during
            // a user run, must update readiness for subsequent initialization.
            Invoke(service, "OnWarmupStatusChanged", new EngineWarmupStatus(EngineWarmupState.Ready));
            Invoke(vm, "OnEngineInitializationChanged", true);
            Require(vm.StatusText == "Initializing Geant4 engine & physics tables...",
                $"{mode}: successful warm-up did not remove the first-use note");
            typeof(MainViewModel).GetProperty(mode)!.SetValue(vm, false);
            typeof(MainViewModel).GetProperty(mode)!.SetValue(vm, true);
            Invoke(vm, "OnEngineInitializationChanged", true);
            Require(!vm.StatusText.Contains("First use"), $"{mode}: later run restored the first-use note");
        }
        Console.WriteLine("Passed cold/retry/warmed/repeated-run message checks in all three modes.");
    }

    private static HashSet<int> WorkerIds()
    {
        var ids = new HashSet<int>();
        foreach (var process in Process.GetProcessesByName("g4_worker_nai"))
        {
            using (process) ids.Add(process.Id);
        }
        return ids;
    }
    private static object CreateWarmup(Func<CancellationToken, Task> run) =>
        Activator.CreateInstance(WarmupType, PrivateInstance, null, new object[] { run }, null)!;
    private static void Watch(object warmup, Action<EngineWarmupStatus> handler) =>
        WarmupType.GetEvent("StatusChanged", PrivateInstance)!.GetAddMethod(true)!.Invoke(warmup, new object[] { handler });
    private static Task Start(object warmup) => (Task)Invoke(warmup, "Start")!;
    private static Task Stop(object warmup) => (Task)Invoke(warmup, "StopAsync")!;
    private static object? Invoke(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, PrivateInstance)!.Invoke(target, args);
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
