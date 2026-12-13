using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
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
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "config"));
        var window = new MainWindow();
        var vm = (MainViewModel)window.DataContext!;
        vm.Threads = 2;
        vm.SelectedPlaybackRate = "Uncapped";
        var settingsMenus=window.GetLogicalDescendants().OfType<MenuItem>()
            .Where(item=>new[]{"_Source","_Detector","_Environment","_Physics","_Acquisition"}.Contains(item.Header as string)).ToArray();
        Require(settingsMenus.Length==5,"Configuration menu inventory changed");
        vm.DiscreteLines.Add(new DiscreteLineItem(511,1));
        vm.SpectrumBins.Add(new SpectrumBinItem(10,20,1));
        foreach(string state in new[]{nameof(vm.IsContinuousAcquiring),nameof(vm.IsRunning),nameof(vm.IsTracingTrajectories)})
        {
            string original=System.Text.Json.JsonSerializer.Serialize(vm.CreateSimulationConfig());
            int originalBatchMode=vm.BatchIncrementModeIndex;
            decimal originalBatchValue=vm.BatchIncrementValue;
            int geometryChanges=0;
            Action changed=()=>geometryChanges++;
            vm.GeometryChanged+=changed;
            typeof(MainViewModel).GetProperty(state)!.SetValue(vm,true);
            Dispatcher.UIThread.RunJobs();
            Require(settingsMenus.All(menu => menu.Header as string is "_Acquisition" or "_Physics"
                ? menu.IsEnabled && !menu.Items.OfType<MenuItem>().First().IsEnabled : !menu.IsEnabled),
                "Configuration controls must lock without hiding Stop and applied physics during " + state);
            string status=vm.StatusText;
            var logs=vm.WorkerLog.Records.ToArray();
            foreach (string handler in new[] { "OnClearButtonClicked", "OnClearRoisClicked", "OnClearTracksClicked", "OnClearLogClicked" })
                Invoke(window,handler,window,new RoutedEventArgs());
            Require(vm.WorkerLog.Records.SequenceEqual(logs) && vm.StatusText == status && !window.OwnedWindows.Any(),
                "A queued clear bypassed the lock during " + state);
            // Clicks and text/row updates already queued before disabling must be harmless.
            foreach (string id in new[] { "hpge-bulletized", "Co60", "triple_calibration", "cs137_mono",
                         "xray_100kvp", "cylinder_vial", "well", "lead_shield", "vacuum" })
            {
                var item = window.GetLogicalDescendants().OfType<MenuItem>().Single(m => Equals(m.Tag, id));
                Require(!item.IsEnabled, $"Busy command {id} is enabled");
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }
            Invoke(window,"OnGain3000Click",window,new RoutedEventArgs());
            Invoke(window,"OnHistories10kClicked",window,new RoutedEventArgs());
            var open=(Task)Invoke(window,"OpenExperimentSetupDialogAsync",SetupSection.Source)!;
            Require(open.IsCompletedSuccessfully && typeof(MainWindow).GetField("_setupDialog",PrivateInstance)!.GetValue(window)==null,"Settings shortcut opened a dialog while busy");
            vm.DetectorRadiusMm+=1; vm.SourceXMm+=1; vm.StandoffDistanceMm+=1;
            vm.EnvironmentLeadThicknessMm+=1; vm.EnvironmentPresetId="graded_shield";
            vm.ContainerWallMm+=1; vm.MatrixDensityGcm3+=1; vm.VialHeightMm+=1;
            vm.ActivityKBq+=1; vm.CoolingTimeMinutes+=1; vm.EffectiveEmissionRate+=1;
            vm.SelectedEmissionMode=SourceEmissionMode.DiscreteLines;
            vm.SelectedThreadOption=vm.AvailableThreads.FirstOrDefault(t=>t.Threads!=vm.Threads);
            vm.Threads=vm.Threads==1 ? 2 : 1; vm.Seed+=1; vm.Channels+=1; vm.MaxEnergyKeV+=1;
            vm.CoeffB+=0.01; vm.ResolutionMinKeV+=1; vm.ResolutionMaxKeV+=1;
            int traceCount=vm.HistoriesToTrace;
            bool record=vm.RecordTrajectories;
            int recordLimit=vm.MaxRecordedTrajectories;
            vm.HistoriesToTraceInput="777"; vm.HistoriesToTrace+=1;
            vm.RecordTrajectories=!record; vm.MaxRecordedTrajectories+=1;
            vm.TotalEvents+=1; vm.BatchIncrementModeIndex=1; vm.BatchIncrementValue+=1; vm.BatchLiveTimeSeconds+=1;
            vm.ApplyContainerPreset(0); vm.ApplyCocktailPreset(vm.CocktailPresets[1]);
            vm.AddSelectedNuclideToCocktail(); vm.RemoveNuclideFromCocktail(vm.ActiveNuclides[0]);
            vm.ApplyDiscreteLinesPreset(vm.DiscreteLinePresets[0]); vm.AddDiscreteLine(); vm.ClearDiscreteLines();
            vm.ApplyDiscreteLinesFromText(); vm.ApplySpectrumBinPreset(vm.SpectrumBinPresets[0]); vm.ApplySpectrumBinsFromText();
            vm.ActiveNuclides[0].ActivityKBq+=1; vm.ActiveNuclides[0].IsEnabled=false;
            vm.ActiveNuclides[0].Nuclide=vm.Nuclides.First(n=>n.Id!=vm.ActiveNuclides[0].Nuclide.Id);
            vm.ActiveNuclides[0].UpdateTiming(10,20);
            vm.DiscreteLines[0].EnergyKeV+=1; vm.DiscreteLines[0].Intensity+=1;
            vm.SpectrumBins[0].Weight+=1; vm.SpectrumBins[0].EMaxKeV+=1;
            vm.ActiveNuclides.Clear(); vm.DiscreteLines.Clear(); vm.SpectrumBins.Clear();
            vm.ActiveNuclides.Add(new SourceNuclideItem(vm.Nuclides[0]));
            vm.DiscreteLines.Add(new DiscreteLineItem(100,1)); vm.SpectrumBins.Add(new SpectrumBinItem(1,2,1));
            Require(System.Text.Json.JsonSerializer.Serialize(vm.CreateSimulationConfig())==original &&
                vm.BatchIncrementModeIndex==originalBatchMode && vm.BatchIncrementValue==originalBatchValue && geometryChanges==0 && vm.StatusText==status,
                "Running configuration changed or queued action reported success: " + state);
            Require(vm.HistoriesToTrace==traceCount && vm.RecordTrajectories==record && vm.MaxRecordedTrajectories==recordLimit,
                "Trajectory acquisition settings changed while busy");
            bool physicsBlocked=false;
            try {vm.Physics=vm.Physics with {GammaCutMm=0.2};} catch(InvalidOperationException) {physicsBlocked=true;}
            Require(physicsBlocked,"Physics changed while busy");
            bool logScale=vm.IsLogScale;
            vm.IsLogScale=!logScale; vm.SelectedPlaybackRate="10.0x";
            Require(vm.IsLogScale!=logScale && vm.SelectedPlaybackRate=="10.0x","Display/playback controls were frozen");
            vm.IsLogScale=logScale; vm.SelectedPlaybackRate="Uncapped";
            typeof(MainViewModel).GetProperty(state)!.SetValue(vm,false);
            Dispatcher.UIThread.RunJobs();
            Require(settingsMenus.All(menu=>menu.IsEnabled),"Configuration menu remained disabled after " + state);
            double energy=vm.DiscreteLines[0].EnergyKeV;
            vm.DiscreteLines[0].EnergyKeV=energy+1;
            Require(vm.DiscreteLines[0].EnergyKeV==energy+1,"Source row remained frozen after completion");
            vm.DiscreteLines[0].EnergyKeV=energy;
            vm.GeometryChanged-=changed;
        }
        Console.WriteLine("Passed all configuration menu bindings, queued actions, source rows/collections, physical settings freeze and post-run unlocking in all three run states.");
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
            vm.ClearSpectrum();
            vm.SelectedEmissionModeIndex = 1;
            vm.DiscreteLines.Clear();
            vm.DiscreteLines.Add(new DiscreteLineItem(661.657, 1));
            vm.Channels = 1024;
            vm.Seed = 4321;
            var continuous = vm.ToggleContinuousAcquisitionAsync();
            PumpUntil(() => vm.CurrentSpectrum?.TotalSimulatedHistories >= 100_000, vm, TimeSpan.FromSeconds(90));
            vm.StopSimulation();
            PumpUntil(() => continuous.IsCompleted, vm, TimeSpan.FromSeconds(30));
            continuous.GetAwaiter().GetResult();
            var streamed = vm.CurrentSpectrum!;
            long histories = streamed.TotalSimulatedHistories;
            vm.ClearSpectrum();
            vm.TotalEvents = histories;
            var bounded = vm.RunSimulationAsync();
            PumpUntil(() => bounded.IsCompleted, vm, TimeSpan.FromSeconds(90));
            bounded.GetAwaiter().GetResult();
            Require(vm.CurrentSpectrum != null && vm.CurrentSpectrum.TotalSimulatedHistories == histories &&
                streamed.RawCounts.SequenceEqual(vm.CurrentSpectrum.RawCounts) &&
                streamed.SmearedCounts.SequenceEqual(vm.CurrentSpectrum.SmearedCounts) &&
                streamed.ConvolvedCounts.SequenceEqual(vm.CurrentSpectrum.ConvolvedCounts),
                "Continuous Stop finalization and fresh F5 disagree at the same total histories: " + vm.StatusText);
            Require(threadViolations.IsEmpty, "Chunk commits changed a UI collection on a worker thread");
            Console.WriteLine($"Passed native continuous vs fresh F5 exact spectrum equality at {histories:N0} histories.");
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
