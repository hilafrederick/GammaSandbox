using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

// Opt-in evidence only. Never overwrite an earlier capture or refresh golden files.
internal static class GuiBaselineCapture
{
    internal static void Run(string directory, int cycles = 10)
    {
        if (Directory.Exists(directory)) throw new IOException("Choose a new capture directory: " + directory);
        Directory.CreateDirectory(directory);
        foreach (bool minimum in new[] { false, true })
        foreach (var mode in new[] { AppAppearanceMode.Light, AppAppearanceMode.Dark })
        {
            var main = new MainWindow();
            var vm = (MainViewModel)main.DataContext!;
            vm.StopEngineWarmupAsync().GetAwaiter().GetResult();
            vm.AppearanceMode = mode;
            var theme = mode == AppAppearanceMode.Light ? ThemeVariant.Light : ThemeVariant.Dark;
            try
            {
                ShowOffscreen(main, minimum ? new Size(1200, 700) : new Size(1400, 880));
                var tabs = main.FindControl<TabControl>("MainTabControl")!;
                Capture(main, "idle");
                var paused = new PausedAcquisition(vm);
                vm.TotalEvents = 7_000;
                // Sample the same status formats as a cancelled batch and progressing jobs.
                // The flags below stage each view independently, without launching a worker.
                vm.StatusText = $"Paused at {30_000:N0} / {100_000:N0} histories. F5 resumes the remaining histories.";
                Capture(main, "paused");
                vm.IsContinuousAcquiring = true;
                var spectrum = vm.CurrentSpectrum!;
                vm.StatusText = $"Acquiring live... Total Events: {spectrum.TotalSimulatedHistories:N0} | Hits: {spectrum.TotalScoredEvents:N0} | Rate: {spectrum.TotalCPS:F1} CPS | Live Time: {spectrum.LiveTimeSeconds:F1} s";
                Capture(main, "streaming");
                vm.IsContinuousAcquiring = false;
                tabs.SelectedIndex = 1;
                vm.IsTracingTrajectories = true;
                vm.ProgressValue = 40;
                vm.StatusText = $"Simulating: {vm.ProgressValue:F1}% (1.20s elapsed in current chunk, {vm.Threads} threads)";
                Capture(main, "tracing");
                vm.IsTracingTrajectories = false;
                vm.StatusText = "Ready.";
                tabs.SelectedIndex = 2;
                Capture(main, "schematic");
                tabs.SelectedIndex = 3;
                foreach (string line in new[] { "Fixture output", "DAEMON_READY", "OK:CONFIG",
                    "Geant4 worker communication failed during spectrum reception.", "truncated spectrum diagnostic" })
                    vm.WorkerLog.Receive(line);
                Capture(main, "logs");
                tabs.SelectedIndex = 0;
                var setup = new ExperimentSetupDialog(vm);
                try
                {
                    ShowOffscreen(setup, minimum ? new Size(1040, 620) : new Size(1280, 840));
                    foreach (var section in Enum.GetValues<SetupSection>())
                    {
                        setup.SelectedSection = section;
                        setup.RefreshValidation();
                        Capture(setup, section.ToString());
                    }
                    setup.SelectedSection = SetupSection.Acquisition;
                    SeedEditor(setup).Text = "";
                    setup.RefreshValidation();
                    if (setup.FindControl<Button>("SaveButton")!.IsEnabled)
                        throw new InvalidOperationException("Invalid seed left Save enabled");
                    Capture(setup, "invalid");
                }
                finally { setup.FindControl<Button>("CancelButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); }
                if (!minimum && mode == AppAppearanceMode.Light) MeasureSetup(vm, directory, cycles);
                paused.ExpectRetained("after layout checks");
            }
            finally { main.Close(); }

            void Capture(Window window, string state)
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var content = (Control)window.Content!;
                var size = new Size(window.Width, window.Height);
                if (window.ActualThemeVariant != theme || content.Bounds.Size != size)
                    throw new InvalidOperationException($"{state}: expected {theme} {size}, got {window.ActualThemeVariant} {content.Bounds}");
                using var image = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
                image.Render(content);
                image.Save(Path.Combine(directory, $"{state}-{mode}-{size.Width}x{size.Height}.png"));
            }
        }
        Console.WriteLine("GUI baseline captures and timings: " + Path.GetFullPath(directory));
    }

    internal static void ShowOffscreen(Window window, Size size)
    {
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.WindowState = WindowState.Normal;
        window.Position = new PixelPoint(-32000, -32000);
        window.Width = size.Width;
        window.Height = size.Height;
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        if (window.ClientSize != size)
            throw new InvalidOperationException($"Requested {size} DIP, received {window.ClientSize}");
    }

    private static TextBox SeedEditor(ExperimentSetupDialog setup) =>
        setup.GetLogicalDescendants().OfType<TextBox>().Distinct().Single(t => Equals(t.Tag, nameof(MainViewModel.Seed)));

    private static void MeasureSetup(MainViewModel vm, string directory, int cycles)
    {
        using var output = new StreamWriter(Path.Combine(directory, "setup.csv"));
        output.WriteLine("cycle,open_ms,invalid_ms,correct_ms,allocated_bytes,managed_bytes,working_set_bytes");
        // Warm the Acquisition tab once. No forced collection or PNG encoding in timed sections.
        for (int cycle = 0; cycle <= cycles; cycle++)
        {
            long start = GC.GetTotalAllocatedBytes(precise: true);
            var (open, invalid, correct) = MeasureCycle(vm);
            Dispatcher.UIThread.RunJobs();
            long allocated = GC.GetTotalAllocatedBytes(precise: true) - start;
            long managed = GC.GetTotalMemory(forceFullCollection: true);
            using var process = Process.GetCurrentProcess();
            output.WriteLine(FormattableString.Invariant($"{cycle},{open:F3},{invalid:F3},{correct:F3},{allocated},{managed},{process.WorkingSet64}"));
        }
    }

    private static (double Open, double Invalid, double Correct) MeasureCycle(MainViewModel vm)
    {
        var timer = Stopwatch.StartNew();
        var setup = new ExperimentSetupDialog(vm, SetupSection.Acquisition);
        try
        {
            ShowOffscreen(setup, new Size(1280, 840));
            double open = timer.Elapsed.TotalMilliseconds;
            var editor = SeedEditor(setup);
            var save = setup.FindControl<Button>("SaveButton")!;
            return (open, Edit("", false), Edit(vm.Seed.ToString(CultureInfo.InvariantCulture), true));

            double Edit(string value, bool valid)
            {
                timer.Restart();
                editor.Text = value;
                setup.RefreshValidation();
                Dispatcher.UIThread.RunJobs();
                setup.UpdateLayout();
                timer.Stop();
                if (save.IsEnabled != valid) throw new InvalidOperationException($"Unexpected Save state for seed '{value}'");
                return timer.Elapsed.TotalMilliseconds;
            }
        }
        finally { setup.Close(); }
    }
}
