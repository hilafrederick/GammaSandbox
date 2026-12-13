using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

internal static class ResultReviewRegression
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void WaitFor(Func<bool> done, string message, int seconds = 5)
    {
        var timer = Stopwatch.StartNew();
        while (!done() && timer.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        Check(done(), message);
    }

    internal static ResultReviewDialog Review(Window owner)
    {
        WaitFor(() => owner.OwnedWindows.Any(), "No review on " + owner.Title);
        Dispatcher.UIThread.RunJobs();
        var prompt = owner.OwnedWindows.Single();
        Check(prompt is ResultReviewDialog, "Unexpected prompt " + prompt.Title);
        return (ResultReviewDialog)prompt;
    }

    internal static void Respond(Window owner, bool confirm)
    {
        var review = Review(owner);
        Click(review, confirm ? "ConfirmButton" : "BackButton");
        Dispatcher.UIThread.RunJobs();
        Check(!review.IsVisible && !owner.OwnedWindows.Any(), "Expected a single decision");
    }

    private static void Click(Window owner, string name)
    {
        var button = owner.FindControl<Button>(name)!;
        Check(button.IsEnabled, "Disabled " + name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private sealed class ExportWindow : MainWindow
    {
        public IStorageFile? Destination;
        public bool Fail;
        protected override Task<IStorageFile?> PickResultFileAsync(Window owner, FilePickerSaveOptions options)
        {
            Check(owner is ResultReviewDialog && options.DefaultExtension == "csv", "Incorrect export route");
            if (Fail) throw new IOException("Test export failure");
            return Task.FromResult(Destination);
        }
    }

    private static string Text(Window owner, string name) => owner.FindControl<TextBlock>(name)!.Text ?? "";

    internal static void RunNative()
    {
        var main = new MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        try
        {
            GuiBaselineCapture.ShowOffscreen(main, new(1200, 700));
            vm.Threads = 2;
            vm.TotalEvents = 25_000;
            bool pause = true;
            vm.SpectrumUpdated += spectrum =>
            {
                if (!pause || !vm.IsRunning || spectrum?.TotalSimulatedHistories != 10_000) return;
                pause = false;
                vm.StopSimulation();
            };
            Click(main, "RunButton");
            Check(!main.OwnedWindows.Any(), "Fresh Run opened a review");
            Finish("pause");
            Check(vm.AcquisitionState is { NextAction: AcquisitionAction.Resume, RemainingHistories: 15_000 } &&
                vm.RetainedResults.HasCheckpoint, "Paused run has no continuation. " + vm.StatusText);
            vm.TotalEvents = 7_000;
            var retained = vm.CurrentSpectrum;
            var tabs = main.FindControl<TabControl>("MainTabControl")!;
            tabs.SelectedIndex = 1;
            vm.HistoriesToTrace = 3;
            var old = new EventTrajectory { EventId = 0 };
            vm.PopulateTrajectories([old]);
            Click(main, "TraceButton");
            Respond(main, true);
            Finish("trace");
            Check(!vm.RawTrajectories.Contains(old) && ReferenceEquals(vm.CurrentSpectrum, retained) &&
                vm.AcquisitionState is { NextAction: AcquisitionAction.Resume, RemainingHistories: 15_000 },
                "Trace replacement changed the pending MCA run. " + vm.StatusText);
            tabs.SelectedIndex = 0;
            Click(main, "ContinuousButton");
            Respond(main, true);
            WaitFor(() => vm.CurrentSpectrum?.TotalSimulatedHistories > 10_000 || !vm.IsSimulationBusy,
                "Waiting for Continuous", 90);
            Click(main, "StopButton");
            Finish("continuous");
            Check(ReferenceEquals(vm.CurrentSpectrum, retained) &&
                vm.AcquisitionState is { PendingTargetHistories: null, RetainedHistories: > 10_000, NextAction: AcquisitionAction.Add },
                "Continuous failed to keep compatible data and end the pending target. " + vm.StatusText);
            long total = vm.AcquisitionState.RetainedHistories;
            vm.CorrelatedGamma = !vm.CorrelatedGamma;
            Click(main, "RunButton");
            Respond(main, true);
            Finish("replacement");
            Check(!ReferenceEquals(vm.CurrentSpectrum, retained) &&
                vm.AcquisitionState is { RetainedHistories: 7_000, NextAction: AcquisitionAction.Add, IsSpectrumStale: false },
                "Approved incompatible acquisition did not restart. " + vm.StatusText);
            Console.WriteLine($"PASS native buttons. Paused at 10,000 of 25,000, replaced tracks, continued to {total:N0} and restarted with 7,000.");
        }
        finally { main.Close(); }

        void Finish(string label)
        {
            WaitFor(() => !vm.IsSimulationBusy, "Timeout on " + label, 90);
            Check(!vm.HasWorkerFailure && !main.OwnedWindows.Any(), label + " failed. " + vm.StatusText);
        }
    }

    internal static void Run(string? output = null)
    {
        if (output != null)
        {
            if (Directory.Exists(output)) throw new IOException("Choose a fresh capture directory.");
            Directory.CreateDirectory(output);
        }
        foreach (var mode in new[] { AppAppearanceMode.Light, AppAppearanceMode.Dark })
        foreach (bool minimum in new[] { true, false })
        {
            bool exercise = minimum && mode == AppAppearanceMode.Light;
            if (!exercise && output == null) continue;
            var main = new ExportWindow();
            var live = (MainViewModel)main.DataContext!;
            live.StopEngineWarmupAsync().GetAwaiter().GetResult();
            live.AppearanceMode = mode;
            try
            {
                GuiBaselineCapture.ShowOffscreen(main, minimum ? new Size(1200, 700) : new Size(1400, 880));
                var paused = new PausedAcquisition(live);
                main.FindControl<IncrementEditor>("LiveIncrement")!.FindControl<NumericUpDown>("BatchIncrementInput")!.Value = 7_000;
                string summary = Text(main, "AcquisitionSummary");
                Check(summary.Contains($"{30_000:N0} retained") && summary.Contains($"{100_000:N0}") &&
                    summary.Contains($"{70_000:N0} remaining") && summary.Contains("after Resume") &&
                    live.TotalEvents == 7_000, "Paused request drifted with next increment. " + summary);
                Capture(main, "paused");
                Click(main, "ContinuousButton");
                var review = Review(main);
                Check(Text(review, "Consequence").Contains($"{100_000:N0}") &&
                    !Text(review, "Consequence").Contains("Clears") &&
                    Text(review, "Details").Contains($"{30_000:N0}"), "Wrong Continuous loss");
                Capture(review, "continuous");
                Respond(main, false);
                paused.ExpectRetained("cancel Continuous");

                var setup = new ExperimentSetupDialog(live, SetupSection.Acquisition)
                {
                    Width = minimum ? 1040 : 1280, Height = minimum ? 620 : 840,
                    WindowStartupLocation = WindowStartupLocation.Manual, Position = new(-32000, -32000),
                    ShowInTaskbar = false, ShowActivated = false
                };
                var setupTask = setup.ShowDialog(main);
                Dispatcher.UIThread.RunJobs();
                var draft = setup.WorkingViewModel;
                draft.TotalEvents = 8_000;
                setup.RefreshValidation();
                var panel = setup.FindControl<StackPanel>("LiveAcquisition")!;
                Check(panel.GetLogicalDescendants().OfType<TextBlock>().Any(b => b.Text == summary) &&
                    Text(setup, "ImpactStatus").Contains("Resume"), "Setup showed the empty draft's acquisition");
                Capture(setup, "next");
                if (exercise)
                {
                    Click(setup, "ReviewChangesButton");
                    Check(Equals(Review(setup).FindControl<Button>("ConfirmButton")!.Content, "Save"),
                        "Voluntary review of a safe change advertised data loss");
                    Respond(setup, false);
                }
                draft.RoiBackgroundWidthChannels += 2;
                setup.RefreshValidation();
                Check(Text(setup, "ImpactStatus").Contains("Recalculates"), "ROI-only update missing");
                draft.CoeffA += 0.01;
                setup.RefreshValidation();
                Check(Text(setup, "ImpactStatus").Contains("resolution"), "Rebroadening missing");
                draft.Seed++;
                draft.CorrelatedGamma = !draft.CorrelatedGamma;
                draft.SpectrumColors.RawStrokeColorHex = "#345678";
                setup.RefreshValidation();
                string loss = Text(setup, "ImpactStatus");
                Check(loss.Contains($"{30_000:N0}") && loss.Contains("1 ROI") && loss.Contains("2 recorded events") &&
                    loss.Contains("2 tracks") && loss.Contains($"{100_000:N0}") && !loss.Contains("recalculat") &&
                    !loss.Contains("checkpoint"), "Wrong Setup impact. " + loss);
                Capture(setup, "reset");
                Click(setup, "ReviewChangesButton");
                review = Review(setup);
                Check(Text(review, "Consequence") == loss &&
                    Text(review, "Details").Contains("Detector, Acquisition & MCA, Physics") &&
                    Equals(review.FindControl<Button>("ConfirmButton")!.Content, "Save and clear results"),
                    "Review does not match Setup");
                Capture(review, "review");
                if (exercise) CheckExports(main, setup, review, paused);
                Respond(setup, false);
                Check(!setup.IsCommitted && draft.Seed == live.Seed + 1 && live.SpectrumColors.RawStrokeColorHex != "#345678",
                    "Keep editing applied settings or lost edits");
                paused.ExpectRetained("Keep editing");
                if (exercise) CheckStaleSave(setup, live, paused);
                Click(setup, "CancelButton");
                WaitFor(() => setupTask.IsCompleted, "Setup did not close");
                if (exercise) CheckCommands(main, live);
                live.ClearSpectrum();
                live.ClearTrajectories();
                SetTarget(live, 100_000);
                Check(live.CanClear && Text(main, "AcquisitionSummary").Contains("0 retained") &&
                    Text(main, "AcquisitionSummary").Contains($"{100_000:N0} remaining"), "Zero-history Resume missing");
                Capture(main, "zero");
                Click(main, "ContinuousButton");
                review = Review(main);
                Check(!review.FindControl<Button>("ExportButton")!.IsVisible && !Text(review, "Consequence").Contains("spectrum"),
                    "Offered export or claimed spectrum loss for empty pause");
                Respond(main, false);
                Click(main, "ClearButton");
                Respond(main, true);
                Check(!live.CanClear && live.AcquisitionState.PendingTargetHistories == null, "Explicit clear left the empty target");
                _ = new PausedAcquisition(live);
                SetTarget(live, null);
                live.TotalEvents = 7_000;
                Check(Text(main, "AcquisitionSummary").Contains($"Add {7_000:N0} histories → {37_000:N0} total"),
                    "Add destination missing");
                Capture(main, "add");
                live.IsContinuousAcquiring = true;
                Capture(main, "streaming");
                live.IsContinuousAcquiring = false;
                live.ClearSpectrum();
                live.SurroundingsMode = "counting_room";
                live.EnvironmentTableHeightMm = 20;
                live.EnvironmentTableThicknessMm = 25;
                Check(live.AcquisitionState.NextAction == AcquisitionAction.Blocked &&
                    Text(main, "AcquisitionSummary").Contains("geometry overlap"),
                    $"Missing run blocker. {live.AcquisitionState.NextAction} / {Text(main, "AcquisitionSummary")}");
                Capture(main, "blocked");
            }
            finally { main.Close(); }

            void Capture(Window window, string kind)
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var content = (Control)window.Content!;
                var size = window.ClientSize;
                Check(window.ActualThemeVariant == (mode == AppAppearanceMode.Light ? ThemeVariant.Light : ThemeVariant.Dark) &&
                    size == content.Bounds.Size, $"Incorrect theme or bounds for {kind}. {size} / {content.Bounds}");
                if (window is ResultReviewDialog)
                {
                    foreach (var name in new[] { "BackButton", "ConfirmButton", "ExportButton" })
                    {
                        var button = window.FindControl<Button>(name)!;
                        var point = button.TranslatePoint(new Point(), content)!.Value;
                        Check(button.Bounds.Width > 0 && new Rect(size).Contains(new Rect(point, button.Bounds.Size)), name + " clipped");
                    }
                }
                if (window == main)
                {
                    var plot = main.FindControl<Control>("PlotControl")!;
                    var surface = main.FindControl<Grid>("McaPlotSurface")!;
                    // Fractional DIP layout can differ by one floating-point rounding step.
                    Check(new Rect(surface.Bounds.Size).Inflate(0.001).Contains(plot.Bounds),
                        $"Plot or axis label clipped in {kind}. Plot {plot.Bounds} in {surface.Bounds}");
                }
                if (output == null) return;
                using var image = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
                image.Render(content);
                image.Save(Path.Combine(output, $"{kind}-{mode}-{main.Width}x{main.Height}.png"));
            }
        }
        Console.WriteLine("PASS destructive reviews, export decisions, stale results, paused and zero-history layouts.");
    }

    private static void SetTarget(MainViewModel vm, long? target)
    {
        typeof(MainViewModel).GetField("_pendingRunTargetHistories", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(vm, target);
        vm.NotifyLiveAcquisitionProperties();
    }

    private static void CheckExports(ExportWindow main, ExperimentSetupDialog setup, ResultReviewDialog review, PausedAcquisition paused)
    {
        var button = review.FindControl<Button>("ExportButton")!;
        var menu = (MenuFlyout)button.Flyout!;
        var exports = menu.Items.OfType<MenuItem>().ToArray();
        Check(exports.Length == 5, "Review export choices missing");
        void Export(string expected)
        {
            menu.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            exports[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.Hide();
            WaitFor(() => Text(review, "ReviewStatus").Contains(expected), "Unexpected export status " + Text(review, "ReviewStatus"));
            Check(ReferenceEquals(review, Review(setup)) && !setup.IsCommitted && review.FindControl<Button>("ConfirmButton")!.IsEnabled,
                "Export confirmed the destructive action or failed to return to review");
            paused.ExpectRetained("Export during review");
        }
        main.Fail = true;
        Export("Test export failure");
        main.Fail = false;
        Export("cancelled");
        string path = Path.GetTempFileName();
        try
        {
            using var destination = main.StorageProvider.TryGetFileFromPathAsync(path).GetAwaiter().GetResult();
            main.Destination = destination;
            Export("Exported Spectrum CSV");
            Check(File.ReadAllText(path).StartsWith("# GammaSandbox MCA Spectrum Export"), "Review did not write live spectrum");
        }
        finally { main.Destination = null; File.Delete(path); }
    }

    private static void CheckStaleSave(ExperimentSetupDialog setup, MainViewModel live, PausedAcquisition paused)
    {
        var seed = setup.GetLogicalDescendants().OfType<TextBox>().Distinct().Single(t => Equals(t.Tag, nameof(MainViewModel.Seed)));
        Click(setup, "SaveButton");
        Review(setup);
        seed.Text = "";
        Respond(setup, true);
        Check(!setup.IsCommitted && setup.PendingImpact == null, "Invalid editor allowed a destructive Save");
        seed.Text = (live.Seed + 1).ToString();
        setup.RefreshValidation();
        Click(setup, "SaveButton");
        setup.WorkingViewModel.Seed++;
        Respond(setup, true);
        Check(!setup.IsCommitted && setup.WorkingViewModel.Seed == live.Seed + 2, "Changed draft applied or lost");
        Click(setup, "SaveButton");
        live.IsTracingTrajectories = true;
        Respond(setup, true);
        Check(!setup.IsCommitted, "Busy lock bypassed at Save");
        live.IsTracingTrajectories = false;
        setup.RefreshValidation();
        paused.ExpectRetained("stale decisions");
        Click(setup, "SaveButton");
        var replacement = new PausedAcquisition(live);
        Respond(setup, true);
        Check(!setup.IsCommitted, "Replacement data with the same totals was cleared");
        replacement.ExpectRetained("replacement identity");
    }

    private static void CheckCommands(MainWindow main, MainViewModel vm)
    {
        var paused = new PausedAcquisition(vm);
        var before = vm.CreateConfigurationSnapshot();
        foreach (string tag in new[] { "nai-2x2", "Cs137", "cs137_co60", "th232_eq_photon_lines_5", "counting_room",
            "Cylindrical Vial", "Ideal Vacuum", "attenuation-plate" })
        {
            var item = main.GetLogicalDescendants().OfType<MenuItem>().Single(m => Equals(m.Tag, tag) ||
                m.Tag is EnvironmentAccessoryOption option && option.Id == tag ||
                m.Header?.ToString()?.StartsWith(tag + " (", StringComparison.Ordinal) == true ||
                Equals(m.Header, tag));
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var review = Review(main);
            if (tag == "th232_eq_photon_lines_5")
                Check(Text(review, "Details").Contains("Independent lines"), "Hidden emission-mode change");
            if (tag == "Cs137")
                Check(Text(review, "Details").Contains("MCA maximum"), "Hidden axis change");
            Respond(main, false);
            Check(!before.HasAnyChanges(vm.CreateConfigurationSnapshot()), "Preset leaked before review " + tag);
            paused.ExpectRetained("Cancelled " + tag);
        }
        var tabs = main.FindControl<TabControl>("MainTabControl")!;
        void KeyReview(int workspace, Key key, string word)
        {
            tabs.SelectedIndex = workspace;
            Dispatcher.UIThread.RunJobs();
            Check(((TabItem)tabs.Items[workspace]!).Focus(), "No keyboard focus");
            GuiConsistencyRegression.Press(main, key);
            Check(Text(Review(main), "Heading").Contains(word), "Unexpected " + key + " review");
            Respond(main, false);
        }
        KeyReview(1, Key.F5, "Replace");
        Click(main, "ClearTracksButton");
        Check(!Review(main).FindControl<Button>("ExportButton")!.IsVisible, "Offered spectrum export for tracks");
        Respond(main, false);
        KeyReview(0, Key.F6, "Continuous");
        Click(main, "ClearButton");
        vm.IsContinuousAcquiring = true;
        vm.IsContinuousAcquiring = false;
        Respond(main, true);
        paused.ExpectRetained("job completed during clear");
        vm.CorrelatedGamma = !vm.CorrelatedGamma;
        KeyReview(0, Key.F5, "new acquisition");
        Click(main, "ContinuousButton");
        Check(Text(Review(main), "Consequence").Contains("spectrum"), "Continuous overlooked incompatible spectrum");
        Respond(main, false);
        paused.ExpectRetained("cancel incompatible acquisition", stale: true);
        paused = new PausedAcquisition(vm);
        vm.WorkerLog.Receive("Retained worker output");
        Dispatcher.UIThread.RunJobs();
        var records = vm.WorkerLog.Records.ToArray();
        Click(main, "ClearRoisButton");
        Respond(main, true);
        Check(!vm.HasRois && vm.HasSpectrum && vm.HasTrajectories && vm.AcquisitionState.NextAction == AcquisitionAction.Resume,
            "Clear ROIs exceeded its scope");
        Click(main, "ClearButton");
        Respond(main, true);
        Check(!vm.HasSpectrum && vm.HasTrajectories && vm.WorkerLog.Records.SequenceEqual(records) &&
            vm.AcquisitionState.PendingTargetHistories == null, "Clear spectrum removed events/logs or retained target");
        Click(main, "ClearTracksButton");
        Respond(main, true);
        Check(!vm.HasTrajectories && vm.WorkerLog.Records.Last().Text == "Retained worker output", "Incorrect Clear tracks scope");
        main.FindControl<TabControl>("MainTabControl")!.SelectedIndex = 3;
        Click(main, "ClearLogButton");
        Click(main, "CancelLogClear");
        Check(vm.WorkerLog.Records.SequenceEqual(records), "Cancelling Clear view removed logs");
        Click(main, "ClearLogButton");
        Click(main, "ConfirmLogClear");
        Check(vm.WorkerLog.Records.Count == 0, "Explicit clear view did not empty log");
    }
}
