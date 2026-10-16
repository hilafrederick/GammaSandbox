using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GammaSandbox.Models;

namespace GammaSandbox.Services
{
    public struct EngineEnvironment
    {
        public string WorkerExePath { get; set; }
        public string EngineDir { get; set; }
        public string DataDir { get; set; }
        public bool IsBundled { get; set; }
    }

    public class Geant4SimulationService
    {
        public static string Geant4InstallPath { get; set; } = @"C:\Custom\Geant4\install";
        public static string Geant4DataPath { get; set; } = @"C:\Custom\Geant4\install\share\Geant4\data";

        public long Seed { get; set; } = 42;

        public event Action<double, double>? ProgressChanged; // percent, elapsedSeconds
        public event Action<bool>? InitializationChanged;
        public event Action<EngineWarmupStatus>? WarmupStatusChanged;
        public event Action<string>? LogReceived;

        private readonly EngineWarmup _warmup;
        private volatile bool _hasCompletedInitialization;
        public bool HasCompletedInitialization => _hasCompletedInitialization;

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

        public void StartBackgroundWarmup() => _ = _warmup.Start();
        public Task StopBackgroundWarmupAsync() => _warmup.StopAsync();

        private async Task WarmUpCoreAsync(CancellationToken cancellationToken)
        {
            // Never derive this config from the UI or use its random-engine checkpoint.
            var directory = Directory.CreateTempSubdirectory("GammaSandbox-warmup-");
            try
            {
                var config = new SimulationConfig
                {
                    TotalEvents = 1,
                    Threads = 1,
                    Source = "Co-60",
                    Seed = 42,
                    OutputPath = Path.Combine(directory.FullName, "spectrum.json"),
                    SaveEngineStatusPath = null,
                    RestoreEngineStatusPath = null,
                    RecordTrajectories = false
                };
                // The result and progress belong only to this disposable warm-up.
                var isolatedService = new Geant4SimulationService();
                await isolatedService.RunSimulationCoreAsync(config, cancellationToken, directory.FullName).ConfigureAwait(false);
            }
            finally
            {
                try { directory.Delete(recursive: true); }
                catch (IOException ex) { Debug.WriteLine($"[EngineWarmup] Cleanup: {ex.Message}"); }
                catch (UnauthorizedAccessException ex) { Debug.WriteLine($"[EngineWarmup] Cleanup: {ex.Message}"); }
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

        public async Task<McaSpectrum> RunSimulationAsync(SimulationConfig config, CancellationToken cancellationToken = default)
        {
            InitializationChanged?.Invoke(true);
            try
            {
                await _warmup.StopAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                // Process.Start can itself stall on a cold DLL load or virus scan.
                // Keep discovery, serialization, and process launch off the UI thread.
                var result = await Task.Run(() => RunSimulationCoreAsync(config, cancellationToken), cancellationToken)
                    .ConfigureAwait(false);
                _hasCompletedInitialization = true;
                return result;
            }
            finally { InitializationChanged?.Invoke(false); }
        }

        private async Task<McaSpectrum> RunSimulationCoreAsync(SimulationConfig config,
            CancellationToken cancellationToken, string? warmupDirectory = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var engine = DiscoverEngine();
            string workerExe = engine.WorkerExePath;
            string outputJson = config.OutputPath ?? Path.Combine(Path.GetTempPath(), $"g4_spec_{Guid.NewGuid():N}.json");
            string configJson = Path.Combine(warmupDirectory ?? Path.GetTempPath(), $"g4_config_{Guid.NewGuid():N}.json");

            var nuclide = config.Nuclide ?? RadionuclideLibrary.GetById(config.Source ?? "Cs137");

            var clock = config.AcquisitionClock ?? AcquisitionClock.Create(config.EmissionMode, nuclide,
                config.ActivityKBq, config.CoolingTimeSeconds, config.EffectiveEmissionRate, config.NuclideMixture);
            if (config.AcquisitionHistoryOffset < 0 || config.TotalEvents < 1 ||
                config.TotalEvents > clock.MaximumHistories - config.AcquisitionHistoryOffset)
                throw new InvalidOperationException("The requested batch exceeds the remaining source inventory. Reduce +Histories or +Time.");
            object sourceObj;
            if (config.EmissionMode == SourceEmissionMode.DiscreteLines)
            {
                var lines = (config.DiscreteLines != null && config.DiscreteLines.Count > 0)
                    ? config.DiscreteLines.Select(l => new { energy_keV = l.EnergyKeV, intensity = l.Intensity, yield = l.Intensity, description = l.Description }).ToArray()
                    : (nuclide.DiscreteLines.Count > 0
                        ? nuclide.DiscreteLines.Select(l => new { energy_keV = l.EnergyKeV, intensity = l.Yield, yield = l.Yield, description = l.Description }).ToArray()
                        : new[] { new { energy_keV = config.MonoEnergyKeV > 0 ? config.MonoEnergyKeV : 661.657, intensity = 1.0, yield = 1.0, description = "Mono" } });

                sourceObj = new
                {
                    source_mode = "discrete_lines",
                    record_pulses = config.RecordPulses,
                    geometry = config.SourceGeometry,
                    type = "discrete",
                    isotope = nuclide.Name,
                    is_cascade = config.IsCascade || (nuclide != null && nuclide.IsCascade),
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
                        container_wall_mm = config.Matrix.ContainerWallMm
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
                        container_wall_mm = config.Matrix.ContainerWallMm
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
                        activity_kBq = n.CurrentActivityKBq,
                        weight = n.CurrentActivityKBq,
                        half_life_s = double.IsFinite(n.Nuclide.HalfLifeSeconds) ? n.Nuclide.HalfLifeSeconds : 0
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
                    isotope = nuclide.Name,
                    z = nuclide.Z,
                    a = nuclide.A,
                    isomer_level = nuclide.IsomerLevel,
                    isomer_energy_kev = nuclide.IsomerEnergyKeV,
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
                        container_wall_mm = config.Matrix.ContainerWallMm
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

            long seedToUse = config.Seed > 0 ? config.Seed : Seed;

            // Serialize structured JSON configuration for C++ worker
            var configObject = new
            {
                run = new
                {
                    events = config.TotalEvents,
                    threads = config.Threads,
                    seed = seedToUse,
                    save_engine_status = config.SaveEngineStatusPath ?? string.Empty,
                    restore_engine_status = config.RestoreEngineStatusPath ?? string.Empty
                },
                detector = new
                {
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
                        bullet_radius_mm = config.Coaxial.BulletRadiusMm
                    }
                },
                source = sourceObj,
                environment = new
                {
                    preset = config.Environment.Preset,
                    atmosphere = config.Environment.Atmosphere,
                    lead_thickness_mm = config.Environment.LeadThicknessMm,
                    tin_thickness_mm = config.Environment.TinThicknessMm,
                    copper_thickness_mm = config.Environment.CopperThicknessMm,
                    cavity_radius_mm = config.Environment.CavityRadiusMm,
                    cavity_height_mm = config.Environment.CavityHeightMm,
                    table_thickness_mm = config.Environment.TableThicknessMm,
                    table_width_mm = config.Environment.TableWidthMm,
                    room_distance_m = config.Environment.RoomDistanceM,
                    wall_thickness_mm = config.Environment.WallThicknessMm
                },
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
                output = outputJson,
                progress = true
            };

            await File.WriteAllTextAsync(configJson, JsonSerializer.Serialize(configObject, new JsonSerializerOptions { WriteIndented = true }), cancellationToken);

            var psi = new ProcessStartInfo
            {
                FileName = workerExe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = warmupDirectory ?? engine.EngineDir
            };

            psi.ArgumentList.Add("--config");
            psi.ArgumentList.Add(configJson);
            psi.ArgumentList.Add("--output");
            psi.ArgumentList.Add(outputJson);
            psi.ArgumentList.Add("--threads");
            psi.ArgumentList.Add(config.Threads.ToString());
            psi.ArgumentList.Add("--progress");
            if (!string.IsNullOrEmpty(config.SaveEngineStatusPath))
            {
                psi.ArgumentList.Add("--save-engine-status");
                psi.ArgumentList.Add(config.SaveEngineStatusPath);
            }
            if (!string.IsNullOrEmpty(config.RestoreEngineStatusPath))
            {
                psi.ArgumentList.Add("--restore-engine-status");
                psi.ArgumentList.Add(config.RestoreEngineStatusPath);
            }

            // Adaptive Geant4 environment configuration
            ConfigureGeant4Environment(psi.Environment, engine);

            string fullCliArgs = string.Join(" ", psi.ArgumentList.Select(a => (a.Contains(' ') || a.Contains('\"')) ? $"\"{a}\"" : a));
            string cliLog = $"[Geant4Service] CLI: {workerExe} {fullCliArgs}";
            LogReceived?.Invoke(cliLog);
            System.Diagnostics.Debug.WriteLine(cliLog);
            Console.WriteLine(cliLog);

            if (!string.IsNullOrEmpty(config.RestoreEngineStatusPath))
            {
                bool restoreExists = File.Exists(config.RestoreEngineStatusPath);
                long restoreSize = restoreExists ? new FileInfo(config.RestoreEngineStatusPath).Length : 0;
                string restoreLog = $"[Geant4Service] Restore Engine Status: {(restoreExists ? $"FOUND ({restoreSize} bytes)" : "MISSING")} at '{config.RestoreEngineStatusPath}'";
                LogReceived?.Invoke(restoreLog);
                System.Diagnostics.Debug.WriteLine(restoreLog);
                Console.WriteLine(restoreLog);
            }

            if (!string.IsNullOrEmpty(config.SaveEngineStatusPath))
            {
                string saveLog = $"[Geant4Service] Save Engine Status Target: '{config.SaveEngineStatusPath}'";
                LogReceived?.Invoke(saveLog);
                System.Diagnostics.Debug.WriteLine(saveLog);
                Console.WriteLine(saveLog);
            }

            LogReceived?.Invoke($"[Geant4Service] Engine Mode: {(engine.IsBundled ? "Embedded Standalone" : "Development Host")}");
            LogReceived?.Invoke($"[Geant4Service] Worker Binary: {workerExe}");
            LogReceived?.Invoke($"[Geant4Service] Simulation Parameters: {config.TotalEvents:N0} events, {config.Threads} CPU threads, seed {config.Seed}");
            LogReceived?.Invoke($"[Geant4Service] Detector Material: {config.DetectorMaterial} (R={config.DetectorRadiusMm} mm, L={config.DetectorLengthMm} mm)");
            LogReceived?.Invoke($"[Geant4Service] Launching with config: {configJson}");

            using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            bool receivedProgress = false;

            process.OutputDataReceived += (s, e) =>
            {
                if (string.IsNullOrEmpty(e.Data)) return;

                if (e.Data.StartsWith("PROGRESS:"))
                {
                    var parts = e.Data.Split(':');
                    if (parts.Length >= 3 &&
                        double.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out double pct) &&
                        double.TryParse(parts[2], NumberStyles.Any, CultureInfo.InvariantCulture, out double elapsed))
                    {
                        if (warmupDirectory == null)
                        {
                            if (!receivedProgress)
                            {
                                receivedProgress = true;
                                InitializationChanged?.Invoke(false);
                            }
                            ProgressChanged?.Invoke(pct, elapsed);
                        }
                        return;
                    }
                }

                LogReceived?.Invoke(e.Data);
            };

            process.ErrorDataReceived += (s, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                {
                    LogReceived?.Invoke("[STDERR] " + e.Data);
                }
            };

            cancellationToken.ThrowIfCancellationRequested();
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start Geant4 worker process.");
            }

            if (warmupDirectory != null)
            {
                try { process.PriorityClass = ProcessPriorityClass.BelowNormal; }
                catch (InvalidOperationException) { /* Already finished. */ }
                catch (System.ComponentModel.Win32Exception ex) { Debug.WriteLine($"[EngineWarmup] Priority: {ex.Message}"); }
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var registration = cancellationToken.Register(() =>
            {
                try
                {
                    if (!process.HasExited)
                    {
                        // The worker uses threads and launches no child processes.
                        // Avoid enumerating every process on Windows for each Stop.
                        process.Kill();
                    }
                }
                catch { /* Process already exited */ }
            });

            try
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Do not let a foreground request overlap a still-exiting warm-up worker.
                try { if (!process.HasExited) process.Kill(); }
                catch (InvalidOperationException) { /* Cancellation callback already killed it. */ }
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                try { File.Delete(configJson); } catch { }
                throw;
            }

            // Cleanup temp config file
            try { File.Delete(configJson); } catch { }

            if (!string.IsNullOrEmpty(config.SaveEngineStatusPath))
            {
                bool saveExists = File.Exists(config.SaveEngineStatusPath);
                long saveSize = saveExists ? new FileInfo(config.SaveEngineStatusPath).Length : 0;
                string saveDoneMsg = $"[Geant4Service] Engine Status Saved: {(saveExists ? $"YES ({saveSize} bytes)" : "NO (file not found)")} at '{config.SaveEngineStatusPath}'";
                LogReceived?.Invoke(saveDoneMsg);
                System.Diagnostics.Debug.WriteLine(saveDoneMsg);
                Console.WriteLine(saveDoneMsg);
            }

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"Geant4 worker process exited with code {process.ExitCode}");
            }

            if (!File.Exists(outputJson))
            {
                throw new FileNotFoundException($"Expected simulation output file was not found: {outputJson}");
            }

            LogReceived?.Invoke($"[Geant4Service] Deserializing raw spectrum results from: {outputJson}");
            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            };

            SimulationResult simResult;
            await using (var outputStream = File.OpenRead(outputJson))
            {
                simResult = await JsonSerializer.DeserializeAsync<SimulationResult>(outputStream, options, cancellationToken)
                    .ConfigureAwait(false) ?? throw new JsonException("Failed to deserialize simulation JSON output.");
            }

            // Cleanup temp file if generated automatically
            if (config.OutputPath == null)
            {
                try { File.Delete(outputJson); } catch { }
            }

            LogReceived?.Invoke($"[Geant4Service] Simulation complete! Scored {simResult.Metadata.ScoredEvents} events. Applying empirical resolution convolution (a={config.ResolutionCoeffA:G4}, b={config.ResolutionCoeffB:G4}, c={config.ResolutionCoeffC:G4}) in C#...");

            if (simResult.Metadata.AcquisitionClockVersion != 1 || (config.RecordPulses && simResult.Pulses == null))
                throw new InvalidOperationException("The native worker does not support decay-aware acquisition. Rebuild or update g4_worker_nai.");
            cancellationToken.ThrowIfCancellationRequested();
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
            return spectrum;
        }

        private static void ConfigureGeant4Environment(System.Collections.Generic.IDictionary<string, string?> env, EngineEnvironment engine)
        {
            string currentPath = env.ContainsKey("PATH") ? (env["PATH"] ?? string.Empty) : Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            if (!currentPath.Contains(engine.EngineDir, StringComparison.OrdinalIgnoreCase))
            {
                env["PATH"] = $"{engine.EngineDir};{currentPath}";
            }

            string dataDir = engine.DataDir;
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
