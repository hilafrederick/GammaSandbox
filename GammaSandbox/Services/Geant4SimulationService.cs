using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using GammaSandbox.Models;
using GammaSandbox.Scene;

namespace GammaSandbox.Services
{
    public struct EngineEnvironment
    {
        public string WorkerExePath { get; set; }
        public string EngineDir { get; set; }
        public string DataDir { get; set; }
        public bool IsBundled { get; set; }
    }

    public class Geant4SimulationService : IDisposable
    {
        private long _traceBatchSequence;

        public static string Geant4InstallPath { get; set; } = @"C:\Custom\Geant4\install";
        public static string Geant4DataPath { get; set; } = @"C:\Custom\Geant4\install\share\Geant4\data";

        private static readonly ConcurrentDictionary<int, Process> ActiveDaemons = new();

        static Geant4SimulationService()
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                foreach (var kvp in ActiveDaemons)
                {
                    try
                    {
                        var proc = kvp.Value;
                        if (!proc.HasExited)
                        {
                            try
                            {
                                proc.StandardInput.WriteLine("EXIT");
                                proc.StandardInput.Flush();
                            }
                            catch { }
                            if (!proc.WaitForExit(150))
                            {
                                proc.Kill();
                            }
                        }
                    }
                    catch { }
                }
            };
        }

        public long Seed { get; set; } = 42;

        private void ValidateCheckpointPhysics(string path, PhysicsConfiguration requested, string? sourceSignature = null)
        {
            var metadataPath = path + ".physics.json";
            if (!File.Exists(metadataPath))
                throw new InvalidOperationException("This random-engine checkpoint has no physics provenance. Start a new acquisition.");
            string metadataJson = File.ReadAllText(metadataPath);
            using var doc = JsonDocument.Parse(metadataJson);
            var root = doc.RootElement;
            if (!root.TryGetProperty("requested", out var reqEl) || reqEl.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("effective", out var effEl) || effEl.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("This random-engine checkpoint has invalid physics provenance. Start a new acquisition.");
            // Historical checkpoints created before correlatedGamma was added used Geant4's default (false).
            // Never assume requested or effective correlatedGamma is true when omitted.
            if (!reqEl.TryGetProperty("correlatedGamma", out var reqCorrEl) || (reqCorrEl.ValueKind != JsonValueKind.True && reqCorrEl.ValueKind != JsonValueKind.False) ||
                !effEl.TryGetProperty("correlatedGamma", out var effCorrEl) || (effCorrEl.ValueKind != JsonValueKind.True && effCorrEl.ValueKind != JsonValueKind.False))
                throw new InvalidOperationException("This random-engine checkpoint predates correlatedGamma provenance (recorded under legacy default false). Start a new acquisition.");
            var provenance = JsonSerializer.Deserialize<PhysicsProvenance>(metadataJson);
            if (provenance?.Requested != requested || provenance.Effective.CorrelatedGamma != requested.CorrelatedGamma ||
                (_lastPhysicsProvenance != null && provenance.Effective.Geant4Version != _lastPhysicsProvenance.Effective.Geant4Version))
                throw new InvalidOperationException("The random-engine checkpoint belongs to different physics. Start a new acquisition.");
            if (sourceSignature != null)
            {
                if (!File.Exists(path + ".source.json") ||
                    JsonSerializer.Deserialize<string>(File.ReadAllText(path + ".source.json")) != sourceSignature)
                    throw new InvalidOperationException("The random-engine checkpoint belongs to a different or legacy source/timing model. Start a new acquisition.");
            }
        }

        private static void VerifySource(SimulationConfig config, SpectrumMetadata metadata)
        {
            if (config.Encapsulation.IsCompositeFoil && metadata.FoilGeometryVersion != 1)
                throw new InvalidOperationException("The native worker did not confirm composite foil geometry support. Rebuild or update g4_worker_nai.");
            if (metadata.SourceModelVersion != SourceModel.Version || metadata.SourceSignature != SourceModel.Signature(config) ||
                metadata.TimingPolicy != DecayTiming.Resolve(config) || metadata.TransportPolicy != SourceModel.TransportPolicy ||
                metadata.CoincidenceWindowSeconds != config.CoincidenceWindowSeconds ||
                metadata.DecayOwnershipPolicy != (metadata.TimingPolicy == DecayTiming.LocalPolicy ? DecayTiming.OwnershipPolicy : "legacy_recursive_isomers_v1"))
                throw new InvalidOperationException("The native worker did not confirm the requested source activity model. Rebuild or update g4_worker_nai.");
            if (metadata.TimingPolicy == DecayTiming.LocalPolicy && metadata.TimingDiagnostics == null)
                throw new InvalidOperationException("The native worker omitted local decay timing diagnostics.");
            if (config.EmissionMode == SourceEmissionMode.DiscreteLines &&
                (metadata.PrimaryPhotonHistories == null || metadata.PrimaryPhotonHistories.Any(p => p.Histories < 0 || !double.IsFinite(p.EnergyKeV)) ||
                 metadata.PrimaryPhotonHistories.Sum(p => p.Histories) != config.TotalEvents))
                throw new InvalidOperationException("The native worker did not account for exactly one primary photon per history.");
        }

        private static void VerifyPhysics(PhysicsConfiguration requested, PhysicsProvenance? applied)
        {
            if (applied == null || applied.Requested != requested || applied.ConstructorDefaults == null ||
                string.IsNullOrWhiteSpace(applied.Effective.Geant4Version) || applied.Effective.ConstructorName != requested.NativeConstructorName)
                throw new InvalidOperationException("The native worker did not report the requested physics configuration. Rebuild or update g4_worker_nai.");
            var e = applied.Effective;
            var d = applied.ConstructorDefaults;
            bool Matches(ProcessOverride p, bool value, bool constructorDefault) => value == (p == ProcessOverride.ConstructorDefault ? constructorDefault : p == ProcessOverride.Enabled);
            if (e.GammaCutMm != requested.GammaCutMm || e.ElectronCutMm != requested.ElectronCutMm || e.PositronCutMm != requested.PositronCutMm ||
                !Matches(requested.Fluorescence, e.Fluorescence, d.Fluorescence) || !Matches(requested.Auger, e.AugerParameter, d.Auger) ||
                e.Auger != (e.Fluorescence && e.AugerParameter) || e.DeexcitationIgnoreCut != d.DeexcitationIgnoreCut ||
                !Matches(requested.Rayleigh, e.Rayleigh, d.Rayleigh) || !Matches(requested.Bremsstrahlung, e.ElectronBremsstrahlung, d.ElectronBremsstrahlung) || !Matches(requested.Bremsstrahlung, e.PositronBremsstrahlung, d.PositronBremsstrahlung) ||
                e.CorrelatedGamma != requested.CorrelatedGamma || d.CorrelatedGamma == null)
                throw new InvalidOperationException("Native effective physics differs from the requested cuts or process overrides.");
        }

        public event Action<double, double>? ProgressChanged; // percent, elapsedSeconds
        public event Action<bool>? InitializationChanged;
        public event Action<EngineWarmupStatus>? WarmupStatusChanged;
        public event Action<string>? LogReceived;
        internal event Action<string, WorkerLogSource, WorkerLogSeverity>? WorkerMessage;

        private void PublishLog(string text, WorkerLogSource source = WorkerLogSource.Stdout,
            WorkerLogSeverity severity = WorkerLogSeverity.Unknown)
        {
            WorkerMessage?.Invoke(text, source, severity);
            // Keep the text contract for command-line tools and geometry audit subscribers.
            LogReceived?.Invoke(source == WorkerLogSource.Stderr ? "[STDERR] " + text : text);
        }

        private void ThrowIfDaemonError(string line, string context = "")
        {
            if (!line.StartsWith("ERROR:", StringComparison.Ordinal)) return;
            if (!_suppressDaemonLogs) WorkerMessage?.Invoke(line, WorkerLogSource.Stdout, WorkerLogSeverity.Error);
            throw new InvalidOperationException(context + line);
        }

        private readonly EngineWarmup _warmup;
        private readonly object _warmupConfigSync = new();
        private SimulationConfig? _warmupConfig;
        private int _warmupThreads;
        private PhysicsConfiguration? _warmupPhysics;
        private string? _warmupMaterialSignature;
        private volatile bool _hasCompletedInitialization;
        private volatile bool _suppressDaemonLogs;
        public bool HasCompletedInitialization => _hasCompletedInitialization;

        private readonly SemaphoreSlim _daemonLock = new(1, 1);
        private Process? _daemonProcess;
        private Channel<string>? _daemonChannel;
        private WorkerDiagnostics? _daemonDiagnostics;
        private int _daemonThreads;
        private PhysicsConfiguration? _daemonPhysics;
        private string? _daemonMaterialSignature;
        private string? _daemonSourceSignature;
        private PhysicsProvenance? _lastPhysicsProvenance;
        private int _activeAcquisition;
        private string? _lastCommittedPrngB64;

        public string? LastCommittedPrngB64 => _lastCommittedPrngB64;
        public PhysicsProvenance? LastCommittedPhysics => _lastPhysicsProvenance;
        public string? LastCommittedSourceSignature => _daemonSourceSignature;

        public void SetCommittedPrngB64(string? prngB64)
        {
            _lastCommittedPrngB64 = prngB64;
        }

        public Geant4SimulationService()
        {
            _warmup = new EngineWarmup(WarmUpCoreAsync);
            _warmup.StatusChanged += OnWarmupStatusChanged;
        }

        private void OnWarmupStatusChanged(EngineWarmupStatus status)
        {
            if (status.State == EngineWarmupState.Ready) _hasCompletedInitialization = true;
            WarmupStatusChanged?.Invoke(status);
        }

        public void StartBackgroundWarmup(SimulationConfig? initialConfig = null)
        {
            lock (_warmupConfigSync)
            {
                if (_warmupConfig == null)
                {
                    var cfg = CreateWarmupConfig(initialConfig);
                    _warmupConfig = cfg;
                    _warmupThreads = Math.Max(1, cfg.Threads);
                    _warmupPhysics = cfg.Physics;
                    _warmupMaterialSignature = MaterialSignature(cfg);
                }
            }
            _ = _warmup.Start();
        }

        public Task StopBackgroundWarmupAsync() => _warmup.StopAsync();

        private static SimulationConfig CreateWarmupConfig(SimulationConfig? source)
        {
            if (source == null)
            {
                return new SimulationConfig
                {
                    TotalEvents = 1,
                    Source = "Co-60",
                    Seed = 42,
                    SaveEngineStatusPath = null,
                    RestoreEngineStatusPath = null,
                    RecordTrajectories = false,
                    RecordPulses = false
                };
            }

            var snapshot = source.DetectorSnapshot();
            snapshot.TotalEvents = 1;
            snapshot.AcquisitionHistoryOffset = 0;
            snapshot.Seed = source.Seed > 0 ? source.Seed : 42;
            snapshot.OutputPath = null;
            snapshot.SaveEngineStatusPath = null;
            snapshot.RestoreEngineStatusPath = null;
            snapshot.PreservePrngState = false;
            snapshot.RestorePrngAfterRun = false;
            snapshot.RecordTrajectories = false;
            snapshot.MaxRecordedTrajectories = 0;
            snapshot.RecordPulses = false;
            snapshot.Nuclide = source.Nuclide;
            snapshot.PhotonSource = source.PhotonSource;
            snapshot.NuclideMixture = source.NuclideMixture?.ToList() ?? new();
            snapshot.DiscreteLines = source.DiscreteLines?.ToList() ?? new();
            snapshot.SpectrumBins = source.SpectrumBins?.ToList() ?? new();
            return snapshot;
        }

        private bool IsWarmupCompatible(SimulationConfig config)
        {
            lock (_warmupConfigSync)
            {
                if (_warmupConfig == null || _warmupPhysics == null || _warmupMaterialSignature == null)
                    return false;
                return _warmupThreads == Math.Max(1, config.Threads)
                    && _warmupPhysics == config.Physics
                    && _warmupMaterialSignature == MaterialSignature(config);
            }
        }

        private async Task WaitForWarmupForForegroundAsync(SimulationConfig config, CancellationToken cancellationToken)
        {
            if (IsWarmupCompatible(config) && _warmup.TryGetActiveCompletion(out var completion))
            {
                try
                {
                    await completion.WaitAsync(cancellationToken).ConfigureAwait(false);
                    return;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    await _warmup.StopAsync().ConfigureAwait(false);
                    throw;
                }
            }

            await _warmup.StopAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        private async Task WarmUpCoreAsync(CancellationToken cancellationToken)
        {
            SimulationConfig config;
            lock (_warmupConfigSync)
            {
                config = _warmupConfig ?? CreateWarmupConfig(null);
            }

            try
            {
                config.Physics.Validate();
                SourceModel.Validate(config);
                DetectorValidation.Validate(config);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EngineWarmup] Falling back to default warmup configuration: {ex.Message}");
                config = new SimulationConfig
                {
                    TotalEvents = 1,
                    Physics = config.Physics ?? PhysicsConfiguration.Default,
                    Threads = Math.Max(1, config.Threads),
                    Source = "Co-60",
                    Seed = 42,
                    CustomMaterials = config.CustomMaterials?.Select(m => m.Clone()).ToList() ?? new()
                };
                config.Physics.Validate();
            }

            var engine = DiscoverEngine();
            var (nuclide, clock) = ResolveSourceAndClock(config);
            long seedToUse = config.Seed > 0 ? config.Seed : Seed;
            object sourceObj = BuildSourcePayload(config, nuclide, clock);
            string materialSignature = MaterialSignature(config);
            int threads = Math.Max(1, config.Threads);

            await _daemonLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (_daemonProcess != null && !_daemonProcess.HasExited &&
                    _daemonThreads == threads && _daemonPhysics == config.Physics &&
                    _daemonMaterialSignature == materialSignature)
                {
                    return;
                }

                if (_daemonProcess != null && !_daemonProcess.HasExited)
                {
                    ShutdownDaemon();
                }

                _suppressDaemonLogs = true;
                try
                {
                    await EnsureDaemonProcessAsync(engine, threads, cancellationToken,
                        WorkerDiagnostics.Snapshot(config), seedToUse).ConfigureAwait(false);

                    // Initialize physics tables and geometry on the resident daemon
                    // via CONFIG only (no RUN), keeping G4Random and checkpoints untouched.
                    await SendDaemonConfigAsync(_daemonProcess!, _daemonChannel!, _daemonDiagnostics!,
                        config, seedToUse, sourceObj, materialSignature, cancellationToken).ConfigureAwait(false);
                    _daemonPhysics = config.Physics;
                }
                catch (OperationCanceledException)
                {
                    KillDaemonProcess();
                    throw;
                }
                catch
                {
                    KillDaemonProcess();
                    throw;
                }
                finally
                {
                    _suppressDaemonLogs = false;
                }
            }
            finally
            {
                _daemonLock.Release();
            }
        }

        public EngineEnvironment DiscoverEngine()
        {
            // 1. Embedded standalone bundle: <AppContext>/engine/g4_worker_nai.exe
            string bundledWorker = Path.Combine(AppContext.BaseDirectory, "engine", "g4_worker_nai.exe");
            if (File.Exists(bundledWorker))
            {
                string engineDir = Path.GetDirectoryName(bundledWorker)!;
                string dataDir = Path.Combine(engineDir, "data");
                return new EngineEnvironment
                {
                    WorkerExePath = bundledWorker,
                    EngineDir = engineDir,
                    DataDir = dataDir,
                    IsBundled = true
                };
            }

            // 2. Direct app directory: <AppContext>/g4_worker_nai.exe
            string appLocal = Path.Combine(AppContext.BaseDirectory, "g4_worker_nai.exe");
            if (File.Exists(appLocal))
            {
                string engineDir = AppContext.BaseDirectory;
                string dataDir = Path.Combine(engineDir, "data");
                return new EngineEnvironment
                {
                    WorkerExePath = appLocal,
                    EngineDir = engineDir,
                    DataDir = Directory.Exists(dataDir) ? dataDir : Geant4DataPath,
                    IsBundled = Directory.Exists(dataDir)
                };
            }

            // 3. Development project relative build (Search Release, RelWithDebInfo, and Debug up to 5 parent levels)
            string currentBase = AppContext.BaseDirectory;
            string[] candidateConfigs = new[] { "Release", "RelWithDebInfo", "Debug" };
            for (int depth = 0; depth < 5; depth++)
            {
                foreach (var cfg in candidateConfigs)
                {
                    string candidatePath = Path.Combine(currentBase, "native", "g4_worker_nai", "build", cfg, "g4_worker_nai.exe");
                    if (File.Exists(candidatePath))
                    {
                        return new EngineEnvironment
                        {
                            WorkerExePath = candidatePath,
                            EngineDir = Path.Combine(Geant4InstallPath, "bin"),
                            DataDir = Geant4DataPath,
                            IsBundled = false
                        };
                    }
                }
                var parent = Directory.GetParent(currentBase);
                if (parent == null) break;
                currentBase = parent.FullName;
            }

            // 4. Absolute development path fallbacks
            string[] absoluteKnownCandidates = new[]
            {
                @"D:\dev-hub\avalonia\GammaSandbox\GammaSandbox\native\g4_worker_nai\build\Release\g4_worker_nai.exe",
                @"D:\dev-hub\avalonia\GammaSandbox\GammaSandbox\native\g4_worker_nai\build\Debug\g4_worker_nai.exe"
            };
            foreach (var absPath in absoluteKnownCandidates)
            {
                if (File.Exists(absPath))
                {
                    return new EngineEnvironment
                    {
                        WorkerExePath = absPath,
                        EngineDir = Path.Combine(Geant4InstallPath, "bin"),
                        DataDir = Geant4DataPath,
                        IsBundled = false
                    };
                }
            }

            throw new FileNotFoundException($"Cannot locate g4_worker_nai.exe. Searched paths:\n- {bundledWorker}\n- {appLocal}\n- {string.Join("\n- ", absoluteKnownCandidates)}");
        }

        public static System.Text.Json.Nodes.JsonObject DetectorPayload(SimulationConfig config)
        {
            var payload = JsonSerializer.SerializeToNode(new {
                    topology = config.Topology,
                    material = config.DetectorMaterial,
                    density_g_cm3 = config.DetectorDensityGcm3,
                    radius_mm = config.DetectorRadiusMm,
                    length_mm = config.DetectorLengthMm,
                    reflector_thickness_mm = config.ReflectorThicknessMm,
                    casing_thickness_mm = config.CasingThicknessMm,
                    window_thickness_mm = config.WindowThicknessMm >= 0.0 ? config.WindowThicknessMm : config.CasingThicknessMm,
                    window_material = config.WindowMaterial,
                    light_guide_thickness_mm = config.LightGuideThicknessMm,
                    x_mm = config.DetectorXMm,
                    y_mm = config.DetectorYMm,
                    z_mm = config.DetectorZMm,
                    theta_deg = config.DetectorTiltThetaDeg,
                    phi_deg = config.DetectorAzimuthPhiDeg,
                    well = new
                    {
                        radius_mm = config.Well.RadiusMm,
                        depth_mm = config.Well.DepthMm,
                        liner_thickness_mm = config.Well.LinerThicknessMm,
                        liner_material = config.Well.LinerMaterial
                    },
                    coaxial = new
                    {
                        core_radius_mm = config.Coaxial.CoreRadiusMm,
                        core_depth_mm = config.Coaxial.CoreDepthMm,
                        outer_dead_layer_mm = config.Coaxial.OuterDeadLayerMm,
                        inner_dead_layer_mm = config.Coaxial.InnerDeadLayerMm,
                        bullet_radius_mm = config.Coaxial.BulletRadiusMm,
                        bore_tip_radius_mm = config.Coaxial.BoreTipRadiusMm,
                        contact_pin_radius_mm = config.Coaxial.ContactPinRadiusMm,
                        contact_pin_length_mm = config.Coaxial.ContactPinLengthMm,
                        copper_cup_thickness_mm = config.Coaxial.CopperCupThicknessMm,
                        copper_cup_length_mm = config.Coaxial.CopperCupLengthMm,
                        copper_cup_bottom_mm = config.Coaxial.CopperCupBottomMm
                    },
                    scintillator = new
                    {
                        optical_window_thickness_mm = config.Scintillator.OpticalWindowThicknessMm,
                        optical_window_material = config.Scintillator.OpticalWindowMaterial,
                        enable_pmt_backscatter = config.Scintillator.EnablePmtBackscatter,
                        pmt_length_mm = config.Scintillator.PmtLengthMm,
                        pmt_density_g_cm3 = config.Scintillator.PmtDensityGcm3
                    }
                })!.AsObject();
            if (config.UseIndependentGeometry || config.CrystalShape != "cylindrical")
            {
                payload["shape"] = config.CrystalShape;
                payload["width_mm"] = config.WidthMm; payload["height_mm"] = config.HeightMm; payload["thickness_mm"] = config.ThicknessMm;
                payload["independent_geometry"] = config.UseIndependentGeometry;
                payload["front_dead_layer_mm"] = config.FrontDeadLayerMm;
                payload["side_dead_layer_mm"] = config.SideDeadLayerMm;
                payload["rear_dead_layer_mm"] = config.RearDeadLayerMm;
            }
            if(config.UseMaterialDensityOverride) payload["allow_density_override"]=true;
            if(config.UseExpandedCoaxial) payload["expanded_coaxial"]=true;
            return payload;
        }

        private static object EnvironmentPayload(SimulationConfig config) => new
        {
            preset = config.Environment.Preset,
            shield_enclosure = config.Environment.ShieldEnclosure,
            surroundings = config.Environment.Surroundings,
            atmosphere = config.Environment.Atmosphere,
            shield_material = config.Environment.ShieldMaterial,
            tin_liner_material = config.Environment.TinLinerMaterial,
            copper_liner_material = config.Environment.CopperLinerMaterial,
            table_material = config.Environment.TableMaterial,
            wall_material = config.Environment.WallMaterial,
            lead_thickness_mm = config.Environment.LeadThicknessMm,
            tin_thickness_mm = config.Environment.TinThicknessMm,
            copper_thickness_mm = config.Environment.CopperThicknessMm,
            cavity_radius_mm = config.Environment.CavityRadiusMm,
            cavity_height_mm = config.Environment.CavityHeightMm,
            table_thickness_mm = config.Environment.TableThicknessMm,
            table_width_mm = config.Environment.TableWidthMm,
            table_height_mm = config.Environment.TableHeightMm,
            room_distance_m = config.Environment.RoomDistanceM,
            ceiling_height_m = config.Environment.CeilingHeightM,
            wall_thickness_mm = config.Environment.WallThicknessMm,
            custom_objects = (config.Environment.CustomObjects ?? new List<EnvironmentCustomObject>())
                .Where(o => o != null)
                .Select(o => new
                {
                    id = o.Id ?? string.Empty,
                    name = o.Name ?? string.Empty,
                    enabled = o.IsEnabled,
                    accessory_object = o.IsPresetObject && o.IsAccessoryObject,
                    shape = EnvironmentObjectShapes.Normalize(o.Shape),
                    material = o.MaterialId ?? string.Empty,
                    radius_mm = o.RadiusMm,
                    inner_radius_mm = o.InnerRadiusMm,
                    outer_radius_mm = o.OuterRadiusMm,
                    height_mm = o.HeightMm,
                    start_phi_deg = o.StartPhiDeg,
                    delta_phi_deg = o.DeltaPhiDeg,
                    inner_radius_bottom_mm = o.InnerRadiusBottomMm,
                    outer_radius_bottom_mm = o.OuterRadiusBottomMm,
                    inner_radius_top_mm = o.InnerRadiusTopMm,
                    outer_radius_top_mm = o.OuterRadiusTopMm,
                    size_x_mm = o.SizeXMm,
                    size_y_mm = o.SizeYMm,
                    size_z_mm = o.SizeZMm,
                    outer_size_x_mm = o.OuterSizeXMm,
                    outer_size_y_mm = o.OuterSizeYMm,
                    outer_size_z_mm = o.OuterSizeZMm,
                    wall_thickness_mm = o.WallThicknessMm,
                    open_ends = EnvironmentObjectOpenEnds.Normalize(o.OpenEnds),
                    x_mm = o.XMm,
                    y_mm = o.YMm,
                    z_mm = o.ZMm,
                    rot_x_deg = o.RotXDeg,
                    rot_y_deg = o.RotYDeg,
                    rot_z_deg = o.RotZDeg
                })
                .ToList()
        };

        internal static object BuildEnvironmentPayload(SimulationConfig config) => EnvironmentPayload(config);

        public async Task<McaSpectrum> RunSimulationAsync(SimulationConfig config, CancellationToken cancellationToken = default) =>
            (await RunSimulationWithEventsAsync(config, cancellationToken).ConfigureAwait(false)).Spectrum;

        internal async Task<(McaSpectrum Spectrum, ImmutableEventBatch? TraceBatch)> RunSimulationWithEventsAsync(
            SimulationConfig config, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(config);
            if (config.Physics == null) throw new ArgumentException("Physics configuration cannot be null. Omit it to use defaults.", nameof(config));
            config.Physics.Validate();
            SourceModel.Validate(config);
            DetectorValidation.Validate(config);
            if (Interlocked.CompareExchange(ref _activeAcquisition, 1, 0) != 0)
                throw new InvalidOperationException("An acquisition or trajectory run is already active in this simulation service. Physics is frozen until it finishes.");
            try
            {
                InitializationChanged?.Invoke(true);
                await WaitForWarmupForForegroundAsync(config, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                // Process.Start can itself stall on a cold DLL load or virus scan.
                // Keep discovery, serialization, and process launch off the UI thread.
                var result = await Task.Run(() => RunSimulationCoreAsync(config, cancellationToken), cancellationToken)
                    .ConfigureAwait(false);
                if (!config.RestorePrngAfterRun)
                {
                    _lastPhysicsProvenance = result.Spectrum.Metadata.Physics;
                    if (!string.IsNullOrEmpty(config.SaveEngineStatusPath))
                        await File.WriteAllTextAsync(config.SaveEngineStatusPath + ".physics.json", JsonSerializer.Serialize(result.Spectrum.Metadata.Physics), cancellationToken).ConfigureAwait(false);
                }
                _hasCompletedInitialization = true;
                return result;
            }
            finally { Interlocked.Exchange(ref _activeAcquisition, 0); InitializationChanged?.Invoke(false); }
        }

        private async Task<(McaSpectrum Spectrum, ImmutableEventBatch? TraceBatch)> RunSimulationCoreAsync(
            SimulationConfig config, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.IsNullOrEmpty(config.RestoreEngineStatusPath) && File.Exists(config.RestoreEngineStatusPath))
                ValidateCheckpointPhysics(config.RestoreEngineStatusPath, config.Physics, SourceModel.Signature(config));
            var engine = DiscoverEngine();
            var (nuclide, clock) = ResolveSourceAndClock(config);
            if (config.AcquisitionHistoryOffset < 0 || config.TotalEvents < 1 ||
                config.TotalEvents > clock.MaximumHistories - config.AcquisitionHistoryOffset)
                throw new InvalidOperationException("The requested batch exceeds the remaining source inventory. Reduce +Histories or +Time.");
            object sourceObj = BuildSourcePayload(config, nuclide, clock);
            long seedToUse = config.Seed > 0 ? config.Seed : Seed;

            return await RunDaemonSimulationCoreAsync(config, engine, nuclide, clock, seedToUse, sourceObj, cancellationToken)
                .ConfigureAwait(false);
        }

        private static (NuclideDefinition Nuclide, AcquisitionClock Clock) ResolveSourceAndClock(SimulationConfig config)
        {
            var nuclide = config.Nuclide ?? RadionuclideLibrary.GetById(config.Source ?? "Cs137");
            var resolvedClock = AcquisitionClock.Create(config.EmissionMode, nuclide,
                config.ActivityKBq, config.CoolingTimeSeconds, config.EffectiveEmissionRate, config.NuclideMixture, config.PhotonSource);
            var clock = config.AcquisitionClock ?? resolvedClock;
            if (!clock.SameSource(resolvedClock))
                throw new InvalidOperationException("The acquisition clock does not describe the configured source activity model.");
            return (nuclide, clock);
        }

        private static object BuildSourcePayload(SimulationConfig config, NuclideDefinition nuclide, AcquisitionClock clock)
        {
            object sourceObj;
            if (config.EmissionMode == SourceEmissionMode.DiscreteLines)
            {
                // One photon per history. Older workers use branch_weight to choose the
                // independent line and yield as a subsequent acceptance probability.
                var lines = (config.DiscreteLines != null && config.DiscreteLines.Count > 0)
                    ? config.DiscreteLines.Where(l => l.SamplingWeight > 0).Select(l => new { energy_keV = l.EnergyKeV, intensity = l.SamplingWeight, yield = 1.0, description = l.Description, branch_weight = l.SamplingWeight }).ToArray()
                    : (nuclide.DiscreteLines.Count > 0
                        ? nuclide.DiscreteLines.Where(l => l.EnergyKeV > 0 && l.Yield > 0).Select(l => new { energy_keV = l.EnergyKeV, intensity = l.Yield, yield = 1.0, description = l.Description, branch_weight = l.Yield }).ToArray()
                        : new[] { new { energy_keV = config.MonoEnergyKeV > 0 ? config.MonoEnergyKeV : 661.657, intensity = 1.0, yield = 1.0, description = "Mono", branch_weight = 1.0 } });
                if (lines.Length == 0)
                    throw new InvalidOperationException("Discrete sources require at least one positive energy and intensity.");

                sourceObj = new
                {
                    source_mode = "discrete_lines",
                    record_pulses = config.RecordPulses,
                    geometry = config.SourceGeometry,
                    type = "discrete",
                    isotope = SourceModel.DisplayName(config),
                    is_cascade = false,
                    in_well = config.SourceInWell,
                    disk_radius_mm = config.SourceDiskRadiusMm,
                    standoff_distance_mm = config.StandoffDistanceMm,
                    x_mm = config.SourceXMm,
                    y_mm = config.SourceYMm,
                    z_mm = config.SourceZMm,
                    theta_deg = config.SourceTiltThetaDeg,
                    phi_deg = config.SourceAzimuthPhiDeg,
                    discrete_lines = lines,
                    matrix = new
                    {
                        material = config.Matrix.Material,
                        density_g_cm3 = config.Matrix.DensityGcm3,
                        fill_height_mm = config.Matrix.FillHeightMm,
                        container_wall_mm = config.Matrix.ContainerWallMm,
                        container_wall_material = config.Matrix.ContainerWallMaterial
                    },
                    encapsulation = new
                    {
                        enabled = config.Encapsulation?.Enabled ?? false,
                        preset = config.Encapsulation?.Preset ?? "bare",
                        inverted = config.Encapsulation?.Inverted ?? false,
                        body_material = config.Encapsulation?.BodyMaterial ?? "G4_PLEXIGLASS",
                        body_diameter_mm = config.Encapsulation?.BodyDiameterMm ?? 25.4,
                        body_thickness_mm = config.Encapsulation?.BodyThicknessMm ?? 3.18,
                        well_diameter_mm = config.Encapsulation?.WellDiameterMm ?? 6.35,
                        window_thickness_mm = config.Encapsulation?.WindowThicknessMm ?? 0.38,
                        window_material = config.Encapsulation?.WindowMaterial ?? "G4_PLEXIGLASS",
                        plug_material = config.Encapsulation?.PlugMaterial ?? "Epoxy",
                        active_diameter_mm = config.Encapsulation?.ActiveDiameterMm ?? 5.0,
                        active_thickness_mm = config.Encapsulation?.ActiveThicknessMm ?? 0.10,
                        backing_material = config.Encapsulation?.BackingMaterial ?? "G4_PLEXIGLASS",
                        backing_thickness_mm = config.Encapsulation?.BackingThicknessMm ?? 0.0,
                        foil_layers = config.Encapsulation?.FoilLayers ?? Array.Empty<SourceFoilLayer>(),
                        active_plane_from_front_mm = config.Encapsulation?.ActivePlaneFromFrontMm ?? 0
                    },
                    vial = new
                    {
                        outer_radius_mm = config.Vial.OuterRadiusMm,
                        height_mm = config.Vial.HeightMm
                    },
                    marinelli = new
                    {
                        outer_radius_mm = config.Marinelli.OuterRadiusMm,
                        total_height_mm = config.Marinelli.TotalHeightMm,
                        well_depth_mm = config.Marinelli.WellDepthMm,
                        annular_gap_mm = config.Marinelli.AnnularGapMm
                    }
                };
            }
            else if (config.EmissionMode == SourceEmissionMode.HistogramSpectrum)
            {
                var bins = (config.SpectrumBins != null && config.SpectrumBins.Count > 0)
                    ? config.SpectrumBins.Select(b => new { e_min_keV = b.EMinKeV, e_max_keV = b.EMaxKeV, weight = b.Weight }).ToArray()
                    : new[] { new { e_min_keV = 20.0, e_max_keV = 100.0, weight = 1.0 } };

                sourceObj = new
                {
                    source_mode = "histogram_spectrum",
                    record_pulses = config.RecordPulses,
                    geometry = config.SourceGeometry,
                    type = "discrete",
                    isotope = "Continuum",
                    is_cascade = false,
                    in_well = config.SourceInWell,
                    disk_radius_mm = config.SourceDiskRadiusMm,
                    standoff_distance_mm = config.StandoffDistanceMm,
                    x_mm = config.SourceXMm,
                    y_mm = config.SourceYMm,
                    z_mm = config.SourceZMm,
                    theta_deg = config.SourceTiltThetaDeg,
                    phi_deg = config.SourceAzimuthPhiDeg,
                    spectrum_bins = bins,
                    matrix = new
                    {
                        material = config.Matrix.Material,
                        density_g_cm3 = config.Matrix.DensityGcm3,
                        fill_height_mm = config.Matrix.FillHeightMm,
                        container_wall_mm = config.Matrix.ContainerWallMm,
                        container_wall_material = config.Matrix.ContainerWallMaterial
                    },
                    encapsulation = new
                    {
                        enabled = config.Encapsulation?.Enabled ?? false,
                        preset = config.Encapsulation?.Preset ?? "bare",
                        inverted = config.Encapsulation?.Inverted ?? false,
                        body_material = config.Encapsulation?.BodyMaterial ?? "G4_PLEXIGLASS",
                        body_diameter_mm = config.Encapsulation?.BodyDiameterMm ?? 25.4,
                        body_thickness_mm = config.Encapsulation?.BodyThicknessMm ?? 3.18,
                        well_diameter_mm = config.Encapsulation?.WellDiameterMm ?? 6.35,
                        window_thickness_mm = config.Encapsulation?.WindowThicknessMm ?? 0.38,
                        window_material = config.Encapsulation?.WindowMaterial ?? "G4_PLEXIGLASS",
                        plug_material = config.Encapsulation?.PlugMaterial ?? "Epoxy",
                        active_diameter_mm = config.Encapsulation?.ActiveDiameterMm ?? 5.0,
                        active_thickness_mm = config.Encapsulation?.ActiveThicknessMm ?? 0.10,
                        backing_material = config.Encapsulation?.BackingMaterial ?? "G4_PLEXIGLASS",
                        backing_thickness_mm = config.Encapsulation?.BackingThicknessMm ?? 0.0,
                        foil_layers = config.Encapsulation?.FoilLayers ?? Array.Empty<SourceFoilLayer>(),
                        active_plane_from_front_mm = config.Encapsulation?.ActivePlaneFromFrontMm ?? 0
                    },
                    vial = new
                    {
                        outer_radius_mm = config.Vial.OuterRadiusMm,
                        height_mm = config.Vial.HeightMm
                    },
                    marinelli = new
                    {
                        outer_radius_mm = config.Marinelli.OuterRadiusMm,
                        total_height_mm = config.Marinelli.TotalHeightMm,
                        well_depth_mm = config.Marinelli.WellDepthMm,
                        annular_gap_mm = config.Marinelli.AnnularGapMm
                    }
                };
            }
            else // SourceEmissionMode.RadioactiveDecay
            {
                var activeNuclides = config.NuclideMixture?.Where(n => n.IsEnabled && n.CurrentActivityKBq > 0).ToList() ?? new List<SourceNuclideItem>();
                object nuclidesArray;
                if (activeNuclides.Count > 0)
                {
                    nuclidesArray = activeNuclides.Select(n => new
                    {
                        name = n.Nuclide.Name,
                        isotope = n.Nuclide.Name,
                        z = n.Nuclide.Z,
                        a = n.Nuclide.A,
                        isomer_level = n.Nuclide.IsomerLevel,
                        isomer_energy_kev = n.Nuclide.IsomerEnergyKeV,
                        float_level_base = n.Nuclide.FloatLevelBase ?? "",
                        activity_kBq = n.CurrentActivityKBq,
                        weight = n.CurrentActivityKBq,
                        half_life_s = double.IsFinite(n.Nuclide.HalfLifeSeconds) ? n.Nuclide.HalfLifeSeconds : 0,
                        activity_model = n.ActivityModel,
                        activity_half_life_s = double.IsFinite(n.ActivityHalfLifeSeconds) ? n.ActivityHalfLifeSeconds : 0,
                        support_parent_id = n.Support?.ParentNuclideId ?? "",
                        support_preset_id = n.Support?.PresetId ?? ""
                    }).ToArray();
                }
                else
                {
                    nuclidesArray = new[]
                    {
                        new
                        {
                            name = nuclide.Name,
                            isotope = nuclide.Name,
                            z = nuclide.Z,
                            a = nuclide.A,
                            isomer_level = nuclide.IsomerLevel,
                            isomer_energy_kev = nuclide.IsomerEnergyKeV,
                            float_level_base = nuclide.FloatLevelBase ?? "",
                            activity_kBq = clock.InitialRate / 1000,
                            weight = clock.InitialRate / 1000,
                            half_life_s = double.IsFinite(nuclide.HalfLifeSeconds) ? nuclide.HalfLifeSeconds : 0
                        }
                    };
                }

                sourceObj = new
                {
                    source_mode = "radioactive_decay",
                    record_pulses = config.RecordPulses,
                    evolve_activity = true,
                    acquisition_history_offset = config.AcquisitionHistoryOffset,
                    geometry = config.SourceGeometry,
                    type = "ion",
                    isotope = SourceModel.DisplayName(config),
                    z = nuclide.Z,
                    a = nuclide.A,
                    isomer_level = nuclide.IsomerLevel,
                    isomer_energy_kev = nuclide.IsomerEnergyKeV,
                    float_level_base = nuclide.FloatLevelBase ?? "",
                    is_cascade = true,
                    in_well = config.SourceInWell,
                    disk_radius_mm = config.SourceDiskRadiusMm,
                    standoff_distance_mm = config.StandoffDistanceMm,
                    x_mm = config.SourceXMm,
                    y_mm = config.SourceYMm,
                    z_mm = config.SourceZMm,
                    theta_deg = config.SourceTiltThetaDeg,
                    phi_deg = config.SourceAzimuthPhiDeg,
                    nuclides = nuclidesArray,
                    matrix = new
                    {
                        material = config.Matrix.Material,
                        density_g_cm3 = config.Matrix.DensityGcm3,
                        fill_height_mm = config.Matrix.FillHeightMm,
                        container_wall_mm = config.Matrix.ContainerWallMm,
                        container_wall_material = config.Matrix.ContainerWallMaterial
                    },
                    encapsulation = new
                    {
                        enabled = config.Encapsulation?.Enabled ?? false,
                        preset = config.Encapsulation?.Preset ?? "bare",
                        inverted = config.Encapsulation?.Inverted ?? false,
                        body_material = config.Encapsulation?.BodyMaterial ?? "G4_PLEXIGLASS",
                        body_diameter_mm = config.Encapsulation?.BodyDiameterMm ?? 25.4,
                        body_thickness_mm = config.Encapsulation?.BodyThicknessMm ?? 3.18,
                        well_diameter_mm = config.Encapsulation?.WellDiameterMm ?? 6.35,
                        window_thickness_mm = config.Encapsulation?.WindowThicknessMm ?? 0.38,
                        window_material = config.Encapsulation?.WindowMaterial ?? "G4_PLEXIGLASS",
                        plug_material = config.Encapsulation?.PlugMaterial ?? "Epoxy",
                        active_diameter_mm = config.Encapsulation?.ActiveDiameterMm ?? 5.0,
                        active_thickness_mm = config.Encapsulation?.ActiveThicknessMm ?? 0.10,
                        backing_material = config.Encapsulation?.BackingMaterial ?? "G4_PLEXIGLASS",
                        backing_thickness_mm = config.Encapsulation?.BackingThicknessMm ?? 0.0,
                        foil_layers = config.Encapsulation?.FoilLayers ?? Array.Empty<SourceFoilLayer>(),
                        active_plane_from_front_mm = config.Encapsulation?.ActivePlaneFromFrontMm ?? 0
                    },
                    vial = new
                    {
                        outer_radius_mm = config.Vial.OuterRadiusMm,
                        height_mm = config.Vial.HeightMm
                    },
                    marinelli = new
                    {
                        outer_radius_mm = config.Marinelli.OuterRadiusMm,
                        total_height_mm = config.Marinelli.TotalHeightMm,
                        well_depth_mm = config.Marinelli.WellDepthMm,
                        annular_gap_mm = config.Marinelli.AnnularGapMm
                    }
                };
            }

            // All emission modes carry an explicit protocol handshake.
            var sourceNode = JsonSerializer.SerializeToNode(sourceObj)!;
            sourceNode["source_model_version"] = SourceModel.Version;
            sourceNode["source_signature"] = SourceModel.Signature(config);
            sourceNode["timing_policy"] = DecayTiming.Resolve(config);
            sourceNode["record_decay_photons"] = config.RecordDecayPhotons;
            if (config.PhotonSource != null) sourceNode["photon_source"] = JsonSerializer.SerializeToNode(config.PhotonSource);
            return sourceNode;
        }

        private static object BuildWorkerConfigObject(SimulationConfig config, long seedToUse, object sourceObj) => new
        {
            profile_transport = config.ProfileTransport,
            physics = config.Physics,
            run = new
            {
                events = config.TotalEvents,
                threads = config.Threads,
                seed = seedToUse,
                preserve_prng = config.PreservePrngState,
                restore_prng_after_run = config.RestorePrngAfterRun,
                save_engine_status = config.SaveEngineStatusPath ?? string.Empty,
                restore_engine_status = config.RestoreEngineStatusPath ?? string.Empty,
                coincidence_window_seconds = config.CoincidenceWindowSeconds,
                time_window_seconds = config.CoincidenceWindowSeconds
            },
            detector = DetectorPayload(config),
            source = sourceObj,
            environment = EnvironmentPayload(config),
            custom_materials = config.CustomMaterials?.Select(m => new
            {
                id = m.Id,
                name = m.Name,
                density_g_cm3 = m.DensityGcm3,
                category = m.Category,
                elements = m.Elements.Select(e => new
                {
                    symbol = e.ElementSymbol,
                    mass_fraction_percent = e.MassFractionPercent,
                    mass_fraction = e.MassFractionPercent / 100.0
                }).ToList()
            }).ToList() ?? new(),
            tally = new
            {
                channels = config.Channels,
                max_energy_kev = config.MaxEnergyKeV
            },
            record_trajectories = new
            {
                enabled = config.RecordTrajectories,
                max_events = config.MaxRecordedTrajectories
            },
            output = config.OutputPath ?? string.Empty,
            progress = true,
            stream_output = true
        };

        private async Task EnsureDaemonProcessAsync(EngineEnvironment engine, int threads, CancellationToken cancellationToken,
            string? configurationJson = null, long? seed = null)
        {
            if (_daemonProcess != null && !_daemonProcess.HasExited && _daemonChannel != null &&
                !_daemonChannel.Reader.Completion.IsCompleted)
            {
                _daemonDiagnostics!.BeginOperation(threads, configurationJson, seed);
                return;
            }

            KillDaemonProcess();
            var diagnostics = new WorkerDiagnostics(engine.WorkerExePath, engine.EngineDir);
            diagnostics.BeginOperation(threads, configurationJson, seed);

            var channel = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false
            });

            var psi = new ProcessStartInfo
            {
                FileName = engine.WorkerExePath,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = engine.EngineDir
            };

            psi.ArgumentList.Add("--daemon");
            psi.ArgumentList.Add("--threads");
            psi.ArgumentList.Add(Math.Max(1, threads).ToString(CultureInfo.InvariantCulture));

            ConfigureGeant4Environment(psi.Environment, engine);

            var process = new Process { StartInfo = psi, EnableRaisingEvents = true };

            process.OutputDataReceived += (s, e) =>
            {
                if (e.Data == null)
                {
                    channel.Writer.TryComplete();
                    return;
                }
                diagnostics.Record("stdout", e.Data);
                channel.Writer.TryWrite(e.Data);
            };

            process.ErrorDataReceived += (s, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                {
                    diagnostics.Record("stderr", e.Data);
                    if (!_suppressDaemonLogs) PublishLog(e.Data, WorkerLogSource.Stderr);
                }
            };

            process.Exited += (s, e) =>
            {
                // EOF completes the channel after all stdout has been delivered.
                try { ActiveDaemons.TryRemove(process.Id, out _); } catch { }
            };

            _daemonProcess = process;
            _daemonChannel = channel;
            _daemonDiagnostics = diagnostics;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!process.Start())
                    throw new InvalidOperationException("Failed to start resident Geant4 daemon process.");

                try { ActiveDaemons[process.Id] = process; } catch { }
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                while (true)
                {
                    string line = await ReadDaemonLineAsync(channel, cancellationToken).ConfigureAwait(false);
                    if (line == "DAEMON_READY")
                    {
                        break;
                    }
                    if (!_suppressDaemonLogs) PublishLog(line);
                }
            }
            catch (OperationCanceledException)
            {
                KillDaemonProcess();
                throw;
            }
            catch (WorkerProcessException) { throw; }
            catch (Exception ex)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    KillDaemonProcess();
                    cancellationToken.ThrowIfCancellationRequested();
                }
                throw await FailDaemonAsync(ex).ConfigureAwait(false);
            }

            _daemonThreads = Math.Max(1, threads);
        }

        private async ValueTask<string> ReadDaemonLineAsync(Channel<string> channel, CancellationToken cancellationToken)
        {
            try { return await channel.Reader.ReadAsync(cancellationToken).ConfigureAwait(false); }
            catch (ChannelClosedException ex)
            {
                cancellationToken.ThrowIfCancellationRequested();
                throw await FailDaemonAsync(ex).ConfigureAwait(false);
            }
        }

        private async Task<WorkerProcessException> FailDaemonAsync(Exception cause)
        {
            var process = _daemonProcess;
            var diagnostics = _daemonDiagnostics;
            try
            {
                if (process == null || diagnostics == null)
                    return new WorkerProcessException("Geant4 worker is no longer available: " + cause.Message,
                        cause, null, "communication", null);
                var failure = await diagnostics.FailureAsync(process, cause).ConfigureAwait(false);
                if (!_suppressDaemonLogs) PublishLog("[Geant4Service] " + failure.Message,
                    WorkerLogSource.Application, WorkerLogSeverity.Error);
                return failure;
            }
            finally { KillDaemonProcess(); }
        }

        private void KillDaemonProcess()
        {
            var proc = _daemonProcess;
            _daemonProcess = null;
            _daemonChannel = null;
            _daemonDiagnostics = null;
            if (proc != null)
            {
                try { ActiveDaemons.TryRemove(proc.Id, out _); } catch { }
                try
                {
                    if (!proc.HasExited)
                    {
                        proc.Kill();
                        proc.WaitForExit(1000);
                    }
                }
                catch { }
                try { proc.Dispose(); } catch { }
            }
        }

        public void ShutdownDaemon()
        {
            var proc = _daemonProcess;
            _daemonProcess = null;
            _daemonChannel = null;
            _daemonDiagnostics = null;
            if (proc != null)
            {
                try { ActiveDaemons.TryRemove(proc.Id, out _); } catch { }
                try
                {
                    if (!proc.HasExited)
                    {
                        try
                        {
                            proc.StandardInput.WriteLine("EXIT");
                            proc.StandardInput.Flush();
                        }
                        catch { }
                        if (!proc.WaitForExit(200))
                        {
                            proc.Kill();
                        }
                    }
                }
                catch { }
                try { proc.Dispose(); } catch { }
            }
        }

        public void Dispose()
        {
            ShutdownDaemon();
        }

        public async Task SavePrngStatusAsync(string path, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            await _daemonLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var engine = DiscoverEngine();
                await EnsureDaemonProcessAsync(engine, Math.Max(1, _daemonThreads), cancellationToken).ConfigureAwait(false);
                var proc = _daemonProcess!;
                var chan = _daemonChannel!;
                _daemonDiagnostics!.SetPhase("checkpoint save");
                await proc.StandardInput.WriteLineAsync($"SAVE_PRNG {path}").ConfigureAwait(false);
                await proc.StandardInput.FlushAsync().ConfigureAwait(false);
                while (true)
                {
                    string line = await ReadDaemonLineAsync(chan, cancellationToken).ConfigureAwait(false);
                    if (line == "OK:SAVE_PRNG")
                    {
                        ValidateCheckpointPhysics(path, _daemonPhysics ?? throw new InvalidOperationException("Cannot checkpoint a worker without physics provenance."));
                        break;
                    }
                    ThrowIfDaemonError(line);
                    PublishLog(line);
                }
            }
            catch (OperationCanceledException) { KillDaemonProcess(); throw; }
            catch (WorkerProcessException) { throw; }
            catch (Exception ex) when (_daemonProcess != null)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    KillDaemonProcess();
                    cancellationToken.ThrowIfCancellationRequested();
                }
                throw await FailDaemonAsync(ex).ConfigureAwait(false);
            }
            finally
            {
                _daemonLock.Release();
            }
        }

        public async Task RestorePrngStatusAsync(string path, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            await _daemonLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_daemonPhysics == null) throw new InvalidOperationException("Initialize the requested physics before restoring a checkpoint.");
                ValidateCheckpointPhysics(path, _daemonPhysics, _daemonSourceSignature);
                var engine = DiscoverEngine();
                await EnsureDaemonProcessAsync(engine, Math.Max(1, _daemonThreads), cancellationToken).ConfigureAwait(false);
                var proc = _daemonProcess!;
                var chan = _daemonChannel!;
                _daemonDiagnostics!.SetPhase("checkpoint restore");
                await proc.StandardInput.WriteLineAsync($"RESTORE_PRNG {path}").ConfigureAwait(false);
                await proc.StandardInput.FlushAsync().ConfigureAwait(false);
                while (true)
                {
                    string line = await ReadDaemonLineAsync(chan, cancellationToken).ConfigureAwait(false);
                    if (line == "OK:RESTORE_PRNG") break;
                    ThrowIfDaemonError(line);
                    PublishLog(line);
                }
            }
            catch (OperationCanceledException) { KillDaemonProcess(); throw; }
            catch (WorkerProcessException) { throw; }
            catch (Exception ex) when (_daemonProcess != null)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    KillDaemonProcess();
                    cancellationToken.ThrowIfCancellationRequested();
                }
                throw await FailDaemonAsync(ex).ConfigureAwait(false);
            }
            finally
            {
                _daemonLock.Release();
            }
        }

        // Capture values, not mutable material objects shared with the caller.
        // Names matter because the native registry also accepts material aliases.
        private static string MaterialSignature(SimulationConfig config) => JsonSerializer.Serialize(new
        {
            PmtDensity = config.Scintillator.PmtDensityGcm3,
            FoilMaterials = config.Encapsulation.FoilLayers.Select(layer => new { layer.Material, layer.DensityGcm3 }).ToArray(),
            Materials = config.CustomMaterials?.Select(m => new
            {
                m.Id, m.Name, m.DensityGcm3,
                Elements = m.Elements.Select(e => new { e.ElementSymbol, e.MassFractionPercent }).ToArray()
            }).ToArray()
        });

        private async Task SendDaemonConfigAsync(
            Process proc,
            Channel<string> chan,
            WorkerDiagnostics diagnostics,
            SimulationConfig config,
            long seedToUse,
            object sourceObj,
            string materialSignature,
            CancellationToken cancellationToken)
        {
            var configObject = BuildWorkerConfigObject(config, seedToUse, sourceObj);
            string inlineConfigJson = JsonSerializer.Serialize(configObject);
            diagnostics.SetWorkerConfiguration(inlineConfigJson);
            diagnostics.SetPhase("geometry configuration");

            if (!_suppressDaemonLogs)
                PublishLog($"[Geant4Service] Resident Daemon IPC: {config.TotalEvents:N0} events, {config.Threads} CPU threads, seed {seedToUse}, offset {config.AcquisitionHistoryOffset}",
                    WorkerLogSource.Application, WorkerLogSeverity.Info);

            await proc.StandardInput.WriteLineAsync($"CONFIG {inlineConfigJson}").ConfigureAwait(false);
            await proc.StandardInput.FlushAsync().ConfigureAwait(false);

            while (true)
            {
                string line = await ReadDaemonLineAsync(chan, cancellationToken).ConfigureAwait(false);
                if (line == "OK:CONFIG")
                {
                    _daemonMaterialSignature = materialSignature;
                    break;
                }
                ThrowIfDaemonError(line, "Geant4 daemon CONFIG failed: ");
                if (!_suppressDaemonLogs) PublishLog(line);
            }
        }

        private async Task<(McaSpectrum Spectrum, ImmutableEventBatch? TraceBatch)> RunDaemonSimulationCoreAsync(
            SimulationConfig config,
            EngineEnvironment engine,
            NuclideDefinition? nuclide,
            AcquisitionClock clock,
            long seedToUse,
            object sourceObj,
            CancellationToken cancellationToken)
        {
            await _daemonLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            bool workerOperationStarted = false;
            bool cancellationHandled = false;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                string sourceSignature = SourceModel.Signature(config);
                if (config.PreservePrngState && _daemonSourceSignature != null && _daemonSourceSignature != sourceSignature)
                    throw new InvalidOperationException("A changed source or timing model requires a new acquisition.");

                string materialSignature = MaterialSignature(config);
                bool materialsChanged = _daemonMaterialSignature != null && _daemonMaterialSignature != materialSignature;
                if (materialsChanged)
                {
                    if (config.PreservePrngState)
                        throw new InvalidOperationException("Changed material definitions or PMT density require a new acquisition; they cannot continue the previous worker's random stream.");
                    _lastCommittedPrngB64 = null;
                }
                if (_daemonPhysics != null && _daemonPhysics != config.Physics)
                {
                    if (config.PreservePrngState)
                        throw new InvalidOperationException("A changed physics configuration requires a new acquisition; it cannot continue the previous worker's random stream.");
                    _lastCommittedPrngB64 = null;
                }
                if (_daemonProcess != null && !_daemonProcess.HasExited &&
                    (_daemonThreads != Math.Max(1, config.Threads) || _daemonPhysics != config.Physics || materialsChanged))
                {
                    ShutdownDaemon();
                }

                await EnsureDaemonProcessAsync(engine, config.Threads, cancellationToken,
                    WorkerDiagnostics.Snapshot(config), seedToUse).ConfigureAwait(false);
                _daemonPhysics = config.Physics;

                workerOperationStarted = true;
                var proc = _daemonProcess!;
                var chan = _daemonChannel!;
                var diagnostics = _daemonDiagnostics!;

                while (chan.Reader.TryRead(out _)) { }

                if (config.PreservePrngState &&
                    string.IsNullOrEmpty(config.RestoreEngineStatusPath) &&
                    !string.IsNullOrEmpty(_lastCommittedPrngB64))
                {
                    diagnostics.SetPhase("checkpoint restore");
                    await proc.StandardInput.WriteLineAsync($"RESTORE_PRNG_B64 {_lastCommittedPrngB64}").ConfigureAwait(false);
                    await proc.StandardInput.FlushAsync().ConfigureAwait(false);
                    while (true)
                    {
                        string resp = await ReadDaemonLineAsync(chan, cancellationToken).ConfigureAwait(false);
                        if (resp == "OK:RESTORE_PRNG_B64") break;
                        ThrowIfDaemonError(resp);
                        PublishLog(resp);
                    }
                }

                await SendDaemonConfigAsync(proc, chan, diagnostics, config, seedToUse, sourceObj, materialSignature, cancellationToken)
                    .ConfigureAwait(false);

                bool receivedProgress = false;
                bool cleanlyAbortedByDaemon = false;
                SpectrumMetadata? metadata = null;
                ConstructedWorldIdentity? worldIdentity = null;
                long[]? edepRaw = null;
                int[][]? pulses = null;
                List<EventTrajectory>? trajectories = null;
                string? prngB64 = null;

                var jsonOptions = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };

                diagnostics.SetPhase("simulation");
                await proc.StandardInput.WriteLineAsync($"RUN {config.TotalEvents} {config.AcquisitionHistoryOffset}").ConfigureAwait(false);
                await proc.StandardInput.FlushAsync().ConfigureAwait(false);

                using var abortRegistration = cancellationToken.Register(() =>
                {
                    try
                    {
                        if (!proc.HasExited)
                        {
                            proc.StandardInput.WriteLine("ABORT");
                            proc.StandardInput.Flush();
                        }
                    }
                    catch { }
                });

                try
                {
                    while (true)
                    {
                        string line = await ReadDaemonLineAsync(chan, cancellationToken).ConfigureAwait(false);

                        if (line.StartsWith("PROGRESS:", StringComparison.Ordinal))
                        {
                            var parts = line.Split(':');
                            if (parts.Length >= 3 &&
                                double.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out double pct) &&
                                double.TryParse(parts[2], NumberStyles.Any, CultureInfo.InvariantCulture, out double elapsed))
                            {
                                if (!receivedProgress)
                                {
                                    receivedProgress = true;
                                    InitializationChanged?.Invoke(false);
                                }
                                ProgressChanged?.Invoke(pct, elapsed);
                            }
                            continue;
                        }

                        if (line.StartsWith("FRAME_SPECTRUM:", StringComparison.Ordinal))
                        {
                            if (metadata != null)
                                throw new InvalidDataException("Duplicate FRAME_SPECTRUM in one run.");
                            diagnostics.SetPhase("spectrum reception");
                            string metaJson = await ReadDaemonLineAsync(chan, cancellationToken).ConfigureAwait(false);
                            VerifyFrameLength(line, "FRAME_SPECTRUM:", metaJson);
                            string rawB64 = await ReadDaemonLineAsync(chan, cancellationToken).ConfigureAwait(false);

                            using var metaDocument = JsonDocument.Parse(metaJson);
                            metadata = metaDocument.RootElement.Deserialize<SpectrumMetadata>(jsonOptions)
                                ?? throw new JsonException("Failed to deserialize FRAME_SPECTRUM metadata.");
                            if (config.RecordTrajectories)
                                worldIdentity = RunGeometryIdentity.Read(metaDocument.RootElement);

                            byte[] rawBytes = Convert.FromBase64String(rawB64);
                            edepRaw = new long[rawBytes.Length / sizeof(long)];
                            Buffer.BlockCopy(rawBytes, 0, edepRaw, 0, rawBytes.Length);
                            continue;
                        }

                        if (line.StartsWith("FRAME_PULSES:", StringComparison.Ordinal))
                        {
                            int secondColon = line.IndexOf(':', 13);
                            if (secondColon > 13 &&
                                int.TryParse(line.AsSpan(13, secondColon - 13), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pulseCount))
                            {
                                string pulsesB64 = line.Substring(secondColon + 1);
                                if (pulseCount == 0 || string.IsNullOrEmpty(pulsesB64))
                                {
                                    pulses = Array.Empty<int[]>();
                                }
                                else
                                {
                                    byte[] pulseBytes = Convert.FromBase64String(pulsesB64);
                                    int[] flat = new int[pulseCount * 2];
                                    Buffer.BlockCopy(pulseBytes, 0, flat, 0, pulseBytes.Length);
                                    pulses = new int[pulseCount][];
                                    for (int i = 0; i < pulseCount; i++)
                                    {
                                        pulses[i] = new int[] { flat[i * 2], flat[i * 2 + 1] };
                                    }
                                }
                            }
                            continue;
                        }

                        if (line.StartsWith("FRAME_TRAJECTORIES:", StringComparison.Ordinal))
                        {
                            diagnostics.SetPhase("trajectory reception");
                            if (metadata == null || trajectories != null)
                                throw new InvalidDataException("Unexpected FRAME_TRAJECTORIES order or duplicate in one run.");
                            string trajJson = await ReadDaemonLineAsync(chan, cancellationToken).ConfigureAwait(false);
                            VerifyFrameLength(line, "FRAME_TRAJECTORIES:", trajJson);
                            trajectories = JsonSerializer.Deserialize<List<EventTrajectory>>(trajJson, jsonOptions)
                                ?? throw new JsonException("Missing trajectory array.");
                            continue;
                        }

                        if (line.StartsWith("FRAME_PRNG:", StringComparison.Ordinal))
                        {
                            prngB64 = line.Substring(11);
                            continue;
                        }

                        if (line == "FRAME_END")
                        {
                            break;
                        }

                        if (line == "RUN_ABORTED")
                        {
                            cleanlyAbortedByDaemon = true;
                            throw new OperationCanceledException(cancellationToken);
                        }

                        ThrowIfDaemonError(line, "Geant4 daemon RUN error: ");
                        PublishLog(line);
                    }
                }
                catch (OperationCanceledException)
                {
                    cancellationHandled = true;
                    bool cleanlyAborted = cleanlyAbortedByDaemon;
                    bool completedBeforeAbort = false;
                    if (!cleanlyAborted)
                    {
                        try
                        {
                            using var drainCts = new CancellationTokenSource(200);
                            while (await chan.Reader.WaitToReadAsync(drainCts.Token).ConfigureAwait(false))
                            {
                                while (chan.Reader.TryRead(out var drainLine))
                                {
                                    if (drainLine == "RUN_ABORTED")
                                    {
                                        cleanlyAborted = true;
                                        break;
                                    }
                                    if (drainLine == "FRAME_END")
                                    {
                                        cleanlyAborted = true;
                                        completedBeforeAbort = true;
                                        break;
                                    }
                                }
                                if (cleanlyAborted) break;
                            }
                        }
                        catch { }
                    }

                    if (!cleanlyAborted || proc.HasExited)
                    {
                        KillDaemonProcess();
                    }
                    else if (completedBeforeAbort && !string.IsNullOrEmpty(_lastCommittedPrngB64) && !config.RestorePrngAfterRun)
                    {
                        try
                        {
                            await proc.StandardInput.WriteLineAsync($"RESTORE_PRNG_B64 {_lastCommittedPrngB64}").ConfigureAwait(false);
                            await proc.StandardInput.FlushAsync().ConfigureAwait(false);
                            using var restoreCts = new CancellationTokenSource(200);
                            while (await chan.Reader.WaitToReadAsync(restoreCts.Token).ConfigureAwait(false))
                            {
                                if (chan.Reader.TryRead(out var rLine) && rLine == "OK:RESTORE_PRNG_B64")
                                    break;
                            }
                        }
                        catch
                        {
                            KillDaemonProcess();
                        }
                    }
                    throw;
                }

                if (metadata == null || edepRaw == null)
                {
                    throw new InvalidOperationException("Geant4 daemon did not return a valid FRAME_SPECTRUM.");
                }
                if (config.RecordTrajectories && trajectories == null)
                    throw new InvalidDataException("Completed trace response is missing FRAME_TRAJECTORIES.");

                var simResult = new SimulationResult
                {
                    Metadata = metadata,
                    EdepRaw = edepRaw,
                    Pulses = pulses,
                    Trajectories = trajectories
                };

                diagnostics.SetPhase("result verification");
                try
                {
                    VerifyPhysics(config.Physics, simResult.Metadata.Physics);
                    VerifySource(config, simResult.Metadata);
                }
                catch
                {
                    _lastCommittedPrngB64 = null;
                    throw;
                }
                if (simResult.Metadata.AcquisitionClockVersion != 1 || (config.RecordPulses && simResult.Pulses == null))
                    throw new InvalidOperationException("The native worker does not support decay-aware acquisition. Rebuild or update g4_worker_nai.");

                if (!config.RestorePrngAfterRun) _daemonSourceSignature = sourceSignature;

                cancellationToken.ThrowIfCancellationRequested();
                diagnostics.SetPhase("spectrum processing");
                var spectrum = new McaSpectrum(
                    simResult,
                    config.ResolutionCoeffA,
                    config.ResolutionCoeffB,
                    config.ResolutionCoeffC,
                    nuclide,
                    config.ActivityKBq,
                    config.CoolingTimeSeconds,
                    config.LiveTimeSeconds,
                    config.StandoffDistanceMm,
                    config.EmissionMode,
                    config.NuclideMixture,
                    config.DiscreteLines,
                    config.SpectrumBins,
                    (int)(seedToUse & 0x7FFFFFFF),
                    config.EffectiveEmissionRate, clock, config.AcquisitionHistoryOffset, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                spectrum.Metadata.DetectorConfiguration = config.DetectorSnapshot();
                spectrum.Metadata.PhotonSource = config.PhotonSource;
                spectrum.Metadata.PhotonEvaluation = config.PhotonSource?.Definition;
                ImmutableEventBatch? traceBatch = null;
                if (trajectories is { Count: > 0 } && config.RecordTrajectories)
                {
                    var identity = new EventBatchIdentity(Guid.NewGuid().ToString("N"), ++_traceBatchSequence,
                        config.AcquisitionHistoryOffset, trajectories.Count,
                        worldIdentity ?? ConstructedWorldIdentity.Unknown(), DateTimeOffset.UtcNow);
                    traceBatch = EventSnapshotBuilder.CreateBatch(trajectories, identity);
                }
                cancellationToken.ThrowIfCancellationRequested();
                if (!config.RestorePrngAfterRun && !string.IsNullOrEmpty(prngB64)) _lastCommittedPrngB64 = prngB64;
                return (spectrum, traceBatch);
            }
            catch (OperationCanceledException)
            {
                if (workerOperationStarted && !cancellationHandled) KillDaemonProcess();
                throw;
            }
            catch (WorkerProcessException) { throw; }
            catch (Exception ex) when (workerOperationStarted)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    KillDaemonProcess();
                    cancellationToken.ThrowIfCancellationRequested();
                }
                throw await FailDaemonAsync(ex).ConfigureAwait(false);
            }
            finally
            {
                _daemonLock.Release();
            }
        }

        private static void VerifyFrameLength(string header, string prefix, string payload)
        {
            if (!int.TryParse(header.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int bytes) ||
                bytes != Encoding.UTF8.GetByteCount(payload))
                throw new InvalidDataException($"Invalid byte count for {prefix.TrimEnd(':')}.");
        }

        private static void ConfigureGeant4Environment(System.Collections.Generic.IDictionary<string, string?> env, EngineEnvironment engine) =>
            ConfigureGeant4Environment(env, engine.EngineDir, engine.DataDir);

        internal static void ConfigureGeant4Environment(
            System.Collections.Generic.IDictionary<string, string?> env, string runtimeDirectory, string dataDir)
        {
            string currentPath = env.ContainsKey("PATH") ? (env["PATH"] ?? string.Empty) : Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            if (!currentPath.Contains(runtimeDirectory, StringComparison.OrdinalIgnoreCase))
            {
                env["PATH"] = $"{runtimeDirectory};{currentPath}";
            }

            env["GEANT4_DATA_DIR"] = dataDir;

            SetDataVarIfExists(env, "G4LEDATA", Path.Combine(dataDir, "G4EMLOW8.8"));
            SetDataVarIfExists(env, "G4LEVELGAMMADATA", Path.Combine(dataDir, "PhotonEvaporation6.1.2"));
            SetDataVarIfExists(env, "G4RADIOACTIVEDATA", Path.Combine(dataDir, "RadioactiveDecay6.1.2"));
            SetDataVarIfExists(env, "G4ENSDFSTATEDATA", Path.Combine(dataDir, "G4ENSDFSTATE3.0"));

            SetDataVarIfExists(env, "G4NEUTRONHPDATA", Path.Combine(dataDir, "G4NDL4.7.1"));
            SetDataVarIfExists(env, "G4PARTICLEXSDATA", Path.Combine(dataDir, "G4PARTICLEXS4.2"));
            SetDataVarIfExists(env, "G4PIIDATA", Path.Combine(dataDir, "G4PII1.3"));
            SetDataVarIfExists(env, "G4REALSURFACEDATA", Path.Combine(dataDir, "RealSurface2.2"));
            SetDataVarIfExists(env, "G4SAIDXSDATA", Path.Combine(dataDir, "G4SAIDDATA2.0"));
            SetDataVarIfExists(env, "G4ABLADATA", Path.Combine(dataDir, "G4ABLA3.3"));
            SetDataVarIfExists(env, "G4INCLDATA", Path.Combine(dataDir, "G4INCL1.3"));
            SetDataVarIfExists(env, "G4CHANNELINGDATA", Path.Combine(dataDir, "G4CHANNELING2.0"));
        }

        private static void SetDataVarIfExists(System.Collections.Generic.IDictionary<string, string?> env, string varName, string targetPath)
        {
            if (Directory.Exists(targetPath))
            {
                env[varName] = targetPath;
            }
        }
    }
}
