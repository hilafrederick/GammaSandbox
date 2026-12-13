using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

internal static partial class Program
{
    private sealed class LogWindow : MainWindow
    {
        internal string? Copied;
        internal IStorageFile? Target;

        protected override Task CopySummaryAsync(string summary)
        {
            Copied = summary;
            return Task.CompletedTask;
        }

        protected override Task<IStorageFile?> PickResultFileAsync(Window owner, FilePickerSaveOptions options)
        {
            Require(options.Title!.Contains("paths and configuration") && options.DefaultExtension == "txt",
                "Missing privacy warning or incorrect file extension");
            return Task.FromResult(Target);
        }

        protected override Task<bool> LaunchReportAsync(string path) =>
            throw new InvalidOperationException("Missing report passed to the launcher");
    }

    private static void CheckLogWorkspace(string output)
    {
        if (Directory.Exists(output)) throw new IOException("Choose a new capture folder.");
        Directory.CreateDirectory(output);
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "config"));
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
        string path = Path.Combine(AppContext.BaseDirectory, "g4_worker_nai.exe");
        File.Copy(Environment.ProcessPath!, path, overwrite: false);
        var previous = Environment.GetEnvironmentVariable("GAMMASANDBOX_TEST_BURST");
        try
        {
            Environment.SetEnvironmentVariable("GAMMASANDBOX_TEST_BURST", "1");
            foreach (var mode in new[] { AppAppearanceMode.Light, AppAppearanceMode.Dark })
            foreach (var size in new[] { new Size(1200, 700), new Size(1400, 880) })
                ExerciseLogs(output, path, mode, size);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GAMMASANDBOX_TEST_BURST", previous);
            File.Delete(path);
        }
    }

    private static void ExerciseLogs(string output, string path, AppAppearanceMode mode, Size size)
    {
        var main = new LogWindow();
        var vm = (MainViewModel)main.DataContext!;
        vm.StopEngineWarmupAsync().GetAwaiter().GetResult();
        var service = (Geant4SimulationService)typeof(MainViewModel).GetField("_simulationService", Private)!.GetValue(vm)!;
        var log = vm.WorkerLog;
        string? report = null;
        T Get<T>(string name) where T : Control => main.FindControl<T>(name)!;
        void Pump()
        {
            Dispatcher.UIThread.RunJobs();
            main.UpdateLayout();
        }
        void Until(Func<bool> done, string reason)
        {
            var timer = Stopwatch.StartNew();
            while (!done() && timer.Elapsed < TimeSpan.FromSeconds(12)) { Pump(); Thread.Sleep(5); }
            Pump();
            Require(done(), $"{reason} · {vm.StatusText} · {log.LastSequence} received");
        }
        void Click(string name, bool pump = true)
        {
            var button = Get<Button>(name);
            Require(button.IsEffectivelyVisible && button.IsEffectivelyEnabled, $"Unavailable {name}");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (pump) Pump();
        }
        void Capture(string state)
        {
            Pump();
            var content = (Control)main.Content!;
            Require(content.Bounds.Size == size && main.ActualThemeVariant ==
                (mode == AppAppearanceMode.Light ? ThemeVariant.Light : ThemeVariant.Dark), "Incorrect bounds or theme");
            foreach (string id in new[] { "LogPrevious", "LogNext", "LogFollow", "LogCopy", "LogSave", "ClearLogButton" })
            {
                var action = Get<Control>(id);
                var origin = action.TranslatePoint(default, main)!.Value;
                Require(origin.X >= 0 && origin.X + action.Bounds.Width <= size.Width &&
                    origin.Y >= 0 && origin.Y + action.Bounds.Height <= size.Height, $"Clipped {id}");
            }
            using var image = new RenderTargetBitmap(PixelSize.FromSize(size, 1), new Vector(96, 96));
            image.Render(content);
            image.Save(Path.Combine(output, $"{state}-{mode}-{size.Width}x{size.Height}.png"));
        }

        using var burst = new ManualResetEventSlim();
        service.LogReceived += line => { if (line == "burst complete") burst.Set(); };
        Process Worker() => (Process)ProcessField.GetValue(service)!;
        void Send(string command)
        {
            Worker().StandardInput.WriteLine(command);
            Worker().StandardInput.Flush();
        }
        void Flood()
        {
            burst.Reset();
            Send("BURST");
            Require(burst.Wait(TimeSpan.FromSeconds(8)), "Fake worker did not finish its burst");
            Require(log.PendingCount == 5000 && log.PendingBytes <= WorkerLogBuffer.MaxBytes && log.Omitted > 0,
                "Pending records unbounded during a stalled dispatcher");
        }

        try
        {
            Require(service.DiscoverEngine().WorkerExePath == path, "Expected the isolated controlled worker");
            vm.AppearanceMode = mode;
            vm.TotalEvents = 10;
            main.ShowInTaskbar = main.ShowActivated = false;
            main.WindowStartupLocation = WindowStartupLocation.Manual;
            main.WindowState = WindowState.Normal;
            main.Position = new PixelPoint(-32000, -32000);
            main.Width = size.Width;
            main.Height = size.Height;
            main.Show();
            Get<TabControl>("MainTabControl").SelectedIndex = 3;
            Pump();
            var rows = Get<ListBox>("LogRows");
            var search = Get<TextBox>("LogSearch");
            var detail = Get<TextBox>("LogTextBox");
            var source = Get<ComboBox>("LogSource");
            var severity = Get<ComboBox>("LogSeverity");
            var follow = Get<CheckBox>("LogFollow");
            var unread = Get<Button>("LogUnread");
            var scroller = rows.GetVisualDescendants().OfType<ScrollViewer>().First();
            Capture("empty");
            log.AddStartup("Preset catalog fallback fixture", WorkerLogSeverity.Warning);

            var run = vm.RunSimulationAsync();
            Until(() => log.Records.Any(r => r.Text == "worker output 99") &&
                log.Records.Any(r => r.Source == WorkerLogSource.Stderr), "Did not receive both streams");
            Require(log.Records.Single(r => r.Source == WorkerLogSource.Stderr) is
                { Text: "worker diagnostic without severity", Severity: WorkerLogSeverity.Unknown, OperationId: 1 } &&
                !vm.HasWorkerFailure && rows.ItemCount == log.Records.Count, "Stream misclassified or duplicated");
            Require(scroller.Offset.Y > 0 && scroller.Offset.Y + scroller.Viewport.Height >= scroller.Extent.Height - 2,
                $"Initial follow failed at {scroller.Offset.Y}, viewport {scroller.Viewport.Height}, extent {scroller.Extent.Height}");
            scroller.Offset = default;
            Pump();
            Require(follow.IsChecked == false, "Scrolling back did not suspend Follow latest");
            Capture("scrolled");
            Click("LogUnread");
            source.SelectedItem = WorkerLogSource.Stderr;
            severity.SelectedItem = WorkerLogSeverity.Error;
            Pump();
            Require(rows.ItemCount == 0, "stderr was marked as an error");
            severity.SelectedItem = WorkerLogSeverity.Unknown;
            Pump();
            Require(rows.ItemCount == 1, "Unknown severity filter");
            source.SelectedIndex = severity.SelectedIndex = 0;
            search.Text = "end of a long line";
            Click("LogNext");
            Require(detail.Text == new string('x', 32768) + " end of a long line" &&
                detail.SelectedText == search.Text, "Search or detail lost the end of a long line");
            detail.ClearSelection();
            Click("LogCopy");
            Require(main.Copied == detail.Text, "Full long-line copy was truncated");
            Click("LogUnread");
            search.Text = "calibration";
            Click("LogPrevious");
            Require(detail.SelectedText == "CALIBRATION" && rows.SelectedIndex == 1, "Previous did not wrap");
            Click("LogNext");
            Require(detail.SelectedText == "calibration" && rows.SelectedIndex == 0 && follow.IsChecked == false,
                "Next match selection did not pause the log");
            string fileName = Path.Combine(output, $"filtered-{mode}-{size.Width}.txt");
            Click("LogSave");
            Require(!File.Exists(fileName) && rows.ItemCount == 2, "Cancelled export changed log state");
            File.WriteAllText(fileName, new string(' ', 4096));
            main.Target = main.StorageProvider.TryGetFileFromPathAsync(fileName).GetAwaiter().GetResult();
            Click("LogSave");
            Until(() => Get<Button>("LogSave").IsEnabled, "Export did not complete");
            string[] lines = File.ReadAllLines(fileName);
            Require(lines.Length == 4 && lines.Skip(2).SequenceEqual(rows.Items.Cast<WorkerLogRecord>().Select(r => r.ExportLine)),
                "Filtered file did not preserve exact records or contained hidden text");
            Capture("filtered");

            Flood();
            bool inputFirst = false;
            Dispatcher.UIThread.Post(() => inputFirst = log.PendingCount == 5000, DispatcherPriority.Input);
            Pump();
            Require(inputFirst && log.Records.Count == 5000 && log.Records[0].Severity == WorkerLogSeverity.Warning &&
                log.Records.Last().Text == "burst complete" &&
                log.Records.All(r => !r.Text.Contains("calibration")) && rows.ItemCount == 2 &&
                unread.IsVisible && unread.Content!.ToString()!.Contains("new lines"), "Overload changed the paused view");
            Click("LogCopy");
            Require(main.Copied == "calibration" && detail.SelectedText == "calibration", "Selection lost after eviction");
            detail.ClearSelection();
            Click("LogCopy");
            Require(main.Copied == "first calibration message", "Copy selected missed the complete line");
            Capture("paused");
            search.Clear();
            Click("LogUnread");
            Require(follow.IsChecked == true && !unread.IsVisible && rows.ItemCount == 5000 &&
                rows.GetVisualDescendants().OfType<ListBoxItem>().Count() < 100 &&
                scroller.Offset.Y + scroller.Viewport.Height >= scroller.Extent.Height - 2, "Resume failed to follow or virtualize");
            Capture("live");

            Flood();
            Pump();
            Require(follow.IsChecked == true && rows.ItemCount == 5000 &&
                ((WorkerLogRecord)rows.Items[0]!).Sequence == log.Records[0].Sequence &&
                ((WorkerLogRecord)rows.Items[^1]!).Sequence == log.LastSequence &&
                scroller.Offset.Y + scroller.Viewport.Height >= scroller.Extent.Height - 2,
                "Rolling eviction suspended follow or left obsolete rows visible");
            Click("ClearLogButton");
            Capture("clear");
            Click("CancelLogClear");
            Require(rows.ItemCount == 5000, "Cancel cleared records");
            Flood();
            Click("ClearLogButton", pump: false);
            log.Receive("new message after clear prompt");
            Click("ConfirmLogClear");
            Require(log.Omitted == 0 && log.Records.Single().Text == "new message after clear prompt" &&
                rows.ItemCount == 1 && vm.IsRunning, "Clear replayed old lines, lost new ones or stopped the worker");

            Send("FAIL");
            Until(() => run.IsCompleted && !vm.IsSimulationBusy, "Worker did not fail");
            report = vm.LatestWorkerFailure?.ReportPath;
            Require(vm.LatestWorkerFailure is { Phase: "simulation", ExitCode: 42, CanOpenReport: true } &&
                File.Exists(report) && log.CurrentOperation == 1 && ProcessField.GetValue(service) == null &&
                log.Records.Any(r => r.Severity == WorkerLogSeverity.Error), "Unexpected retry, failure detail or report");
            Capture("failure");
            var latest = vm.LatestWorkerFailure;
            var retry = vm.RunTrajectorySimulationAsync(append: false);
            Until(() => log.Records.Any(r => r.OperationId == 2 && r.Text == "worker output 99"), "Explicit fresh launch failed");
            var scope = Get<ComboBox>("LogScope");
            scope.SelectedIndex = 1;
            Pump();
            Require(rows.Items.Cast<WorkerLogRecord>().All(r => r.OperationId == 2) && rows.ItemCount > 100,
                "Current operation leaked previous lines");
            scope.SelectedIndex = 0;
            severity.SelectedItem = WorkerLogSeverity.Error;
            Pump();
            Require(rows.ItemCount == 1 && ((WorkerLogRecord)rows.Items[0]!).OperationId == 1 &&
                ReferenceEquals(vm.LatestWorkerFailure, latest), "Retry hid or discarded the previous failure");
            Capture("recovery");
            severity.SelectedIndex = 0;
            Flood();
            var watch = Stopwatch.StartNew();
            bool stoppedBeforeDrain = false;
            Dispatcher.UIThread.Post(() =>
            {
                watch.Restart();
                Click("GlobalStopButton", pump: false);
                watch.Stop();
                stoppedBeforeDrain = log.PendingCount == 5000;
            }, DispatcherPriority.Input);
            Until(() => retry.IsCompleted && !vm.IsSimulationBusy, "Stop did not cancel trace");
            Require(stoppedBeforeDrain && ReferenceEquals(vm.LatestWorkerFailure, latest) && log.CurrentOperation == 2,
                "Stop stalled, retried or generated a false failure");
            Click("ClearLogButton");
            Click("ConfirmLogClear");
            Require(File.Exists(report) && ReferenceEquals(vm.LatestWorkerFailure, latest) && rows.ItemCount == 0,
                "Clear view removed the report or failure panel");
            File.Delete(report!);
            Click("OpenWorkerReportButton");
            Click("CopyWorkerSummaryButton");
            Require(!Get<Button>("OpenWorkerReportButton").IsVisible && main.Copied!.Contains("missing or inaccessible"),
                "Missing report did not disable launch or surface its missing state");
            Capture("missing");
            Console.WriteLine($"{mode} {size}, four bursts of 12,501 lines, selection and export stable, " +
                $"Stop before drain in {watch.Elapsed.TotalMilliseconds:F3} ms, manual recovery and missing report passed.");
        }
        finally
        {
            if (vm.IsSimulationBusy) vm.StopSimulation();
            main.Close();
            Pump();
            if (report != null) File.Delete(report);
            if (vm.LatestWorkerFailure?.ReportPath is string other && other != report) File.Delete(other);
        }
    }
}
