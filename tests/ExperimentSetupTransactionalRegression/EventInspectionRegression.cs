using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using static ExperimentSetupTransactionalRegression.GuiConsistencyRegression;
using static ExperimentSetupTransactionalRegression.ResultReviewRegression;

namespace ExperimentSetupTransactionalRegression;

internal static class EventInspectionRegression
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void Click(Control control)
    {
        Check(control.IsEnabled, "Disabled " + control.Name);
        control.RaiseEvent(new RoutedEventArgs(control is MenuItem ? MenuItem.ClickEvent : Button.ClickEvent));
        Pump();
    }

    private static object? Field(object obj, string name) =>
        obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(obj);

    internal static void Run(string? output = null)
    {
        if (output != null)
        {
            if (Directory.Exists(output)) throw new IOException("Choose a fresh capture directory.");
            Directory.CreateDirectory(output);
        }
        foreach (var mode in new[] { AppAppearanceMode.Light, AppAppearanceMode.Dark })
        foreach (var size in new[] { new Size(1200, 700), new Size(1400, 880) })
        {
            var window = new MainWindow();
            var vm = (MainViewModel)window.DataContext!;
            vm.StopEngineWarmupAsync().GetAwaiter().GetResult();
            vm.AppearanceMode = mode;
            vm.ColorSettings.ApplyPreset(mode == AppAppearanceMode.Light ?
                DisplayThemePreset.CyberSlate : DisplayThemePreset.LightPublication);
            try
            {
                GuiBaselineCapture.ShowOffscreen(window, size);
                Exercise(window, vm, output);
                Console.WriteLine($"PASS events {mode} {size} · keyboard, hidden unverified overlay, raw steps, cancel, MCA");
            }
            finally
            {
                foreach (var prompt in window.OwnedWindows.ToArray()) prompt.Close();
                window.Close();
            }
        }
    }

    private static void Exercise(MainWindow window, MainViewModel vm, string? output)
    {
        T Get<T>(string id) where T : Control => window.FindControl<T>(id)!;
        var tabs = Get<TabControl>("MainTabControl");
        tabs.SelectedIndex = 1;
        Pump();
        var view = Get<EventDisplay3DControl>("EventDisplay3D");
        var dock = Get<ViewportHudDock>("ViewportDock3D");
        var pane = Get<EventInspector>("EventDetails");
        var picker = Get<ComboBox>("EventPicker");
        var previous = Get<Button>("PreviousEvent");
        var next = Get<Button>("NextEvent");
        var reset = Get<Button>("ResetEventFilters");
        var particles = Get<Button>("ParticleFilters");
        var details = Get<ToggleButton>("EventDetailsButton");
        var tracks = pane.FindControl<ListBox>("Tracks")!;
        var steps = pane.FindControl<ListBox>("Steps")!;
        var menu = Get<MenuItem>("ViewMenu").Items.OfType<MenuItem>().Single(item => Equals(item.Header, "3D"));
        MenuItem Command(string label) => menu.GetLogicalDescendants().OfType<MenuItem>().Single(c => Equals(c.Header, label));
        void Capture(string name, TopLevel? root = null)
        {
            Pump();
            root ??= window;
            root.UpdateLayout();
            var content = (Control)root.Content!;
            using var image = new RenderTargetBitmap(PixelSize.FromSize(content.Bounds.Size, 1), new Vector(96, 96));
            image.Render(content);
            if (output != null) image.Save(Path.Combine(output, $"{name}-{vm.AppearanceMode}-{window.Width}x{window.Height}.png"));
            if (root != window || tabs.SelectedIndex != 1) return;
            Check(new Rect(view.Bounds.Size).Contains(dock.Bounds) && !view.LastMouseGuideBounds.Intersects(dock.Bounds)
                && !view.LastAxisGizmoBounds.Intersects(dock.Bounds), "Camera or guide overlap " + name);
            foreach (var c in new Control[] { Get<Button>("TraceButton"), Get<Button>("AppendTracksButton"),
                Get<Button>("ClearTracksButton"), Get<Button>("StopTrajectoryButton"), Get<Border>("TrajectoryStatusBadge"),
                previous, picker, next, reset, details, particles, pane }.Where(c => c.IsEffectivelyVisible))
            {
                var rect = new Rect(c.TranslatePoint(default, content)!.Value, c.Bounds.Size);
                var bounds = new Rect(content.Bounds.Size);
                if (c == pane && window.Height == 540)
                    bounds = bounds.WithHeight(Get<ScrollViewer>("ShellScroll").Extent.Height + rect.Top);
                Check(rect.Width > 0 && bounds.Contains(rect), $"{name} clipped {c.Name} {rect}");
            }
        }
        byte[] Canvas()
        {
            Pump();
            window.UpdateLayout();
            using var image = new RenderTargetBitmap(PixelSize.FromSize(view.Bounds.Size, 1), new Vector(96, 96));
            image.Render(view);
            using var bytes = new MemoryStream();
            image.Save(bytes);
            return bytes.ToArray();
        }

        Check(!pane.IsVisible && !picker.IsEnabled && !previous.IsEnabled && !next.IsEnabled &&
            picker.PlaceholderText == "No recorded events" && !vm.ShowAllTrajectories, "No-event navigation");
        vm.HistoriesToTrace = 100_000;
        Capture("empty");
        Click(Command("Event details"));
        Check(details.IsChecked == true && pane.IsVisible && !vm.IsSingleEvent, "View did not open details");
        Capture("empty-details");
        vm.HistoriesToTrace = 25;
        vm.SelectedEnvironmentPresetIndex = 1;
        var paused = new PausedAcquisition(vm);
        string input = JsonSerializer.Serialize(vm.CreateSimulationConfig());
        var zero = vm.RawTrajectories[0];
        Check(picker.SelectedItem == EventTrajectory.AllEventsSentinel && vm.MatchingEventCount == 2 &&
            vm.AggregateDetails.Contains("1173") && vm.AggregateDetails.Contains("2 tracks") &&
            Get<TextBlock>("TraceEffect").Text!.Contains("Replaces"), "Initial aggregate includes a sentinel or misses data");
        Capture("aggregate");
        var count = Get<NumericUpDown>("HistoriesToTraceInputBox");
        count.Focus();
        count.Text = "";
        Press(window, Key.F5);
        Check(!vm.IsSimulationBusy && !window.OwnedWindows.Any() && vm.StatusText.Contains("history count"),
            $"Empty trace input reused a stale count ({count.Text}, {vm.StatusText})");
        count.Text = "25";
        vm.StatusText = "Ready";
        Click(pane.FindControl<Button>("FirstEvent")!);
        Check(vm.SelectedTrajectoryEvent == zero && vm.IsSingleEvent && !vm.ShowAllTrajectories &&
            vm.EventHeading == "Event #0" && picker.SelectedItem == zero, "Zero-based first event lost");
        Click(previous);
        Check(vm.ShowAllTrajectories && !vm.IsSingleEvent, "Previous failed to select sentinel");
        Click(previous);
        Check(vm.SelectedTrajectoryEvent?.EventId == 1, "Previous did not wrap");
        Click(Command("Interacting only"));
        Check(vm.ShowAllTrajectories && vm.MatchingEventCount == 1 && picker.ItemCount == 2 &&
            vm.TrajectorySummaryText == "1 of 2 recorded events matches", "Filtered selection or counts");
        Click(next);
        Click(Command("Show environment"));
        Check(!vm.ShowShieldEnclosure && Get<CheckBox>("ShowEnvironment").IsChecked == false, "Environment toggle");
        Capture("interacting");
        Check(vm.SelectedTrajectoryEvent == zero && tracks.ItemCount == 1, "Real zero missing after filter");
        tracks.SelectedIndex = 0;
        Pump();
        var selected = vm.SelectedTrack;
        Check(selected != null && steps.ItemCount == 2, "Track did not expose steps");
        Click(Get<Button>("TraceButton"));
        Capture("replace-review", Review(window));
        Respond(window, false);
        Click(Get<Button>("ClearTracksButton"));
        Respond(window, false);
        Check(vm.SelectedTrack == selected && vm.SelectedTrajectoryEvent == zero, "Cancelled review changed selection");
        Click(reset);
        Check(!vm.ShowShieldEnclosure && vm.SelectedTrajectoryEvent == zero && vm.SelectedTrack == selected,
            "Filter reset changed the environment or a surviving selection");
        Check(input == JsonSerializer.Serialize(vm.CreateSimulationConfig()), "3D view altered simulation input");
        tabs.SelectedIndex = 0;
        Capture("paused");
        paused.ExpectRetained("3D inspection back to MCA");
        tabs.SelectedIndex = 1;
        Pump();

        // Use visibly different tracks with repeated IDs across events. Positions
        // include a step outside the detector and a point without text metadata.
        var photon = new TrackTrajectory
        {
            TrackId = 1, Particle = "gamma", InitialEnergyKeV = 661.657,
            Steps = [new() { Z = 75, Process = "init", Volume = "World" },
                new() { X = 8, Z = 24, Process = "compt", Volume = "Crystal", EdepKeV = 12.75 },
                new() { X = -60, Y = -90, Z = -40, EdepKeV = 0 }]
        };
        var electron = new TrackTrajectory
        {
            TrackId = 2, ParentId = 1, Particle = "e-", InitialEnergyKeV = 511.2,
            Steps = [new() { X = 8, Z = 24, Process = "init", Volume = "Crystal" },
                new() { X = 21, Y = -6, Z = 15, Process = "eIoni", Volume = "Crystal", EdepKeV = 8.125 },
                new() { X = 65, Y = -48, Z = 10, Process = "Transportation", Volume = "AluminumHousing" },
                new() { X = 90, Y = -36, Z = -2, Process = "eIoni", Volume = "AluminumHousing", EdepKeV = 25 }]
        };
        var evt = new EventTrajectory { EventId = 0, TotalEdepKeV = 20.875,
            Tracks = [photon, electron, new() { TrackId = 3, ParentId = 2, Particle = "e+" }] };
        vm.PopulateTrajectories([evt]);
        Click(next);
        Check(vm.SelectedTrack == null && tracks.ItemCount == 3 && vm.EventDeposit.Contains("20.875"), "Same IDs leaked state");
        var plain = Canvas();
        object? scene = Field(view, "_cachedScene"), paths = Field(view, "_cachedTrajectories");
        Check(scene != null && paths == null && vm.EventGeometryStatus.Contains("identity"),
            "Unverified trace overlay was not suppressed");
        tracks.SelectedIndex = 0;
        var highlighted = Canvas();
        Check(plain.SequenceEqual(highlighted) && vm.SelectedTrack == photon, "Raw selection drew an unverified track");
        Capture("photon");
        var text = steps.GetVisualDescendants().OfType<TextBlock>().Select(b => b.Text).ToList();
        Check(text.Contains("compt") && text.Contains("Crystal") && text.Contains("12.75") && text.Contains("—"),
            "Missing step data " + string.Join("/", text));
        Check(tracks.ContainerFromIndex(0)!.Focus(), "Cannot focus track");
        Press(window, Key.Down);
        Check(vm.SelectedTrack == electron && steps.ItemCount == 4 && vm.TrackNotice == "Selected for inspection" &&
            Canvas().SequenceEqual(highlighted), "Keyboard track switch rendered an unverified track");
        Capture("electron");
        Check(particles.Focus(), "Cannot focus particle filters");
        Press(window, Key.Space);
        var flyout = (MenuFlyout)particles.Flyout!;
        var filters = flyout.Items.OfType<MenuItem>().ToArray();
        Check(flyout.IsOpen && filters.Length == 6 && filters.All(f => f.IsChecked), "Particle menu parity");
        Capture("particle-menu", TopLevel.GetTopLevel(filters[0]));
        Check(filters[1].Focus(), "Cannot focus electron item");
        Press(window, Key.Enter);
        Check(!vm.ShowElectrons && !flyout.IsOpen && vm.TrackNotice.Contains("Hidden"),
            "Keyboard particle filter did not change the selected track");
        Capture("hidden-track");
        foreach (int i in new[] { 0, 2, 3, 4, 5 }) Click(filters[i]);
        Capture("hidden-particles");
        Check(vm.AllParticlesHidden && !vm.ShowHits && !vm.ShowSourcePoints && vm.MatchingEventCount == 1 &&
            vm.SelectedTrack == electron && Field(view, "_cachedTrajectories") == paths && Field(view, "_cachedScene") == scene,
            "Selection or particles rebuilt caches or changed event counts");
        Click(Command("Reset filters"));
        Check(!vm.AllParticlesHidden && vm.ShowElectrons && vm.ShowHits && vm.ShowSourcePoints &&
            vm.TrackNotice == "Selected for inspection" && !vm.ShowShieldEnclosure, "Lost selection or wrong reset scope");
        typeof(EventDisplay3DControl).GetMethod("ToggleFilter", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(view, [1]);
        Check(!vm.ShowElectrons && vm.TrackNotice.Contains("Hidden"), "Clickable legend failed to update track visibility");
        Click(reset);
        tracks.SelectedIndex = 2;
        Capture("no-steps");
        Check(steps.ItemCount == 0 && vm.StepHeading.Contains("No steps"), "Stale steps on empty track");
        tracks.SelectedIndex = 1;
        vm.AppendTrajectories([new() { EventId = 0, Tracks = [photon] }]);
        Pump();
        Check(picker.SelectedItem == evt && vm.SelectedTrack == electron && vm.RawTrajectories[1].EventId == 1,
            "Append failed to preserve selection or assign unique event IDs");
        Click(next);
        Check(vm.SelectedTrack == null && steps.ItemCount == 0 && vm.SelectedTrajectoryEvent!.EventId == 1,
            "Track selection carried across event IDs");
        Click(previous);
        vm.IsTracingTrajectories = true;
        vm.StatusText = "Tracing additional events";
        Capture("tracing");
        vm.IsTracingTrajectories = false;
        vm.StatusText = "Ready";
        vm.PopulateTrajectories([new() { EventId = 0, Tracks = [photon] }]);
        Get<CheckBox>("OnlyInteracting").IsChecked = true;
        Capture("no-matches");
        Check(vm.HasTrajectories && vm.Trajectories.Count == 0 && picker.SelectedItem == null && !next.IsEnabled &&
            !previous.IsEnabled && !vm.ShowAllTrajectories && picker.PlaceholderText == "No matching events" &&
            vm.TrajectorySummaryText.StartsWith("0 of 1") && Field(view, "_cachedTrajectories") == null, "Empty filter");
        Click(reset);
        Check(vm.ShowAllTrajectories && vm.MatchingEventCount == 1 && picker.IsEnabled, "Reset did not recover matches");
        picker.SelectedIndex = 1;
        Pump();
        Check(vm.IsSingleEvent, "Picker did not isolate zero");
        tracks.SelectedIndex = 0;
        details.Focus();
        Press(window, Key.Space);
        Capture("collapsed");
        Check(!pane.IsVisible && vm.SelectedTrack == null && view.Bounds.Width > 1100, "Collapse left hidden highlight");
        vm.PopulateTrajectories(Enumerable.Range(0, 25).Select(id => new EventTrajectory
            { EventId = id, TotalEdepKeV = id < 8 ? 0.001 : 0 }).ToList());
        vm.FilterInteractingOnly = true;
        Click(next);
        Check(vm.TrajectorySummaryText == "8 of 25 recorded events match" &&
            vm.SelectedTrajectoryDisplayName.Contains("0.001 keV") && vm.StepHeading == "",
            "Small deposits rounded to zero or wrong match count");
        Capture("eight-matches");
        if (window.Width == 1200)
        {
            window.MinWidth = 840;
            window.MinHeight = 460;
            window.Width = 960;
            window.Height = 540;
            Capture("compact");
            vm.EventDetailsOpen = true;
            vm.PopulateTrajectories([evt]);
            Click(next);
            tracks.SelectedIndex = 1;
            Capture("compact-details");
            var scroll = Get<ScrollViewer>("ShellScroll");
            Check(scroll.Extent.Width <= scroll.Viewport.Width && scroll.Extent.Height > scroll.Viewport.Height,
                "Narrow details should only scroll vertically");
            scroll.Offset = new Vector(0, scroll.Extent.Height);
            Pump();
            window.UpdateLayout();
            if (output != null)
            {
                using var image = new RenderTargetBitmap(new(960, 540), new(96, 96));
                image.Render((Control)window.Content!);
                image.Save(Path.Combine(output, $"compact-scrolled-{vm.AppearanceMode}-960x540.png"));
            }
            Check(steps.TranslatePoint(new Point(0, steps.Bounds.Height), scroll)!.Value.Y <= scroll.Viewport.Height,
                "Step list inaccessible");
        }
        vm.ClearTrajectories();
        Check(!vm.HasTrajectories && vm.SelectedTrajectoryEvent == null && !picker.IsEnabled, "Clear left stale event");
    }

    internal static void RunNative(string? output = null)
    {
        if (output != null)
        {
            if (Directory.Exists(output)) throw new IOException("Use a fresh directory for the native walkthrough.");
            Directory.CreateDirectory(output);
        }
        long target = output == null ? 25_000 : 100_000;
        var window = new MainWindow();
        var vm = (MainViewModel)window.DataContext!;
        try
        {
            GuiBaselineCapture.ShowOffscreen(window, new(1200, 700));
            var tabs = window.FindControl<TabControl>("MainTabControl")!;
            vm.Threads = 2;
            vm.TotalEvents = target;
            if (output != null)
            {
                Click(window.FindControl<Button>("RunButton")!);
                Click(window.FindControl<Button>("GlobalStopButton")!);
                Finish("early stop");
                Check(vm.AcquisitionState is { NextAction: AcquisitionAction.Resume, RetainedHistories: 0,
                        PendingTargetHistories: 100_000 } && vm.AcquisitionSummary.Contains("0 retained"),
                    "Early Stop did not explain the zero committed count. " + vm.AcquisitionSummary);
                Capture("zero");
            }
            bool pause = true;
            vm.SpectrumUpdated += spectrum =>
            {
                if (!pause || !vm.IsRunning || spectrum?.TotalSimulatedHistories != 10_000) return;
                pause = false;
                vm.StopSimulation();
            };
            Click(window.FindControl<Button>("RunButton")!);
            Finish("pause");
            vm.TotalEvents = 7_000;
            Capture("paused");
            var retained = vm.CurrentSpectrum!;
            var raw = retained.RawCounts.ToArray();
            var sampled = retained.SmearedCounts.ToArray();
            var convolved = retained.ConvolvedCounts.ToArray();
            var checkpoint = ((byte[])Field(vm, "_lastCommittedEngineStatusBytes")!).ToArray();
            tabs.SelectedIndex = 1;
            vm.HistoriesToTrace = 8;
            Pump();
            var trace = window.FindControl<Button>("TraceButton")!;
            Check(trace.Focus(), "Trace focus");
            Press(window, Key.F5, repeat: true);
            Finish("fresh trace");
            Check(vm.RawTrajectories.Count == 8 && vm.RawTrajectories.Any(t => t.EventId == 0), "Native event zero missing");
            vm.EventDetailsOpen = true;
            vm.SelectedTrajectoryEvent = vm.RawTrajectories.First(t => t.Tracks.Count > 0);
            vm.SelectedTrack = vm.SelectedTrajectoryEvent.Tracks.First(t => t.Steps.Count > 0);
            var track = vm.SelectedTrack;
            Capture("trace");
            var first = vm.RawTrajectories.ToArray();
            Click(window.FindControl<Button>("AppendTracksButton")!);
            Finish("append");
            Check(vm.RawTrajectories.Count == 16 && vm.RawTrajectories.Take(8).SequenceEqual(first) &&
                vm.RawTrajectories.Select(e => e.EventId).Distinct().Count() == 16 && vm.SelectedTrack == track, "Native append");
            var appended = vm.RawTrajectories.ToArray();
            vm.HistoriesToTrace = 2_000;
            var completedBatches = vm.RecordedEvents;
            Click(window.FindControl<Button>("AppendTracksButton")!);
            Check(vm.IsTracingTrajectories, "Append did not start");
            Click(window.FindControl<Button>("StopTrajectoryButton")!);
            Finish("cancel append");
            Check(ReferenceEquals(completedBatches, vm.RecordedEvents) && vm.SelectedTrack == track &&
                vm.StatusText.Contains("stopped"), "Stop during Append lost the completed snapshot or selection");
            Click(trace);
            Respond(window, true);
            Check(vm.IsTracingTrajectories, "Replacement did not start");
            Click(window.FindControl<Button>("StopTrajectoryButton")!);
            Finish("cancel");
            Check(vm.RawTrajectories.SequenceEqual(appended) && vm.SelectedTrack == track &&
                vm.StatusText.Contains("stopped"), "Stop lost recorded events or selection. " + vm.StatusText);
            vm.HistoriesToTrace = 5;
            Click(trace);
            Respond(window, true);
            Finish("replace");
            Check(vm.RawTrajectories.Count == 5 && !vm.RawTrajectories.Intersect(appended).Any() &&
                vm.ShowAllTrajectories && vm.SelectedTrack == null, "Approved replacement kept old paths");
            tabs.SelectedIndex = 0;
            Pump();
            Check(vm.CurrentSpectrum == retained && raw.SequenceEqual(retained.RawCounts) &&
                sampled.SequenceEqual(retained.SmearedCounts) && convolved.SequenceEqual(retained.ConvolvedCounts) &&
                vm.AcquisitionState is { NextAction: AcquisitionAction.Resume, RetainedHistories: 10_000, IncrementHistories: 7_000 } &&
                vm.AcquisitionState.PendingTargetHistories == target && vm.AcquisitionState.RemainingHistories == target - 10_000 &&
                checkpoint.SequenceEqual((byte[])Field(vm, "_lastCommittedEngineStatusBytes")!), "Paused MCA or checkpoint changed");
            Capture("return");
            Click(window.FindControl<Button>("RunButton")!);
            Finish("resume");
            Check(vm.CurrentSpectrum?.TotalSimulatedHistories == target && vm.RawTrajectories.Count == 5 &&
                vm.AcquisitionState.NextTargetHistories == target + 7_000,
                "Resume lost the target or recorded events");
            Capture("finished");
            Console.WriteLine($"PASS native routed F5, 8 events + 8 appended, cancelled append and replacement, 5 fresh, MCA bins and checkpoint unchanged at 10,000, resumed to {target:N0}.");
        }
        finally { window.Close(); }

        void Capture(string state)
        {
            if (output == null) return;
            Pump();
            window.UpdateLayout();
            using var image = new RenderTargetBitmap(new PixelSize(1200, 700), new Vector(96, 96));
            image.Render((Control)window.Content!);
            image.Save(Path.Combine(output, state + ".png"));
            Console.WriteLine($"{state} · {window.ActualThemeVariant} · {vm.AcquisitionSummary}");
        }

        void Finish(string name)
        {
            var timer = Stopwatch.StartNew();
            while (vm.IsSimulationBusy && timer.Elapsed.TotalSeconds < 90) { Pump(); Thread.Sleep(5); }
            Pump();
            Check(!vm.IsSimulationBusy && !vm.HasWorkerFailure && !window.OwnedWindows.Any(), name + " failed. " + vm.StatusText);
        }
    }
}
