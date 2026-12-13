using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

internal static class GuiConsistencyRegression
{
    // Exercise the real controls and file writers. Replace only the native picker,
    // launcher and clipboard, so the test never touches an operator's desktop data.
    private sealed class TestWindow : MainWindow
    {
        public List<FilePickerSaveOptions> Requests { get; } = [];
        public List<SetupSection> Sections { get; } = [];
        public IStorageFile? Destination;
        public string? OpenedPath, CopiedText;
        public bool FailPicker;

        protected override Task ShowSetupDialogAsync(ExperimentSetupDialog dialog)
        {
            Sections.Add(dialog.SelectedSection);
            GuiBaselineCapture.ShowOffscreen(dialog, new Size(1040, 620));
            Click(dialog.FindControl<Button>("CancelButton")!);
            return Task.CompletedTask;
        }

        protected override Task<IStorageFile?> PickResultFileAsync(Window owner, FilePickerSaveOptions options)
        {
            Requests.Add(options);
            if (FailPicker) throw new IOException("Test picker unavailable");
            return Task.FromResult(Destination);
        }

        protected override Task<bool> LaunchReportAsync(string path)
        {
            OpenedPath = path;
            return Task.FromResult(true);
        }

        protected override Task CopySummaryAsync(string summary)
        {
            CopiedText = summary;
            return Task.CompletedTask;
        }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    internal static void Run(string? output = null)
    {
        if (output != null)
        {
            if (Directory.Exists(output)) throw new IOException("Choose a new capture directory");
            Directory.CreateDirectory(output);
        }
        using var temp = new TemporaryFiles();
        foreach (var mode in new[] { AppAppearanceMode.Light, AppAppearanceMode.Dark })
        foreach (bool minimum in new[] { true, false })
        {
            var window = new TestWindow();
            var vm = (MainViewModel)window.DataContext!;
            vm.StopEngineWarmupAsync().GetAwaiter().GetResult();
            vm.AppearanceMode = mode;
            Size size = minimum ? new(1200, 700) : new(1400, 880);
            try
            {
                GuiBaselineCapture.ShowOffscreen(window, size);
                Check(window.ActualThemeVariant == (mode == AppAppearanceMode.Light ? ThemeVariant.Light : ThemeVariant.Dark),
                    "Main theme did not apply");
                var file = window.FindControl<MenuItem>("FileExportMenu")!;
                var button = window.FindControl<Button>("SpectrumExportButton")!;
                var flyout = (MenuFlyout)button.Flyout!;
                MenuItem[] fileItems = file.Items.OfType<MenuItem>().ToArray();
                MenuItem[] mcaItems = flyout.Items.OfType<MenuItem>().ToArray();
                CheckMenus();
                vm.SeedRoisFromExpectedLines();
                CheckMenus();
                var paused = new PausedAcquisition(vm);
                CheckMenus();
                if (minimum && mode == AppAppearanceMode.Light)
                {
                    TestExports(window, fileItems, temp.Path);
                    flyout.ShowAt(button);
                    Dispatcher.UIThread.RunJobs();
                    TestExports(window, mcaItems, temp.Path);
                    flyout.Hide();
                }
                Click(window.FindControl<Button>("CollapseBottomPaneButton")!);
                Dispatcher.UIThread.RunJobs();
                Check(!button.IsEffectivelyVisible && fileItems.All(i => i.IsEnabled),
                    "Collapsed analysis must still allow all five File exports");
                Capture(window, "collapsed");
                var collapsed = window.FindControl<Button>("CollapsedExportButton")!;
                var menu = (MenuFlyout)collapsed.Flyout!;
                menu.ShowAt(collapsed);
                Dispatcher.UIThread.RunJobs();
                var actions = menu.Items.OfType<MenuItem>().ToArray();
                Check(collapsed.IsEffectivelyVisible && menu.IsOpen && actions.Length == 5 && actions.All(i => i.IsEnabled),
                    "Collapsed MCA export must retain all five actions");
                if (minimum && mode == AppAppearanceMode.Light) TestExports(window, actions, temp.Path);
                menu.Hide();
                if (output != null)
                {
                    var fileRoot = (MenuItem)file.GetLogicalParent()!;
                    fileRoot.Open();
                    file.Open();
                    Dispatcher.UIThread.RunJobs();
                    Capture(TopLevel.GetTopLevel(fileItems[0])!, "file-exports");
                    file.Close();
                    fileRoot.Close();
                    window.FindControl<Menu>("MainMenuBar")!.Close();
                    Dispatcher.UIThread.RunJobs();
                }
                if (minimum && mode == AppAppearanceMode.Light)
                {
                    TestExports(window, fileItems, temp.Path);
                    TestKeys(window, vm);
                }
                paused.ExpectRetained("after exports");
                TestFailure(window, vm, temp.Path, Capture);
                TestDetector(vm, minimum, Capture);
                var help = MainWindow.CreateDocumentationDialog();
                try
                {
                    GuiBaselineCapture.ShowOffscreen(help, new Size(540, 380));
                    var scroll = help.GetLogicalDescendants().OfType<ScrollViewer>().First();
                    string guide = ((SelectableTextBlock)scroll.Content!).Text!;
                    Check(guide.Contains("CPU threads on the MCA Spectrum toolbar") && guide.Contains("F6 toggles Continuous"),
                        "Quick Reference no longer reflects MCA CPU selection and F6");
                    scroll.ScrollToEnd();
                    Capture(help, "help");
                }
                finally { help.Close(); }
                if (minimum && mode == AppAppearanceMode.Light) TestWorkspaces(window, vm);

                void CheckMenus()
                {
                    flyout.ShowAt(button);
                    Dispatcher.UIThread.RunJobs();
                    string[] names = ["Spectrum CSV", "Spectrum JSON", "Plot PNG", "ROI Report CSV", "Expected Lines CSV"];
                    bool[] enabled = [vm.HasSpectrum, vm.HasSpectrum, vm.HasSpectrum, vm.HasSpectrum && vm.HasRois, vm.HasExpectedLines];
                    Check(flyout.IsOpen && fileItems.Length == 5 && mcaItems.Length == 5, "Both menus need five exports");
                    for (int index = 0; index < 5; index++)
                    {
                        var item = fileItems[index];
                        Check(Equals(item.Header, mcaItems[index].Header) && Equals(item.InputGesture, mcaItems[index].InputGesture)
                            && item.IsEnabled == enabled[index] && mcaItems[index].IsEnabled == enabled[index] &&
                            (enabled[index] ? Equals(item.Header, names[index]) :
                                ((string)item.Header!).StartsWith(names[index] + " · ")),
                            $"Export mismatch at {names[index]}: {item.Header} / {item.IsEnabled} vs {mcaItems[index].Header} / {mcaItems[index].IsEnabled}");
                    }
                    if (!vm.HasSpectrum)
                    {
                        int count = window.Requests.Count;
                        fileItems[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        Check(window.Requests.Count == count, "Disabled export opened a picker");
                    }
                    if (output != null && (vm.HasSpectrum || !vm.HasRois))
                        Capture(TopLevel.GetTopLevel(mcaItems[0])!, vm.HasSpectrum ? "mca-exports" : "idle-exports");
                    flyout.Hide();
                    Dispatcher.UIThread.RunJobs();
                }

                void Capture(TopLevel root, string state)
                {
                    if (output == null) return;
                    Dispatcher.UIThread.RunJobs();
                    root.UpdateLayout();
                    var content = (Control)root.Content!;
                    var bounds = content.Bounds.Size;
                    Check(bounds.Width > 0 && bounds.Height > 0, $"Empty {state}");
                    using var image = new RenderTargetBitmap(PixelSize.FromSize(bounds, 1), new Vector(96, 96));
                    image.Render(content);
                    image.Save(Path.Combine(output, $"{state}-{mode}-{size.Width}x{size.Height}.png"));
                }
            }
            finally { window.Close(); }
        }
        Console.WriteLine("PASS File/MCA exports, shortcuts, focus, Help, detector dimensions and latest failure actions.");
    }

    private static void TestExports(TestWindow window, MenuItem[] items, string directory)
    {
        var vm = (MainViewModel)window.DataContext!;
        string[] prefixes = ["spectrum_", "spectrum_", "mca_plot_", "roi_report_", "expected_lines_"];
        string[] extensions = ["csv", "json", "png", "csv", "csv"];
        for (int i = 0; i < items.Length; i++)
        {
            string path = Path.Combine(directory, $"result-{Guid.NewGuid():N}.{extensions[i]}");
            File.WriteAllText(path, "");
            using var file = window.StorageProvider.TryGetFileFromPathAsync(path).GetAwaiter().GetResult();
            Check(file != null, "Missing disposable export file");
            window.Destination = file;
            int requests = window.Requests.Count;
            vm.StatusText = "Waiting";
            items[i].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var timer = Stopwatch.StartNew();
            while (vm.StatusText == "Waiting" && timer.Elapsed < TimeSpan.FromSeconds(5))
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(1);
            }
            Check(window.Requests.Count == requests + 1 && vm.StatusText.StartsWith("Exported ") &&
                window.Requests.Last().DefaultExtension == extensions[i] &&
                window.Requests.Last().SuggestedFileName!.StartsWith(prefixes[i]), $"Export {i} failed: {vm.StatusText}");
            Check(i switch
            {
                0 => File.ReadAllText(path).StartsWith("# GammaSandbox MCA Spectrum Export"),
                1 => JsonDocument.Parse(File.ReadAllText(path)).RootElement.TryGetProperty("metadata", out _),
                2 => File.ReadAllBytes(path).Take(8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
                3 => File.ReadAllText(path).StartsWith("# GammaSandbox MCA Quantitative ROI"),
                _ => File.ReadAllText(path).StartsWith("# GammaSandbox MCA Expected Emission Lines")
            }, $"Wrong file content for {items[i].Header}");
        }
        window.Destination = null;
    }

    // Feed the application's keyboard device through the same input manager as
    // the platform backend. This includes control handling and window key routing.
    internal static void Press(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None, bool repeat = false)
    {
        var keyboard = (KeyboardDevice)typeof(KeyboardDevice).GetProperty("Instance",
            BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        // Avalonia exposes these backend entry points only in the runtime assembly.
        var input = typeof(KeyboardDevice).GetProperty("InputManager")!.GetValue(keyboard)!;
        Send(RawKeyEventType.KeyDown);
        if (repeat) Send(RawKeyEventType.KeyDown);
        Send(RawKeyEventType.KeyUp);
        Dispatcher.UIThread.RunJobs();

        void Send(RawKeyEventType type)
        {
            var raw = Activator.CreateInstance(typeof(RawKeyEventArgs), keyboard,
                (ulong)Environment.TickCount64, window, type, key, modifiers);
            input.GetType().GetMethod("ProcessInput")!.Invoke(input, [raw]);
        }
    }

    private static void TestKeys(TestWindow window, MainViewModel vm)
    {
        var plot = window.FindControl<ScottPlot.Avalonia.AvaPlot>("PlotControl")!;
        Check(plot.Focus(), "Plot did not receive keyboard focus");
        foreach (var key in new[] { Key.D1, Key.D2, Key.D3, Key.D4, Key.D5, Key.D6, Key.OemComma })
        {
            plot.Focus();
            Press(window, key, RawInputModifiers.Control, repeat: true);
        }
        Check(window.Sections.SequenceEqual(new[] { SetupSection.Source, SetupSection.Detector, SetupSection.Environment,
            SetupSection.Acquisition, SetupSection.Materials, SetupSection.Physics, SetupSection.Physics }), "Setup routing or Ctrl+, last-section recall failed");
        plot.Focus();
        vm.StatusText = "Cancelled picker";
        foreach (var (key, modifiers, extension) in new[]
        {
            (Key.S, RawInputModifiers.Control, "csv"),
            (Key.S, RawInputModifiers.Control | RawInputModifiers.Shift, "json"),
            (Key.P, RawInputModifiers.Control, "png")
        })
        {
            int calls = window.Requests.Count;
            Press(window, key, modifiers, repeat: true);
            Check(window.Requests.Count == calls + 1 && window.Requests.Last().DefaultExtension == extension &&
                vm.StatusText == "Cancelled picker", $"{modifiers}+{key} expected one cancellable {extension} export, " +
                $"got {window.Requests.Count - calls} ({vm.StatusText}), focus={window.FocusManager?.GetFocusedElement()}");
        }
        window.FailPicker = true;
        Press(window, Key.S, RawInputModifiers.Control);
        Check(vm.StatusText.Contains("Test picker unavailable"), "Picker failure was not reported");
        window.FailPicker = false;
        int previous = window.Requests.Count;
        Press(window, Key.P, RawInputModifiers.Control | RawInputModifiers.Shift);
        int marker = vm.MarkerChannel;
        Press(window, Key.Left);
        Press(window, Key.Right, RawInputModifiers.Shift);
        Check(vm.MarkerChannel == marker + 9, "Raw left/right marker input must move by one and ten channels");
        bool log = vm.IsLogScale;
        Press(window, Key.L, repeat: true);
        Check(vm.IsLogScale != log, "L should toggle once while held");
        CheckPeakHeight();
        Press(window, Key.L);
        CheckPeakHeight();
        Press(window, Key.A);
        double Span() => plot.Plot.Axes.GetLimits().Right - plot.Plot.Axes.GetLimits().Left;
        double span = Span();
        Press(window, Key.OemPlus, RawInputModifiers.Shift);
        double zoom = Span();
        Check(Math.Abs(zoom - span / 1.25) < 1e-5, "Plot keyboard zoom did not execute exactly once");

        void CheckPeakHeight()
        {
            // With the baseline pinned, a smaller Y range draws every nonzero peak higher.
            plot.Plot.Axes.SetLimits(100, 1500, 0, 10);
            var before = plot.Plot.Axes.GetLimits();
            Press(window, Key.Up);
            var raised = plot.Plot.Axes.GetLimits();
            Check(raised.Bottom == 0 && Math.Abs(raised.Top - 8) < 1e-6 &&
                raised.Left == before.Left && raised.Right == before.Right,
                $"Up should raise the spectrum without changing energy limits (log={vm.IsLogScale}, Y={raised.Bottom}..{raised.Top})");
            Press(window, Key.Down);
            var restored = plot.Plot.Axes.GetLimits();
            Check(restored.Bottom == 0 && Math.Abs(restored.Top - before.Top) < 1e-6 &&
                restored.Left == before.Left && restored.Right == before.Right,
                "Down should lower the spectrum back to its original height");
        }

        marker = vm.MarkerChannel;
        foreach (string control in new[] { "RunButton", "ThreadsComboBox", "BatchIncrementInput" })
        {
            var target = control == "BatchIncrementInput" ? window.FindControl<IncrementEditor>("LiveIncrement")!
                .FindControl<NumericUpDown>(control)! : window.FindControl<Control>(control)!;
            Check(target.Focus() || target.IsKeyboardFocusWithin, $"Could not focus {control}");
            Press(window, Key.L);
            Press(window, Key.A);
            Press(window, Key.OemMinus);
            if (control != "ThreadsComboBox") Press(window, Key.Left);
            if (control != "RunButton")
            {
                Press(window, Key.S, RawInputModifiers.Control);
                Press(window, Key.D2, RawInputModifiers.Control);
                Press(window, Key.D5, RawInputModifiers.Control);
                Press(window, Key.D6, RawInputModifiers.Control);
            }
            Check(vm.IsLogScale == log && vm.MarkerChannel == marker && window.Requests.Count == previous &&
                window.Sections.Count == 7 && Math.Abs(Span() - zoom) < 1e-5,
                $"Unrelated shortcut affected {control}");
        }
        var menu = window.FindControl<Menu>("MainMenuBar")!;
        ((MenuItem)menu.Items[0]!).Open();
        Press(window, Key.S, RawInputModifiers.Control);
        Check(window.Requests.Count == previous, "An open menu allowed a background export");
        menu.Close();
    }

    private static void TestWorkspaces(TestWindow window, MainViewModel vm)
    {
        vm.ClearSpectrum();
        vm.SurroundingsMode = "counting_room";
        vm.EnvironmentTableHeightMm = 20;
        vm.EnvironmentTableThicknessMm = 25;
        vm.ActivityKBq = 0;
        Check(vm.ValidateConfiguration().Any(i => i.Section == SetupSection.Environment), "Expected a run blocker");
        Check(vm.AcquisitionEmissionRate == 0, "Expected a separate MCA rate blocker");
        var tabs = window.FindControl<TabControl>("MainTabControl")!;
        int previous = window.Requests.Count;
        foreach (int workspace in new[] { 0, 1, 2, 3 })
        {
            tabs.SelectedIndex = workspace;
            Dispatcher.UIThread.RunJobs();
            Check(((TabItem)tabs.Items[workspace]!).Focus(), "Cannot focus workspace tab");
            foreach (var key in new[] { Key.S, Key.P }) Press(window, key, RawInputModifiers.Control);
            Check(window.Requests.Count == previous, "Disabled export gesture opened a picker");
            foreach (var key in new[] { Key.F5, Key.F6 })
            {
                vm.StatusText = "Ready";
                Press(window, key);
                string? expected = workspace == 0 ? "positive activity" :
                    workspace == 1 && key == Key.F5 ? "geometry overlap" : null;
                Check(expected != null ? vm.StatusText.Contains(expected) : vm.StatusText == "Ready",
                    $"Incorrect {key} dispatch on tab {workspace} ({vm.StatusText})");
                vm.StatusText = "Key held";
                Press(window, key, repeat: true);
                Check(expected != null ? vm.StatusText.Contains(expected) : vm.StatusText == "Key held",
                    $"Released {key} could not run again");
            }
        }
        vm.IsContinuousAcquiring = true;
        var logs = window.FindControl<TextBox>("LogSearch")!;
        logs.Text = "diagnostic";
        Check(logs.Focus(), "Cannot focus log search");
        Press(window, Key.Escape);
        Check(!vm.IsContinuousAcquiring, "Esc must stop the active job from Worker Logs");
    }

    private static void TestFailure(TestWindow window, MainViewModel vm, string directory, Action<TopLevel, string> capture)
    {
        string report = Path.Combine(directory, $"worker-crash-{Guid.NewGuid():N}.json");
        File.WriteAllText(report, "{}");
        var warmup = new EngineWarmupStatus(EngineWarmupState.Failed, "Startup failed")
        {
            WorkerFailure = new WorkerProcessException("Startup failed", new IOException("startup diagnostic"),
                0, "initialization", null)
        };
        typeof(MainViewModel).GetMethod("OnWarmupStatusChanged", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(vm, [warmup]);
        Check(vm.LatestWorkerFailure is { Phase: "initialization", ExitCode: 0, CanOpenReport: false },
            "Background worker failure was lost");
        vm.RecordWorkerFailure("MCA acquisition", new WorkerProcessException("Test failure",
            new IOException("Incomplete spectrum frame"), 42, "spectrum reception", report));
        var details = vm.LatestWorkerFailure!;
        vm.StatusText = "Subsequent operation completed.";
        vm.RecordWorkerFailure("User stop", new OperationCanceledException());
        Click(window.FindControl<Button>("LatestFailureButton")!);
        Dispatcher.UIThread.RunJobs();
        var open = window.FindControl<Button>("OpenWorkerReportButton")!;
        var copy = window.FindControl<Button>("CopyWorkerSummaryButton")!;
        Check(open.IsEffectivelyVisible && copy.IsEffectivelyVisible && details.RetainedHistories == 30_000 &&
            window.FindControl<TextBlock>("WorkerFailureHeading")!.Text == details.Heading &&
            window.FindControl<SelectableTextBlock>("WorkerReportPath")!.Text == report, "Failure actions/details missing");
        Click(open);
        Click(copy);
        Check(window.OpenedPath == report && window.CopiedText == details.Summary, "Wrong failure action payload");
        capture(window, "failure");
        File.Delete(report);
        window.OpenedPath = null;
        Click(open);
        Click(copy);
        Check(!open.IsVisible && window.OpenedPath == null && window.CopiedText!.Contains("missing or inaccessible"),
            "A disappeared report must not launch");
        vm.RecordWorkerFailure("3D trace", new WorkerProcessException("Storage failure",
            new IOException("Worker rejected CONFIG"), null, "geometry configuration", null, "Write access denied"));
        Click(copy);
        Check(!open.IsVisible && !window.CopiedText!.Contains("exit ") && window.CopiedText.Contains("Write access denied")
            && window.CopiedText.Contains("3D trace"), "Report storage failure or unknown exit code handled incorrectly");
        capture(window, "storage-error");
    }

    private static void TestDetector(MainViewModel live, bool minimum, Action<TopLevel, string> capture)
    {
        var setup = new ExperimentSetupDialog(live, SetupSection.Detector);
        try
        {
            GuiBaselineCapture.ShowOffscreen(setup, minimum ? new Size(1040, 620) : new Size(1280, 840));
            var vm = setup.WorkingViewModel;
            string Summary(string name)
            {
                setup.RefreshValidation();
                var panel = (Expander)setup.FindControl<Border>(name)!.Child!;
                return ((TextBlock)((StackPanel)panel.Header!).Children[1]).Text!;
            }
            Check(Summary("DetectorPresetSection").Contains($"Solid cylinder · Ø{76.2:G6} × {76.2:G6} mm") &&
                Summary("DetectorHousingSection").Contains($"Aluminum window · {0.8:G6} mm"), "Wrong NaI window or crystal");
            Check(!vm.DetectorTechnicalSummary.Contains("solid_cylinder") &&
                vm.CreateSimulationConfig().DetectorAssumptions.Contains("cylindrical/solid_cylinder"),
                "Display labels leaked into report identifiers or vice versa");
            capture(setup, "detector");
            vm.SelectedDetectorPresetId = "hpge-large-coaxial";
            Check(Summary("DetectorPresetSection").Contains("Ø75 × 75 mm (outer Ge)"), "Outer coaxial dimensions");
            vm.SelectedDetectorPresetId = "nai-well-3x3";
            Check(Summary("DetectorPresetSection").Contains("Well cylinder") &&
                Summary("DetectorWellSection").Contains($"Ø{2 * vm.WellRadiusMm:G6}"), "Wrong well dimensions");
            vm.SelectedDetectorPresetId = "czt-15";
            vm.HeightMm = 13;
            vm.WindowThicknessMm = -1;
            Check(Summary("DetectorPresetSection").Contains("15 × 13 × 10 mm") &&
                !Summary("DetectorPresetSection").Contains("GS_CZT") &&
                Summary("DetectorHousingSection").Contains($"{vm.CasingThicknessMm:G6} mm"), "Edited rectangular dimensions");
            capture(setup, "rectangular");
        }
        finally { Click(setup.FindControl<Button>("CancelButton")!); }
    }

    private sealed class TemporaryFiles : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("GammaSandbox-stage1-");
        public string Path => _root.FullName;
        public void Dispose() => _root.Delete(recursive: true);
    }
}
