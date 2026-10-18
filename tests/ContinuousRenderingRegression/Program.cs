using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Threading;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

internal static class Program
{
    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

    [STAThread]
    private static void Main(string[] args)
    {
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
        var window = new MainWindow();
        var vm = (MainViewModel)window.DataContext!;
        vm.Threads = 2;
        vm.SelectedPlaybackRate = "Uncapped";
        var threadViolations = new ConcurrentQueue<string>();
        vm.Rois.CollectionChanged += (_, _) => CheckThread("ROIs");
        vm.ExpectedEmissionLines.CollectionChanged += (_, _) => CheckThread("expected lines");

        // Exercise the actual background consumer against the live chart subscriptions.
        // No native engine is needed to reproduce collection mutation on a worker thread.
        for (int cycle = 0; cycle < 20; cycle++)
        {
            vm.ClearSpectrum();
            using var cancellation = new CancellationTokenSource();
            Field("_continuousCts").SetValue(vm, cancellation);
            Field("_continuousProducerTask").SetValue(vm, Task.CompletedTask);
            vm.IsContinuousAcquiring = true;
            Enqueue(vm);
            Enqueue(vm);
            var consumer = Task.Run(() => (Task)Invoke(vm, "ContinuousConsumerLoopAsync", cancellation.Token)!);
            PumpUntil(() => consumer.IsCompleted, vm, TimeSpan.FromSeconds(10));
            consumer.GetAwaiter().GetResult();
            Require(threadViolations.IsEmpty, "Background thread modified UI-bound " + string.Join(", ", threadViolations.Distinct()));
            Require(vm.CurrentSpectrum?.TotalSimulatedHistories == 50_000 && vm.CurrentSpectrum.RawCounts.Sum() == 200,
                "Serializing display updates lost histories or counts");
            var watch = Stopwatch.StartNew();
            vm.StopSimulation();
            vm.StopSimulation();
            Require(watch.ElapsedMilliseconds < 250, "Repeated Stop blocked the UI thread");
            ((Task)Field("_continuousCancellationTask").GetValue(vm)!).GetAwaiter().GetResult();
            Field("_continuousCts").SetValue(vm, null);
            vm.IsContinuousAcquiring = false;
        }

        if (args.Contains("--native"))
        {
            for (int cycle = 0; cycle < 6; cycle++)
            {
                vm.ClearSpectrum();
                var acquisition = vm.ToggleContinuousAcquisitionAsync();
                if (cycle % 2 == 1)
                    PumpUntil(() => vm.CurrentSpectrum?.TotalSimulatedHistories > 0 || acquisition.IsCompleted,
                        vm, TimeSpan.FromSeconds(90));
                var tokenSource = Field("_continuousCts").GetValue(vm);
                vm.StopSimulation();
                vm.StopSimulation();
                // Starting while Stop is still finishing must not replace the active session.
                vm.ToggleContinuousAcquisitionAsync().GetAwaiter().GetResult();
                Require(ReferenceEquals(tokenSource, Field("_continuousCts").GetValue(vm)), "Rapid restart replaced a stopping session");
                PumpUntil(() => acquisition.IsCompleted, vm, TimeSpan.FromSeconds(30));
                acquisition.GetAwaiter().GetResult();
                Require(!vm.IsContinuousAcquiring && Field("_continuousCts").GetValue(vm) == null, "Stop left a live acquisition session");
                Require(threadViolations.IsEmpty, "Native start/stop modified a UI collection on a worker thread");
                Require(!vm.StatusText.Contains("Error", StringComparison.OrdinalIgnoreCase), vm.StatusText);
            }
            Console.WriteLine("Passed native rapid start/stop/restart before and after the first acquired batch.");
        }
        Console.WriteLine("Passed 20 continuous consumer/render cycles, UI collection affinity, exact totals, repeated Stop, and overlay toggles.");
        window.Close();

        void CheckThread(string collection)
        {
            if (!Dispatcher.UIThread.CheckAccess()) threadViolations.Enqueue(collection);
        }
    }

    private static void PumpUntil(Func<bool> complete, MainViewModel vm, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        int iterations = 0;
        while (!complete())
        {
            Require(watch.Elapsed < timeout, "Timed out: " + vm.StatusText);
            if (++iterations % 10 == 0)
            {
                vm.ShowGaussianFits = !vm.ShowGaussianFits;
                vm.ShowRoiWindows = !vm.ShowRoiWindows;
            }
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(1);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static void Enqueue(MainViewModel vm)
    {
        var raw = new long[256];
        raw[100] = 100;
        var batch = new McaSpectrum(new SimulationResult
        {
            Metadata = new SpectrumMetadata { Channels = raw.Length, MaxEnergyKeV = 3000,
                TotalEvents = 25_000, ScoredEvents = 100, Source = "Co-60" },
            EdepRaw = raw, EdepSmeared = (long[])raw.Clone()
        }, 0, 0, 0);
        var queue = Field("_incomingBatchQueue").GetValue(vm)!;
        var itemType = typeof(MainViewModel).GetNestedType("QueuedBatchItem", BindingFlags.NonPublic)!;
        var item = Activator.CreateInstance(itemType, new object?[] { batch, null });
        queue.GetType().GetMethod("Enqueue")!.Invoke(queue, new[] { item });
    }

    private static FieldInfo Field(string name) => typeof(MainViewModel).GetField(name, PrivateInstance)!;
    private static object? Invoke(object instance, string method, params object[] args) =>
        instance.GetType().GetMethod(method, PrivateInstance)!.Invoke(instance, args);
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
