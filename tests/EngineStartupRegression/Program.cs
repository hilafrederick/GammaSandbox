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
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

internal static class Program
{
    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type WarmupType = typeof(Geant4SimulationService).Assembly.GetType("GammaSandbox.Services.EngineWarmup")!;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            await CheckCoordination();
            CheckUiState();
            if (args.Contains("--native")) await CheckNativeWorker();
            Console.WriteLine("Engine startup regression checks passed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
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

    private static void CheckUiState()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<GammaSandbox.App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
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
                var bar = window.FindControl<ProgressBar>("EngineStatusProgress")!;
                var label = window.FindControl<TextBlock>("EngineStatusText")!;
                Invoke(windowVm, "OnWarmupStatusChanged", new EngineWarmupStatus(EngineWarmupState.Warming));
                Require(bar.IsVisible && bar.IsIndeterminate && label.Text!.Contains("Warming up"),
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
                Require(!bar.IsVisible && !bar.IsIndeterminate && label.Text!.Contains("completed"),
                    "Actual window did not show successful warm-up");
                Invoke(windowVm, "OnWarmupStatusChanged", new EngineWarmupStatus(EngineWarmupState.Failed, "Expected data-table error"));
                Require(!bar.IsVisible && label.Text!.Contains("failed") && windowVm.LogOutput.Contains("Expected data-table error"),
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
        string originalStatus = vm.StatusText, originalLog = vm.LogOutput;
        var oldDirectories = Directory.GetDirectories(Path.GetTempPath(), "GammaSandbox-warmup-*").ToHashSet();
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
                vm.StatusText == originalStatus && vm.LogOutput == originalLog,
                "Warm-up modified user state");
            Require(progress == 0 && logs == 0 && initialization == 0, "Warm-up emitted foreground notifications");
            Require((await File.ReadAllBytesAsync(checkpoint)).SequenceEqual(sentinel), "Warm-up modified user checkpoint");
            Require(Directory.GetDirectories(Path.GetTempPath(), "GammaSandbox-warmup-*").All(oldDirectories.Contains),
                "Warm-up left its private files behind");
            Console.WriteLine($"Real isolated one-event/one-thread warm-up completed in {timer.Elapsed.TotalSeconds:F2}s.");

            var oldWorkers = WorkerIds();
            service.StartBackgroundWarmup();
            var coordinator = typeof(Geant4SimulationService).GetField("_warmup", PrivateInstance)!.GetValue(service)!;
            // Wait for the warm-up worker to launch, or complete, before requesting a foreground run.
            var warmupTask = (Task)WarmupType.GetField("_completion", PrivateInstance)!.GetValue(coordinator)!;
            int? warmupPid = null;
            for (int i = 0; i < 500 && !warmupTask.IsCompleted; i++)
            {
                warmupPid = WorkerIds().Except(oldWorkers).Select(id => (int?)id).FirstOrDefault();
                if (warmupPid.HasValue) break;
                await Task.Delay(10);
            }
            if (warmupPid.HasValue)
            {
                using var worker = Process.GetProcessById(warmupPid.Value);
                // Priority is set immediately after Process.Start; allow that assignment to finish.
                for (int i = 0; i < 100 && !worker.HasExited && worker.PriorityClass != ProcessPriorityClass.BelowNormal; i++)
                    await Task.Delay(10);
                Require(worker.HasExited || worker.PriorityClass == ProcessPriorityClass.BelowNormal, "Warm-up is not low priority");
            }
            bool initializing = false;
            service.InitializationChanged += value => initializing = value;
            service.ProgressChanged += (_, _) => Require(!initializing, "Progress arrived before busy state cleared");
            service.LogReceived += _ => Require(warmupTask.IsCompleted, "Foreground launch raced warm-up exit");
            var result = await service.RunSimulationAsync(new SimulationConfig { TotalEvents = 1, Threads = 1 })
                .WaitAsync(TimeSpan.FromSeconds(60));
            Require(result.Metadata.TotalEvents == 1 && !initializing && progress > 0, "Foreground run/progress failed");
            Require(service.HasCompletedInitialization &&
                !((string)typeof(MainViewModel).GetProperty("EngineInitializationStatus", PrivateInstance)!.GetValue(vm)!).Contains("First use"),
                "Successful foreground run did not remove the first-use note");
            Require(warmupTask.IsCompleted, "Foreground did not join warm-up");
            Require((await File.ReadAllBytesAsync(checkpoint)).SequenceEqual(sentinel), "Run without checkpoint paths changed user checkpoint");
            Require(Directory.GetDirectories(Path.GetTempPath(), "GammaSandbox-warmup-*").All(oldDirectories.Contains),
                "Cancelled warm-up left private files behind");
            using var cancelledRun = new CancellationTokenSource();
            cancelledRun.Cancel();
            try
            {
                await service.RunSimulationAsync(new SimulationConfig(), cancelledRun.Token);
                throw new Exception("Already-cancelled user run unexpectedly started");
            }
            catch (OperationCanceledException) { }
            Require(!initializing, "Cancellation left initialization busy state set");
            Console.WriteLine("Passed real worker cancellation/join, low priority, progress ordering, and checkpoint/file isolation checks.");
        }
        finally
        {
            await service.StopBackgroundWarmupAsync();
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
