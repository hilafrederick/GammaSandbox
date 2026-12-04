using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.Services;

namespace GammaSandbox.ViewModels
{
    public partial class MainViewModel : INotifyPropertyChanged
    {
        private readonly Geant4SimulationService _simulationService;
        private readonly Dispatcher? _uiDispatcher;
        private CancellationTokenSource? _cts;
        private Task _batchCancellationTask = Task.CompletedTask;
        private Task _continuousCancellationTask = Task.CompletedTask;
        private Task _trajectoryCancellationTask = Task.CompletedTask;

        private readonly int _maxProcessors = Environment.ProcessorCount;
        private int _threads;
        private readonly List<CpuThreadOption> _availableThreads;
        public IReadOnlyList<CpuThreadOption> AvailableThreads => _availableThreads;
        private CpuThreadOption? _selectedThreadOption;
        public CpuThreadOption? SelectedThreadOption
        {
            get => _selectedThreadOption;
            set
            {
                if (value != null && SetField(ref _selectedThreadOption, value))
                {
                    if (_threads != value.Threads)
                    {
                        _threads = value.Threads;
                        OnPropertyChanged(nameof(Threads));
                        OnPropertyChanged(nameof(ThreadLoadText));
                        OnPropertyChanged(nameof(AcquisitionSummaryBadge));
                    }
                }
            }
        }
        private long _totalEvents = 100_000;
        private int _channels = 2048;
        private double _maxEnergyKeV = 3000.0;
        private long _seed = 42;

        // Radionuclide Library & Activity Modeling
        private int _selectedNuclideIndex = 1; // Default: Co-60
        private double _activityKBq = 37.0;    // 37 kBq = 1.0 uCi
        private double _coolingTimeMinutes = 0.0;
        private double _liveTimeSeconds = 60.0;
        private double _standoffDistanceMm = 10.0;
        private double _sourceDiskRadiusMm = 2.5;
        private double _sourceXMm = 0.0;
        private double _sourceYMm = 0.0;
        private double _sourceZMm = 0.0;
        private double _sourceTiltThetaDeg = 0.0;
        private double _sourceAzimuthPhiDeg = 0.0;

        // Continuous Real-Time Simulation Mode (Producer-Consumer Stream Pipeline)
        private bool _isContinuousAcquiring = false;
        private bool _isContinuousInitializing = false;
        private CancellationTokenSource? _continuousCts = null;
        private string _selectedPlaybackRate = "1.0x (Real-time)";
        private readonly record struct QueuedBatchItem(McaSpectrum Spectrum, byte[]? EngineStatusBytes);
        private readonly ConcurrentQueue<QueuedBatchItem> _incomingBatchQueue = new();
        private readonly object _continuousSyncLock = new();
        private ActiveBatchDrainingState? _activeDrainingState;
        private long _totalProducedEvents = 0;
        private double _fractionalHitAccumulator = 0.0;
        private Task? _continuousProducerTask;
        private Task? _continuousConsumerTask;

        private class ActiveBatchDrainingState
        {
            public McaSpectrum BatchSpectrum { get; }
            public byte[]? EngineStatusBytes { get; }
            public (int RawChannel, int SmearedChannel)[] Hits { get; }
            public int DrainedHitIndex { get; set; }
            public long PreviousDrainedEvents { get; set; }
            public long PreviousDrainedScoredEvents { get; set; }

            public int[]? PulseHistories { get; }
            public double PacedElapsedSeconds { get; set; }
            public bool IsComplete => PulseHistories != null
                ? PreviousDrainedEvents >= BatchSpectrum.TotalSimulatedHistories
                : DrainedHitIndex >= Hits.Length;

            public ActiveBatchDrainingState(McaSpectrum batch, int baseSeed, long[]? rawOffset = null, byte[]? engineStatusBytes = null,
                CancellationToken cancellationToken = default)
            {
                BatchSpectrum = batch;
                EngineStatusBytes = engineStatusBytes;
                long rawSum = 0;
                for (int ch = 0; ch < batch.RawCounts.Length; ch++) rawSum += batch.RawCounts[ch];
                int totalHits = (int)Math.Min(int.MaxValue, rawSum);
                var hits = new (int RawChannel, int SmearedChannel)[totalHits];

                int n = batch.Channels;
                double[] sigmas = new double[n];
                const double fwhmToSigma = 2.354820045;
                for (int i = 0; i < n; i++)
                {
                    double eKeV = (i + 0.5) * batch.KeVPerChannel;
                    double fwhmKeV = McaSpectrum.CalculateFwhmKeV(eKeV, batch.CoeffA, batch.CoeffB, batch.CoeffC);
                    sigmas[i] = (fwhmKeV / batch.KeVPerChannel) / fwhmToSigma;
                }

                int idx = 0;
                for (int ch = 0; ch < batch.RawCounts.Length; ch++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    long cnt = batch.RawCounts[ch];
                    if (cnt <= 0) continue;
                    double sigmaCh = sigmas[ch];

                    if (sigmaCh < 0.25)
                    {
                        for (long k = 0; k < cnt && idx < totalHits; k++)
                        {
                            hits[idx++] = (ch, ch);
                        }
                        continue;
                    }

                    long offset = (rawOffset != null && ch < rawOffset.Length) ? rawOffset[ch] : 0;
                    var rng = new Random(McaSpectrum.GetChannelSeed(baseSeed, ch));
                    bool hasSpare = false;
                    double spareZ = 0.0;
                    double NextGaussian()
                    {
                        if (hasSpare)
                        {
                            hasSpare = false;
                            return spareZ;
                        }
                        double u1 = Math.Max(1e-14, rng.NextDouble());
                        double u2 = rng.NextDouble();
                        double r = Math.Sqrt(-2.0 * Math.Log(u1));
                        double theta = 2.0 * Math.PI * u2;
                        spareZ = r * Math.Sin(theta);
                        hasSpare = true;
                        return r * Math.Cos(theta);
                    }

                    for (long k = 0; k < offset; k++)
                    {
                        if ((k & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                        NextGaussian();
                    }

                    for (long k = 0; k < cnt && idx < totalHits; k++)
                    {
                        double z = NextGaussian();
                        int smearedCh = (int)Math.Round(ch + sigmaCh * z);
                        if (smearedCh < 0) smearedCh = 0;
                        else if (smearedCh >= n) smearedCh = n - 1;

                        hits[idx++] = (ch, smearedCh);
                    }
                }

                if (idx < totalHits)
                {
                    Array.Resize(ref hits, idx);
                }

                if (batch.Pulses != null)
                {
                    // Reuse the exact per-channel broadening sequence, but display physical
                    // pulses in their original history order rather than shuffling energies.
                    var byChannel = hits.GroupBy(h => h.RawChannel).ToDictionary(g => g.Key, g => new Queue<(int RawChannel, int SmearedChannel)>(g));
                    if (batch.Pulses.Length != hits.Length) throw new InvalidOperationException("Pulse timeline does not match the histogram.");
                    var ordered = new (int RawChannel, int SmearedChannel)[hits.Length];
                    var histories = new int[hits.Length];
                    for (int i = 0; i < ordered.Length; i++)
                    {
                        var pulse = batch.Pulses[i];
                        if (pulse.Length != 2 || pulse[0] < 0 || pulse[0] >= batch.TotalSimulatedHistories ||
                            (i > 0 && pulse[0] <= histories[i - 1]) ||
                            !byChannel.TryGetValue(pulse[1], out var channelHits) || channelHits.Count == 0)
                            throw new InvalidOperationException("Invalid pulse timeline from worker.");
                        ordered[i] = channelHits.Dequeue();
                        histories[i] = pulse[0];
                    }
                    hits = ordered;
                    PulseHistories = histories;
                }
                else
                {
                    // Legacy spectra without an event timeline retain their playback behavior.
                    var shuffleRng = new Random(baseSeed ^ 0x55555555);
                    for (int i = hits.Length - 1; i > 0; i--)
                    {
                        int j = shuffleRng.Next(i + 1);
                        (hits[i], hits[j]) = (hits[j], hits[i]);
                    }
                }

                Hits = hits;
                DrainedHitIndex = 0;
                PreviousDrainedEvents = 0;
            }
        }

        // Run Control (Continue & Invalidation)
        private readonly string _sharedEngineStatusPath = Path.Combine(Path.GetTempPath(), $"g4_engine_status_{Environment.ProcessId}.rndm");
        private byte[]? _lastCommittedEngineStatusBytes = null;
        private bool _isApplyingPreset = false;
        private bool _isApplyingTransaction = false;
        private readonly bool _isWorkingCopy = false;

        internal bool IsApplyingBulkUpdate => _isApplyingPreset || _isApplyingTransaction;

        // Detector Preset & Topologies
        private int _selectedPresetIndex = 0;
        private string _topology = "solid_cylinder";
        private string _detectorMaterial = "G4_SODIUM_IODIDE";
        private double _detectorDensityGcm3 = 3.67;
        private double _detectorRadiusMm = 38.1;
        private double _detectorLengthMm = 76.2;
        private double _reflectorThicknessMm = 0.5;
        private double _casingThicknessMm = 0.8;
        private double _windowThicknessMm = 0.8;
        private string _windowMaterial = "G4_Al";
        private double _lightGuideThicknessMm = 5.0;
        private double _detectorXMm = 0.0;
        private double _detectorYMm = 0.0;
        private double _detectorZMm = 0.0;
        private double _detectorTiltThetaDeg = 0.0;
        private double _detectorAzimuthPhiDeg = 0.0;

        // Well-Type Counter Dimensions
        private double _wellRadiusMm = 8.5;
        private double _wellDepthMm = 39.0;
        private double _wellLinerThicknessMm = 0.5;
        private string _wellLinerMaterial = "G4_Al";

        // Closed-End Coaxial HPGe Dimensions
        private double _coaxialCoreRadiusMm = 5.0;
        private double _coaxialCoreDepthMm = 50.0;
        private double _coaxialOuterDeadLayerMm = 0.7;
        private double _coaxialInnerDeadLayerMm = 0.3;
        private double _coaxialBulletRadiusMm = 8.0;
        private double _coaxialBoreTipRadiusMm = 5.0;
        private double _coaxialContactPinRadiusMm = 1.2;
        private double _coaxialContactPinLengthMm = 20.0;
        private double _coaxialCopperCupThicknessMm = 0.8;
        private double _coaxialCopperCupLengthMm = 105.0;
        private double _coaxialCopperCupBottomMm = 3.0;

        // Scintillator Optical Interface & PMT Dynode Modeling
        private double _opticalWindowThicknessMm = 3.0;
        private string _opticalWindowMaterial = "G4_SILICON_DIOXIDE";
        private bool _enablePmtBackscatter = true;
        private double _pmtLengthMm = 20.0;
        private double _pmtDensityGcm3 = 0.6;

        // Source Placement
        private bool _sourceInWell = false;

        // Volumetric Container & Matrix Modeling
        private int _selectedContainerPresetIndex = 0;
        private string _sourceGeometry = "point_disk";
        private string _matrixMaterial = "G4_WATER";
        private double _matrixDensityGcm3 = 1.0;
        private double _matrixFillHeightMm = 40.0;
        private double _containerWallMm = 1.0;
        private string _containerWallMaterial = "G4_POLYETHYLENE";
        private double _vialOuterRadiusMm = 12.0;
        private double _vialHeightMm = 50.0;
        private double _marinelliOuterRadiusMm = 65.0;
        private double _marinelliTotalHeightMm = 100.0;
        private double _marinelliWellDepthMm = 65.0;
        private double _marinelliAnnularGapMm = 2.0;

        // Physical Source Encapsulation & Generic Calibration Check Source Form Factors
        private int _selectedEncapsulationPresetIndex = 0;
        private bool _encapsulationEnabled = false;
        private string _encapsulationPreset = "bare";
        private bool _encapsulationInverted = false;
        private string _encapsulationBodyMaterial = "G4_PLEXIGLASS";
        private double _encapsulationBodyDiameterMm = 25.4;
        private double _encapsulationBodyThicknessMm = 3.18;
        private double _encapsulationWellDiameterMm = 6.35;
        private double _encapsulationWindowThicknessMm = 0.38;
        private string _encapsulationWindowMaterial = "G4_PLEXIGLASS";
        private string _encapsulationPlugMaterial = "Epoxy";
        private double _encapsulationActiveDiameterMm = 5.0;
        private double _encapsulationActiveThicknessMm = 0.10;
        private string _encapsulationBackingMaterial = "G4_PLEXIGLASS";
        private double _encapsulationBackingThicknessMm = 0.0;

        // Measurement Environment & Shielding Configurations
        private int _selectedEnvironmentPresetIndex = 0; // Default: Bare / Floating
        private string _environmentPresetId = "bare";
        private string _shieldEnclosureMode = "none"; // "none", "lead_castle", "graded_cave"
        private string _surroundingsMode = "open_atmosphere"; // "open_atmosphere", "vacuum_chamber", "counting_room"
        private string _environmentAtmosphere = "air";
        private double _environmentLeadThicknessMm = 0.0;
        private double _environmentTinThicknessMm = 0.0;
        private double _environmentCopperThicknessMm = 0.0;
        private double _environmentCavityRadiusMm = 100.0;
        private double _environmentCavityHeightMm = 350.0;
        private double _environmentTableThicknessMm = 25.0;
        private double _environmentTableWidthMm = 800.0;
        private double _environmentTableHeightMm = 750.0;
        private double _environmentRoomDistanceM = 1.8;
        private double _environmentCeilingHeightM = 3.6;
        private double _environmentWallThicknessMm = 150.0;
        private bool _isGradedShieldEnabled = false;
        private double _rememberedTinThicknessMm = 1.5;
        private double _rememberedCopperThicknessMm = 1.0;
        private bool _isApplyingEnvironmentPreset = false;
        private bool _environmentEdited = false;
        private bool _showShieldEnclosure = true;
        private readonly ObservableCollection<EnvironmentCustomObject> _environmentCustomObjects = new();
        private readonly HashSet<EnvironmentCustomObject> _trackedEnvironmentCustomObjects = new(ReferenceEqualityComparer.Instance);
        private bool _suppressEnvironmentCustomObjectsEvents;
        public ObservableCollection<EnvironmentCustomObject> EnvironmentCustomObjects => _environmentCustomObjects;
        
        // Empirical resolution coefficients: FWHM(E_MeV) = a + b * sqrt(max(0, E + c * E^2))
        private double _coeffA = 0.0;
        private double _coeffB = 0.05599;
        private double _coeffC = 0.289452;

        // Source Emission Modes & Mixtures / Discrete / Continuous
        private SourceEmissionMode _selectedEmissionMode = SourceEmissionMode.RadioactiveDecay;
        private int _selectedCocktailPresetIndex = -1;
        private int _selectedAddNuclideIndex = 0;
        private int _selectedDiscretePresetIndex = 0;
        private double _newLineEnergyKeV = 661.657;
        private double _newLineIntensity = 1.0;
        private string _newLineDescription = "Photopeak";
        private string _discreteLinesTextInput = string.Empty;
        private int _selectedSpectrumPresetIndex = 0;
        private string _spectrumBinsTextInput = string.Empty;

        private bool _isRunning;
        private double _progressValue;
        private string _statusText = "Ready to simulate";
        private string _summaryText = "No simulation run yet. Click 'Run Simulation' to execute.";
        private string _logOutput = string.Empty;

        private McaSpectrum? _currentSpectrum;
        private bool _showBroadenedSpectrum = true;
        private bool _showRawOverlay = false;
        private bool _showRoiWindows = true;
        private bool _showGaussianFits = false;
        private bool _isLogScale = false;
        private bool _showInteractiveMarker = true;
        private bool _showExpectedLines = false;
        private int _markerChannel = -1;
        private double _markerEnergyKeV = 0.0;
        private long _markerCounts = 0;

        // Quantitative MCA ROI Spectrometry & Peak Fitting
        private readonly ObservableCollection<RoiRecord> _rois = new();
        private readonly ObservableCollection<ExpectedEmissionLineItem> _expectedEmissionLines = new();
        private RoiRecord? _selectedRoi;
        private double _roiStartEnergyKeV = 600.0;
        private double _roiEndEnergyKeV = 720.0;
        private int _roiBackgroundWidthChannels = 3;

        // 3D Particle Trajectory Visualization
        private bool _recordTrajectories = false;
        private int _maxRecordedTrajectories = 25;
        private int _historiesToTrace = 25;
        private string _historiesToTraceInput = "25";
        private bool _isTracingTrajectories = false;
        private CancellationTokenSource? _trajectoryCts;
        private readonly ObservableCollection<EventTrajectory> _trajectories = new();
        private EventTrajectory? _selectedTrajectoryEvent;
        private bool _filterInteractingOnly = false;
        private bool _showGammas = true;
        private bool _showElectrons = true;
        private bool _showPositrons = true;
        private bool _showAlphas = true;
        private bool _showHits = true;
        private bool _showSourcePoints = true;
        private string _trajectorySummaryText = "No 3D trajectories recorded.";
        private List<EventTrajectory> _rawTrajectories = new();

        public event PropertyChangedEventHandler? PropertyChanged;
        public event Action<McaSpectrum?>? SpectrumUpdated;
        public event Action? SpectrumDisplayOptionsChanged;
        public event Action? SpectrumThemeChanged;
        public event Action? GeometryChanged;
        public event Action? TrajectoriesChanged;
        public event Action<RoiRecord?>? RoiSelected;
        public event Action? MarkerPositionChanged;

        public IReadOnlyList<NuclideDefinition> Nuclides => RadionuclideLibrary.All;

        public static List<DetectorPreset> Presets => PresetCatalogs.Detectors;

        internal static List<DetectorPreset> CreateDefaultDetectorPresets()
        {
            var presets = CreateLegacyDetectorPresets();
            DetectorLibrary.Expand(presets);
            return presets;
        }

        private static List<DetectorPreset> CreateLegacyDetectorPresets() => new()
        {
            new DetectorPreset
            {
                Name = "3\"×3\" NaI(Tl 0.2 wt%) Scintillator",
                Topology = "solid_cylinder",
                Material = "G4_SODIUM_IODIDE",
                DensityGcm3 = 3.67,
                RadiusMm = 38.1,
                LengthMm = 76.2,
                ReflectorThicknessMm = 0.5,
                CasingThicknessMm = 0.8,
                WindowThicknessMm = 0.8,
                WindowMaterial = "G4_Al",
                LightGuideThicknessMm = 3.0,
                Scintillator = new ScintillatorConfig
                {
                    OpticalWindowThicknessMm = 3.0,
                    OpticalWindowMaterial = "G4_SILICON_DIOXIDE",
                    EnablePmtBackscatter = true,
                    PmtLengthMm = 20.0,
                    PmtDensityGcm3 = 0.6
                },
                CoeffA = 0.0,
                CoeffB = 0.05599,
                CoeffC = 0.289452
            },
            new DetectorPreset
            {
                Name = "2\"×2\" NaI(Tl 0.2 wt%) Scintillator",
                Topology = "solid_cylinder",
                Material = "G4_SODIUM_IODIDE",
                DensityGcm3 = 3.67,
                RadiusMm = 25.4,
                LengthMm = 50.8,
                ReflectorThicknessMm = 0.5,
                CasingThicknessMm = 0.8,
                WindowThicknessMm = 0.8,
                WindowMaterial = "G4_Al",
                LightGuideThicknessMm = 3.0,
                Scintillator = new ScintillatorConfig
                {
                    OpticalWindowThicknessMm = 3.0,
                    OpticalWindowMaterial = "G4_SILICON_DIOXIDE",
                    EnablePmtBackscatter = true,
                    PmtLengthMm = 20.0,
                    PmtDensityGcm3 = 0.6
                },
                CoeffA = 0.0,
                CoeffB = 0.05599,
                CoeffC = 0.289452
            },
            new DetectorPreset
            {
                Name = "3\"×3\" Well-Type NaI(Tl) Counter",
                Topology = "well_type",
                Material = "G4_SODIUM_IODIDE",
                DensityGcm3 = 3.67,
                RadiusMm = 38.1,
                LengthMm = 76.2,
                ReflectorThicknessMm = 0.5,
                CasingThicknessMm = 0.8,
                WindowThicknessMm = 0.8,
                WindowMaterial = "G4_Al",
                LightGuideThicknessMm = 3.0,
                Well = new WellConfig
                {
                    RadiusMm = 8.5,
                    DepthMm = 39.0,
                    LinerThicknessMm = 0.5,
                    LinerMaterial = "G4_Al"
                },
                Scintillator = new ScintillatorConfig
                {
                    OpticalWindowThicknessMm = 3.0,
                    OpticalWindowMaterial = "G4_SILICON_DIOXIDE",
                    EnablePmtBackscatter = true,
                    PmtLengthMm = 20.0,
                    PmtDensityGcm3 = 0.6
                },
                CoeffA = 0.0,
                CoeffB = 0.05599,
                CoeffC = 0.289452
            },
            new DetectorPreset
            {
                Name = "Closed-End Coaxial HPGe (ORTEC GEM)",
                Topology = "coaxial",
                Material = "G4_Ge",
                DensityGcm3 = 5.323,
                RadiusMm = 29.5, // 59.0 mm diameter (Table 1: A)
                LengthMm = 46.6, // Table 1: B
                ReflectorThicknessMm = 0.0,
                CasingThicknessMm = 1.6, // Carbon fiber side wall (Table 1: L)
                WindowThicknessMm = 0.9, // Carbon fiber entrance window (Table 1: I)
                WindowMaterial = "G4_GRAPHITE",
                LightGuideThicknessMm = 0.0,
                Coaxial = new CoaxialConfig
                {
                    CoreRadiusMm = 4.35, // 8.7 mm diameter (Table 1: C)
                    CoreDepthMm = 32.6, // Table 1: D
                    OuterDeadLayerMm = 1.3, // Table 1: M
                    InnerDeadLayerMm = 0.3,
                    BulletRadiusMm = 8.0, // Table 1: J
                    BoreTipRadiusMm = 5.0, // Table 1: E
                    ContactPinRadiusMm = 1.2,
                    ContactPinLengthMm = 32.6, // Contacts rounded inner bore tip
                    CopperCupThicknessMm = 0.8, // Table 1: K
                    CopperCupLengthMm = 105.0, // Table 1: F
                    CopperCupBottomMm = 3.0 // Table 1: N
                },
                CoeffA = 0.000579606,
                CoeffB = 0.00077485,
                CoeffC = 0.814114194
            },
            new DetectorPreset
            {
                Name = "LaBr3(Ce 5.0 wt%) Scintillator",
                Topology = "solid_cylinder",
                Material = "G4_LANTHANUM_BROMIDE",
                DensityGcm3 = 5.08,
                RadiusMm = 25.4,
                LengthMm = 25.4,
                ReflectorThicknessMm = 0.5,
                CasingThicknessMm = 0.8,
                WindowThicknessMm = 0.8,
                WindowMaterial = "G4_Al",
                LightGuideThicknessMm = 3.0,
                Scintillator = new ScintillatorConfig
                {
                    OpticalWindowThicknessMm = 3.0,
                    OpticalWindowMaterial = "G4_SILICON_DIOXIDE",
                    EnablePmtBackscatter = true,
                    PmtLengthMm = 20.0,
                    PmtDensityGcm3 = 0.6
                },
                CoeffA = 0.000249693,
                CoeffB = 0.025531295,
                CoeffC = -0.083813733
            },
            new DetectorPreset
            {
                Name = "BGO (Bi4Ge3O12) Scintillator",
                Topology = "solid_cylinder",
                Material = "G4_BGO",
                DensityGcm3 = 7.13,
                RadiusMm = 25.4,
                LengthMm = 50.8,
                ReflectorThicknessMm = 0.5,
                CasingThicknessMm = 0.8,
                WindowThicknessMm = 0.8,
                WindowMaterial = "G4_Al",
                LightGuideThicknessMm = 3.0,
                Scintillator = new ScintillatorConfig
                {
                    OpticalWindowThicknessMm = 3.0,
                    OpticalWindowMaterial = "G4_SILICON_DIOXIDE",
                    EnablePmtBackscatter = true,
                    PmtLengthMm = 20.0,
                    PmtDensityGcm3 = 0.6
                },
                CoeffA = 3.29456e-7,
                CoeffB = 0.00245,
                CoeffC = 699.73183
            },
            new DetectorPreset
            {
                Name = "2\"×2\" Well-Type NaI(Tl) Counter",
                Topology = "well_type",
                Material = "G4_SODIUM_IODIDE",
                DensityGcm3 = 3.67,
                RadiusMm = 25.4,
                LengthMm = 50.8,
                ReflectorThicknessMm = 0.5,
                CasingThicknessMm = 0.8,
                WindowThicknessMm = 0.8,
                WindowMaterial = "G4_Al",
                LightGuideThicknessMm = 3.0,
                Well = new WellConfig
                {
                    RadiusMm = 8.0,
                    DepthMm = 35.0,
                    LinerThicknessMm = 0.5,
                    LinerMaterial = "G4_Al"
                },
                Scintillator = new ScintillatorConfig
                {
                    OpticalWindowThicknessMm = 3.0,
                    OpticalWindowMaterial = "G4_SILICON_DIOXIDE",
                    EnablePmtBackscatter = true,
                    PmtLengthMm = 20.0,
                    PmtDensityGcm3 = 0.6
                },
                CoeffA = 0.0,
                CoeffB = 0.05599,
                CoeffC = 0.289452
            },
            new DetectorPreset
            {
                Name = "HPGe Well Detector (65×70 mm)",
                Topology = "well_type",
                Material = "G4_Ge",
                DensityGcm3 = 5.323,
                RadiusMm = 32.5,
                LengthMm = 70.0,
                ReflectorThicknessMm = 0.0,
                CasingThicknessMm = 0.8,
                WindowThicknessMm = 0.5,
                WindowMaterial = "G4_Be",
                LightGuideThicknessMm = 0.0,
                Well = new WellConfig
                {
                    RadiusMm = 8.0,
                    DepthMm = 40.0,
                    LinerThicknessMm = 0.5,
                    LinerMaterial = "G4_Al"
                },
                CoeffA = 0.000579606,
                CoeffB = 0.00077485,
                CoeffC = 0.814114194
            },
            new DetectorPreset
            {
                Name = "CeBr3 (Cerium Bromide) Scintillator",
                Topology = "solid_cylinder",
                Material = "G4_CERIUM_BROMIDE",
                DensityGcm3 = 5.10,
                RadiusMm = 25.4,
                LengthMm = 50.8,
                ReflectorThicknessMm = 0.5,
                CasingThicknessMm = 0.8,
                WindowThicknessMm = 0.8,
                WindowMaterial = "G4_Al",
                LightGuideThicknessMm = 3.0,
                Scintillator = new ScintillatorConfig
                {
                    OpticalWindowThicknessMm = 3.0,
                    OpticalWindowMaterial = "G4_SILICON_DIOXIDE",
                    EnablePmtBackscatter = true,
                    PmtLengthMm = 20.0,
                    PmtDensityGcm3 = 0.6
                },
                CoeffA = 0.0002,
                CoeffB = 0.032,
                CoeffC = 0.05
            }
        };

        public IReadOnlyList<DetectorPreset> DetectorPresets => Presets;

        public MainViewModel() : this(isWorkingCopy: false)
        {
        }

        public MainViewModel(bool isWorkingCopy)
        {
            _rois.CollectionChanged += (_, _) => OnPropertyChanged(nameof(RoiSummaryBadge));
            _isWorkingCopy = isWorkingCopy;
            // UI-owned view models publish spectrum and collection changes on that dispatcher.
            // Standalone/headless acquisition callers do not need a dispatcher pump.
            _uiDispatcher = Avalonia.Application.Current != null && Dispatcher.UIThread.CheckAccess()
                ? Dispatcher.UIThread : null;
            InitializeAcquisitionSettingsLock();
            int defaultThreads = Math.Clamp((int)Math.Floor(_maxProcessors * 0.80), 1, _maxProcessors);
            var threadOptions = new List<CpuThreadOption>();
            for (int t = 1; t <= _maxProcessors; t++)
            {
                int pct = (int)Math.Round((double)t / _maxProcessors * 100.0);
                bool isMax = (t == _maxProcessors && _maxProcessors > 1);

                string badgeText;
                string badgeBg;
                string badgeBorder;
                string badgeFg;
                string toolTip;

                if (isMax)
                {
                    // 100% Core Saturation (Red Warning)
                    badgeText = "100% ⚠";
                    badgeBg = "#FEF2F2";
                    badgeBorder = "#FECACA";
                    badgeFg = "#DC2626";
                    toolTip = $"⚠ {t} of {_maxProcessors} CPU threads (100% Core Saturation)\n" +
                              $"Full core saturation. Using all CPU threads may cause UI rendering, mouse events, " +
                              $"and background tasks to stutter or lag due to zero free logical cores.";
                }
                else if (pct >= 86)
                {
                    // 86% - 99% Heavy CPU Load (Amber)
                    badgeText = $"{pct}%";
                    badgeBg = "#FFFBEB";
                    badgeBorder = "#FDE68A";
                    badgeFg = "#D97706";
                    toolTip = $"{t} of {_maxProcessors} CPU threads ({pct}% CPU load - Heavy Load)";
                }
                else if (pct >= 56)
                {
                    // 56% - 85% High Performance (Green)
                    badgeText = $"{pct}%";
                    badgeBg = "#ECFDF5";
                    badgeBorder = "#A7F3D0";
                    badgeFg = "#059669";
                    toolTip = $"{t} of {_maxProcessors} CPU threads ({pct}% CPU load - High Simulation Throughput)";
                }
                else if (pct >= 26)
                {
                    // 26% - 55% Moderate Load (Light Blue)
                    badgeText = $"{pct}%";
                    badgeBg = "#F0F9FF";
                    badgeBorder = "#BAE6FD";
                    badgeFg = "#0284C7";
                    toolTip = $"{t} of {_maxProcessors} CPU threads ({pct}% CPU load - Moderate Load)";
                }
                else
                {
                    // <= 25% Low Load (Pale White / Light Gray)
                    badgeText = $"{pct}%";
                    badgeBg = "#F8FAFC";
                    badgeBorder = "#E2E8F0";
                    badgeFg = "#64748B";
                    toolTip = $"{t} of {_maxProcessors} CPU threads ({pct}% CPU load - Low Load)";
                }

                threadOptions.Add(new CpuThreadOption
                {
                    Threads = t,
                    MaxProcessors = _maxProcessors,
                    Percent = pct,
                    IsRecommended = false,
                    IsMaxLoad = isMax,
                    BadgeText = badgeText,
                    BadgeBackground = badgeBg,
                    BadgeBorder = badgeBorder,
                    BadgeForeground = badgeFg,
                    ToolTipText = toolTip
                });
            }

            _availableThreads = threadOptions;
            _threads = defaultThreads;
            _selectedThreadOption = _availableThreads.FirstOrDefault(t => t.Threads == defaultThreads) ?? _availableThreads.Last();

            _simulationService = new Geant4SimulationService();
            if (!isWorkingCopy)
            {
                _simulationService.ProgressChanged += OnProgressChanged;
            _simulationService.InitializationChanged += OnEngineInitializationChanged;
            _simulationService.WarmupStatusChanged += OnWarmupStatusChanged;
            _simulationService.LogReceived += OnLogReceived;
            }

            InitializeCustomMaterials();
            InitializeEnvironmentCustomObjects();
            GeometryChanged += InvalidateGeometryWarningCache;
            ApplyPreset(0);
            ApplyContainerPreset(0);
            _selectedEncapsulationPresetIndex = EncapsulationPresets.ToList().FindIndex(p => p.Id == "bare");
            // Keep the historical unencapsulated startup values until a preset is selected.
            ApplyEnvironmentPresetSelection(EnvironmentPresetLibrary.ResolvePresetIndex("bare"));
            SyncActiveNuclides();
            if (DiscreteLinePresets.Count > 0) ApplyDiscreteLinesPreset(DiscreteLinePresets[0]);
            if (SpectrumBinPresets.Count > 0) ApplySpectrumBinPreset(SpectrumBinPresets[0]);

            // Restore MaxEnergyKeV for the default active mode (RadioactiveDecay: Cs-137 = 1000 keV)
            if (SelectedEmissionMode == SourceEmissionMode.RadioactiveDecay)
            {
                MaxEnergyKeV = SelectedNuclide.DefaultMaxEnergyKeV;
            }
            UpdateRoiSeedingForCurrentMode();
            RefreshExpectedEmissionLines();
            _colorSettings.PropertyChanged += OnColorSettingsPropertyChanged;
            _spectrumColors.PropertyChanged += OnSpectrumColorsPropertyChanged;
            if (!isWorkingCopy)
            {
                ApplyAppAppearance();
                foreach (var diagnostic in PresetCatalogs.Diagnostics)
                    AppendLog($"[PresetCatalogs] {diagnostic}");
            }
        }

        public int MaxProcessors => _maxProcessors;

        public int Threads
        {
            get => _threads;
            set
            {
                int clamped = Math.Clamp(value, 1, Math.Max(1, _maxProcessors));
                if (SetField(ref _threads, clamped))
                {
                    var opt = _availableThreads.FirstOrDefault(t => t.Threads == clamped);
                    if (opt != null && _selectedThreadOption != opt)
                    {
                        _selectedThreadOption = opt;
                        OnPropertyChanged(nameof(SelectedThreadOption));
                    }
                    OnPropertyChanged(nameof(ThreadLoadText));
                    OnPropertyChanged(nameof(AcquisitionSummaryBadge));
                }
            }
        }

        public string ThreadLoadText
        {
            get
            {
                int pct = (int)Math.Round((double)_threads / _maxProcessors * 100.0);
                if (_threads == _maxProcessors && _maxProcessors > 1)
                {
                    return $"CPU Threads: {_threads} / {_maxProcessors} ({pct}% load - ⚠ High CPU Saturation)";
                }
                return $"CPU Threads: {_threads} / {_maxProcessors} ({pct}% load)";
            }
        }

        public int SelectedPresetIndex
        {
            get => _selectedPresetIndex;
            set
            {
                if (!CanEditParameters) return;
                if(value==_selectedPresetIndex && _detectorEdited) { ApplyPreset(value); return; }
                if (SetField(ref _selectedPresetIndex, value))
                {
                    ApplyPreset(value);
                    NotifyDetectorBrowser();
                    OnPropertyChanged(nameof(IsCustomPreset));
                    OnPropertyChanged(nameof(DetectorSummaryBadge));
                    if (IsCustomPreset)
                    {
                        IsDetectorExpanded = true;
                    }
                }
            }
        }

        public bool IsCustomPreset => _selectedPresetIndex >= 0 && _selectedPresetIndex < Presets.Count && Presets[_selectedPresetIndex].IsCustom;

        // Left Setup Accordion Expansion States & Summary Header Badges
        private bool _isDetectorExpanded = false;
        private bool _isSourceExpanded = true;
        private bool _isSampleExpanded = false;
        private bool _isShieldingExpanded = false;
        private bool _isMcaExpanded = false;
        private bool _isAcquisitionExpanded = false;

        public bool IsDetectorExpanded
        {
            get => _isDetectorExpanded;
            set => SetField(ref _isDetectorExpanded, value);
        }

        public bool IsSourceExpanded
        {
            get => _isSourceExpanded;
            set => SetField(ref _isSourceExpanded, value);
        }

        public bool IsSampleExpanded
        {
            get => _isSampleExpanded;
            set => SetField(ref _isSampleExpanded, value);
        }

        public bool IsShieldingExpanded
        {
            get => _isShieldingExpanded;
            set => SetField(ref _isShieldingExpanded, value);
        }

        public bool IsMcaExpanded
        {
            get => _isMcaExpanded;
            set => SetField(ref _isMcaExpanded, value);
        }

        public bool IsAcquisitionExpanded
        {
            get => _isAcquisitionExpanded;
            set => SetField(ref _isAcquisitionExpanded, value);
        }

        public string AcquisitionSummaryBadge => $"{TotalEvents:N0} evts • {Threads}T";
        public string DetectorSummaryBadge => _detectorEdited ? $"Custom ({DetectorMaterial})" : BrowserDetectorPreset?.Name ?? "Custom detector";

        public string SourceSummaryBadge
        {
            get
            {
                if (SelectedEmissionMode == SourceEmissionMode.RadioactiveDecay)
                {
                    var enabled = ActiveNuclides.Where(n => n.IsEnabled).ToList();
                    if (enabled.Count == 1)
                    {
                        var n = enabled[0];
                        return $"{n.Nuclide.Name} ({n.CurrentActivityKBq:N0} kBq)";
                    }
                    if (enabled.Count > 1)
                    {
                        double total = enabled.Sum(n => n.CurrentActivityKBq);
                        return $"{enabled.Count} Nuclides ({total:N0} kBq)";
                    }
                    return ActiveNuclides.Count == 0 ? "No nuclides" : "0 enabled nuclides";
                }
                else if (SelectedEmissionMode == SourceEmissionMode.DiscreteLines)
                {
                    return $"Discrete {DiscreteLines.Count} Line{(DiscreteLines.Count == 1 ? "" : "s")}";
                }
                else // HistogramSpectrum
                {
                    return $"Continuous ({SpectrumBins.Count} Bins)";
                }
            }
        }

        public string ContainerSummaryBadge
        {
            get
            {
                if (_selectedContainerPresetIndex >= 0 && _selectedContainerPresetIndex < ContainerPresets.Count)
                {
                    var p = ContainerPresets[_selectedContainerPresetIndex];
                    if (p.Id == "point_disk" || p.Name.StartsWith("Point")) return "Point/Disk";
                    if (p.Id.Contains("marinelli") || p.Name.Contains("Marinelli"))
                    {
                        if (p.Id.Contains("soil")) return "500 mL Marinelli (Soil)";
                        if (p.IsCustom) return "Custom Marinelli";
                        return "500 mL Marinelli";
                    }
                    if (p.Id.Contains("vial_20ml") || p.Name.Contains("20 mL")) return "20 mL Vial";
                    if (p.Id.Contains("tube_50ml") || p.Name.Contains("50 mL")) return "50 mL Tube";
                    if (p.Id.Contains("filter") || p.Name.Contains("Filter")) return "Filter Disk";
                    if (p.IsCustom) return "Custom Container";
                    return p.Name.Split('(')[0].Trim();
                }
                return IsPointDisk ? "Point/Disk" : (IsMarinelli ? "Marinelli" : "Cylinder Vial");
            }
        }

        public string ShieldingSummaryBadge
        {
            get
            {
                if (SelectedEnvironmentPreset.Template != null)
                    return SelectedEnvironmentPreset.Name;

                string shieldPart;
                if (IsShieldEnclosure)
                {
                    shieldPart = HasLinerLayers ? "Pb/Sn/Cu Cave" : $"Lead Castle ({_environmentLeadThicknessMm:F0}mm)";
                }
                else
                {
                    shieldPart = IsVacuumAtmosphere ? "Bare (Ideal Vacuum)" : "Bare";
                }

                if (IsCountingRoom)
                {
                    return IsShieldEnclosure ? $"{shieldPart} + Room" : "Counting Room";
                }
                return shieldPart;
            }
        }

        public string EnvironmentBadgeText => ShieldingSummaryBadge;

        public string McaSummaryBadge => DetectorMaterial=="GS_PVT" ? $"Response broadening {ResolutionPct662:F1}% @ 662 keV" : $"FWHM {ResolutionPct662:F1}% @ 662 keV";

        public IReadOnlyList<string> AvailableTopologies { get; } = new[]
        {
            "solid_cylinder",
            "well_type",
            "coaxial"
        };

        public IReadOnlyList<string> AvailableDetectorMaterials => DetectorLibrary.Materials.Keys.ToArray();

        public IReadOnlyList<string> AvailableWindowMaterials { get; } = new[]
        {
            "G4_Al",
            "G4_Be",
            "G4_GRAPHITE"
        };

        public IReadOnlyList<string> AvailableWellLinerMaterials { get; } = new[]
        {
            "G4_Al",
            "G4_POLYETHYLENE",
            "G4_Be"
        };

        public string Topology
        {
            get => _topology;
            set
            {
                if (SetField(ref _topology, value))
                {
                    if (value == "well_type")
                    {
                        if (!IsMarinelli)
                            SourceInWell = true;
                    }
                    else
                    {
                        SourceInWell = false;
                    }

                    OnPropertyChanged(nameof(IsSolidCylinder));
                    OnPropertyChanged(nameof(IsWellType));
                    OnPropertyChanged(nameof(IsCoaxial));
                    OnPropertyChanged(nameof(IsScintillator));
                    OnPropertyChanged(nameof(ShowScintillatorOpticalControls));
                    OnPropertyChanged(nameof(ShowInactiveDeadLayers));
                    OnPropertyChanged(nameof(CanBeInWell));
                    OnPropertyChanged(nameof(IsVialExceedingWell));
                    OnPropertyChanged(nameof(VialWellWarningNote));
                    OnPropertyChanged(nameof(StandoffLabelText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public bool IsSolidCylinder => _topology == "solid_cylinder";
        public bool IsWellType => _topology == "well_type";
        public bool IsCoaxial => _topology == "coaxial";
        public bool IsScintillator => CurrentDetectorMaterialInfo?.Scintillator == true;
        public bool ShowScintillatorOpticalControls => IsScintillator && !IsCoaxial && !IsRectangular;
        public bool ShowInactiveDeadLayers => !IsCoaxial && !IsScintillator;
        public bool CanBeInWell => IsWellType && !IsMarinelli;
        public bool IsVialExceedingWell => IsWellType && IsVial && (VialOuterRadiusMm >= WellRadiusMm);
        public string VialWellWarningNote => string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "Note: Vial diameter (⌀ {0:0.##} mm) exceeds well opening (⌀ {1:0.##} mm); well insertion auto-scales or places sample at well entrance.",
            VialDiameterMm,
            WellRadiusMm * 2.0);
        public string StandoffLabelText => (SourceInWell && IsWellType) ? "Well Floor Clearance (mm)" : "Axial Standoff Z (mm)";

        public double WellRadiusMm
        {
            get => _wellRadiusMm;
            set
            {
                if (SetField(ref _wellRadiusMm, value))
                {
                    OnPropertyChanged(nameof(IsVialExceedingWell));
                    OnPropertyChanged(nameof(VialWellWarningNote));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double WellDepthMm
        {
            get => _wellDepthMm;
            set
            {
                if (SetField(ref _wellDepthMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double WellLinerThicknessMm
        {
            get => _wellLinerThicknessMm;
            set
            {
                if (SetField(ref _wellLinerThicknessMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public string WellLinerMaterial
        {
            get => _wellLinerMaterial;
            set
            {
                if (SetField(ref _wellLinerMaterial, value))
                {
                    OnPropertyChanged(nameof(SelectedWellLinerMaterialItem));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double CoaxialCoreRadiusMm
        {
            get => _coaxialCoreRadiusMm;
            set
            {
                if (SetField(ref _coaxialCoreRadiusMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double CoaxialCoreDepthMm
        {
            get => _coaxialCoreDepthMm;
            set
            {
                if (SetField(ref _coaxialCoreDepthMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double CoaxialOuterDeadLayerMm
        {
            get => _coaxialOuterDeadLayerMm;
            set
            {
                if (SetField(ref _coaxialOuterDeadLayerMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double CoaxialInnerDeadLayerMm
        {
            get => _coaxialInnerDeadLayerMm;
            set
            {
                if (SetField(ref _coaxialInnerDeadLayerMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double CoaxialBulletRadiusMm
        {
            get => _coaxialBulletRadiusMm;
            set
            {
                if (SetField(ref _coaxialBulletRadiusMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double CoaxialBoreTipRadiusMm
        {
            get => _coaxialBoreTipRadiusMm;
            set
            {
                if (SetField(ref _coaxialBoreTipRadiusMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double CoaxialContactPinRadiusMm
        {
            get => _coaxialContactPinRadiusMm;
            set
            {
                if (SetField(ref _coaxialContactPinRadiusMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double CoaxialContactPinLengthMm
        {
            get => _coaxialContactPinLengthMm;
            set
            {
                if (SetField(ref _coaxialContactPinLengthMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double CoaxialCopperCupThicknessMm
        {
            get => _coaxialCopperCupThicknessMm;
            set { if (SetField(ref _coaxialCopperCupThicknessMm, value)) DetectorGeometryEdited(); }
        }

        public double CoaxialCopperCupLengthMm
        {
            get => _coaxialCopperCupLengthMm;
            set { if (SetField(ref _coaxialCopperCupLengthMm, value)) DetectorGeometryEdited(); }
        }

        public double CoaxialCopperCupBottomMm
        {
            get => _coaxialCopperCupBottomMm;
            set { if (SetField(ref _coaxialCopperCupBottomMm, value)) DetectorGeometryEdited(); }
        }

        public bool SourceInWell
        {
            get => _sourceInWell;
            set
            {
                if (SetField(ref _sourceInWell, value))
                {
                    OnPropertyChanged(nameof(StandoffLabelText));
                    OnPropertyChanged(nameof(IsVialExceedingWell));
                    OnPropertyChanged(nameof(VialWellWarningNote));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public string DetectorMaterial
        {
            get => _detectorMaterial;
            set
            {
                if (SetField(ref _detectorMaterial, value))
                {
                    OnPropertyChanged(nameof(IsScintillator));
                    OnPropertyChanged(nameof(ShowScintillatorOpticalControls));
                    OnPropertyChanged(nameof(ShowInactiveDeadLayers));
                    OnPropertyChanged(nameof(DetectorSummaryBadge));
                    OnPropertyChanged(nameof(SelectedDetectorMaterialItem));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double DetectorDensityGcm3
        {
            get => _detectorDensityGcm3;
            set
            {
                if (SetField(ref _detectorDensityGcm3, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double DetectorRadiusMm
        {
            get => _detectorRadiusMm;
            set
            {
                if (SetField(ref _detectorRadiusMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double DetectorLengthMm
        {
            get => _detectorLengthMm;
            set
            {
                if (SetField(ref _detectorLengthMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double ReflectorThicknessMm
        {
            get => _reflectorThicknessMm;
            set
            {
                if (SetField(ref _reflectorThicknessMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double CasingThicknessMm
        {
            get => _casingThicknessMm;
            set
            {
                if (SetField(ref _casingThicknessMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double WindowThicknessMm
        {
            get => _windowThicknessMm;
            set
            {
                if (SetField(ref _windowThicknessMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public string WindowMaterial
        {
            get => _windowMaterial;
            set
            {
                if (SetField(ref _windowMaterial, value))
                {
                    OnPropertyChanged(nameof(SelectedWindowMaterialItem));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double OpticalWindowThicknessMm
        {
            get => _opticalWindowThicknessMm;
            set
            {
                if (SetField(ref _opticalWindowThicknessMm, value))
                {
                    _lightGuideThicknessMm = value;
                    OnPropertyChanged(nameof(LightGuideThicknessMm));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double LightGuideThicknessMm
        {
            get => _opticalWindowThicknessMm;
            set => OpticalWindowThicknessMm = value;
        }

        public string OpticalWindowMaterial
        {
            get => _opticalWindowMaterial;
            set
            {
                if (SetField(ref _opticalWindowMaterial, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public bool EnablePmtBackscatter
        {
            get => _enablePmtBackscatter;
            set
            {
                if (SetField(ref _enablePmtBackscatter, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double PmtLengthMm
        {
            get => _pmtLengthMm;
            set
            {
                if (SetField(ref _pmtLengthMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double PmtDensityGcm3
        {
            get => _pmtDensityGcm3;
            set
            {
                if (SetField(ref _pmtDensityGcm3, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double DetectorXMm
        {
            get => _detectorXMm;
            set
            {
                if (SetField(ref _detectorXMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double DetectorYMm
        {
            get => _detectorYMm;
            set
            {
                if (SetField(ref _detectorYMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double DetectorZMm
        {
            get => _detectorZMm;
            set
            {
                if (SetField(ref _detectorZMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double DetectorTiltThetaDeg
        {
            get => _detectorTiltThetaDeg;
            set
            {
                if (SetField(ref _detectorTiltThetaDeg, value))
                {
                    OnEnvironmentDimensionChanged();
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double DetectorAzimuthPhiDeg
        {
            get => _detectorAzimuthPhiDeg;
            set
            {
                if (SetField(ref _detectorAzimuthPhiDeg, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double DetectorThetaDeg
        {
            get => DetectorTiltThetaDeg;
            set => DetectorTiltThetaDeg = value;
        }

        public double DetectorPhiDeg
        {
            get => DetectorAzimuthPhiDeg;
            set => DetectorAzimuthPhiDeg = value;
        }

        public double CoeffA
        {
            get => _coeffA;
            set
            {
                if (SetField(ref _coeffA, value))
                {
                    OnResolutionCoefficientsChanged();
                }
            }
        }

        public double CoeffB
        {
            get => _coeffB;
            set
            {
                if (SetField(ref _coeffB, value))
                {
                    OnResolutionCoefficientsChanged();
                }
            }
        }

        public double CoeffC
        {
            get => _coeffC;
            set
            {
                if (SetField(ref _coeffC, value))
                {
                    OnResolutionCoefficientsChanged();
                }
            }
        }

        public double FwhmKeV662 => McaSpectrum.CalculateFwhmKeV(661.657, _coeffA, _coeffB, _coeffC);
        public double ResolutionPct662 => McaSpectrum.CalculateResolutionPct(661.657, _coeffA, _coeffB, _coeffC);

        public string ResolutionReadoutText => $"FWHM @ 662 keV: {FwhmKeV662:F2} keV ({ResolutionPct662:F2}%)";
        public string ResolutionFormulaText => $"FWHM(E) = {_coeffA:G4} + {_coeffB:G4}√(E + {_coeffC:G4}·E²)";

        public void DeleteSharedEngineStatus()
        {
            if (_isWorkingCopy) return;
            _lastCommittedEngineStatusBytes = null;
            _simulationService.SetCommittedPrngB64(null);
            try
            {
                if (File.Exists(_sharedEngineStatusPath))
                {
                    File.Delete(_sharedEngineStatusPath);
                }
                if (File.Exists(_sharedEngineStatusPath + ".physics.json")) File.Delete(_sharedEngineStatusPath + ".physics.json");
                if (File.Exists(_sharedEngineStatusPath + ".source.json")) File.Delete(_sharedEngineStatusPath + ".source.json");
            }
            catch { }
        }

        public void DeleteDiscreteEngineStatus() => DeleteSharedEngineStatus();

        private void RestoreCommittedEngineStatus(byte[]? statusBytes)
        {
            _simulationService.SetCommittedPrngB64(statusBytes == null ? null : Convert.ToBase64String(statusBytes));
        }

        private void InvalidateDetectorSpectrum()
        {
            if (_isWorkingCopy || _isApplyingTransaction) return;
            DeleteSharedEngineStatus();
            if (_currentSpectrum != null && !_isApplyingPreset)
            {
                ClearSpectrum();
            }

            if (_rawTrajectories.Count > 0 && !_isApplyingPreset)
            {
                ClearTrajectories();
            }
        }

        private void OnResolutionCoefficientsChanged()
        {
            OnPropertyChanged(nameof(ResolutionReferenceRangeText));
            OnPropertyChanged(nameof(ResolutionValidationMessage));
            OnPropertyChanged(nameof(FwhmKeV662));
            OnPropertyChanged(nameof(ResolutionPct662));
            OnPropertyChanged(nameof(ResolutionReadoutText));
            OnPropertyChanged(nameof(ResolutionFormulaText));
            OnPropertyChanged(nameof(McaSummaryBadge));

            // Real-time re-convolution on existing spectrum without Geant4
            if (_currentSpectrum != null && !ResolutionValidationMessage.StartsWith("Invalid response:", StringComparison.Ordinal))
            {
                _currentSpectrum.ApplyResolutionBroadening(_coeffA, _coeffB, _coeffC);
                if(_currentSpectrum.Metadata.DetectorConfiguration is { } detector)
                {
                    detector.ResolutionCoeffA=_coeffA; detector.ResolutionCoeffB=_coeffB; detector.ResolutionCoeffC=_coeffC;
                    detector.ResolutionMinKeV=ResolutionMinKeV; detector.ResolutionMaxKeV=ResolutionMaxKeV;
                    detector.DetectorPresetId=SelectedDetectorPresetId;
                }
                RefreshRois();
                SpectrumDisplayOptionsChanged?.Invoke();
            }
        }

        public void ApplyPreset(int index)
        {
            if (!CanEditParameters) return;
            if (index < 0 || index >= Presets.Count) return;
            _selectedPresetIndex = index;
            var p = Presets[index];
            _isApplyingPreset = true;
            try
            {
                ApplyLibraryFields(p);
                Topology = p.Topology;
                DetectorMaterial = p.Material;
                DetectorDensityGcm3 = p.DensityGcm3;
                DetectorRadiusMm = p.RadiusMm;
                DetectorLengthMm = p.LengthMm;
                ReflectorThicknessMm = p.ReflectorThicknessMm;
                CasingThicknessMm = p.CasingThicknessMm;
                WindowThicknessMm = p.WindowThicknessMm;
                WindowMaterial = p.WindowMaterial;
                LightGuideThicknessMm = p.LightGuideThicknessMm;
                OpticalWindowThicknessMm = p.Scintillator.OpticalWindowThicknessMm > 0.001 ? p.Scintillator.OpticalWindowThicknessMm : p.LightGuideThicknessMm;
                OpticalWindowMaterial = p.Scintillator.OpticalWindowMaterial ?? "G4_SILICON_DIOXIDE";
                EnablePmtBackscatter = p.Scintillator.EnablePmtBackscatter;
                PmtLengthMm = p.Scintillator.PmtLengthMm;
                PmtDensityGcm3 = p.Scintillator.PmtDensityGcm3;

                if (p.Topology == "well_type")
                {
                    WellRadiusMm = p.Well.RadiusMm;
                    WellDepthMm = p.Well.DepthMm;
                    WellLinerThicknessMm = p.Well.LinerThicknessMm;
                    WellLinerMaterial = p.Well.LinerMaterial;
                    SourceInWell = !IsMarinelli;
                    if (_standoffDistanceMm > p.Well.DepthMm - 5.0)
                    {
                        StandoffDistanceMm = 2.0;
                    }
                }
                else
                {
                    SourceInWell = false;
                }

                if (p.Topology == "coaxial")
                {
                    CoaxialCoreRadiusMm = p.Coaxial.CoreRadiusMm;
                    CoaxialCoreDepthMm = p.Coaxial.CoreDepthMm;
                    CoaxialOuterDeadLayerMm = p.Coaxial.OuterDeadLayerMm;
                    CoaxialInnerDeadLayerMm = p.Coaxial.InnerDeadLayerMm;
                    CoaxialBulletRadiusMm = p.Coaxial.BulletRadiusMm;
                    CoaxialBoreTipRadiusMm = p.Coaxial.BoreTipRadiusMm;
                    CoaxialContactPinRadiusMm = p.Coaxial.ContactPinRadiusMm;
                    CoaxialContactPinLengthMm = p.Coaxial.ContactPinLengthMm;
                }

                _coeffA = p.CoeffA;
                _coeffB = p.CoeffB;
                _coeffC = p.CoeffC;
                OnPropertyChanged(nameof(CoeffA));
                OnPropertyChanged(nameof(CoeffB));
                OnPropertyChanged(nameof(CoeffC));
                OnResolutionCoefficientsChanged();
                OnPropertyChanged(nameof(DetectorSummaryBadge));
                OnPropertyChanged(nameof(ShowScintillatorOpticalControls));
                OnPropertyChanged(nameof(ShowInactiveDeadLayers));
                if (p.IsCustom)
                {
                    IsDetectorExpanded = true;
                }
            }
            finally
            {
                _isApplyingPreset = false;
            }

            GeometryChanged?.Invoke();
            OnPropertyChanged(nameof(SelectedPresetIndex));
            OnPropertyChanged(nameof(DetectorTechnicalSummary));
            OnPropertyChanged(nameof(ResolutionValidationMessage));

            NotifyDetectorBrowser();
            InvalidateDetectorSpectrum();
        }

        // Volumetric Container & Matrix Properties
        public IReadOnlyList<ContainerPreset> ContainerPresets => ContainerPresetLibrary.Presets.Where(p => p.Geometry == SourceGeometry).ToList();

        public int SelectedContainerPresetIndex
        {
            get => _selectedContainerPresetIndex;
            set
            {
                if (SetField(ref _selectedContainerPresetIndex, value))
                {
                    ApplyContainerPreset(value);
                    OnPropertyChanged(nameof(IsCustomContainerPreset));
                    OnPropertyChanged(nameof(IsCustomContainer));
                    OnPropertyChanged(nameof(ContainerSummaryBadge));
                }
            }
        }

        public bool IsCustomContainerPreset => _selectedContainerPresetIndex >= 0 &&
                                               _selectedContainerPresetIndex < ContainerPresets.Count &&
                                               ContainerPresets[_selectedContainerPresetIndex].IsCustom;

        public bool IsCustomContainer => IsCustomContainerPreset;

        public IReadOnlyList<string> SourceGeometries { get; } = new[]
        {
            "Point / Check Disk",
            "Cylindrical Vial",
            "Marinelli Beaker"
        };

        public int SelectedSourceGeometryIndex
        {
            get => _sourceGeometry switch
            {
                "cylinder_vial" => 1,
                "marinelli" => 2,
                _ => 0
            };
            set
            {
                string geo = value switch
                {
                    1 => "cylinder_vial",
                    2 => "marinelli",
                    _ => "point_disk"
                };
                if (_sourceGeometry != geo)
                {
                    SourceGeometry = geo;
                    OnPropertyChanged(nameof(SelectedSourceGeometryIndex));
                }
            }
        }

        public string SourceGeometry
        {
            get => _sourceGeometry;
            set
            {
                if (SetField(ref _sourceGeometry, value))
                {
                    if (IsMarinelli)
                    {
                        SourceInWell = false;
                    }
                    _selectedContainerPresetIndex = -1;
                    OnPropertyChanged(nameof(ContainerPresets));
                    SelectedContainerPresetIndex = 0;
                    OnPropertyChanged(nameof(SelectedSourceGeometryIndex));
                    OnPropertyChanged(nameof(IsPointDisk));
                    OnPropertyChanged(nameof(IsVial));
                    OnPropertyChanged(nameof(IsMarinelli));
                    OnPropertyChanged(nameof(IsCylinderContainer));
                    OnPropertyChanged(nameof(IsMarinelliContainer));
                    OnPropertyChanged(nameof(CanBeInWell));
                    OnPropertyChanged(nameof(IsVialExceedingWell));
                    OnPropertyChanged(nameof(VialWellWarningNote));
                    OnPropertyChanged(nameof(SampleVolumeMl));
                    OnPropertyChanged(nameof(SampleMassGrams));
                    OnPropertyChanged(nameof(ContainerInfoText));
                    OnPropertyChanged(nameof(VialDiameterMm));
                    OnPropertyChanged(nameof(VialFillVolumeMl));
                    OnPropertyChanged(nameof(MarinelliVolumeMl));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public bool IsPointDisk => _sourceGeometry == "point_disk";
        public bool IsVial => _sourceGeometry == "cylinder_vial";
        public bool IsMarinelli => _sourceGeometry == "marinelli";
        public bool IsCylinderContainer => IsVial;
        public bool IsMarinelliContainer => IsMarinelli;

        public double VialDiameterMm
        {
            get => Math.Round(_vialOuterRadiusMm * 2.0, 2);
            set
            {
                if (value > 0)
                {
                    VialOuterRadiusMm = value / 2.0;
                    OnPropertyChanged(nameof(VialDiameterMm));
                }
            }
        }

        public double VialFillVolumeMl
        {
            get => Math.Round(SampleVolumeMl, 2);
            set
            {
                if (value >= 0 && _sourceGeometry == "cylinder_vial")
                {
                    double rIn = Math.Max(0.1, _vialOuterRadiusMm - _containerWallMm);
                    double targetH = (value * 1000.0) / (Math.PI * rIn * rIn);
                    MatrixFillHeightMm = Math.Round(targetH, 1);
                    OnPropertyChanged(nameof(VialFillVolumeMl));
                }
            }
        }

        public double MarinelliVolumeMl
        {
            get => Math.Round(SampleVolumeMl, 1);
            set
            {
                if (value >= 0 && _sourceGeometry == "marinelli")
                {
                    double rDet = _topology == "coaxial" 
                        ? (_detectorRadiusMm + 2.0 + _casingThicknessMm) 
                        : (_detectorRadiusMm + _reflectorThicknessMm + _casingThicknessMm);
                    double rCav = rDet + _marinelliAnnularGapMm;
                    double rAnnIn = rCav + _containerWallMm;
                    double rAnnOut = Math.Max(rAnnIn, _marinelliOuterRadiusMm - _containerWallMm);
                    double hAnn = _marinelliWellDepthMm + _containerWallMm;
                    double vAnnMm3 = Math.PI * (rAnnOut * rAnnOut - rAnnIn * rAnnIn) * hAnn;
                    double targetVMm3 = value * 1000.0;

                    if (targetVMm3 <= vAnnMm3)
                    {
                        double annArea = Math.PI * (rAnnOut * rAnnOut - rAnnIn * rAnnIn);
                        MatrixFillHeightMm = Math.Round(annArea > 0 ? targetVMm3 / annArea : 0, 1);
                    }
                    else
                    {
                        double topArea = Math.PI * (rAnnOut * rAnnOut);
                        double remVMm3 = targetVMm3 - vAnnMm3;
                        double hTop = topArea > 0 ? remVMm3 / topArea : 0;
                        MatrixFillHeightMm = Math.Round(hAnn + hTop, 1);
                    }
                    OnPropertyChanged(nameof(MarinelliVolumeMl));
                }
            }
        }

        public string MatrixMaterial
        {
            get => _matrixMaterial;
            set
            {
                if (SetField(ref _matrixMaterial, value))
                {
                    OnPropertyChanged(nameof(ContainerInfoText));
                    OnPropertyChanged(nameof(SelectedMatrixMaterialItem));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double MatrixDensityGcm3
        {
            get => _matrixDensityGcm3;
            set
            {
                if (SetField(ref _matrixDensityGcm3, value))
                {
                    OnPropertyChanged(nameof(SampleMassGrams));
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                }
            }
        }

        public double MatrixFillHeightMm
        {
            get => _matrixFillHeightMm;
            set
            {
                if (SetField(ref _matrixFillHeightMm, value))
                {
                    OnPropertyChanged(nameof(SampleVolumeMl));
                    OnPropertyChanged(nameof(SampleMassGrams));
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double ContainerWallMm
        {
            get => _containerWallMm;
            set
            {
                if (SetField(ref _containerWallMm, value))
                {
                    OnPropertyChanged(nameof(SampleVolumeMl));
                    OnPropertyChanged(nameof(SampleMassGrams));
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double VialOuterRadiusMm
        {
            get => _vialOuterRadiusMm;
            set
            {
                if (SetField(ref _vialOuterRadiusMm, value))
                {
                    OnPropertyChanged(nameof(IsVialExceedingWell));
                    OnPropertyChanged(nameof(VialWellWarningNote));
                    OnPropertyChanged(nameof(SampleVolumeMl));
                    OnPropertyChanged(nameof(SampleMassGrams));
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double VialHeightMm
        {
            get => _vialHeightMm;
            set
            {
                if (SetField(ref _vialHeightMm, value))
                {
                    OnPropertyChanged(nameof(SampleVolumeMl));
                    OnPropertyChanged(nameof(SampleMassGrams));
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double MarinelliOuterRadiusMm
        {
            get => _marinelliOuterRadiusMm;
            set
            {
                if (SetField(ref _marinelliOuterRadiusMm, value))
                {
                    OnPropertyChanged(nameof(SampleVolumeMl));
                    OnPropertyChanged(nameof(SampleMassGrams));
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double MarinelliTotalHeightMm
        {
            get => _marinelliTotalHeightMm;
            set
            {
                if (SetField(ref _marinelliTotalHeightMm, value))
                {
                    OnPropertyChanged(nameof(SampleVolumeMl));
                    OnPropertyChanged(nameof(SampleMassGrams));
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double MarinelliWellDepthMm
        {
            get => _marinelliWellDepthMm;
            set
            {
                if (SetField(ref _marinelliWellDepthMm, value))
                {
                    OnPropertyChanged(nameof(SampleVolumeMl));
                    OnPropertyChanged(nameof(SampleMassGrams));
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double MarinelliAnnularGapMm
        {
            get => _marinelliAnnularGapMm;
            set
            {
                if (SetField(ref _marinelliAnnularGapMm, value))
                {
                    OnPropertyChanged(nameof(SampleVolumeMl));
                    OnPropertyChanged(nameof(SampleMassGrams));
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double SampleVolumeMl
        {
            get
            {
                if (_sourceGeometry == "cylinder_vial")
                {
                    double rIn = Math.Max(0.0, _vialOuterRadiusMm - _containerWallMm);
                    double hAvail = Math.Max(0.0, _vialHeightMm - 2.0 * _containerWallMm);
                    double hMat = Math.Min(hAvail, Math.Max(0.0, _matrixFillHeightMm));
                    return (Math.PI * rIn * rIn * hMat) / 1000.0;
                }
                else if (_sourceGeometry == "marinelli")
                {
                    double rDet = _topology == "coaxial" 
                        ? (_detectorRadiusMm + 2.0 + _casingThicknessMm) 
                        : (_detectorRadiusMm + _reflectorThicknessMm + _casingThicknessMm);
                    double rCav = rDet + _marinelliAnnularGapMm;
                    double rAnnIn = rCav + _containerWallMm;
                    double rAnnOut = Math.Max(rAnnIn, _marinelliOuterRadiusMm - _containerWallMm);
                    double hAnn = _marinelliWellDepthMm + _containerWallMm;

                    double hFill = Math.Max(0.0, _matrixFillHeightMm);
                    double hAnnMat = Math.Min(hAnn, hFill);
                    double vAnnMm3 = Math.PI * (rAnnOut * rAnnOut - rAnnIn * rAnnIn) * hAnnMat;

                    double hTopAvail = Math.Max(0.0, _marinelliTotalHeightMm - _marinelliWellDepthMm - 2.0 * _containerWallMm);
                    double hTopMat = (hFill > hAnn) ? Math.Min(hTopAvail, hFill - hAnn) : 0.0;
                    double vTopMm3 = Math.PI * (rAnnOut * rAnnOut) * hTopMat;

                    return (vAnnMm3 + vTopMm3) / 1000.0;
                }
                return 0.0;
            }
        }

        public double SampleMassGrams => SampleVolumeMl * Math.Max(0.0001, _matrixDensityGcm3);

        public string ContainerInfoText
        {
            get
            {
                if (_sourceGeometry == "point_disk")
                {
                    if (IsCompositeFoilSource)
                        return $"Composite foil disc standard · Ø {_encapsulationBodyDiameterMm:G4} mm · {TypeMFoilDisk.ThicknessMm:F4} mm total" +
                            $" · planar Ø {_encapsulationActiveDiameterMm:G4} mm deposit\nPt / Kapton / Al / Mylar · active plane 0.2794 mm behind the front face" +
                            (_encapsulationInverted ? " · inverted" : "");
                    if (_encapsulationEnabled)
                    {
                        string presetName = SelectedEncapsulationPreset?.Name ?? "Encapsulated Source";
                        string invTag = _encapsulationInverted ? " [INVERTED: Backing faces detector]" : "";
                        return $"Encapsulated Check Source: {presetName}{invTag}\n" +
                               $"Body: Ø {_encapsulationBodyDiameterMm:F1} mm × {_encapsulationBodyThicknessMm:F2} mm • Well: Ø {_encapsulationWellDiameterMm:F1} mm • Window: {_encapsulationWindowThicknessMm:F2} mm ({_encapsulationWindowMaterial})";
                    }
                    return "Point / Thin Disk check source (bare, negligible self-absorption)";
                }
                string matName = _matrixMaterial switch
                {
                    "G4_WATER" => "Water",
                    "G4_SILICON_DIOXIDE" => "Soil / Sediment (SiO₂)",
                    "Epoxy" => "Epoxy Matrix",
                    "G4_AIR" => "Air",
                    "G4_POLYETHYLENE" => "Polyethylene Matrix",
                    "G4_CELLULOSE_CELLOPHANE" => "Cellulose / Organic",
                    "G4_CONCRETE" => "Concrete",
                    _ => _matrixMaterial
                };
                string wallName = _containerWallMaterial switch
                {
                    "G4_POLYETHYLENE" => "Polyethylene",
                    "G4_PLEXIGLASS" => "Acrylic (Plexiglas)",
                    "G4_Pyrex_Glass" => "Borosilicate Glass",
                    "G4_Al" => "Aluminum",
                    "G4_TEFLON" => "Teflon",
                    _ => _containerWallMaterial
                };
                return $"Volumetric Matrix: {matName} (ρ={_matrixDensityGcm3:F2} g/cm³) in {wallName} Wall ({_containerWallMm:F1} mm)\n" +
                       $"Sample Fill: {_matrixFillHeightMm:F1} mm • Volume: {SampleVolumeMl:F1} mL • Mass: {SampleMassGrams:F1} g";
            }
        }

        public void ApplyContainerPreset(int index)
        {
            if (!CanEditParameters) return;
            if (index < 0 || index >= ContainerPresets.Count) return;
            var cp = ContainerPresets[index];

            _sourceGeometry = cp.Geometry;
            _matrixMaterial = cp.MatrixMaterial;
            _matrixDensityGcm3 = cp.MatrixDensityGcm3;
            _matrixFillHeightMm = cp.MatrixFillHeightMm;
            _containerWallMm = cp.ContainerWallMm;
            if (!string.IsNullOrEmpty(cp.ContainerWallMaterial))
            {
                _containerWallMaterial = cp.ContainerWallMaterial;
            }

            if (cp.Geometry == "cylinder_vial")
            {
                _vialOuterRadiusMm = cp.VialOuterRadiusMm;
                _vialHeightMm = cp.VialHeightMm;
            }
            else if (cp.Geometry == "marinelli")
            {
                _marinelliOuterRadiusMm = cp.MarinelliOuterRadiusMm;
                _marinelliTotalHeightMm = cp.MarinelliTotalHeightMm;
                _marinelliWellDepthMm = cp.MarinelliWellDepthMm;
                _marinelliAnnularGapMm = cp.MarinelliAnnularGapMm;
            }

            OnPropertyChanged(nameof(SourceGeometry));
            OnPropertyChanged(nameof(IsPointDisk));
            OnPropertyChanged(nameof(IsVial));
            OnPropertyChanged(nameof(IsMarinelli));
            OnPropertyChanged(nameof(IsCylinderContainer));
            OnPropertyChanged(nameof(IsMarinelliContainer));
            OnPropertyChanged(nameof(CanBeInWell));
            OnPropertyChanged(nameof(IsVialExceedingWell));
            OnPropertyChanged(nameof(VialWellWarningNote));
            OnPropertyChanged(nameof(IsCustomContainerPreset));
            OnPropertyChanged(nameof(IsCustomContainer));
            OnPropertyChanged(nameof(MatrixMaterial));
            OnPropertyChanged(nameof(SelectedMatrixMaterialItem));
            OnPropertyChanged(nameof(MatrixDensityGcm3));
            OnPropertyChanged(nameof(MatrixFillHeightMm));
            OnPropertyChanged(nameof(ContainerWallMm));
            OnPropertyChanged(nameof(ContainerWallMaterial));
            OnPropertyChanged(nameof(SelectedContainerWallMaterialItem));
            OnPropertyChanged(nameof(VialOuterRadiusMm));
            OnPropertyChanged(nameof(VialHeightMm));
            OnPropertyChanged(nameof(MarinelliOuterRadiusMm));
            OnPropertyChanged(nameof(MarinelliTotalHeightMm));
            OnPropertyChanged(nameof(MarinelliWellDepthMm));
            OnPropertyChanged(nameof(MarinelliAnnularGapMm));
            OnPropertyChanged(nameof(SampleVolumeMl));
            OnPropertyChanged(nameof(SampleMassGrams));
            OnPropertyChanged(nameof(ContainerInfoText));
            OnPropertyChanged(nameof(ContainerSummaryBadge));
            OnPropertyChanged(nameof(SelectedSourceGeometryIndex));
            OnPropertyChanged(nameof(VialDiameterMm));
            OnPropertyChanged(nameof(VialFillVolumeMl));
            OnPropertyChanged(nameof(MarinelliVolumeMl));
            InvalidateDetectorSpectrum();
            GeometryChanged?.Invoke();
        }

        public string ContainerWallMaterial
        {
            get => _containerWallMaterial;
            set
            {
                if (SetField(ref _containerWallMaterial, value))
                {
                    OnPropertyChanged(nameof(ContainerInfoText));
                    OnPropertyChanged(nameof(SelectedContainerWallMaterialItem));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        // Physical Source Encapsulation & Generic Calibration Check Source Form Factors
        public IReadOnlyList<EncapsulationPreset> EncapsulationPresets => EncapsulationPresetLibrary.Presets;

        public int SelectedEncapsulationPresetIndex
        {
            get => _selectedEncapsulationPresetIndex;
            set
            {
                if (SetField(ref _selectedEncapsulationPresetIndex, value))
                {
                    ApplyEncapsulationPreset(value);
                    OnPropertyChanged(nameof(SelectedEncapsulationPreset));
                    OnPropertyChanged(nameof(IsCustomEncapsulation));
                    OnPropertyChanged(nameof(EncapsulationSummaryBadge));
                    OnPropertyChanged(nameof(IsCompositeFoilSource));
                    OnPropertyChanged(nameof(ShowLegacyEncapsulationSummary));
                    OnPropertyChanged(nameof(ContainerInfoText));
                }
            }
        }

        public EncapsulationPreset? SelectedEncapsulationPreset =>
            (_selectedEncapsulationPresetIndex >= 0 && _selectedEncapsulationPresetIndex < EncapsulationPresets.Count)
                ? EncapsulationPresets[_selectedEncapsulationPresetIndex]
                : null;

        private bool _encapsulationEdited = false;
        private bool _isApplyingEncapsulationPreset = false;

        public bool IsEncapsulationEdited => _encapsulationEdited;

        private void MarkEncapsulationEdited()
        {
            if (_isApplyingEncapsulationPreset || _isApplyingTransaction) return;
            _encapsulationEdited = true;
            OnPropertyChanged(nameof(IsEncapsulationEdited));
            OnPropertyChanged(nameof(IsCustomEncapsulation));
            OnPropertyChanged(nameof(EncapsulationSummaryBadge));
        }

        public void ResetActiveEncapsulationPresetToDefaults()
        {
            ApplyEncapsulationPreset(_selectedEncapsulationPresetIndex);
        }

        public bool IsCompositeFoilSource => EncapsulationEnabled && EncapsulationPreset == TypeMFoilDisk.PresetId;
        public bool ShowLegacyEncapsulationSummary => EncapsulationEnabled && !IsCompositeFoilSource;
        public bool IsCustomEncapsulation => !IsCompositeFoilSource && (_encapsulationEdited ||
                                            (SelectedEncapsulationPreset?.IsCustom ?? false));

        public string EncapsulationSummaryBadge
        {
            get
            {
                if (!EncapsulationEnabled) return "Bare";
                var baseName = SelectedEncapsulationPreset?.BadgeText ?? "Mount";
                if (_encapsulationEdited) baseName += " (Modified)";
                return EncapsulationInverted ? $"{baseName} (Inv)" : baseName;
            }
        }

        public bool EncapsulationEnabled
        {
            get => _encapsulationEnabled;
            set
            {
                if (SetField(ref _encapsulationEnabled, value))
                {
                    OnPropertyChanged(nameof(EncapsulationSummaryBadge));
                    OnPropertyChanged(nameof(IsCompositeFoilSource));
                    OnPropertyChanged(nameof(ShowLegacyEncapsulationSummary));
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public string EncapsulationPreset
        {
            get => _encapsulationPreset;
            set
            {
                if (SetField(ref _encapsulationPreset, value))
                {
                    OnPropertyChanged(nameof(IsCustomEncapsulation));
                    OnPropertyChanged(nameof(EncapsulationSummaryBadge));
                    OnPropertyChanged(nameof(IsCompositeFoilSource));
                    OnPropertyChanged(nameof(ShowLegacyEncapsulationSummary));
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public bool EncapsulationInverted
        {
            get => _encapsulationInverted;
            set
            {
                if (SetField(ref _encapsulationInverted, value))
                {
                    OnPropertyChanged(nameof(EncapsulationSummaryBadge));
                    OnPropertyChanged(nameof(IsCompositeFoilSource));
                    OnPropertyChanged(nameof(ShowLegacyEncapsulationSummary));
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public string EncapsulationBodyMaterial
        {
            get => _encapsulationBodyMaterial;
            set
            {
                if (SetField(ref _encapsulationBodyMaterial, value))
                {
                    MarkEncapsulationEdited();
                    OnPropertyChanged(nameof(SelectedEncapsulationBodyMaterialItem));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double EncapsulationBodyDiameterMm
        {
            get => _encapsulationBodyDiameterMm;
            set
            {
                if (SetField(ref _encapsulationBodyDiameterMm, value))
                {
                    MarkEncapsulationEdited();
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double EncapsulationBodyThicknessMm
        {
            get => _encapsulationBodyThicknessMm;
            set
            {
                if (SetField(ref _encapsulationBodyThicknessMm, value))
                {
                    MarkEncapsulationEdited();
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double EncapsulationWellDiameterMm
        {
            get => _encapsulationWellDiameterMm;
            set
            {
                if (SetField(ref _encapsulationWellDiameterMm, value))
                {
                    MarkEncapsulationEdited();
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double EncapsulationWindowThicknessMm
        {
            get => _encapsulationWindowThicknessMm;
            set
            {
                if (SetField(ref _encapsulationWindowThicknessMm, value))
                {
                    MarkEncapsulationEdited();
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public string EncapsulationWindowMaterial
        {
            get => _encapsulationWindowMaterial;
            set
            {
                if (SetField(ref _encapsulationWindowMaterial, value))
                {
                    MarkEncapsulationEdited();
                    OnPropertyChanged(nameof(SelectedEncapsulationWindowMaterialItem));
                    OnPropertyChanged(nameof(ContainerInfoText));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public string EncapsulationPlugMaterial
        {
            get => _encapsulationPlugMaterial;
            set
            {
                if (SetField(ref _encapsulationPlugMaterial, value))
                {
                    MarkEncapsulationEdited();
                    OnPropertyChanged(nameof(SelectedEncapsulationPlugMaterialItem));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double EncapsulationActiveDiameterMm
        {
            get => _encapsulationActiveDiameterMm;
            set
            {
                if (SetField(ref _encapsulationActiveDiameterMm, value))
                {
                    MarkEncapsulationEdited();
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double EncapsulationActiveThicknessMm
        {
            get => _encapsulationActiveThicknessMm;
            set
            {
                if (SetField(ref _encapsulationActiveThicknessMm, value))
                {
                    MarkEncapsulationEdited();
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public string EncapsulationBackingMaterial
        {
            get => _encapsulationBackingMaterial;
            set
            {
                if (SetField(ref _encapsulationBackingMaterial, value))
                {
                    MarkEncapsulationEdited();
                    OnPropertyChanged(nameof(SelectedEncapsulationBackingMaterialItem));
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double EncapsulationBackingThicknessMm
        {
            get => _encapsulationBackingThicknessMm;
            set
            {
                if (SetField(ref _encapsulationBackingThicknessMm, value))
                {
                    MarkEncapsulationEdited();
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public void ApplyEncapsulationPreset(int index)
        {
            if (index < 0 || index >= EncapsulationPresets.Count) return;
            var preset = EncapsulationPresets[index];
            _isApplyingEncapsulationPreset = true;
            try
            {
                _encapsulationEdited = false;
                _encapsulationEnabled = preset.Enabled;
                _encapsulationPreset = preset.Id;
                _encapsulationBodyMaterial = preset.BodyMaterial;
                _encapsulationBodyDiameterMm = preset.BodyDiameterMm;
                _encapsulationBodyThicknessMm = preset.BodyThicknessMm;
                _encapsulationWellDiameterMm = preset.WellDiameterMm;
                _encapsulationWindowThicknessMm = preset.WindowThicknessMm;
                _encapsulationWindowMaterial = preset.WindowMaterial;
                _encapsulationPlugMaterial = preset.PlugMaterial;
                _encapsulationActiveDiameterMm = preset.ActiveDiameterMm;
                _encapsulationActiveThicknessMm = preset.ActiveThicknessMm;
                _encapsulationBackingMaterial = preset.BackingMaterial;
                _encapsulationBackingThicknessMm = preset.BackingThicknessMm;

                OnPropertyChanged(nameof(EncapsulationEnabled));
                OnPropertyChanged(nameof(EncapsulationPreset));
                OnPropertyChanged(nameof(EncapsulationBodyMaterial));
                OnPropertyChanged(nameof(SelectedEncapsulationBodyMaterialItem));
                OnPropertyChanged(nameof(EncapsulationBodyDiameterMm));
                OnPropertyChanged(nameof(EncapsulationBodyThicknessMm));
                OnPropertyChanged(nameof(EncapsulationWellDiameterMm));
                OnPropertyChanged(nameof(EncapsulationWindowThicknessMm));
                OnPropertyChanged(nameof(EncapsulationWindowMaterial));
                OnPropertyChanged(nameof(SelectedEncapsulationWindowMaterialItem));
                OnPropertyChanged(nameof(EncapsulationPlugMaterial));
                OnPropertyChanged(nameof(SelectedEncapsulationPlugMaterialItem));
                OnPropertyChanged(nameof(EncapsulationActiveDiameterMm));
                OnPropertyChanged(nameof(EncapsulationActiveThicknessMm));
                OnPropertyChanged(nameof(EncapsulationBackingMaterial));
                OnPropertyChanged(nameof(SelectedEncapsulationBackingMaterialItem));
                OnPropertyChanged(nameof(EncapsulationBackingThicknessMm));
                OnPropertyChanged(nameof(IsEncapsulationEdited));
                OnPropertyChanged(nameof(IsCustomEncapsulation));
                OnPropertyChanged(nameof(EncapsulationSummaryBadge));
                OnPropertyChanged(nameof(IsCompositeFoilSource));
                OnPropertyChanged(nameof(ShowLegacyEncapsulationSummary));
                OnPropertyChanged(nameof(ContainerInfoText));

                InvalidateDetectorSpectrum();
                GeometryChanged?.Invoke();
            }
            finally
            {
                _isApplyingEncapsulationPreset = false;
            }
        }

        // Measurement Environment & Shielding Properties
        public IReadOnlyList<EnvironmentPreset> EnvironmentPresets => EnvironmentPresetLibrary.Presets;
        private static readonly string[] DisplayEnvironmentPresetOrder =
        {
            "bare",
            "counting_room",
            EnvironmentPresetLibrary.LeadBrickCaveId,
            "lead_shield"
        };
        private IReadOnlyList<EnvironmentPreset>? _displayEnvironmentPresets;

        public IReadOnlyList<EnvironmentPreset> DisplayEnvironmentPresets => _displayEnvironmentPresets ??= BuildDisplayEnvironmentPresets();

        private IReadOnlyList<EnvironmentPreset> BuildDisplayEnvironmentPresets()
        {
            var byId = EnvironmentPresets.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
            var ordered = new List<EnvironmentPreset>(EnvironmentPresets.Count);
            foreach (string id in DisplayEnvironmentPresetOrder)
            {
                if (byId.TryGetValue(id, out var preset))
                    ordered.Add(preset);
            }
            foreach (var preset in EnvironmentPresets)
            {
                if (!ordered.Contains(preset))
                    ordered.Add(preset);
            }
            return ordered.AsReadOnly();
        }
        public IReadOnlyList<ShieldEnclosureOption> AvailableShieldEnclosures => EnvironmentOptionsLibrary.ShieldEnclosures;
        public IReadOnlyList<SurroundingsOption> AvailableSurroundings => EnvironmentOptionsLibrary.Surroundings;

        public string ShieldEnclosureMode
        {
            get => _shieldEnclosureMode;
            set
            {
                if (!CanEditParameters) return;
                if (SetField(ref _shieldEnclosureMode, value))
                {
                    ApplyShieldEnclosureMode(value);
                }
            }
        }

        public string SurroundingsMode
        {
            get => _surroundingsMode;
            set
            {
                if (!CanEditParameters) return;
                if (SetField(ref _surroundingsMode, value))
                {
                    ApplySurroundingsMode(value);
                }
            }
        }

        public int SelectedShieldEnclosureIndex
        {
            get
            {
                for (int i = 0; i < AvailableShieldEnclosures.Count; i++)
                {
                    if (AvailableShieldEnclosures[i].Id == _shieldEnclosureMode) return i;
                }
                return 0;
            }
            set
            {
                if (value >= 0 && value < AvailableShieldEnclosures.Count)
                {
                    ShieldEnclosureMode = AvailableShieldEnclosures[value].Id;
                    OnPropertyChanged();
                }
            }
        }

        public int SelectedSurroundingsIndex
        {
            get
            {
                for (int i = 0; i < AvailableSurroundings.Count; i++)
                {
                    if (AvailableSurroundings[i].Id == _surroundingsMode) return i;
                }
                return 0;
            }
            set
            {
                if (value >= 0 && value < AvailableSurroundings.Count)
                {
                    SurroundingsMode = AvailableSurroundings[value].Id;
                    OnPropertyChanged();
                }
            }
        }

        public int SelectedEnvironmentPresetIndex
        {
            get => _selectedEnvironmentPresetIndex;
            set
            {
                if (!CanEditParameters || value < 0 || value >= EnvironmentPresets.Count) return;
                var result = ApplyEnvironmentPresetSelection(value);
                if (!result.Succeeded && result.ErrorMessage != null) StatusText = result.ErrorMessage;
            }
        }

        public EnvironmentPreset SelectedEnvironmentPreset =>
            (_selectedEnvironmentPresetIndex >= 0 && _selectedEnvironmentPresetIndex < EnvironmentPresets.Count)
                ? EnvironmentPresets[_selectedEnvironmentPresetIndex]
                : EnvironmentPresets[0];

        public int SelectedDisplayEnvironmentPresetIndex
        {
            get
            {
                string activeId = SelectedEnvironmentPreset.Id;
                for (int i = 0; i < DisplayEnvironmentPresets.Count; i++)
                {
                    if (string.Equals(DisplayEnvironmentPresets[i].Id, activeId, StringComparison.OrdinalIgnoreCase))
                        return i;
                }
                return 0;
            }
        }

        public string EnvironmentPresetId
        {
            get => _environmentPresetId;
            set => SetField(ref _environmentPresetId, value);
        }

        public bool IsCustomEnvironmentPreset => SelectedEnvironmentPreset.IsCustom;
        public bool IsCustomEnvironment => _environmentEdited || SelectedEnvironmentPreset.IsCustom;
        public bool IsEnvironmentEdited
        {
            get => _environmentEdited;
            set => SetField(ref _environmentEdited, value);
        }
        public string EnvironmentProvenance => _environmentEdited ? "custom (edited preset)" :
            (SelectedEnvironmentPreset.IsCustom ? "custom" : SelectedEnvironmentPreset.Provenance);
        public bool IsShieldEnclosure => _shieldEnclosureMode is "lead_castle" or "graded_cave" or "lead_shield" or "graded_shield"
            || (_shieldEnclosureMode != "none" && _shieldEnclosureMode != "bare" && _environmentLeadThicknessMm > 0.0)
            || _environmentPresetId == "lead_shield" || _environmentPresetId == "graded_shield"
            || (_environmentPresetId == "custom" && _environmentLeadThicknessMm > 0.0);
        public bool IsCountingRoom => _surroundingsMode == "counting_room" || _surroundingsMode == "lab_bench" || _environmentPresetId == "counting_room";
        public bool HasLinerLayers => _environmentTinThicknessMm > 0.0 || _environmentCopperThicknessMm > 0.0;

        public EnvironmentGeometryBounds ComputeEnvironmentGeometryBounds() => EnvironmentGeometrySolver.Compute(this);

        private void SyncShieldModeToLinerThicknesses()
        {
            bool hasAnyLiner = _environmentTinThicknessMm > 0.0 || _environmentCopperThicknessMm > 0.0;
            if (hasAnyLiner && !_isGradedShieldEnabled)
            {
                _isGradedShieldEnabled = true;
                OnPropertyChanged(nameof(IsGradedShieldEnabled));
            }
            string targetMode = !IsShieldEnclosure ? "none" : (hasAnyLiner ? "graded_cave" : "lead_castle");
            if (_shieldEnclosureMode != targetMode && SetField(ref _shieldEnclosureMode, targetMode, nameof(ShieldEnclosureMode)))
            {
                OnPropertyChanged(nameof(SelectedShieldEnclosureIndex));
            }
        }

        public bool IsGradedShieldEnabled
        {
            get => _isGradedShieldEnabled;
            set
            {
                if (value == _isGradedShieldEnabled) return;
                ApplyGradedShieldToggle(value);
            }
        }

        public double EnvironmentLeadThicknessMm
        {
            get => _environmentLeadThicknessMm;
            set
            {
                if (SetField(ref _environmentLeadThicknessMm, value))
                {
                    OnEnvironmentDimensionChanged();
                }
            }
        }

        public double EnvironmentTinThicknessMm
        {
            get => _environmentTinThicknessMm;
            set
            {
                if (value > 0.0) _rememberedTinThicknessMm = value;
                if (SetField(ref _environmentTinThicknessMm, value))
                {
                    if (!_isApplyingEnvironmentPreset && !_isApplyingTransaction)
                    {
                        SyncShieldModeToLinerThicknesses();
                    }
                    OnEnvironmentDimensionChanged();
                }
            }
        }

        public double EnvironmentCopperThicknessMm
        {
            get => _environmentCopperThicknessMm;
            set
            {
                if (value > 0.0) _rememberedCopperThicknessMm = value;
                if (SetField(ref _environmentCopperThicknessMm, value))
                {
                    if (!_isApplyingEnvironmentPreset && !_isApplyingTransaction)
                    {
                        SyncShieldModeToLinerThicknesses();
                    }
                    OnEnvironmentDimensionChanged();
                }
            }
        }

        public double EnvironmentCavityRadiusMm
        {
            get => _environmentCavityRadiusMm;
            set
            {
                if (SetField(ref _environmentCavityRadiusMm, value))
                {
                    OnEnvironmentDimensionChanged();
                }
            }
        }

        public double EnvironmentCavityHeightMm
        {
            get => _environmentCavityHeightMm;
            set
            {
                if (SetField(ref _environmentCavityHeightMm, value))
                {
                    OnEnvironmentDimensionChanged();
                }
            }
        }

        public double EnvironmentTableThicknessMm
        {
            get => _environmentTableThicknessMm;
            set
            {
                if (SetField(ref _environmentTableThicknessMm, value))
                {
                    OnEnvironmentDimensionChanged();
                }
            }
        }

        public double EnvironmentTableHeightMm
        {
            get => _environmentTableHeightMm;
            set
            {
                if (SetField(ref _environmentTableHeightMm, value))
                {
                    OnEnvironmentDimensionChanged();
                }
            }
        }

        public double EnvironmentRoomDistanceM
        {
            get => _environmentRoomDistanceM;
            set
            {
                if (SetField(ref _environmentRoomDistanceM, value))
                {
                    OnEnvironmentDimensionChanged();
                }
            }
        }

        public double EnvironmentCeilingHeightM
        {
            get => _environmentCeilingHeightM;
            set
            {
                if (SetField(ref _environmentCeilingHeightM, value))
                {
                    OnEnvironmentDimensionChanged();
                }
            }
        }

        public double EnvironmentTableWidthMm
        {
            get => _environmentTableWidthMm;
            set
            {
                if (SetField(ref _environmentTableWidthMm, value))
                {
                    OnEnvironmentDimensionChanged();
                }
            }
        }

        public double EnvironmentWallThicknessMm
        {
            get => _environmentWallThicknessMm;
            set
            {
                if (SetField(ref _environmentWallThicknessMm, value))
                {
                    OnEnvironmentDimensionChanged();
                }
            }
        }

        public bool ShowShieldEnclosure
        {
            get => _showShieldEnclosure;
            set
            {
                if (SetField(ref _showShieldEnclosure, value))
                {
                    GeometryChanged?.Invoke();
                }
            }
        }

        public string EnvironmentAtmosphere
        {
            get => _environmentAtmosphere;
            set
            {
                if (SetField(ref _environmentAtmosphere, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                    OnPropertyChanged(nameof(IsVacuumAtmosphere));
                    OnPropertyChanged(nameof(SelectedAtmosphereIndex));
                    OnPropertyChanged(nameof(AtmosphereDisplayName));
                    OnPropertyChanged(nameof(EnvironmentInfoText));
                    OnPropertyChanged(nameof(ShieldingSummaryBadge));
                    OnPropertyChanged(nameof(EnvironmentBadgeText));
                }
            }
        }

        public bool IsVacuumAtmosphere
        {
            get => _environmentAtmosphere == "vacuum" || _environmentAtmosphere == "void";
            set => EnvironmentAtmosphere = value ? "vacuum" : "air";
        }

        public int SelectedAtmosphereIndex
        {
            get => IsVacuumAtmosphere ? 1 : 0;
            set => EnvironmentAtmosphere = (value == 1) ? "vacuum" : "air";
        }

        public string AtmosphereDisplayName => IsVacuumAtmosphere ? "Ideal Vacuum" : "Air (1.205 mg/cm³)";

        public string EnvironmentPhysicsNote => SelectedEnvironmentPreset.PhysicsNote;

        public string EnvironmentInfoText =>
            (IsShieldEnclosure
                ? $"{SelectedEnvironmentPreset.Name}: {EnvironmentLeadThicknessMm:F0} mm Pb outer shell" +
                  (HasLinerLayers ? $" with {EnvironmentTinThicknessMm:F1} mm Sn + {EnvironmentCopperThicknessMm:F1} mm Cu liners" : "") +
                  $" (Cavity R={EnvironmentCavityRadiusMm:F0} × H={EnvironmentCavityHeightMm:F0} mm)"
                : (IsCountingRoom
                    ? $"{SelectedEnvironmentPreset.Name}: {EnvironmentTableThicknessMm:F0} mm Al bench ({EnvironmentTableHeightMm:F0} mm high) in {EnvironmentRoomDistanceM:F1} m × {EnvironmentCeilingHeightM:F1} m H concrete room"
                    : $"{SelectedEnvironmentPreset.Name}")) + $" • Medium: {AtmosphereDisplayName}";

        public bool CheckEnvironmentEdited()
        {
            var p = SelectedEnvironmentPreset;
            if (p.IsCustom) return true;
            bool presetGraded = p.TinThicknessMm > 0.0 || p.CopperThicknessMm > 0.0;
            return _isGradedShieldEnabled != presetGraded
                || Math.Abs(EnvironmentLeadThicknessMm - p.LeadThicknessMm) > 1e-4
                || Math.Abs(EnvironmentTinThicknessMm - p.TinThicknessMm) > 1e-4
                || Math.Abs(EnvironmentCopperThicknessMm - p.CopperThicknessMm) > 1e-4
                || Math.Abs(EnvironmentCavityRadiusMm - p.CavityRadiusMm) > 1e-4
                || Math.Abs(EnvironmentCavityHeightMm - p.CavityHeightMm) > 1e-4
                || Math.Abs(EnvironmentTableThicknessMm - p.TableThicknessMm) > 1e-4
                || Math.Abs(EnvironmentTableWidthMm - p.TableWidthMm) > 1e-4
                || Math.Abs(EnvironmentTableHeightMm - p.TableHeightMm) > 1e-4
                || Math.Abs(EnvironmentRoomDistanceM - p.RoomDistanceM) > 1e-4
                || Math.Abs(EnvironmentCeilingHeightM - p.CeilingHeightM) > 1e-4
                || Math.Abs(EnvironmentWallThicknessMm - p.WallThicknessMm) > 1e-4
                || (p.Template == null && Math.Abs(DetectorTiltThetaDeg - p.DefaultDetectorTiltDeg) > 1e-4)
                || _environmentCustomObjects.Any(obj => obj.IsEnabled && !obj.IsPresetObject);
        }

        private void OnEnvironmentDimensionChanged()
        {
            if (!_isApplyingEnvironmentPreset && !_isApplyingTransaction)
            {
                _environmentEdited = CheckEnvironmentEdited();
                InvalidateDetectorSpectrum();
                GeometryChanged?.Invoke();
                OnPropertyChanged(nameof(IsEnvironmentEdited));
                OnPropertyChanged(nameof(IsCustomEnvironment));
                OnPropertyChanged(nameof(EnvironmentProvenance));
                OnPropertyChanged(nameof(IsShieldEnclosure));
                OnPropertyChanged(nameof(IsCountingRoom));
                OnPropertyChanged(nameof(HasLinerLayers));
                OnPropertyChanged(nameof(IsGradedShieldEnabled));
                OnPropertyChanged(nameof(EnvironmentInfoText));
                OnPropertyChanged(nameof(ShieldingSummaryBadge));
                OnPropertyChanged(nameof(EnvironmentBadgeText));
            }
        }

        public void ApplyGradedShieldToggle(bool enable)
        {
            if (!CanEditParameters) return;
            _isApplyingEnvironmentPreset = true;
            try
            {
                if (enable)
                {
                    var defaults = AvailableShieldEnclosures.First(p => p.Id == "graded_cave");
                    if (_shieldEnclosureMode == "none" || !IsShieldEnclosure)
                    {
                        if (_environmentLeadThicknessMm <= 0.0) _environmentLeadThicknessMm = defaults.LeadThicknessMm;
                        if (_environmentCavityRadiusMm <= 0.0) _environmentCavityRadiusMm = defaults.CavityRadiusMm;
                        if (_environmentCavityHeightMm <= 0.0) _environmentCavityHeightMm = defaults.CavityHeightMm;
                    }
                    _environmentTinThicknessMm = _rememberedTinThicknessMm > 0.0 ? _rememberedTinThicknessMm : defaults.TinThicknessMm;
                    _environmentCopperThicknessMm = _rememberedCopperThicknessMm > 0.0 ? _rememberedCopperThicknessMm : defaults.CopperThicknessMm;
                    _isGradedShieldEnabled = true;
                    _shieldEnclosureMode = "graded_cave";
                }
                else
                {
                    if (_environmentTinThicknessMm > 0.0) _rememberedTinThicknessMm = _environmentTinThicknessMm;
                    if (_environmentCopperThicknessMm > 0.0) _rememberedCopperThicknessMm = _environmentCopperThicknessMm;
                    _environmentTinThicknessMm = 0.0;
                    _environmentCopperThicknessMm = 0.0;
                    _isGradedShieldEnabled = false;
                    if (_shieldEnclosureMode == "graded_cave")
                    {
                        _shieldEnclosureMode = "lead_castle";
                    }
                }

                SyncLegacyPresetFromModes();
                _environmentEdited = CheckEnvironmentEdited();

                OnPropertyChanged(nameof(IsGradedShieldEnabled));
                OnPropertyChanged(nameof(ShieldEnclosureMode));
                OnPropertyChanged(nameof(SelectedShieldEnclosureIndex));
                OnPropertyChanged(nameof(IsShieldEnclosure));
                OnPropertyChanged(nameof(HasLinerLayers));
                OnPropertyChanged(nameof(IsEnvironmentEdited));
                OnPropertyChanged(nameof(IsCustomEnvironment));
                OnPropertyChanged(nameof(EnvironmentProvenance));
                OnPropertyChanged(nameof(EnvironmentLeadThicknessMm));
                OnPropertyChanged(nameof(EnvironmentTinThicknessMm));
                OnPropertyChanged(nameof(EnvironmentCopperThicknessMm));
                OnPropertyChanged(nameof(EnvironmentCavityRadiusMm));
                OnPropertyChanged(nameof(EnvironmentCavityHeightMm));
                OnPropertyChanged(nameof(ShieldingSummaryBadge));
                OnPropertyChanged(nameof(EnvironmentBadgeText));
                OnPropertyChanged(nameof(EnvironmentInfoText));
            }
            finally
            {
                _isApplyingEnvironmentPreset = false;
            }

            InvalidateDetectorSpectrum();
            GeometryChanged?.Invoke();
        }

        public void ApplyShieldEnclosureMode(string mode)
        {
            if (!CanEditParameters) return;
            _isApplyingEnvironmentPreset = true;
            try
            {
                _shieldEnclosureMode = mode;
                var defaults = AvailableShieldEnclosures.FirstOrDefault(p => p.Id == mode);
                if (mode == "none")
                {
                    if (_environmentTinThicknessMm > 0.0) _rememberedTinThicknessMm = _environmentTinThicknessMm;
                    if (_environmentCopperThicknessMm > 0.0) _rememberedCopperThicknessMm = _environmentCopperThicknessMm;
                    _environmentLeadThicknessMm = 0.0;
                    _environmentTinThicknessMm = 0.0;
                    _environmentCopperThicknessMm = 0.0;
                    _isGradedShieldEnabled = false;
                }
                else if (defaults != null && mode == "lead_castle")
                {
                    if (_environmentLeadThicknessMm <= 0.0) _environmentLeadThicknessMm = defaults.LeadThicknessMm;
                    if (_environmentTinThicknessMm > 0.0) _rememberedTinThicknessMm = _environmentTinThicknessMm;
                    if (_environmentCopperThicknessMm > 0.0) _rememberedCopperThicknessMm = _environmentCopperThicknessMm;
                    _environmentTinThicknessMm = 0.0;
                    _environmentCopperThicknessMm = 0.0;
                    _isGradedShieldEnabled = false;
                    if (_environmentCavityRadiusMm <= 0.0) _environmentCavityRadiusMm = defaults.CavityRadiusMm;
                    if (_environmentCavityHeightMm <= 0.0) _environmentCavityHeightMm = defaults.CavityHeightMm;
                }
                else if (defaults != null && mode == "graded_cave")
                {
                    if (_environmentLeadThicknessMm <= 0.0) _environmentLeadThicknessMm = defaults.LeadThicknessMm;
                    if (_environmentTinThicknessMm <= 0.0) _environmentTinThicknessMm = _rememberedTinThicknessMm > 0.0 ? _rememberedTinThicknessMm : defaults.TinThicknessMm;
                    if (_environmentCopperThicknessMm <= 0.0) _environmentCopperThicknessMm = _rememberedCopperThicknessMm > 0.0 ? _rememberedCopperThicknessMm : defaults.CopperThicknessMm;
                    _isGradedShieldEnabled = true;
                    if (_environmentCavityRadiusMm <= 0.0) _environmentCavityRadiusMm = defaults.CavityRadiusMm;
                    if (_environmentCavityHeightMm <= 0.0) _environmentCavityHeightMm = defaults.CavityHeightMm;
                }

                SyncLegacyPresetFromModes();
                _environmentEdited = CheckEnvironmentEdited();

                OnPropertyChanged(nameof(ShieldEnclosureMode));
                OnPropertyChanged(nameof(SelectedShieldEnclosureIndex));
                OnPropertyChanged(nameof(IsShieldEnclosure));
                OnPropertyChanged(nameof(HasLinerLayers));
                OnPropertyChanged(nameof(IsGradedShieldEnabled));
                OnPropertyChanged(nameof(IsEnvironmentEdited));
                OnPropertyChanged(nameof(IsCustomEnvironment));
                OnPropertyChanged(nameof(EnvironmentProvenance));
                OnPropertyChanged(nameof(EnvironmentLeadThicknessMm));
                OnPropertyChanged(nameof(EnvironmentTinThicknessMm));
                OnPropertyChanged(nameof(EnvironmentCopperThicknessMm));
                OnPropertyChanged(nameof(EnvironmentCavityRadiusMm));
                OnPropertyChanged(nameof(EnvironmentCavityHeightMm));
                OnPropertyChanged(nameof(ShieldingSummaryBadge));
                OnPropertyChanged(nameof(EnvironmentBadgeText));
                OnPropertyChanged(nameof(EnvironmentInfoText));
            }
            finally
            {
                _isApplyingEnvironmentPreset = false;
            }

            InvalidateDetectorSpectrum();
            GeometryChanged?.Invoke();
        }

        public void ApplySurroundingsMode(string mode)
        {
            if (!CanEditParameters) return;
            _isApplyingEnvironmentPreset = true;
            try
            {
                _surroundingsMode = mode;
                var defaults = AvailableSurroundings.FirstOrDefault(p => p.Id == mode);
                if (defaults != null)
                {
                    _environmentAtmosphere = defaults.Atmosphere;
                    if (mode == "counting_room")
                    {
                        if (_environmentTableThicknessMm <= 0.0) _environmentTableThicknessMm = defaults.TableThicknessMm;
                        if (_environmentTableWidthMm <= 0.0) _environmentTableWidthMm = defaults.TableWidthMm;
                        if (_environmentTableHeightMm <= 0.0) _environmentTableHeightMm = defaults.TableHeightMm;
                        if (_environmentRoomDistanceM <= 0.0) _environmentRoomDistanceM = defaults.RoomDistanceM;
                        if (_environmentCeilingHeightM <= 0.0) _environmentCeilingHeightM = defaults.CeilingHeightM;
                        if (_environmentWallThicknessMm <= 0.0) _environmentWallThicknessMm = defaults.WallThicknessMm;
                    }
                }

                SyncLegacyPresetFromModes();
                _environmentEdited = CheckEnvironmentEdited();

                OnPropertyChanged(nameof(SurroundingsMode));
                OnPropertyChanged(nameof(SelectedSurroundingsIndex));
                OnPropertyChanged(nameof(IsCountingRoom));
                OnPropertyChanged(nameof(EnvironmentAtmosphere));
                OnPropertyChanged(nameof(IsVacuumAtmosphere));
                OnPropertyChanged(nameof(SelectedAtmosphereIndex));
                OnPropertyChanged(nameof(AtmosphereDisplayName));
                OnPropertyChanged(nameof(IsEnvironmentEdited));
                OnPropertyChanged(nameof(IsCustomEnvironment));
                OnPropertyChanged(nameof(EnvironmentProvenance));
                OnPropertyChanged(nameof(EnvironmentTableThicknessMm));
                OnPropertyChanged(nameof(EnvironmentTableWidthMm));
                OnPropertyChanged(nameof(EnvironmentTableHeightMm));
                OnPropertyChanged(nameof(EnvironmentRoomDistanceM));
                OnPropertyChanged(nameof(EnvironmentCeilingHeightM));
                OnPropertyChanged(nameof(EnvironmentWallThicknessMm));
                OnPropertyChanged(nameof(ShieldingSummaryBadge));
                OnPropertyChanged(nameof(EnvironmentBadgeText));
                OnPropertyChanged(nameof(EnvironmentInfoText));
            }
            finally
            {
                _isApplyingEnvironmentPreset = false;
            }

            InvalidateDetectorSpectrum();
            GeometryChanged?.Invoke();
        }

        private void SyncLegacyPresetFromModes()
        {
            if (_surroundingsMode == "counting_room" && _shieldEnclosureMode == "none")
            {
                _environmentPresetId = "counting_room";
            }
            else if (_shieldEnclosureMode == "graded_cave" || _shieldEnclosureMode == "lead_castle")
            {
                _environmentPresetId = "lead_shield";
            }
            else if (SelectedEnvironmentPreset.Template == null)
            {
                _environmentPresetId = "bare";
            }
            _selectedEnvironmentPresetIndex = EnvironmentPresetLibrary.ResolvePresetIndex(_environmentPresetId);
            OnPropertyChanged(nameof(EnvironmentPresetId));
            OnPropertyChanged(nameof(SelectedEnvironmentPresetIndex));
            OnPropertyChanged(nameof(SelectedDisplayEnvironmentPresetIndex));
            OnPropertyChanged(nameof(SelectedEnvironmentPreset));
            OnPropertyChanged(nameof(EnvironmentPhysicsNote));
        }

        public void ResetShieldEnclosureToDefaults()
        {
            if (!CanEditParameters) return;
            ApplyShieldEnclosureMode(_shieldEnclosureMode);
        }

        public void ResetSurroundingsToDefaults()
        {
            if (!CanEditParameters) return;
            ApplySurroundingsMode(_surroundingsMode);
        }

        internal SetupTemplateApplyResult ApplyEnvironmentPresetSelection(int index, bool reset = false)
        {
            if (!CanEditParameters || index < 0 || index >= EnvironmentPresets.Count)
                return new SetupTemplateApplyResult { ErrorMessage = "The environment preset cannot be applied right now." };

            var preset = EnvironmentPresets[index];
            if (preset.Template is { } template)
                return ApplySetupTemplate(template);

            if (ActiveEnvironmentAccessory != null)
            {
                var candidate = CreateConfigurationWorkingCopy();
                candidate.ApplyEnvironmentEnclosureDefaults(index, reset);
                return ApplyComposedEnvironment(candidate);
            }

            RemovePresetEnvironmentObjects();
            ApplyEnvironmentEnclosureDefaults(index, reset);
            return new SetupTemplateApplyResult { Succeeded = true };
        }

        internal void ApplyEnvironmentEnclosureDefaults(int index, bool reset = false)
        {
            if (reset)
            {
                _rememberedTinThicknessMm = 1.5;
                _rememberedCopperThicknessMm = 1.0;
            }
            _selectedEnvironmentPresetIndex = index;
            var preset = EnvironmentPresets[index];
            ApplyEnvironmentPresetCore(preset, applyDimensions: reset || !preset.IsCustom);
        }

        public void ResetActiveEnvironmentPresetToDefaults() =>
            ApplyEnvironmentPresetSelection(_selectedEnvironmentPresetIndex, reset: true);

        private void ApplyEnvironmentPresetCore(EnvironmentPreset preset, bool applyDimensions)
        {
            _isApplyingEnvironmentPreset = true;
            try
            {
                EnvironmentPresetId = preset.Id;
                if (preset.Id == "graded_shield")
                {
                    _isGradedShieldEnabled = true;
                    _shieldEnclosureMode = "graded_cave";
                    _surroundingsMode = "open_atmosphere";
                }
                else if (preset.Id == "lead_shield")
                {
                    bool hasLinerDefaults = preset.TinThicknessMm > 0.0 || preset.CopperThicknessMm > 0.0;
                    _isGradedShieldEnabled = hasLinerDefaults;
                    _shieldEnclosureMode = hasLinerDefaults ? "graded_cave" : "lead_castle";
                    _surroundingsMode = "open_atmosphere";
                }
                else if (preset.Id == "counting_room")
                {
                    _isGradedShieldEnabled = false;
                    _shieldEnclosureMode = "none";
                    _surroundingsMode = "counting_room";
                }
                else
                {
                    _isGradedShieldEnabled = false;
                    _shieldEnclosureMode = "none";
                    _surroundingsMode = "open_atmosphere";
                }

                if (applyDimensions)
                {
                    EnvironmentLeadThicknessMm = preset.LeadThicknessMm;
                    EnvironmentTinThicknessMm = preset.TinThicknessMm;
                    EnvironmentCopperThicknessMm = preset.CopperThicknessMm;
                    EnvironmentCavityRadiusMm = preset.CavityRadiusMm;
                    EnvironmentCavityHeightMm = preset.CavityHeightMm;
                    EnvironmentTableThicknessMm = preset.TableThicknessMm;
                    EnvironmentTableHeightMm = preset.TableHeightMm;
                    EnvironmentRoomDistanceM = preset.RoomDistanceM;
                    EnvironmentCeilingHeightM = preset.CeilingHeightM;
                    EnvironmentTableWidthMm = preset.TableWidthMm;
                    EnvironmentWallThicknessMm = preset.WallThicknessMm;
                }
                DetectorTiltThetaDeg = preset.DefaultDetectorTiltDeg;
                _environmentEdited = preset.IsCustom || _environmentCustomObjects.Any(obj => obj.IsEnabled && !obj.IsPresetObject);

                OnPropertyChanged(nameof(ShieldEnclosureMode));
                OnPropertyChanged(nameof(SurroundingsMode));
                OnPropertyChanged(nameof(SelectedShieldEnclosureIndex));
                OnPropertyChanged(nameof(SelectedSurroundingsIndex));
                OnPropertyChanged(nameof(SelectedEnvironmentPresetIndex));
                OnPropertyChanged(nameof(SelectedDisplayEnvironmentPresetIndex));
                OnPropertyChanged(nameof(SelectedEnvironmentPreset));
                OnPropertyChanged(nameof(IsCustomEnvironmentPreset));
                OnPropertyChanged(nameof(IsCustomEnvironment));
                OnPropertyChanged(nameof(IsEnvironmentEdited));
                OnPropertyChanged(nameof(EnvironmentProvenance));
                OnPropertyChanged(nameof(IsShieldEnclosure));
                OnPropertyChanged(nameof(IsCountingRoom));
                OnPropertyChanged(nameof(HasLinerLayers));
                OnPropertyChanged(nameof(IsGradedShieldEnabled));
                OnPropertyChanged(nameof(EnvironmentPhysicsNote));
                OnPropertyChanged(nameof(EnvironmentInfoText));
                OnPropertyChanged(nameof(ShieldingSummaryBadge));
                OnPropertyChanged(nameof(EnvironmentBadgeText));
            }
            finally
            {
                _isApplyingEnvironmentPreset = false;
            }

            InvalidateDetectorSpectrum();
            GeometryChanged?.Invoke();
        }

        public void ResetActiveDetectorPresetToDefaults()
        {
            if (!CanEditParameters) return;
            if (SelectedPresetIndex < 0 || SelectedPresetIndex >= Presets.Count) return;
            ApplyPreset(SelectedPresetIndex);
            _detectorEdited = false;
            OnPropertyChanged(nameof(SelectedPresetIndex));
            OnPropertyChanged(nameof(BrowserDetectorPreset));
            OnPropertyChanged(nameof(SelectedDetectorPresetId));
            OnPropertyChanged(nameof(DetectorSummaryBadge));
            OnPropertyChanged(nameof(DetectorTechnicalSummary));
            OnPropertyChanged(nameof(ResolutionValidationMessage));
            InvalidateDetectorSpectrum();
            GeometryChanged?.Invoke();
        }

        public EnvironmentConfig CreateEnvironmentConfig() => new EnvironmentConfig
        {
            Preset = EnvironmentPresetId,
            ShieldEnclosure = _shieldEnclosureMode,
            Surroundings = _surroundingsMode,
            Atmosphere = EnvironmentAtmosphere,
            LeadThicknessMm = EnvironmentLeadThicknessMm,
            TinThicknessMm = EnvironmentTinThicknessMm,
            CopperThicknessMm = EnvironmentCopperThicknessMm,
            CavityRadiusMm = EnvironmentCavityRadiusMm,
            CavityHeightMm = EnvironmentCavityHeightMm,
            TableThicknessMm = EnvironmentTableThicknessMm,
            TableHeightMm = EnvironmentTableHeightMm,
            RoomDistanceM = EnvironmentRoomDistanceM,
            CeilingHeightM = EnvironmentCeilingHeightM,
            TableWidthMm = EnvironmentTableWidthMm,
            WallThicknessMm = EnvironmentWallThicknessMm,
            Provenance = EnvironmentProvenance,
            ShieldMaterial = EnvironmentShieldMaterial,
            TinLinerMaterial = EnvironmentTinLinerMaterial,
            CopperLinerMaterial = EnvironmentCopperLinerMaterial,
            TableMaterial = EnvironmentTableMaterial,
            WallMaterial = EnvironmentWallMaterial,
            CustomObjects = _environmentCustomObjects.Select(o => o.Clone()).ToList()
        };

        private void InitializeEnvironmentCustomObjects()
        {
            _environmentCustomObjects.CollectionChanged += OnEnvironmentCustomObjectsCollectionChanged;
        }

        private void RemovePresetEnvironmentObjects()
        {
            var presetObjects = _environmentCustomObjects.Where(obj => obj.IsPresetObject).ToArray();
            if (presetObjects.Length == 0) return;

            _suppressEnvironmentCustomObjectsEvents = true;
            try
            {
                foreach (var obj in presetObjects)
                    _environmentCustomObjects.Remove(obj);
            }
            finally
            {
                _suppressEnvironmentCustomObjectsEvents = false;
            }
            NotifyEnvironmentCustomObjectsListChanged();
        }

        private void AttachEnvironmentCustomObjectHandlers(IEnumerable<EnvironmentCustomObject> items)
        {
            foreach (var item in items)
            {
                if (item != null && _trackedEnvironmentCustomObjects.Add(item))
                {
                    item.PropertyChanged += OnEnvironmentCustomObjectPropertyChanged;
                }
            }
        }

        private void DetachAllEnvironmentCustomObjectHandlers()
        {
            foreach (var item in _trackedEnvironmentCustomObjects)
            {
                item.PropertyChanged -= OnEnvironmentCustomObjectPropertyChanged;
            }
            _trackedEnvironmentCustomObjects.Clear();
        }

        private void OnEnvironmentCustomObjectsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
            {
                DetachAllEnvironmentCustomObjectHandlers();
                AttachEnvironmentCustomObjectHandlers(_environmentCustomObjects);
            }
            else
            {
                if (e.OldItems != null)
                {
                    foreach (EnvironmentCustomObject oldItem in e.OldItems)
                    {
                        if (_trackedEnvironmentCustomObjects.Remove(oldItem))
                        {
                            oldItem.PropertyChanged -= OnEnvironmentCustomObjectPropertyChanged;
                        }
                    }
                }
                if (e.NewItems != null)
                {
                    AttachEnvironmentCustomObjectHandlers(e.NewItems.OfType<EnvironmentCustomObject>());
                }
            }

            if (_suppressEnvironmentCustomObjectsEvents) return;

            bool affectsActivePhysics = (e.NewItems?.OfType<EnvironmentCustomObject>().Any(o => o.IsEnabled) ?? false) ||
                                        (e.OldItems?.OfType<EnvironmentCustomObject>().Any(o => o.IsEnabled) ?? false) ||
                                        e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset ||
                                        e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Move;
            if (affectsActivePhysics)
            {
                _environmentEdited = true;
                OnPropertyChanged(nameof(IsEnvironmentEdited));
                OnPropertyChanged(nameof(EnvironmentProvenance));
            }
            NotifyEnvironmentCustomObjectsListChanged();
            GeometryChanged?.Invoke();
        }

        private void OnEnvironmentCustomObjectPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_suppressEnvironmentCustomObjectsEvents) return;

            bool affectsEnabledPhysics = !EnvironmentCustomObject.IsCosmeticPropertyName(e.PropertyName) &&
                                         ((sender is EnvironmentCustomObject obj && obj.IsEnabled) ||
                                          e.PropertyName == nameof(EnvironmentCustomObject.IsEnabled));
            if (affectsEnabledPhysics)
            {
                _environmentEdited = true;
                OnPropertyChanged(nameof(IsEnvironmentEdited));
                OnPropertyChanged(nameof(EnvironmentProvenance));
            }
            if (e.PropertyName == nameof(EnvironmentCustomObject.IsEnabled) && sender is EnvironmentCustomObject accessory && accessory.IsAccessoryObject)
                OnPropertyChanged(nameof(NarrowBeamApertureEnabled));
            GeometryChanged?.Invoke();
        }

        // Radionuclide Library Properties
        public int SelectedNuclideIndex
        {
            get => _selectedNuclideIndex;
            set
            {
                if (!CanEditParameters) return;
                if (value < 0 || value >= Nuclides.Count) return;

                // Historical series entries describe inventories, never a primordial ion.
                string? seriesPreset = Nuclides[value].Id switch
                {
                    "Th232_series" => "th232_eq_gamma_roots",
                    "U238_series" => "ra226_eq_lower_gamma_roots",
                    _ => null
                };
                if (seriesPreset != null)
                {
                    _selectedNuclideIndex = value;
                    OnPropertyChanged(nameof(SelectedNuclideIndex));
                    OnPropertyChanged(nameof(SelectedNuclide));
                    OnPropertyChanged(nameof(NuclideInfoText));
                    ApplyCocktailPresetById(seriesPreset);
                    return;
                }

                _selectedNuclideIndex = value;
                OnPropertyChanged(nameof(SelectedNuclideIndex));
                OnPropertyChanged(nameof(SelectedNuclide));
                OnPropertyChanged(nameof(NuclideInfoText));

                _selectedCocktailPresetIndex = -1;
                OnPropertyChanged(nameof(SelectedCocktailPresetIndex));

                if (SelectedEmissionMode != SourceEmissionMode.RadioactiveDecay)
                {
                    _selectedEmissionMode = SourceEmissionMode.RadioactiveDecay;
                    OnPropertyChanged(nameof(SelectedEmissionMode));
                    OnPropertyChanged(nameof(SelectedEmissionModeIndex));
                    OnPropertyChanged(nameof(IsRadioactiveDecayMode));
                    OnPropertyChanged(nameof(IsDiscreteLinesMode));
                    OnPropertyChanged(nameof(IsHistogramSpectrumMode));
                    NotifyDecayTimingPresentationChanged();
                }

                var nuclide = SelectedNuclide;
                MaxEnergyKeV = nuclide.DefaultMaxEnergyKeV;
                NotifyCalculatedActivityProperties();
                SyncActiveNuclides(forceReset: true);
                InvalidateDetectorSpectrum();
                RefreshExpectedEmissionLines();
                UpdateRoiSeedingForCurrentMode();
            }
        }

        public NuclideDefinition SelectedNuclide
        {
            get
            {
                if (_selectedNuclideIndex >= 0 && _selectedNuclideIndex < Nuclides.Count)
                    return Nuclides[_selectedNuclideIndex];
                return Nuclides[0];
            }
            set
            {
                if (!CanEditParameters) return;
                if (value != null)
                {
                    for (int i = 0; i < Nuclides.Count; i++)
                    {
                        if (string.Equals(Nuclides[i].Id, value.Id, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(Nuclides[i].Name, value.Name, StringComparison.OrdinalIgnoreCase))
                        {
                            SelectedNuclideIndex = i;
                            return;
                        }
                    }
                }
            }
        }

        public string NuclideInfoText
        {
            get
            {
                if (SelectedEmissionMode == SourceEmissionMode.RadioactiveDecay &&
                    _selectedCocktailPresetIndex >= 0 && _selectedCocktailPresetIndex < CocktailPresets.Count)
                    return CocktailPresets[_selectedCocktailPresetIndex].Description;
                var n = SelectedNuclide;
                string modeDesc = n.SourceType == NuclideSourceType.RadioactiveIon
                    ? $"Radioactive Ion Decay (Z={n.Z}, A={n.A}, isomer {n.IsomerLevel})"
                    : (n.IsCascade ? "Prompt Coincident Cascade" : $"{n.DiscreteLines.Count} Discrete Gamma Line(s)");
                return $"Half-life: {n.HalfLifeDisplay} • {modeDesc}";
            }
        }

        public double ActivityKBq
        {
            get => _activityKBq;
            set
            {
                if (SetField(ref _activityKBq, value))
                {
                    OnPropertyChanged(nameof(ActivityMicroCi));
                    NotifyCalculatedActivityProperties();
                    SyncActiveNuclides();
                }
            }
        }

        public double ActivityMicroCi
        {
            get => Math.Round(_activityKBq / 37.0, 4);
            set => ActivityKBq = Math.Round(value * 37.0, 3);
        }

        // Emission Mode Controls
        public SourceEmissionMode SelectedEmissionMode
        {
            get => _selectedEmissionMode;
            set
            {
                if (SetField(ref _selectedEmissionMode, value))
                {
                    OnPropertyChanged(nameof(SelectedEmissionModeIndex));
                    OnPropertyChanged(nameof(IsRadioactiveDecayMode));
                    OnPropertyChanged(nameof(IsDiscreteLinesMode));
                    OnPropertyChanged(nameof(IsHistogramSpectrumMode));
                    OnPropertyChanged(nameof(SourceSummaryBadge));

                    // Adapt MaxEnergyKeV to the active mode content
                    switch (value)
                    {
                        case SourceEmissionMode.RadioactiveDecay:
                            if (ActiveNuclides.Count > 0)
                            {
                                double maxE = ActiveNuclides.Where(n => n.IsEnabled).Select(n => n.Nuclide.DefaultMaxEnergyKeV).DefaultIfEmpty(SelectedNuclide.DefaultMaxEnergyKeV).Max();
                                MaxEnergyKeV = maxE;
                            }
                            else
                            {
                                MaxEnergyKeV = SelectedNuclide.DefaultMaxEnergyKeV;
                            }
                            break;
                        case SourceEmissionMode.DiscreteLines:
                            if (DiscreteLines.Count > 0)
                            {
                                double maxLine = DiscreteLines.Max(l => l.EnergyKeV);
                                double maxE = maxLine * 1.25;
                                MaxEnergyKeV = Math.Ceiling(maxE / 500.0) * 500.0;
                            }
                            break;
                        case SourceEmissionMode.HistogramSpectrum:
                            if (SpectrumBins.Count > 0)
                            {
                                double maxE = SpectrumBins.Max(b => b.EMaxKeV) * 1.15;
                                MaxEnergyKeV = Math.Max(100.0, Math.Ceiling(maxE / 100.0) * 100.0);
                            }
                            break;
                    }

                    NotifyDecayTimingPresentationChanged();
                    RefreshExpectedEmissionLines();
                    UpdateRoiSeedingForCurrentMode();
                    InvalidateDetectorSpectrum();
                    NotifyBatchIncrement();
                    OnPropertyChanged(nameof(IsParentPhotonNormalization));
                    OnPropertyChanged(nameof(CanEditPhotonRate));
                    OnPropertyChanged(nameof(EffectiveEmissionRate));
                    OnPropertyChanged(nameof(PhotonSourceSummary));
                }
            }
        }

        public int SelectedEmissionModeIndex
        {
            get => (int)_selectedEmissionMode;
            set
            {
                if (value >= 0 && value <= 2 && (int)_selectedEmissionMode != value)
                {
                    SelectedEmissionMode = (SourceEmissionMode)value;
                }
            }
        }

        public bool IsRadioactiveDecayMode => _selectedEmissionMode == SourceEmissionMode.RadioactiveDecay;
        public bool IsDiscreteLinesMode => _selectedEmissionMode == SourceEmissionMode.DiscreteLines;
        public bool IsHistogramSpectrumMode => _selectedEmissionMode == SourceEmissionMode.HistogramSpectrum;

        // Multi-Nuclide Cocktail Library & Presets
        public ObservableCollection<SourceNuclideItem> ActiveNuclides { get; } = new AcquisitionSettingsCollection<SourceNuclideItem>();
        public IReadOnlyList<NuclideCocktailPreset> CocktailPresets => NuclideCocktailPresetLibrary.Presets;

        public void ApplyCocktailPresetById(string id)
        {
            if (!CanEditParameters) return;
            int index = CocktailPresets.ToList().FindIndex(p => p.Id == id);
            if (index < 0) throw new ArgumentException($"Unknown source preset: {id}", nameof(id));
            SelectedCocktailPresetIndex = index;
        }

        public int SelectedCocktailPresetIndex
        {
            get => _selectedCocktailPresetIndex;
            set
            {
                if (!CanEditParameters) return;
                _selectedCocktailPresetIndex = value;
                OnPropertyChanged(nameof(SelectedCocktailPresetIndex));
                if (value >= 0 && value < CocktailPresets.Count)
                {
                    ApplyCocktailPreset(CocktailPresets[value]);
                }
            }
        }

        public int SelectedAddNuclideIndex
        {
            get => _selectedAddNuclideIndex;
            set
            {
                if (SetField(ref _selectedAddNuclideIndex, value))
                {
                    OnPropertyChanged(nameof(SelectedAddNuclide));
                    SyncNuclidePickerFromAddNuclideIndex();
                }
            }
        }

        public NuclideDefinition SelectedAddNuclide =>
            (_selectedAddNuclideIndex >= 0 && _selectedAddNuclideIndex < Nuclides.Count) ? Nuclides[_selectedAddNuclideIndex] : Nuclides[0];

        public void AddSelectedNuclideToCocktail()
        {
            AddNuclideToCocktail(SelectedAddNuclide);
        }

        private void SyncSingleNuclideSelectionFromActiveNuclides()
        {
            if (ActiveNuclides.Count != 1 || ActiveNuclides[0].Nuclide == null) return;
            for (int i = 0; i < Nuclides.Count; i++)
            {
                if (string.Equals(Nuclides[i].Id, ActiveNuclides[0].Nuclide.Id, StringComparison.OrdinalIgnoreCase))
                {
                    _selectedNuclideIndex = i;
                    OnPropertyChanged(nameof(SelectedNuclideIndex));
                    OnPropertyChanged(nameof(SelectedNuclide));
                    OnPropertyChanged(nameof(NuclideInfoText));
                    break;
                }
            }
        }

        public void AddNuclideToCocktail(NuclideDefinition? nuclide)
        {
            if (!CanEditParameters || nuclide == null) return;
            if (nuclide.SourceType != NuclideSourceType.RadioactiveIon)
            {
                StatusText = "Choose the equilibrium source preset for a decay series, or add its individual physical nuclides.";
                return;
            }
            bool wasEmpty = ActiveNuclides.Count == 0;
            var item = new SourceNuclideItem(nuclide, 37.0);
            item.UpdateTiming(CoolingTimeMinutes, LiveTimeSeconds);
            item.PropertyChanged += (s, e) => NotifyCocktailMetrics();
            ActiveNuclides.Add(item);
            _selectedCocktailPresetIndex = -1;
            OnPropertyChanged(nameof(SelectedCocktailPresetIndex));
            if (wasEmpty)
            {
                SyncSingleNuclideSelectionFromActiveNuclides();
                MaxEnergyKeV = nuclide.DefaultMaxEnergyKeV;
            }
            else if (nuclide.DefaultMaxEnergyKeV > MaxEnergyKeV)
            {
                MaxEnergyKeV = nuclide.DefaultMaxEnergyKeV;
            }
            InvalidateDetectorSpectrum();
            RefreshExpectedEmissionLines();
            UpdateRoiSeedingForCurrentMode();
            NotifyCocktailMetrics();
        }

        public void RemoveNuclideFromCocktail(SourceNuclideItem item)
        {
            if (!CanEditParameters) return;
            if (ActiveNuclides.Contains(item))
            {
                ActiveNuclides.Remove(item);
                _selectedCocktailPresetIndex = -1;
                OnPropertyChanged(nameof(SelectedCocktailPresetIndex));

                SyncSingleNuclideSelectionFromActiveNuclides();

                if (ActiveNuclides.Count > 0)
                {
                    double maxE = ActiveNuclides.Where(n => n.IsEnabled)
                        .Select(n => n.Nuclide.DefaultMaxEnergyKeV)
                        .DefaultIfEmpty(ActiveNuclides.Select(n => n.Nuclide.DefaultMaxEnergyKeV).DefaultIfEmpty(SelectedNuclide.DefaultMaxEnergyKeV).Max())
                        .Max();
                    MaxEnergyKeV = maxE;
                }

                InvalidateDetectorSpectrum();
                RefreshExpectedEmissionLines();
                UpdateRoiSeedingForCurrentMode();
                NotifyCocktailMetrics();
            }
        }

        public void ApplyCocktailPreset(NuclideCocktailPreset preset)
        {
            if (!CanEditParameters) return;
            // Resolve every component before changing state; unknown IDs must never select the library's fallback nuclide.
            var resolved = preset.Components.Select(comp => (Component: comp,
                Nuclide: GammaSandbox.Services.RadionuclideLibraryService.Instance.FindById(comp.NuclideId)
                    ?? throw new ArgumentException("Preset nuclide is unavailable: " + comp.NuclideId))).ToList();
            if (SelectedEmissionMode != SourceEmissionMode.RadioactiveDecay)
            {
                _selectedEmissionMode = SourceEmissionMode.RadioactiveDecay;
                OnPropertyChanged(nameof(SelectedEmissionMode));
                OnPropertyChanged(nameof(SelectedEmissionModeIndex));
                OnPropertyChanged(nameof(IsRadioactiveDecayMode));
                OnPropertyChanged(nameof(IsDiscreteLinesMode));
                OnPropertyChanged(nameof(IsHistogramSpectrumMode));
            }

            ActiveNuclides.Clear();
            double maxE = 0.0;
            foreach (var (comp, nucl) in resolved)
            {
                if (nucl != null)
                {
                    var item = new SourceNuclideItem(nucl, comp.ActivityKBq, preset.Support);
                    item.UpdateTiming(CoolingTimeMinutes, LiveTimeSeconds);
                    item.PropertyChanged += (s, e) => NotifyCocktailMetrics();
                    ActiveNuclides.Add(item);
                    if (nucl.DefaultMaxEnergyKeV > maxE) maxE = nucl.DefaultMaxEnergyKeV;
                }
            }
            if (maxE > 0)
            {
                MaxEnergyKeV = maxE;
            }
            SyncSingleNuclideSelectionFromActiveNuclides();
            OnPropertyChanged(nameof(NuclideInfoText));
            InvalidateDetectorSpectrum();
            RefreshExpectedEmissionLines();
            UpdateRoiSeedingForCurrentMode();
            NotifyCocktailMetrics();
        }

        public void SyncActiveNuclides(bool forceReset = false)
        {
            if (!CanEditParameters) return;
            if (forceReset || ActiveNuclides.Count != 1)
            {
                ActiveNuclides.Clear();
                var item = new SourceNuclideItem(SelectedNuclide, ActivityKBq);
                item.UpdateTiming(CoolingTimeMinutes, LiveTimeSeconds);
                item.PropertyChanged += (s, e) => NotifyCocktailMetrics();
                ActiveNuclides.Add(item);
            }
            else
            {
                ActiveNuclides[0].Nuclide = SelectedNuclide;
                ActiveNuclides[0].ActivityKBq = ActivityKBq;
                ActiveNuclides[0].IsEnabled = true;
                ActiveNuclides[0].UpdateTiming(CoolingTimeMinutes, LiveTimeSeconds);
            }
            NotifyCocktailMetrics();
        }

        public bool HasNoActiveNuclides => ActiveNuclides.Count == 0;
        public double TotalCocktailActivityKBq => ActiveNuclides.Where(n => n.IsEnabled).Sum(n => n.CurrentActivityKBq);
        public string TotalCocktailActivityText => $"{TotalCocktailActivityKBq:N2} kBq ({TotalCocktailActivityKBq / 37.0:N3} μCi)" +
            (ActiveNuclides.Any(n => n.IsEnabled && n.Support != null) ? " • supported root activity" : "");
        public double TotalCocktailExpectedDecays => ActiveNuclides.Where(n => n.IsEnabled).Sum(n => n.ExpectedDecays);
        public string TotalCocktailDecaysText => $"{TotalCocktailExpectedDecays:N0} total decays ({LiveTimeSeconds:F0}s live)";

        private void NotifyCocktailMetrics()
        {
            NotifyDecayTimingPresentationChanged();
            double rate = ActiveNuclides.Where(n => n.IsEnabled).Sum(n => n.CurrentActivityKBq) * 1000.0;
            if (_currentSpectrum?.EmissionMode == SourceEmissionMode.RadioactiveDecay)
            {
                bool compositionChanged = false;
                if (_currentSpectrum.NuclideMixture != null)
                {
                    var enabledItems = ActiveNuclides.Where(n => n.IsEnabled).ToList();
                    if (_currentSpectrum.NuclideMixture.Count != enabledItems.Count)
                    {
                        compositionChanged = true;
                    }
                    else
                    {
                        for (int i = 0; i < enabledItems.Count; i++)
                        {
                            if (_currentSpectrum.NuclideMixture[i].Nuclide?.Id != enabledItems[i].Nuclide?.Id ||
                                _currentSpectrum.NuclideMixture[i].Support != enabledItems[i].Support ||
                                Math.Abs(_currentSpectrum.NuclideMixture[i].ActivityKBq - enabledItems[i].ActivityKBq) > 1e-6)
                            {
                                compositionChanged = true;
                                break;
                            }
                        }
                    }
                }
                else if (ActiveNuclides.Count != 1 || ActiveNuclides[0].Nuclide?.Id != _currentSpectrum.Nuclide?.Id)
                {
                    compositionChanged = true;
                }

                if (compositionChanged || Math.Abs(_currentSpectrum.InitialEmissionRate - rate) > 1e-9)
                {
                    InvalidateDetectorSpectrum();
                }
            }
            NotifyBatchIncrement();
            // The transaction decides which analysis needs refreshing after all fields
            // are applied. An analysis-only setting must not replace existing ROIs.
            if (!_isApplyingTransaction)
            {
                RefreshExpectedEmissionLines();
                UpdateRoiSeedingForCurrentMode();
            }
            OnPropertyChanged(nameof(HasNoActiveNuclides));
            OnPropertyChanged(nameof(TotalCocktailActivityKBq));
            OnPropertyChanged(nameof(TotalCocktailActivityText));
            OnPropertyChanged(nameof(TotalCocktailExpectedDecays));
            OnPropertyChanged(nameof(TotalCocktailDecaysText));
            OnPropertyChanged(nameof(CurrentActivityText));
            OnPropertyChanged(nameof(ExpectedDecaysText));
            OnPropertyChanged(nameof(SourceSummaryBadge));
            SpectrumDisplayOptionsChanged?.Invoke();
        }

        // Discrete Photon Lines Mode
        public ObservableCollection<DiscreteLineItem> DiscreteLines { get; } = new AcquisitionSettingsCollection<DiscreteLineItem>();
        public IReadOnlyList<DiscreteLinesPreset> DiscreteLinePresets => DiscreteLinesPresetLibrary.Presets;

        public int SelectedDiscretePresetIndex
        {
            get => _selectedDiscretePresetIndex;
            set
            {
                if (SetField(ref _selectedDiscretePresetIndex, value))
                {
                    if (value >= 0 && value < DiscreteLinePresets.Count)
                    {
                        ApplyDiscreteLinesPreset(DiscreteLinePresets[value]);
                    }
                }
            }
        }

        public double NewLineEnergyKeV
        {
            get => _newLineEnergyKeV;
            set => SetField(ref _newLineEnergyKeV, value);
        }

        public double NewLineIntensity
        {
            get => _newLineIntensity;
            set => SetField(ref _newLineIntensity, value);
        }

        public string NewLineDescription
        {
            get => _newLineDescription;
            set => SetField(ref _newLineDescription, value);
        }

        public void AddDiscreteLine()
        {
            if (!CanEditParameters) return;
            if (NewLineEnergyKeV > 0 && NewLineIntensity > 0)
            {
                var line = new DiscreteLineItem(NewLineEnergyKeV, NewLineIntensity, NewLineDescription);
                line.PropertyChanged += (s, e) => HandleDiscreteLineEdit();
                DiscreteLines.Add(line);
                HandleDiscreteLineEdit();
                FormatDiscreteLinesAsText();
                UpdateRoiSeedingForCurrentMode();
                RefreshExpectedEmissionLines();
                InvalidateDetectorSpectrum();
                SpectrumDisplayOptionsChanged?.Invoke();
            }
        }

        public void RemoveDiscreteLine(DiscreteLineItem line)
        {
            if (!CanEditParameters) return;
            if (DiscreteLines.Count > 1 && DiscreteLines.Contains(line))
            {
                DiscreteLines.Remove(line);
                HandleDiscreteLineEdit();
                FormatDiscreteLinesAsText();
                UpdateRoiSeedingForCurrentMode();
                RefreshExpectedEmissionLines();
                InvalidateDetectorSpectrum();
                SpectrumDisplayOptionsChanged?.Invoke();
            }
        }

        public void ClearDiscreteLines()
        {
            if (!CanEditParameters) return;
            DiscreteLines.Clear();
            HandleDiscreteLineEdit();
            FormatDiscreteLinesAsText();
            UpdateRoiSeedingForCurrentMode();
            RefreshExpectedEmissionLines();
            InvalidateDetectorSpectrum();
            SpectrumDisplayOptionsChanged?.Invoke();
        }

        public void ApplyDiscreteLinesPreset(DiscreteLinesPreset preset)
        {
            if (!CanEditParameters) return;
            var evaluation = EquilibriumPhotonLibrary.Find(preset.Id);
            _photonPresetId = evaluation?.Id;
            _photonPresetRevision = evaluation?.Revision ?? 0;
            _photonNormalizationIndex = evaluation == null ? 0 : 1;
            DiscreteLines.Clear();
            double maxE = 1000.0;
            foreach (var l in preset.Lines)
            {
                var item = new DiscreteLineItem(l.EnergyKeV, l.Intensity, l.Description);
                item.PropertyChanged += (s, e) => HandleDiscreteLineEdit();
                DiscreteLines.Add(item);
                if (l.EnergyKeV * 1.25 > maxE) maxE = l.EnergyKeV * 1.25;
            }
            MaxEnergyKeV = Math.Ceiling(maxE / 500.0) * 500.0;
            NotifyPhotonSettingsChanged();
            FormatDiscreteLinesAsText();
            UpdateRoiSeedingForCurrentMode();
            RefreshExpectedEmissionLines();
            InvalidateDetectorSpectrum();
            SpectrumDisplayOptionsChanged?.Invoke();
        }

        public string DiscreteLinesTextInput
        {
            get => _discreteLinesTextInput;
            set => SetField(ref _discreteLinesTextInput, value);
        }

        public void ApplyDiscreteLinesFromText()
        {
            if (!CanEditParameters) return;
            if (string.IsNullOrWhiteSpace(_discreteLinesTextInput)) return;
            var parsed = new List<DiscreteLineItem>();
            var lines = _discreteLinesTextInput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                var trimmed = rawLine.Trim();
                if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("#") || trimmed.StartsWith("//")) continue;

                if (trimmed.Contains(',') || trimmed.Contains(';'))
                {
                    var parts = trimmed.Split(new[] { ',', ';' });
                    if (parts.Length >= 1 && double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double energy))
                    {
                        double intensity = 1.0;
                        if (parts.Length >= 2 && double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedInt))
                        {
                            intensity = parsedInt;
                        }

                        string desc = $"{energy:F1} keV";

                        if (parts.Length >= 3)
                        {
                            string p2 = parts[2].Trim();
                            // Accept the obsolete group column in saved text, without changing photon multiplicity.
                            if (int.TryParse(p2, out _))
                            {
                                if (parts.Length >= 4)
                                {
                                    desc = string.Join(",", parts.Skip(3)).Trim();
                                }
                            }
                            else
                            {
                                desc = string.Join(",", parts.Skip(2)).Trim();
                            }
                        }
                        parsed.Add(new DiscreteLineItem(energy, intensity, desc));
                    }
                }
                else
                {
                    var tokens = trimmed.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (tokens.Length >= 1 && double.TryParse(tokens[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double energy))
                    {
                        double intensity = 1.0;
                        string desc = $"{energy:F1} keV";
                        if (tokens.Length >= 2 && double.TryParse(tokens[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedInt))
                        {
                            intensity = parsedInt;
                        }
                        if (tokens.Length >= 3)
                        {
                            if (int.TryParse(tokens[2], out _))
                            {
                                if (tokens.Length >= 4)
                                    desc = string.Join(" ", tokens.Skip(3));
                            }
                            else
                            {
                                desc = string.Join(" ", tokens.Skip(2));
                            }
                        }
                        parsed.Add(new DiscreteLineItem(energy, intensity, desc));
                    }
                }
            }

            if (parsed.Count > 0)
            {
                DiscreteLines.Clear();
                foreach (var item in parsed)
                {
                    item.PropertyChanged += (s, e) => HandleDiscreteLineEdit();
                    DiscreteLines.Add(item);
                }
                HandleDiscreteLineEdit();
                double maxLine = DiscreteLines.Max(l => l.EnergyKeV);
                double maxE = maxLine * 1.25;
                if (maxE > MaxEnergyKeV) MaxEnergyKeV = Math.Ceiling(maxE / 500.0) * 500.0;
                FormatDiscreteLinesAsText();
                UpdateRoiSeedingForCurrentMode();
                RefreshExpectedEmissionLines();
                InvalidateDetectorSpectrum();
                SpectrumDisplayOptionsChanged?.Invoke();
            }
        }

        public void FormatDiscreteLinesAsText()
        {
            var sb = new StringBuilder();
            foreach (var l in DiscreteLines)
            {
                sb.AppendLine($"{l.EnergyKeV:F2}, {l.Intensity:G17}, {l.Description}");
            }
            _discreteLinesTextInput = sb.ToString();
            OnPropertyChanged(nameof(DiscreteLinesTextInput));
            OnPropertyChanged(nameof(SourceSummaryBadge));
        }

        // Continuous / Histogram Spectrum Mode
        public ObservableCollection<SpectrumBinItem> SpectrumBins { get; } = new AcquisitionSettingsCollection<SpectrumBinItem>();
        public IReadOnlyList<SpectrumBinsPreset> SpectrumBinPresets => SpectrumBinsPresetLibrary.Presets;

        public int SelectedSpectrumPresetIndex
        {
            get => _selectedSpectrumPresetIndex;
            set
            {
                if (SetField(ref _selectedSpectrumPresetIndex, value))
                {
                    if (value >= 0 && value < SpectrumBinPresets.Count)
                    {
                        ApplySpectrumBinPreset(SpectrumBinPresets[value]);
                    }
                }
            }
        }

        public void ApplySpectrumBinPreset(SpectrumBinsPreset preset)
        {
            if (!CanEditParameters) return;
            SpectrumBins.Clear();
            double maxE = 100.0;
            foreach (var b in preset.Bins)
            {
                var item = new SpectrumBinItem(b.EMinKeV, b.EMaxKeV, b.Weight);
                item.PropertyChanged += (s, e) => { FormatSpectrumBinsAsText(); OnPropertyChanged(nameof(SpectrumEnergyRangeText)); };
                SpectrumBins.Add(item);
                if (b.EMaxKeV > maxE) maxE = b.EMaxKeV;
            }
            MaxEnergyKeV = Math.Max(100.0, Math.Ceiling(maxE * 1.15 / 100.0) * 100.0);
            FormatSpectrumBinsAsText();
            OnPropertyChanged(nameof(SpectrumEnergyRangeText));
            UpdateRoiSeedingForCurrentMode();
            InvalidateDetectorSpectrum();
        }

        public string SpectrumBinsTextInput
        {
            get => _spectrumBinsTextInput;
            set => SetField(ref _spectrumBinsTextInput, value);
        }

        public void ApplySpectrumBinsFromText()
        {
            if (!CanEditParameters) return;
            if (string.IsNullOrWhiteSpace(_spectrumBinsTextInput)) return;
            var parsed = new List<SpectrumBinItem>();
            var lines = _spectrumBinsTextInput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                var trimmed = rawLine.Trim();
                if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("#") || trimmed.StartsWith("//")) continue;
                var tokens = trimmed.Split(new[] { ',', ';', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length >= 3 &&
                    double.TryParse(tokens[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double emin) &&
                    double.TryParse(tokens[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double emax) &&
                    double.TryParse(tokens[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double weight))
                {
                    if (emax > emin && weight >= 0.0)
                    {
                        parsed.Add(new SpectrumBinItem(emin, emax, weight));
                    }
                }
            }

            if (parsed.Count > 0)
            {
                SpectrumBins.Clear();
                foreach (var item in parsed)
                {
                    item.PropertyChanged += (s, e) => { FormatSpectrumBinsAsText(); OnPropertyChanged(nameof(SpectrumEnergyRangeText)); };
                    SpectrumBins.Add(item);
                }
                double maxE = SpectrumBins.Max(b => b.EMaxKeV) * 1.15;
                if (maxE > MaxEnergyKeV) MaxEnergyKeV = Math.Ceiling(maxE / 100.0) * 100.0;
                FormatSpectrumBinsAsText();
                OnPropertyChanged(nameof(SpectrumEnergyRangeText));
                UpdateRoiSeedingForCurrentMode();
                InvalidateDetectorSpectrum();
            }
        }

        public void FormatSpectrumBinsAsText()
        {
            var sb = new StringBuilder();
            foreach (var b in SpectrumBins)
            {
                sb.AppendLine($"{b.EMinKeV:F1}, {b.EMaxKeV:F1}, {b.Weight:F2}");
            }
            _spectrumBinsTextInput = sb.ToString();
            OnPropertyChanged(nameof(SpectrumBinsTextInput));
            OnPropertyChanged(nameof(SourceSummaryBadge));
        }

        public string SpectrumEnergyRangeText
        {
            get
            {
                if (SpectrumBins.Count == 0) return "0 bins";
                return $"{SpectrumBins.Count} Bins ({SpectrumBins.Min(b => b.EMinKeV):F0} – {SpectrumBins.Max(b => b.EMaxKeV):F0} keV)";
            }
        }

        public double CoolingTimeMinutes
        {
            get => _coolingTimeMinutes;
            set
            {
                if (SetField(ref _coolingTimeMinutes, value))
                {
                    foreach (var item in ActiveNuclides)
                    {
                        item.UpdateTiming(_coolingTimeMinutes, _liveTimeSeconds);
                    }
                    NotifyCalculatedActivityProperties();
                    if (IsParentPhotonNormalization) NotifyPhotonSettingsChanged();
                }
            }
        }

        public double LiveTimeSeconds
        {
            get => _liveTimeSeconds;
            set
            {
                if (SetField(ref _liveTimeSeconds, value))
                {
                    foreach (var item in ActiveNuclides)
                    {
                        item.UpdateTiming(_coolingTimeMinutes, _liveTimeSeconds);
                    }
                    NotifyCalculatedActivityProperties();
                }
            }
        }

        public double StandoffDistanceMm
        {
            get => _standoffDistanceMm;
            set
            {
                if (SetField(ref _standoffDistanceMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double SourceXMm
        {
            get => _sourceXMm;
            set
            {
                if (SetField(ref _sourceXMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double SourceYMm
        {
            get => _sourceYMm;
            set
            {
                if (SetField(ref _sourceYMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double SourceZMm
        {
            get => _sourceZMm;
            set
            {
                if (SetField(ref _sourceZMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double SourceDiskRadiusMm
        {
            get => _sourceDiskRadiusMm;
            set
            {
                if (SetField(ref _sourceDiskRadiusMm, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double SourceTiltThetaDeg
        {
            get => _sourceTiltThetaDeg;
            set
            {
                if (SetField(ref _sourceTiltThetaDeg, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double SourceAzimuthPhiDeg
        {
            get => _sourceAzimuthPhiDeg;
            set
            {
                if (SetField(ref _sourceAzimuthPhiDeg, value))
                {
                    InvalidateDetectorSpectrum();
                    GeometryChanged?.Invoke();
                }
            }
        }

        public double SourceThetaDeg
        {
            get => SourceTiltThetaDeg;
            set => SourceTiltThetaDeg = value;
        }

        public double SourcePhiDeg
        {
            get => SourceAzimuthPhiDeg;
            set => SourceAzimuthPhiDeg = value;
        }

        // Calculated Activity & Timing Metrics
        public string CurrentActivityText
        {
            get
            {
                if (_currentSpectrum?.EmissionMode == SourceEmissionMode.RadioactiveDecay)
                    return $"{_currentSpectrum.CurrentActivityKBq:G6} kBq (current)";
                if (ActiveNuclides.Count > 1 || ActiveNuclides.Count == 0 || !ActiveNuclides[0].IsEnabled)
                {
                    return TotalCocktailActivityText;
                }
                double bq = _activityKBq * 1000.0;
                double coolSec = _coolingTimeMinutes * 60.0;
                double curBq = NuclideDefinition.CalculateActivityAtTime(bq, SelectedNuclide.HalfLifeSeconds, coolSec);
                double curKBq = curBq / 1000.0;
                double curUCi = curKBq / 37.0;
                return $"{curKBq:N2} kBq ({curUCi:N3} μCi)";
            }
        }

        public string ExpectedDecaysText
        {
            get
            {
                if (ActiveNuclides.Count > 1 || ActiveNuclides.Count == 0 || !ActiveNuclides[0].IsEnabled)
                {
                    return TotalCocktailDecaysText;
                }
                double bq = _activityKBq * 1000.0;
                double coolSec = _coolingTimeMinutes * 60.0;
                double decays = NuclideDefinition.CalculateExpectedDecays(bq, SelectedNuclide.HalfLifeSeconds, coolSec, _liveTimeSeconds);
                return $"{decays:N0} decays in {_liveTimeSeconds:F0}s live time";
            }
        }

        public string PhysicalCountsMetricText
        {
            get
            {
                if (_currentSpectrum == null) return "—";
                return $"{_currentSpectrum.TotalPhysicalCounts:N0} physical counts";
            }
        }

        public string CpsRateMetricText
        {
            get
            {
                if (_currentSpectrum == null) return "—";
                return $"{_currentSpectrum.TotalCPS:N1} CPS";
            }
        }

        public string DetectorEfficiencyMetricText
        {
            get
            {
                if (_currentSpectrum == null) return "—";
                return $"{_currentSpectrum.AbsoluteEfficiencyPct:F2}% absolute";
            }
        }

        private void NotifyCalculatedActivityProperties()
        {
            OnPropertyChanged(nameof(SelectedNuclide));
            OnPropertyChanged(nameof(NuclideInfoText));
            OnPropertyChanged(nameof(ActivityMicroCi));
            OnPropertyChanged(nameof(CurrentActivityText));
            OnPropertyChanged(nameof(ExpectedDecaysText));
            OnPropertyChanged(nameof(PhysicalCountsMetricText));
            OnPropertyChanged(nameof(CpsRateMetricText));
            OnPropertyChanged(nameof(DetectorEfficiencyMetricText));
        }

        public long TotalEvents
        {
            get => _totalEvents;
            set
            {
                if (!CanEditParameters && !_updatingBatchIncrement) return;
                bool changedMode = !_updatingBatchIncrement && _batchIncrementUsesTime;
                if (!_updatingBatchIncrement) _batchIncrementUsesTime = false;
                if (SetField(ref _totalEvents, Math.Clamp(value, 1, 1_000_000_000)))
                {
                    OnPropertyChanged(nameof(AcquisitionSummaryBadge));
                    OnPropertyChanged(nameof(TotalEventsDecimal));
                    NotifyBatchIncrement();
                }
                else if (changedMode) NotifyBatchIncrement();
            }
        }

        public decimal TotalEventsDecimal
        {
            get => (decimal)_totalEvents;
            set => TotalEvents = (long)Math.Max(1, Math.Min(1_000_000_000, value));
        }

        private bool _batchIncrementUsesTime;
        private bool _updatingBatchIncrement;
        private double _requestedBatchTime;
        public IReadOnlyList<string> BatchIncrementModes { get; } = new[] { "+Histories", "+Live Time (s)" };
        public int BatchIncrementModeIndex
        {
            get => _batchIncrementUsesTime ? 1 : 0;
            set
            {
                if (!CanEditParameters) return;
                if ((value == 1) == _batchIncrementUsesTime) return;
                if (value == 1) _requestedBatchTime = BatchLiveTimeSeconds;
                _batchIncrementUsesTime = value == 1;
                NotifyBatchIncrement();
            }
        }
        public decimal BatchIncrementValue
        {
            get => _batchIncrementUsesTime ? (decimal)_requestedBatchTime : TotalEventsDecimal;
            set
            {
                if (!CanEditParameters) return;
                if (_batchIncrementUsesTime) BatchLiveTimeSeconds = (double)value;
                else
                {
                    TotalEventsDecimal = value;
                    // Return a clamped value to the editor even if the stored value
                    // was already at the one-history lower bound.
                    if (value != TotalEventsDecimal) OnPropertyChanged(nameof(BatchIncrementValue));
                }
            }
        }
        public decimal BatchIncrementStep => _batchIncrementUsesTime ? 0.1m : 100m;
        public string BatchIncrementFormat => _batchIncrementUsesTime ? "G8" : "N0";
        public string BatchIncrementEquivalent => _batchIncrementUsesTime
            ? $"≈ {TotalEvents:N0} histories" : $"≈ {BatchLiveTimeSeconds:G6} s live time";
        // Preserve the user's time increment as activity falls; explicit history edits
        // switch back to a fixed-history increment.
        public double BatchLiveTimeSeconds
        {
            get
            {
                var clock = TryAcquisitionClock;
                long start = _currentSpectrum?.TotalSimulatedHistories ?? 0;
                return clock == null ? 0 : clock.Duration(start, Math.Min(TotalEvents, clock.MaximumHistories - start));
            }
            set
            {
                if (!CanEditParameters) return;
                if (!double.IsFinite(value) || value < 0 || !double.IsFinite(AcquisitionEmissionRate) || AcquisitionEmissionRate <= 0)
                    return;
                _batchIncrementUsesTime = true;
                _requestedBatchTime = value;
                NotifyBatchIncrement();
            }
        }
        private double _effectiveEmissionRate = 10_000;
        public double EffectiveEmissionRate
        {
            get => IsParentPhotonNormalization ? CurrentPhotonSource!.CreateClock(_effectiveEmissionRate).InitialRate : _effectiveEmissionRate;
            set
            {
                if (IsParentPhotonNormalization) return;
                if (SetField(ref _effectiveEmissionRate, double.IsFinite(value) ? Math.Clamp(value, 0.000001, 1e12) : 10_000))
                {
                    InvalidateDetectorSpectrum();
                    NotifyBatchIncrement();
                    OnPropertyChanged(nameof(PhotonSourceSummary));
                }
            }
        }
        private AcquisitionClock? TryAcquisitionClock
        {
            get
            {
                if (_currentSpectrum != null) return _currentSpectrum.Clock;
                try { return AcquisitionClock.Create(SelectedEmissionMode, SelectedNuclide, ActivityKBq,
                    CoolingTimeMinutes * 60, EffectiveEmissionRate, ActiveNuclides.ToList(), CurrentPhotonSource); }
                catch (ArgumentException) { return null; }
            }
        }
        public AcquisitionClock ActiveAcquisitionClock => TryAcquisitionClock ?? throw new InvalidOperationException("Enable a source with positive activity.");
        public double AcquisitionEmissionRate => TryAcquisitionClock?.RateAtHistories(_currentSpectrum?.TotalSimulatedHistories ?? 0) ?? 0;
        public string AcquisitionMixtureText => SelectedEmissionMode == SourceEmissionMode.RadioactiveDecay
            ? TryAcquisitionClock?.DescribeAt(_currentSpectrum?.TotalSimulatedHistories ?? 0) ?? "No active source"
            : $"{AcquisitionEmissionRate:G6} photons/s";
        public string BatchIncrementText => $"Batch increment: +{TotalEvents:N0} histories • +{BatchLiveTimeSeconds:G6} s";
        private void NotifyBatchIncrement()
        {
            if (_batchIncrementUsesTime && !_updatingBatchIncrement && TryAcquisitionClock is { } clock)
            {
                _updatingBatchIncrement = true;
                try { TotalEvents = Math.Max(1, clock.HistoriesForDuration(_currentSpectrum?.TotalSimulatedHistories ?? 0, _requestedBatchTime)); }
                finally { _updatingBatchIncrement = false; }
            }
            OnPropertyChanged(nameof(BatchLiveTimeSeconds));
            OnPropertyChanged(nameof(BatchIncrementModeIndex));
            OnPropertyChanged(nameof(BatchIncrementValue));
            OnPropertyChanged(nameof(BatchIncrementStep));
            OnPropertyChanged(nameof(BatchIncrementFormat));
            OnPropertyChanged(nameof(BatchIncrementEquivalent));
            OnPropertyChanged(nameof(BatchIncrementText));
            OnPropertyChanged(nameof(AcquisitionEmissionRate));
            OnPropertyChanged(nameof(AcquisitionMixtureText));
        }
        private bool ValidateAcquisitionRate()
        {
            if (!double.IsFinite(AcquisitionEmissionRate) || AcquisitionEmissionRate <= 0)
            {
                StatusText = "Set a positive activity or emission rate before acquiring a spectrum.";
                return false;
            }
            return true;
        }
        public string CumulativeAcquisitionText => $"Cumulative Histories: {_currentSpectrum?.TotalSimulatedHistories ?? 0:N0} • Cumulative Effective Live Time: {_currentSpectrum?.LiveTimeSeconds ?? 0:G6} s";

        public string LiveHistoriesSimulatedText => _currentSpectrum != null ? $"{_currentSpectrum.Metadata.TotalEvents:N0}" : "0";
        public string LiveEffectiveTimeText => $"{_currentSpectrum?.LiveTimeSeconds ?? 0:G4}";
        public string LiveScoredHitsText => _currentSpectrum != null ? $"{_currentSpectrum.TotalScoredEvents:N0}" : "0";
        public string LiveCpsText => _currentSpectrum != null ? $"{_currentSpectrum.TotalCPS:F1}" : "0.0";
        public string LiveAcquisitionBadgeText => _currentSpectrum != null
            ? $"{_currentSpectrum.Metadata.TotalEvents:N0} evts  •  {_currentSpectrum.TotalScoredEvents:N0} hits  •  {_currentSpectrum.TotalCPS:F1} CPS"
            : "0 evts  •  0 hits  •  0.0 CPS";

        public void NotifyLiveAcquisitionProperties()
        {
            OnPropertyChanged(nameof(RunButtonText));
            NotifyBatchIncrement();
            RefreshMarkerCounts();
            OnPropertyChanged(nameof(CurrentActivityText));
            OnPropertyChanged(nameof(LiveEffectiveTimeText));
            OnPropertyChanged(nameof(CumulativeAcquisitionText));
            OnPropertyChanged(nameof(LiveHistoriesSimulatedText));
            OnPropertyChanged(nameof(LiveScoredHitsText));
            OnPropertyChanged(nameof(LiveCpsText));
            OnPropertyChanged(nameof(LiveAcquisitionBadgeText));
        }

        public static readonly IReadOnlyList<int> ChannelsList = new[] { 256, 512, 1024, 2048, 4096, 8192, 16384, 32768 };
        public static readonly IReadOnlyList<double> MaxEnergiesList = new[] { 1000.0, 2000.0, 3000.0 };

        public IReadOnlyList<int> AvailableChannels => ChannelsList;
        public IReadOnlyList<double> AvailableMaxEnergies => MaxEnergiesList;

        public double EnergyBinWidthKeV => (_channels > 0 && _maxEnergyKeV > 0) ? (_maxEnergyKeV / _channels) : 0.0;
        public string EnergyBinWidthText => $"{EnergyBinWidthKeV:F3} keV/ch";

        public int Channels
        {
            get => _channels;
            set
            {
                if (SetField(ref _channels, Math.Clamp(value, 64, 32768)))
                {
                    InvalidateDetectorSpectrum();
                    OnPropertyChanged(nameof(EnergyBinWidthKeV));
                    OnPropertyChanged(nameof(EnergyBinWidthText));
                }
            }
        }

        public double MaxEnergyKeV
        {
            get => _maxEnergyKeV;
            set
            {
                if (SetField(ref _maxEnergyKeV, value))
                {
                    InvalidateDetectorSpectrum();
                    OnPropertyChanged(nameof(EnergyBinWidthKeV));
                    OnPropertyChanged(nameof(EnergyBinWidthText));
                }
            }
        }

        public long Seed
        {
            get => _seed;
            set
            {
                if (SetField(ref _seed, value))
                {
                    InvalidateDetectorSpectrum();
                }
            }
        }

        public bool IsRunning
        {
            get => _isRunning;
            set
            {
                if (SetField(ref _isRunning, value))
                {
                    NotifySimulationBusyChanged();
                    OnPropertyChanged(nameof(CanRun));
                    OnPropertyChanged(nameof(CanEditParameters));
                    OnPropertyChanged(nameof(CanContinue));
                    OnPropertyChanged(nameof(CanClear));
                    OnPropertyChanged(nameof(CanClearTracks));
                    OnPropertyChanged(nameof(CanAdjustResolution));
                    OnPropertyChanged(nameof(CanTraceTrajectories));
                }
            }
        }

        public bool IsContinuousAcquiring
        {
            get => _isContinuousAcquiring;
            set
            {
                if (SetField(ref _isContinuousAcquiring, value))
                {
                    NotifySimulationBusyChanged();
                    OnPropertyChanged(nameof(CanRun));
                    OnPropertyChanged(nameof(CanEditParameters));
                    OnPropertyChanged(nameof(CanContinue));
                    OnPropertyChanged(nameof(CanClear));
                    OnPropertyChanged(nameof(CanClearTracks));
                    OnPropertyChanged(nameof(CanAdjustResolution));
                    OnPropertyChanged(nameof(ContinuousButtonText));
                    OnPropertyChanged(nameof(ContinuousButtonBackground));
                    OnPropertyChanged(nameof(ContinuousButtonToolTip));
                    OnPropertyChanged(nameof(CanTraceTrajectories));
                }
            }
        }

        public bool IsContinuousInitializing
        {
            get => _isContinuousInitializing;
            set
            {
                if (SetField(ref _isContinuousInitializing, value))
                {
                    if (!value) IsEngineInitializing = false;
                    OnPropertyChanged(nameof(ContinuousButtonText));
                    OnPropertyChanged(nameof(ContinuousButtonBackground));
                    OnPropertyChanged(nameof(ContinuousButtonToolTip));
                    OnPropertyChanged(nameof(CanAdjustResolution));
                }
            }
        }

        public bool IsTracingTrajectories
        {
            get => _isTracingTrajectories;
            set
            {
                if (SetField(ref _isTracingTrajectories, value))
                {
                    NotifySimulationBusyChanged();
                    OnPropertyChanged(nameof(CanRun));
                    OnPropertyChanged(nameof(CanEditParameters));
                    OnPropertyChanged(nameof(CanContinue));
                    OnPropertyChanged(nameof(CanClear));
                    OnPropertyChanged(nameof(CanClearTracks));
                    OnPropertyChanged(nameof(CanAdjustResolution));
                    OnPropertyChanged(nameof(CanTraceTrajectories));
                }
            }
        }

        private bool _isEngineInitializing;
        public bool IsEngineInitializing
        {
            get => _isEngineInitializing;
            private set
            {
                if (SetField(ref _isEngineInitializing, value))
                    OnPropertyChanged(nameof(IsStatusIndeterminate));
            }
        }

        private bool _isEngineWarmingUp;
        private bool _warmupFeedbackSuppressed;
        public bool IsEngineWarmingUp
        {
            get => _isEngineWarmingUp;
            private set
            {
                if (SetField(ref _isEngineWarmingUp, value))
                {
                    OnPropertyChanged(nameof(IsStatusBusy));
                    OnPropertyChanged(nameof(IsStatusIndeterminate));
                }
            }
        }

        public bool IsStatusBusy => IsSimulationBusy || IsEngineWarmingUp;
        public bool IsStatusIndeterminate => IsEngineInitializing || IsEngineWarmingUp;
        public bool IsSimulationBusy => IsRunning || IsContinuousAcquiring || IsTracingTrajectories;

        private void NotifySimulationBusyChanged()
        {
            if (IsSimulationBusy)
            {
                // Queued warm-up notifications must never overwrite a user's run,
                // including its final status after it has already completed.
                _warmupFeedbackSuppressed = true;
                IsEngineWarmingUp = false;
            }
            OnPropertyChanged(nameof(IsSimulationBusy));
            OnPropertyChanged(nameof(IsStatusBusy));
            OnPropertyChanged(nameof(IsStatusIndeterminate));
            OnPropertyChanged(nameof(CanClear));
            OnPropertyChanged(nameof(CanClearTracks));
        }
        private string EngineInitializationStatus =>
            "Initializing Geant4 engine & physics tables..." +
            (_simulationService.HasCompletedInitialization ? string.Empty : " First use may take longer.");

        public void StartEngineWarmup()
        {
            if (!_isWorkingCopy)
            {
                SimulationConfig? warmupConfig = null;
                try { warmupConfig = CreateSimulationConfig(totalEvents: 1); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[EngineWarmup] Config snapshot fallback: {ex.Message}"); }
                _simulationService.StartBackgroundWarmup(warmupConfig);
            }
        }
        public Task StopEngineWarmupAsync() => _isWorkingCopy ? Task.CompletedTask : _simulationService.StopBackgroundWarmupAsync();
        public void DisposeSimulationService()
        {
            if (!_isWorkingCopy) _simulationService.Dispose();
        }

        public int HistoriesToTrace
        {
            get => _historiesToTrace;
            set
            {
                int clamped = Math.Clamp(value, 1, 100_000);
                if (SetField(ref _historiesToTrace, clamped))
                {
                    _historiesToTraceInput = clamped.ToString();
                    OnPropertyChanged(nameof(HistoriesToTraceInput));
                }
            }
        }

        public string HistoriesToTraceInput
        {
            get => _historiesToTraceInput;
            set
            {
                if (SetField(ref _historiesToTraceInput, value))
                {
                    if (TryParseHistoryCount(value, out int parsed))
                    {
                        _historiesToTrace = parsed;
                        OnPropertyChanged(nameof(HistoriesToTrace));
                    }
                }
            }
        }

        public static bool TryParseHistoryCount(string? text, out int result)
        {
            result = 25;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string s = text.Trim().Replace(" ", "");
            if (double.TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double d) ||
                double.TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out d))
            {
                if (double.IsNaN(d) || double.IsInfinity(d)) return false;
                long rounded = (long)Math.Round(d, MidpointRounding.AwayFromZero);
                result = (int)Math.Clamp(rounded, 1, 100_000);
                return true;
            }
            return false;
        }

        public bool CanRun => !IsRunning && !IsContinuousAcquiring && !IsTracingTrajectories;
        public bool CanEditParameters => !IsRunning && !IsContinuousAcquiring && !IsTracingTrajectories;
        public bool CanTraceTrajectories => !IsRunning && !IsContinuousAcquiring && !IsTracingTrajectories;

        public string ContinuousButtonText => "▶  Continuous Mode";
        public string ContinuousButtonBackground => "#2563EB";
        public string ContinuousButtonToolTip => $"Start continuous Monte Carlo pulse acquisition (Current speed: {SelectedPlaybackRate})";

        public IReadOnlyList<string> PlaybackRates { get; } = new string[]
        {
            "0.25x",
            "0.5x",
            "1.0x (Real-time)",
            "2.0x",
            "5.0x",
            "10.0x",
            "Uncapped"
        };

        public string SelectedPlaybackRate
        {
            get => _selectedPlaybackRate;
            set
            {
                if (SetField(ref _selectedPlaybackRate, value))
                {
                    OnPropertyChanged(nameof(ContinuousButtonToolTip));
                }
            }
        }

        public double PlaybackRateMultiplier
        {
            get
            {
                if (string.IsNullOrWhiteSpace(_selectedPlaybackRate)) return 1.0;
                string s = _selectedPlaybackRate.Trim();
                if (s.StartsWith("Uncapped", StringComparison.OrdinalIgnoreCase)) return 1000.0;

                string prefix = s.Split('(')[0].Trim().TrimEnd('x', 'X').Trim();
                if (double.TryParse(prefix, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && parsed > 0)
                {
                    return parsed;
                }
                if (s.Contains("Real-time", StringComparison.OrdinalIgnoreCase) || s.Contains("1:1", StringComparison.OrdinalIgnoreCase))
                {
                    return 1.0;
                }
                return 1.0;
            }
        }

        public bool IsSpectrumStale
        {
            get => _spectrumPhysicsInvalidated || (_currentSpectrum?.Metadata.Physics is { } provenance && provenance.Requested != Physics);
            set { OnPropertyChanged(); }
        }

        public bool CanAdjustResolution => !IsRunning && !IsContinuousAcquiring && !IsTracingTrajectories;
        public bool CanContinue => !IsRunning && !IsContinuousAcquiring && !IsTracingTrajectories && HasSpectrum && !IsSpectrumStale;
        public bool CanClear => !IsRunning && !IsContinuousAcquiring && !IsTracingTrajectories && HasSpectrum;
        public bool CanClearTracks => !IsRunning && !IsContinuousAcquiring && !IsTracingTrajectories && HasTrajectories;

        public double ProgressValue
        {
            get => _progressValue;
            set => SetField(ref _progressValue, value);
        }

        public string StatusText
        {
            get => _statusText;
            set => SetField(ref _statusText, value);
        }

        public string SummaryText
        {
            get => _summaryText;
            set => SetField(ref _summaryText, value);
        }

        public string LogOutput
        {
            get => _logOutput;
            set => SetField(ref _logOutput, value);
        }

        public McaSpectrum? CurrentSpectrum
        {
            get => _currentSpectrum;
            private set
            {
                if (SetField(ref _currentSpectrum, value))
                {
                    _spectrumPhysicsInvalidated = false;
                    _committedConfigurationSnapshot = value == null ? null : CreateConfigurationSnapshot();
                    OnPropertyChanged(nameof(SpectrumPhysicsSummary));
                    OnPropertyChanged(nameof(IsSpectrumStale));
                    if (value == null) UpdateRoiSeedingForCurrentMode();
                    UpdateMarkerForSpectrumChange();
                    RefreshExpectedEmissionLines();
                    OnPropertyChanged(nameof(HasSpectrum));
                    OnPropertyChanged(nameof(IsMarkerReadoutVisible));
                    OnPropertyChanged(nameof(CanContinue));
                    OnPropertyChanged(nameof(CanClear));
                    OnPropertyChanged(nameof(CanAdjustResolution));
                    NotifyCalculatedActivityProperties();
                    NotifyLiveAcquisitionProperties();
                    NotifyBatchIncrement();
                }
            }
        }

        public bool HasSpectrum => _currentSpectrum != null;

        public bool ShowBroadenedSpectrum
        {
            get => _showBroadenedSpectrum;
            set
            {
                if (SetField(ref _showBroadenedSpectrum, value))
                {
                    SpectrumDisplayOptionsChanged?.Invoke();
                }
            }
        }

        public bool ShowRawOverlay
        {
            get => _showRawOverlay;
            set
            {
                if (SetField(ref _showRawOverlay, value))
                {
                    SpectrumDisplayOptionsChanged?.Invoke();
                }
            }
        }

        public bool ShowRoiWindows
        {
            get => _showRoiWindows;
            set
            {
                if (SetField(ref _showRoiWindows, value))
                {
                    SpectrumDisplayOptionsChanged?.Invoke();
                }
            }
        }

        public bool ShowGaussianFits
        {
            get => _showGaussianFits;
            set
            {
                if (SetField(ref _showGaussianFits, value))
                {
                    SpectrumDisplayOptionsChanged?.Invoke();
                }
            }
        }

        public bool ShowInteractiveMarker
        {
            get => _showInteractiveMarker;
            set
            {
                if (SetField(ref _showInteractiveMarker, value))
                {
                    OnPropertyChanged(nameof(IsMarkerReadoutVisible));
                    SpectrumDisplayOptionsChanged?.Invoke();
                }
            }
        }

        public bool ShowExpectedLines
        {
            get => _showExpectedLines;
            set
            {
                if (SetField(ref _showExpectedLines, value))
                {
                    SpectrumDisplayOptionsChanged?.Invoke();
                }
            }
        }

        public bool IsMarkerReadoutVisible => _showInteractiveMarker && HasSpectrum;

        public int MarkerChannel
        {
            get => _markerChannel;
            private set => SetField(ref _markerChannel, value);
        }

        public double MarkerEnergyKeV
        {
            get => _markerEnergyKeV;
            private set => SetField(ref _markerEnergyKeV, value);
        }

        public long MarkerCounts
        {
            get => _markerCounts;
            private set => SetField(ref _markerCounts, value);
        }

        public string MarkerChannelDisplay => (_markerChannel >= 0 && HasSpectrum) ? _markerChannel.ToString() : "—";
        public string MarkerEnergyDisplay => (_markerChannel >= 0 && HasSpectrum) ? $"{_markerEnergyKeV:F2} keV" : "— keV";
        public string MarkerCountsDisplay => (_markerChannel >= 0 && HasSpectrum) ? $"{_markerCounts:N0}" : "—";

        public void SnapMarkerToEnergy(double energyKeV)
        {
            if (_currentSpectrum == null || _currentSpectrum.Channels <= 0 || _currentSpectrum.KeVPerChannel <= 0) return;
            int ch = (int)Math.Round(energyKeV / _currentSpectrum.KeVPerChannel);
            SetMarkerChannel(ch);
        }

        public void NudgeMarker(int deltaChannels)
        {
            if (_currentSpectrum == null || _currentSpectrum.Channels <= 0) return;
            int current = _markerChannel >= 0 ? _markerChannel : 0;
            SetMarkerChannel(current + deltaChannels);
        }

        public void SetMarkerChannel(int channel)
        {
            if (_currentSpectrum == null || _currentSpectrum.Channels <= 0) return;
            channel = Math.Clamp(channel, 0, _currentSpectrum.Channels - 1);
            MarkerChannel = channel;
            MarkerEnergyKeV = channel * _currentSpectrum.KeVPerChannel;
            MarkerCounts = (channel < _currentSpectrum.SmearedCounts.Length) ? _currentSpectrum.SmearedCounts[channel] : 0;
            UpdateMarkerDisplays();
            MarkerPositionChanged?.Invoke();
        }

        public void RefreshMarkerCounts()
        {
            if (_currentSpectrum != null && _markerChannel >= 0 && _markerChannel < _currentSpectrum.Channels)
            {
                MarkerCounts = (_markerChannel < _currentSpectrum.SmearedCounts.Length) ? _currentSpectrum.SmearedCounts[_markerChannel] : 0;
                UpdateMarkerDisplays();
            }
        }

        private void UpdateMarkerDisplays()
        {
            OnPropertyChanged(nameof(MarkerChannelDisplay));
            OnPropertyChanged(nameof(MarkerEnergyDisplay));
            OnPropertyChanged(nameof(MarkerCountsDisplay));
        }

        public void UpdateMarkerForSpectrumChange()
        {
            if (_currentSpectrum == null || _currentSpectrum.Channels <= 0)
            {
                MarkerChannel = -1;
                MarkerEnergyKeV = 0.0;
                MarkerCounts = 0;
            }
            else
            {
                if (_markerChannel < 0 || _markerChannel >= _currentSpectrum.Channels)
                {
                    int peakCh = 0;
                    long maxVal = 0;
                    for (int i = 0; i < _currentSpectrum.Channels; i++)
                    {
                        if (_currentSpectrum.SmearedCounts[i] > maxVal)
                        {
                            maxVal = _currentSpectrum.SmearedCounts[i];
                            peakCh = i;
                        }
                    }
                    int initialCh = maxVal > 0 ? peakCh : _currentSpectrum.Channels / 4;
                    MarkerChannel = initialCh;
                }
                MarkerEnergyKeV = _markerChannel * _currentSpectrum.KeVPerChannel;
                MarkerCounts = (_markerChannel < _currentSpectrum.SmearedCounts.Length) ? _currentSpectrum.SmearedCounts[_markerChannel] : 0;
            }
            UpdateMarkerDisplays();
            OnPropertyChanged(nameof(IsMarkerReadoutVisible));
            MarkerPositionChanged?.Invoke();
        }

        public string LogScaleButtonText => IsLogScale ? "Log" : "Lin";

        public bool IsLogScale
        {
            get => _isLogScale;
            set
            {
                if (SetField(ref _isLogScale, value))
                {
                    OnPropertyChanged(nameof(LogScaleButtonText));
                    SpectrumDisplayOptionsChanged?.Invoke();
                }
            }
        }

        // Quantitative ROI Properties
        public ObservableCollection<RoiRecord> Rois => _rois;
        public bool HasRois => _rois.Count > 0;
        public string RoiSummaryBadge => $"{_rois.Count} ROIs ({_rois.Count(r => r.HasDetectedPeak)} detected)";

        public RoiRecord? SelectedRoi
        {
            get => _selectedRoi;
            set
            {
                if (SetField(ref _selectedRoi, value))
                {
                    RoiSelected?.Invoke(value);
                }
            }
        }

        public double RoiStartEnergyKeV
        {
            get => _roiStartEnergyKeV;
            set => SetField(ref _roiStartEnergyKeV, value);
        }

        public double RoiEndEnergyKeV
        {
            get => _roiEndEnergyKeV;
            set => SetField(ref _roiEndEnergyKeV, value);
        }

        public int RoiBackgroundWidthChannels
        {
            get => _roiBackgroundWidthChannels;
            set
            {
                if (SetField(ref _roiBackgroundWidthChannels, Math.Clamp(value, 1, 64)))
                {
                    if (_rois.Count > 0) RecalculateRois();
                    SpectrumDisplayOptionsChanged?.Invoke();
                }
            }
        }

        public bool RecordTrajectories
        {
            get => _recordTrajectories;
            set => SetField(ref _recordTrajectories, value);
        }

        public int MaxRecordedTrajectories
        {
            get => _maxRecordedTrajectories;
            set => SetField(ref _maxRecordedTrajectories, value);
        }

        public ObservableCollection<EventTrajectory> Trajectories => _trajectories;

        public EventTrajectory? SelectedTrajectoryEvent
        {
            get => _selectedTrajectoryEvent;
            set
            {
                if (SetField(ref _selectedTrajectoryEvent, value))
                {
                    OnPropertyChanged(nameof(SelectedTrajectoryDisplayName));
                    TrajectoriesChanged?.Invoke();
                }
            }
        }

        public string SelectedTrajectoryDisplayName => _selectedTrajectoryEvent != null ? _selectedTrajectoryEvent.DisplayName : "All Events (Overlaid)";

        public bool ShowAllTrajectories
        {
            get => _selectedTrajectoryEvent == null || _selectedTrajectoryEvent.IsAllEvents;
            set
            {
                if (value && _trajectories.Count > 0)
                {
                    SelectedTrajectoryEvent = EventTrajectory.AllEventsSentinel;
                }
            }
        }

        public bool FilterInteractingOnly
        {
            get => _filterInteractingOnly;
            set
            {
                if (SetField(ref _filterInteractingOnly, value))
                {
                    UpdateTrajectoryDisplayList();
                    TrajectoriesChanged?.Invoke();
                }
            }
        }

        public bool ShowGammas
        {
            get => _showGammas;
            set
            {
                if (SetField(ref _showGammas, value)) TrajectoriesChanged?.Invoke();
            }
        }

        public bool ShowElectrons
        {
            get => _showElectrons;
            set
            {
                if (SetField(ref _showElectrons, value)) TrajectoriesChanged?.Invoke();
            }
        }

        public bool ShowPositrons
        {
            get => _showPositrons;
            set
            {
                if (SetField(ref _showPositrons, value)) TrajectoriesChanged?.Invoke();
            }
        }

        public bool ShowAlphas
        {
            get => _showAlphas;
            set
            {
                if (SetField(ref _showAlphas, value)) TrajectoriesChanged?.Invoke();
            }
        }

        public bool ShowHits
        {
            get => _showHits;
            set
            {
                if (SetField(ref _showHits, value)) TrajectoriesChanged?.Invoke();
            }
        }

        public bool ShowSourcePoints
        {
            get => _showSourcePoints;
            set
            {
                if (SetField(ref _showSourcePoints, value)) TrajectoriesChanged?.Invoke();
            }
        }

        private EventDisplayColorSettings _colorSettings = new();

        public EventDisplayColorSettings ColorSettings
        {
            get => _colorSettings;
            set
            {
                if (ReferenceEquals(_colorSettings, value)) return;
                ArgumentNullException.ThrowIfNull(value);
                _colorSettings.PropertyChanged -= OnColorSettingsPropertyChanged;
                _colorSettings = value;
                _colorSettings.PropertyChanged += OnColorSettingsPropertyChanged;
                OnPropertyChanged();
                GeometryChanged?.Invoke();
                TrajectoriesChanged?.Invoke();
            }
        }

        private void OnColorSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            GeometryChanged?.Invoke();
            TrajectoriesChanged?.Invoke();
        }

        private SpectrumColorSettings _spectrumColors = new();
        private AppAppearanceMode _appearanceMode = AppAppearanceMode.FollowSpectrum;

        public IReadOnlyList<string> AppearanceModeOptions => SpectrumColorSettings.AppearanceModeOptions;

        public AppAppearanceMode AppearanceMode
        {
            get => _appearanceMode;
            set
            {
                if (!Enum.IsDefined(value)) return;
                if (SetField(ref _appearanceMode, value))
                {
                    OnPropertyChanged(nameof(SelectedAppearanceModeIndex));
                    if (!IsWorkingCopy)
                    {
                        ApplyAppAppearance();
                    }
                }
            }
        }

        public int SelectedAppearanceModeIndex
        {
            get => (int)_appearanceMode;
            set
            {
                if (value >= 0 && value < SpectrumColorSettings.AppearanceModeOptions.Count && (int)_appearanceMode != value)
                {
                    AppearanceMode = (AppAppearanceMode)value;
                }
            }
        }

        public Avalonia.Styling.ThemeVariant ResolveEffectiveThemeVariant() => _appearanceMode switch
        {
            AppAppearanceMode.Light => Avalonia.Styling.ThemeVariant.Light,
            AppAppearanceMode.Dark => Avalonia.Styling.ThemeVariant.Dark,
            AppAppearanceMode.System => Avalonia.Styling.ThemeVariant.Default,
            _ => _spectrumColors.IsLightFigure ? Avalonia.Styling.ThemeVariant.Light : Avalonia.Styling.ThemeVariant.Dark
        };

        public void ApplyAppAppearance()
        {
            App.ApplyThemeVariant(ResolveEffectiveThemeVariant());
        }

        public SpectrumColorSettings SpectrumColors
        {
            get => _spectrumColors;
            set
            {
                if (ReferenceEquals(_spectrumColors, value)) return;
                ArgumentNullException.ThrowIfNull(value);
                _spectrumColors.PropertyChanged -= OnSpectrumColorsPropertyChanged;
                _spectrumColors = value;
                _spectrumColors.PropertyChanged += OnSpectrumColorsPropertyChanged;
                OnPropertyChanged();
                if (!IsWorkingCopy)
                {
                    ApplyAppAppearance();
                }
                SpectrumThemeChanged?.Invoke();
            }
        }

        private void OnSpectrumColorsPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (!IsWorkingCopy)
            {
                ApplyAppAppearance();
            }
            SpectrumThemeChanged?.Invoke();
        }

        public IReadOnlyList<EventTrajectory> RawTrajectories => _rawTrajectories;
        public bool HasTrajectories => _rawTrajectories.Count > 0;

        public string TrajectorySummaryText
        {
            get => _trajectorySummaryText;
            set => SetField(ref _trajectorySummaryText, value);
        }

        public void PopulateTrajectories(List<EventTrajectory>? trajectories)
        {
            _rawTrajectories = trajectories ?? new List<EventTrajectory>();
            UpdateTrajectoryDisplayList();
            OnPropertyChanged(nameof(HasTrajectories));
            OnPropertyChanged(nameof(CanClearTracks));
            if (_rawTrajectories.Count > 0)
            {
                int interacting = _rawTrajectories.Count(t => t.TotalEdepKeV > 0);
                int tracks = _rawTrajectories.Sum(t => t.Tracks.Count);
                TrajectorySummaryText = $"{_rawTrajectories.Count} events recorded ({interacting} with detector energy deposition, {tracks} total tracks).";
            }
            else
            {
                TrajectorySummaryText = "No 3D trajectories recorded.";
            }
            TrajectoriesChanged?.Invoke();
        }

        public void AppendTrajectories(List<EventTrajectory>? trajectories)
        {
            if (trajectories == null || trajectories.Count == 0) return;

            long currentMaxId = _rawTrajectories.Count > 0 ? _rawTrajectories.Max(t => t.EventId) : 0;
            foreach (var t in trajectories)
            {
                currentMaxId++;
                var appended = new EventTrajectory
                {
                    EventId = currentMaxId,
                    TotalEdepKeV = t.TotalEdepKeV,
                    Tracks = t.Tracks
                };
                _rawTrajectories.Add(appended);
            }
            UpdateTrajectoryDisplayList();
            OnPropertyChanged(nameof(HasTrajectories));
            OnPropertyChanged(nameof(CanClearTracks));
            int interacting = _rawTrajectories.Count(t => t.TotalEdepKeV > 0);
            int tracks = _rawTrajectories.Sum(t => t.Tracks.Count);
            TrajectorySummaryText = $"{_rawTrajectories.Count} events recorded ({interacting} with detector energy deposition, {tracks} total tracks).";
            TrajectoriesChanged?.Invoke();
        }

        public void ClearTrajectories()
        {
            _rawTrajectories.Clear();
            _trajectories.Clear();
            SelectedTrajectoryEvent = null;
            TrajectorySummaryText = "No 3D trajectories recorded.";
            OnPropertyChanged(nameof(HasTrajectories));
            OnPropertyChanged(nameof(CanClearTracks));
            TrajectoriesChanged?.Invoke();
        }

        public void StopTrajectorySimulation()
        {
            if (!IsTracingTrajectories && _trajectoryCts == null) return;
            if (_trajectoryCts == null)
            {
                IsTracingTrajectories = false;
                return;
            }
            if (_trajectoryCts.IsCancellationRequested) return;
            StatusText = "Stopping 3D trajectory simulation...";
            _trajectoryCancellationTask = _trajectoryCts.CancelAsync();
        }

        public SimulationConfig CreateSimulationConfig(
            long runSeed = 0, 
            long? totalEvents = null, 
            bool recordTrajectories = false, 
            int maxTrajectories = 0,
            int? threads = null,
            long acquisitionHistoryOffset = 0,
            AcquisitionClock? acquisitionClock = null)
        {
            var nuclide = SelectedNuclide;
            return new SimulationConfig
            {
                Physics = Physics,
                TotalEvents = totalEvents ?? TotalEvents,
                AcquisitionHistoryOffset = acquisitionHistoryOffset,
                AcquisitionClock = acquisitionClock,
                Threads = threads ?? Threads,
                Channels = Channels,
                MaxEnergyKeV = MaxEnergyKeV,
                Source = nuclide.Id,
                Nuclide = nuclide,
                ActivityKBq = ActivityKBq,
                CoolingTimeSeconds = CoolingTimeMinutes * 60.0,
                LiveTimeSeconds = LiveTimeSeconds,
                EffectiveEmissionRate = EffectiveEmissionRate,
                PhotonSource = CurrentPhotonSource,
                DecayTimingMode = _decayTimingMode,
                CoincidenceWindowSeconds = _coincidenceWindowMicroseconds / 1_000_000.0,
                EmissionMode = SelectedEmissionMode,
                NuclideMixture = ActiveNuclides.Select(n => {
                    var snapshot = new SourceNuclideItem(n.Nuclide, n.ActivityKBq, n.Support) { IsEnabled = n.IsEnabled };
                    snapshot.UpdateTiming(n.CoolingTimeMinutes, n.LiveTimeSeconds);
                    return snapshot;
                }).ToList(),
                DiscreteLines = DiscreteLines.ToList(),
                SpectrumBins = SpectrumBins.ToList(),
                StandoffDistanceMm = StandoffDistanceMm,
                SourceXMm = SourceXMm,
                SourceYMm = SourceYMm,
                SourceZMm = SourceZMm,
                SourceDiskRadiusMm = SourceDiskRadiusMm,
                SourceTiltThetaDeg = SourceTiltThetaDeg,
                SourceAzimuthPhiDeg = SourceAzimuthPhiDeg,
                Seed = runSeed > 0 ? runSeed : Seed,
                RecordTrajectories = recordTrajectories,
                MaxRecordedTrajectories = maxTrajectories,
                SourceGeometry = SourceGeometry,
                Matrix = new SourceMatrixConfig
                {
                    Material = MatrixMaterial,
                    DensityGcm3 = MatrixDensityGcm3,
                    FillHeightMm = MatrixFillHeightMm,
                    ContainerWallMm = ContainerWallMm,
                    ContainerWallMaterial = ContainerWallMaterial
                },
                Encapsulation = new EncapsulationConfig
                {
                    Enabled = EncapsulationEnabled,
                    Preset = EncapsulationPreset,
                    Inverted = EncapsulationInverted,
                    BodyMaterial = EncapsulationBodyMaterial,
                    BodyDiameterMm = EncapsulationBodyDiameterMm,
                    BodyThicknessMm = EncapsulationBodyThicknessMm,
                    WellDiameterMm = EncapsulationWellDiameterMm,
                    WindowThicknessMm = EncapsulationWindowThicknessMm,
                    WindowMaterial = EncapsulationWindowMaterial,
                    PlugMaterial = EncapsulationPlugMaterial,
                    ActiveDiameterMm = EncapsulationActiveDiameterMm,
                    ActiveThicknessMm = EncapsulationActiveThicknessMm,
                    BackingMaterial = EncapsulationBackingMaterial,
                    BackingThicknessMm = EncapsulationBackingThicknessMm
                },
                Vial = new VialConfig
                {
                    OuterRadiusMm = VialOuterRadiusMm,
                    HeightMm = VialHeightMm
                },
                Marinelli = new MarinelliConfig
                {
                    OuterRadiusMm = MarinelliOuterRadiusMm,
                    TotalHeightMm = MarinelliTotalHeightMm,
                    WellDepthMm = MarinelliWellDepthMm,
                    AnnularGapMm = MarinelliAnnularGapMm
                },
                DetectorPresetId = SelectedDetectorPresetId,
                UseMaterialDensityOverride = _useMaterialDensityOverride,
                UseExpandedCoaxial = UsesExpandedCoaxial,
                DetectorFamily = CurrentDetectorMaterialInfo?.Family ?? "Custom",
                CrystalShape = CrystalShape, WidthMm = WidthMm, HeightMm = HeightMm, ThicknessMm = ThicknessMm,
                UseIndependentGeometry = UsesIndependentGeometry,
                FrontDeadLayerMm = FrontDeadLayerMm, SideDeadLayerMm = SideDeadLayerMm, RearDeadLayerMm = RearDeadLayerMm,
                ResolutionMinKeV = ResolutionMinKeV,
                ResolutionMaxKeV = ResolutionMaxKeV,
                DetectorProvenance = _detectorEdited ? "custom" : BrowserDetectorPreset?.Provenance ?? "custom",
                DetectorAssumptions = DetectorTechnicalSummary,
                Topology = Topology,
                DetectorMaterial = DetectorMaterial,
                DetectorDensityGcm3 = DetectorDensityGcm3,
                DetectorRadiusMm = IsRectangular ? Math.Sqrt(WidthMm*WidthMm+HeightMm*HeightMm)/2 : DetectorRadiusMm,
                DetectorLengthMm = IsRectangular ? ThicknessMm : DetectorLengthMm,
                ReflectorThicknessMm = ReflectorThicknessMm,
                CasingThicknessMm = CasingThicknessMm,
                WindowThicknessMm = WindowThicknessMm,
                WindowMaterial = WindowMaterial,
                LightGuideThicknessMm = LightGuideThicknessMm,
                DetectorXMm = DetectorXMm,
                DetectorYMm = DetectorYMm,
                DetectorZMm = DetectorZMm,
                DetectorTiltThetaDeg = DetectorTiltThetaDeg,
                DetectorAzimuthPhiDeg = DetectorAzimuthPhiDeg,
                Well = new WellConfig
                {
                    RadiusMm = WellRadiusMm,
                    DepthMm = WellDepthMm,
                    LinerThicknessMm = WellLinerThicknessMm,
                    LinerMaterial = WellLinerMaterial
                },
                Coaxial = new CoaxialConfig
                {
                    CoreRadiusMm = CoaxialCoreRadiusMm,
                    CoreDepthMm = CoaxialCoreDepthMm,
                    OuterDeadLayerMm = CoaxialOuterDeadLayerMm,
                    InnerDeadLayerMm = CoaxialInnerDeadLayerMm,
                    BulletRadiusMm = CoaxialBulletRadiusMm,
                    BoreTipRadiusMm = CoaxialBoreTipRadiusMm,
                    ContactPinRadiusMm = CoaxialContactPinRadiusMm,
                    ContactPinLengthMm = CoaxialContactPinLengthMm,
                    CopperCupThicknessMm = CoaxialCopperCupThicknessMm,
                    CopperCupLengthMm = CoaxialCopperCupLengthMm,
                    CopperCupBottomMm = CoaxialCopperCupBottomMm
                },
                Scintillator = new ScintillatorConfig
                {
                    OpticalWindowThicknessMm = OpticalWindowThicknessMm,
                    OpticalWindowMaterial = OpticalWindowMaterial,
                    EnablePmtBackscatter = EnablePmtBackscatter,
                    PmtLengthMm = PmtLengthMm,
                    PmtDensityGcm3 = PmtDensityGcm3
                },
                SourceInWell = SourceInWell && IsWellType,
                Environment = CreateEnvironmentConfig(),
                CustomMaterials = CustomMaterials.Select(m => m.Clone()).ToList(),
                ResolutionCoeffA = CoeffA,
                ResolutionCoeffB = CoeffB,
                ResolutionCoeffC = CoeffC
            };
        }

        private bool ValidateEnvironmentGeometryBeforeRun()
        {
            var envIssue = ValidateConfiguration().FirstOrDefault(i => i.Section == SetupSection.Environment);
            if (envIssue == null) return true;
            StatusText = $"Cannot start simulation — geometry overlap: {envIssue.Message}";
            return false;
        }

        public async Task RunTrajectorySimulationAsync(bool append = true)
        {
            if (IsRunning || IsContinuousAcquiring || IsTracingTrajectories) return;
            if (!ValidateEnvironmentGeometryBeforeRun()) return;

            if (TryParseHistoryCount(_historiesToTraceInput, out int count))
            {
                HistoriesToTrace = count;
            }

            IsTracingTrajectories = true;
            _trajectoryCts = new CancellationTokenSource();

            var nuclide = SelectedNuclide;
            double coolingSeconds = CoolingTimeMinutes * 60.0;
            long trajSeed = Math.Abs((Seed + DateTime.UtcNow.Ticks) % 2_000_000_000L + 1L);
            int traceThreads = Math.Min(Threads, Math.Max(1, HistoriesToTrace));
            var config = CreateSimulationConfig(trajSeed, HistoriesToTrace, recordTrajectories: true, maxTrajectories: HistoriesToTrace, threads: traceThreads);
            config.RestorePrngAfterRun = true;

            try
            {
                IsEngineInitializing = true;
                StatusText = EngineInitializationStatus;
                ProgressValue = 0.0;

                var result = await _simulationService.RunSimulationAsync(config, _trajectoryCts.Token);

                if (append)
                {
                    AppendTrajectories(result.Trajectories);
                    StatusText = $"Appended {result.Trajectories?.Count ?? 0} trajectories ({HistoriesToTrace} histories traced in {result.Metadata.ElapsedSeconds:F2}s). Total: {_rawTrajectories.Count} events.";
                }
                else
                {
                    PopulateTrajectories(result.Trajectories);
                    StatusText = $"Traced {HistoriesToTrace} histories ({result.Trajectories?.Count ?? 0} events recorded in {result.Metadata.ElapsedSeconds:F2}s).";
                }
            }
            catch (OperationCanceledException)
            {
                StatusText = "3D trajectory simulation stopped by user.";
            }
            catch (Exception ex)
            {
                StatusText = $"3D trajectory simulation failed: {ex.Message}";
            }
            finally
            {
                await _trajectoryCancellationTask;
                _trajectoryCancellationTask = Task.CompletedTask;
                IsEngineInitializing = false;
                IsTracingTrajectories = false;
                _trajectoryCts?.Dispose();
                _trajectoryCts = null;
                ProgressValue = 0.0;
            }
        }

        private void UpdateTrajectoryDisplayList()
        {
            _trajectories.Clear();
            if (_rawTrajectories.Count > 0)
            {
                _trajectories.Add(EventTrajectory.AllEventsSentinel);
                var list = _filterInteractingOnly 
                    ? _rawTrajectories.Where(t => t.TotalEdepKeV > 0).ToList()
                    : _rawTrajectories;

                foreach (var t in list)
                {
                    _trajectories.Add(t);
                }
            }

            if (_selectedTrajectoryEvent == null || !_trajectories.Contains(_selectedTrajectoryEvent))
            {
                SelectedTrajectoryEvent = _trajectories.Count > 0 ? EventTrajectory.AllEventsSentinel : null;
            }
        }

        public void SelectPreviousTrajectory()
        {
            if (_trajectories.Count <= 1) return;
            var current = _selectedTrajectoryEvent ?? EventTrajectory.AllEventsSentinel;
            int idx = _trajectories.IndexOf(current);
            if (idx > 0)
            {
                SelectedTrajectoryEvent = _trajectories[idx - 1];
            }
            else
            {
                SelectedTrajectoryEvent = _trajectories[^1];
            }
        }

        public void SelectNextTrajectory()
        {
            if (_trajectories.Count <= 1) return;
            var current = _selectedTrajectoryEvent ?? EventTrajectory.AllEventsSentinel;
            int idx = _trajectories.IndexOf(current);
            if (idx >= 0 && idx < _trajectories.Count - 1)
            {
                SelectedTrajectoryEvent = _trajectories[idx + 1];
            }
            else
            {
                SelectedTrajectoryEvent = _trajectories[0]; // AllEventsSentinel
            }
        }

        public async Task RunSimulationAsync(bool? isContinue = null)
        {
            if (IsRunning || IsContinuousAcquiring || IsTracingTrajectories) return;

            bool isEmptySpectrum = CurrentSpectrum == null || CurrentSpectrum.TotalSimulatedHistories == 0;
            bool compatible = IsAcquisitionConfigurationCompatible;
            bool accumulate = isContinue ?? (!isEmptySpectrum && !IsSpectrumStale && compatible);

            if (isContinue == true && (isEmptySpectrum || IsSpectrumStale || !compatible))
            {
                StatusText = "Cannot continue: the acquisition configuration changed or no spectrum exists. Start a new acquisition.";
                return;
            }

            if (!ValidateAcquisitionRate()) return;
            if (!ValidateEnvironmentGeometryBeforeRun()) return;
            var clockForRun = accumulate && CurrentSpectrum != null ? CurrentSpectrum.Clock : ActiveAcquisitionClock;
            long startForRun = accumulate ? CurrentSpectrum?.TotalSimulatedHistories ?? 0 : 0;
            long? resumeTarget = isContinue != false && compatible && !IsSpectrumStale && _pendingRunTargetHistories > startForRun
                ? _pendingRunTargetHistories : null;
            if (_batchIncrementUsesTime && resumeTarget == null)
            {
                _updatingBatchIncrement = true;
                try { TotalEvents = Math.Max(1, clockForRun.HistoriesForDuration(startForRun, _requestedBatchTime)); }
                finally { _updatingBatchIncrement = false; }
            }
            long requestedHistories = resumeTarget is long pausedTarget ? pausedTarget - startForRun : TotalEvents;
            if (requestedHistories > clockForRun.MaximumHistories - startForRun)
            {
                StatusText = "The batch exceeds the remaining source inventory. Reduce +Histories or +Time.";
                return;
            }

            long target = checked(startForRun + requestedHistories);
            if (!accumulate && !isEmptySpectrum) ClearSpectrum();

            IsRunning = true;
            ProgressValue = 0.0;
            IsEngineInitializing = true;
            StatusText = EngineInitializationStatus;
            LogOutput = string.Empty;
            _cts = new CancellationTokenSource();

            var nuclide = SelectedNuclide;
            _pendingRunTargetHistories = target;
            OnPropertyChanged(nameof(RunButtonText));

            if (!accumulate)
            {
                IsSpectrumStale = false;
                DeleteSharedEngineStatus();
            }

            try
            {
                McaSpectrum spectrum = await RunCommittedChunksAsync(clockForRun, startForRun, target, accumulate, _cts.Token);
                _pendingRunTargetHistories = null;
                OnPropertyChanged(nameof(RunButtonText));

                UpdateExpectedEmissionLineCounts();

                double efficiency = spectrum.AbsoluteEfficiencyPct;

                // Find max channel in smeared spectrum
                long maxCount = 0;
                int maxChannel = 0;
                for (int i = 0; i < spectrum.SmearedCounts.Length; i++)
                {
                    if (spectrum.SmearedCounts[i] > maxCount)
                    {
                        maxCount = spectrum.SmearedCounts[i];
                        maxChannel = i;
                    }
                }

                double peakEnergy = spectrum.GetChannelEnergy(maxChannel);

                string containerDesc = SourceGeometry == "point_disk" 
                    ? "Point/Disk Check Source" 
                    : (SourceGeometry == "cylinder_vial" 
                        ? $"Vial ({SampleVolumeMl:F1} mL {MatrixMaterial}, ρ={MatrixDensityGcm3:F2} g/cm³)" 
                        : $"Marinelli Beaker ({SampleVolumeMl:F1} mL {MatrixMaterial}, ρ={MatrixDensityGcm3:F2} g/cm³)");

                string sourceDesc;
                if (SelectedEmissionMode == SourceEmissionMode.DiscreteLines)
                {
                    sourceDesc = $"Discrete Lines ({DiscreteLines.Count} line(s): {string.Join(", ", DiscreteLines.Take(3).Select(l => $"{l.EnergyKeV:F1} keV"))}{(DiscreteLines.Count > 3 ? "..." : "")})";
                }
                else if (SelectedEmissionMode == SourceEmissionMode.HistogramSpectrum)
                {
                    sourceDesc = $"Continuous Spectrum ({SpectrumBins.Count} bins)";
                }
                else
                {
                    sourceDesc = ActiveNuclides.Count > 1
                        ? $"Mixture ({string.Join(", ", ActiveNuclides.Where(n => n.IsEnabled).Select(n => $"{n.Nuclide.Name} {n.CurrentActivityKBq:N1} kBq"))})"
                        : nuclide.DisplayName;
                }

                string prefix = accumulate ? "✓ Continued & Accumulated" : "✓ Completed";
                SummaryText = $"{prefix} {spectrum.Metadata.TotalEvents:N0} total events in {spectrum.Metadata.ElapsedSeconds:F2}s " +
                              $"({spectrum.Metadata.Threads} threads)\n" +
                              $"• Source: {sourceDesc} (d={StandoffDistanceMm:F1} mm)\n" +
                              $"• Container: {containerDesc}\n" +
                              $"• Detector: {spectrum.Metadata.Detector}\n" +
                              $"• Scored Hits: {spectrum.TotalScoredEvents:N0} ({efficiency:F2}% efficiency)\n" +
                              $"• Peak Channel: {maxChannel} (~{peakEnergy:F1} keV, {maxCount:N0} counts)\n" +
                              $"• {(spectrum.EmissionMode == SourceEmissionMode.RadioactiveDecay ? $"Sampled root activity: {spectrum.CurrentActivityKBq:G6} kBq" : $"Photon emission rate: {spectrum.EffectiveEmissionRate:G6} photons/s")}\n" +
                              $"• Physical Yield: {spectrum.TotalPhysicalCounts:N0} counts ({spectrum.TotalCPS:N1} CPS in {spectrum.LiveTimeSeconds:G6}s)\n" +
                              $"• Current mixture: {AcquisitionMixtureText}\n" +
                              $"• Cumulative Histories: {spectrum.TotalSimulatedHistories:N0} • Cumulative Effective Live Time: {spectrum.LiveTimeSeconds:G6} s";

                StatusText = accumulate 
                    ? $"Continued & accumulated to {spectrum.Metadata.TotalEvents:N0} events ({spectrum.TotalScoredEvents:N0} hits). Ready."
                    : $"Completed in {spectrum.Metadata.ElapsedSeconds:F2} seconds!";
                ProgressValue = 100.0;

                NotifyLiveAcquisitionProperties();
                Dispatcher.UIThread.Post(() => SpectrumUpdated?.Invoke(spectrum));
            }
            catch (OperationCanceledException)
            {
                RestoreCommittedEngineStatus(_lastCommittedEngineStatusBytes);
                StatusText = $"Paused at {(_currentSpectrum?.TotalSimulatedHistories ?? 0):N0} / {target:N0} histories. F5 resumes the remaining histories.";
                SummaryText = $"Partial acquisition retained: {(_currentSpectrum?.TotalSimulatedHistories ?? 0):N0} completed histories, {(_currentSpectrum?.TotalScoredEvents ?? 0):N0} scored hits. Export is available; F5 resumes toward {target:N0} histories.";
            }
            catch (Exception ex)
            {
                RestoreCommittedEngineStatus(_lastCommittedEngineStatusBytes);
                StatusText = $"Error: {ex.Message}";
                SummaryText = $"Simulation failed: {ex.Message}";
            }
            finally
            {
                await _batchCancellationTask;
                _batchCancellationTask = Task.CompletedTask;
                IsEngineInitializing = false;
                IsRunning = false;
                _cts?.Dispose();
                _cts = null;
                OnPropertyChanged(nameof(CanContinue));
                OnPropertyChanged(nameof(CanClear));
            }
        }

        public void ClearSpectrum()
        {
            if (IsRunning || IsContinuousAcquiring) return;

            _pendingRunTargetHistories = null;
            CurrentSpectrum = null;
            OnPropertyChanged(nameof(RunButtonText));
            IsSpectrumStale = false;
            DeleteSharedEngineStatus();

            lock (_continuousSyncLock)
            {
                while (_incomingBatchQueue.TryDequeue(out _)) { }
                _activeDrainingState = null;
                _totalProducedEvents = 0;
                _fractionalHitAccumulator = 0.0;
            }

            ClearRois();

            ProgressValue = 0.0;
            StatusText = "Ready.";
            SummaryText = "Ready for simulation.";
            LogOutput = string.Empty;

            Dispatcher.UIThread.Post(() => SpectrumUpdated?.Invoke(null));
        }

        private static void MergePrimaryHistories(McaSpectrum target, McaSpectrum batch)
        {
            target.EnsureCompatibleAcquisition(batch);
            target.MergeTimingDiagnostics(batch);
            target.MergePhotonHistories(batch);
            foreach (var item in batch.Metadata.PrimaryNuclideHistories)
                target.Metadata.PrimaryNuclideHistories[item.Key] = target.Metadata.PrimaryNuclideHistories.GetValueOrDefault(item.Key) + item.Value;
        }

        private void FlushPendingContinuousData() => FinalizeContinuousData(refreshDisplay: true);

        private void FinalizeContinuousData(bool refreshDisplay)
        {
            lock (_continuousSyncLock)
            {
                if (_activeDrainingState != null && !_activeDrainingState.IsComplete && CurrentSpectrum != null)
                {
                    int rem = _activeDrainingState.Hits.Length - _activeDrainingState.DrainedHitIndex;
                    for (int i = _activeDrainingState.DrainedHitIndex; i < _activeDrainingState.Hits.Length; i++)
                    {
                        var hit = _activeDrainingState.Hits[i];
                        if (hit.RawChannel >= 0 && hit.RawChannel < CurrentSpectrum.RawCounts.Length)
                        {
                            CurrentSpectrum.RawCounts[hit.RawChannel]++;
                            if (CurrentSpectrum.FractionalRawCounts != null)
                            {
                                CurrentSpectrum.FractionalRawCounts[hit.RawChannel] = CurrentSpectrum.RawCounts[hit.RawChannel];
                            }
                        }
                        if (hit.SmearedChannel >= 0 && hit.SmearedChannel < CurrentSpectrum.SmearedCounts.Length)
                        {
                            CurrentSpectrum.SmearedCounts[hit.SmearedChannel]++;
                            if (CurrentSpectrum.FractionalSmearedCounts != null)
                            {
                                CurrentSpectrum.FractionalSmearedCounts[hit.SmearedChannel] = CurrentSpectrum.SmearedCounts[hit.SmearedChannel];
                            }
                        }
                    }
                    long remScored = _activeDrainingState.BatchSpectrum.Metadata.ScoredEvents - _activeDrainingState.PreviousDrainedScoredEvents;
                    CurrentSpectrum.Metadata.ScoredEvents += remScored;
                    long remEvents = _activeDrainingState.BatchSpectrum.Metadata.TotalEvents - _activeDrainingState.PreviousDrainedEvents;
                    CurrentSpectrum.Metadata.TotalEvents += remEvents;
                    _activeDrainingState.DrainedHitIndex = _activeDrainingState.Hits.Length;
                    _activeDrainingState.PreviousDrainedScoredEvents = _activeDrainingState.BatchSpectrum.Metadata.ScoredEvents;
                    _activeDrainingState.PreviousDrainedEvents = _activeDrainingState.BatchSpectrum.Metadata.TotalEvents;
                    MergePrimaryHistories(CurrentSpectrum, _activeDrainingState.BatchSpectrum);
                    CurrentSpectrum.Metadata.ElapsedSeconds += _activeDrainingState.BatchSpectrum.Metadata.ElapsedSeconds;
                    if (_activeDrainingState.EngineStatusBytes != null)
                    {
                        _lastCommittedEngineStatusBytes = _activeDrainingState.EngineStatusBytes;
                    }
                }

                while (_incomingBatchQueue.TryDequeue(out var queuedItem))
                {
                    var batch = queuedItem.Spectrum;
                    if (CurrentSpectrum == null)
                    {
                        CurrentSpectrum = CreateEmptySpectrumTemplate(batch);
                        UpdateRoiSeedingForCurrentMode();
                    }
                    CurrentSpectrum.Accumulate(batch, updateConvolution: false);
                    if (queuedItem.EngineStatusBytes != null)
                    {
                        _lastCommittedEngineStatusBytes = queuedItem.EngineStatusBytes;
                    }
                }

                // Ensure _sharedEngineStatusPath on disk strictly matches the committed batches in CurrentSpectrum
                RestoreCommittedEngineStatus(_lastCommittedEngineStatusBytes);

                if (CurrentSpectrum != null)
                {
                    CurrentSpectrum.ConvolvedCounts = McaSpectrum.ConvolveResolution(
                        CurrentSpectrum.RawCounts, 
                        CurrentSpectrum.KeVPerChannel, 
                        CurrentSpectrum.CoeffA, 
                        CurrentSpectrum.CoeffB, 
                        CurrentSpectrum.CoeffC);
                    if (CurrentSpectrum.FractionalConvolvedCounts != null)
                    {
                        for (int i = 0; i < CurrentSpectrum.ConvolvedCounts.Length; i++)
                        {
                            CurrentSpectrum.FractionalConvolvedCounts[i] = CurrentSpectrum.ConvolvedCounts[i];
                        }
                    }
                    if (refreshDisplay)
                    {
                        RecalculateRois();
                        NotifyLiveAcquisitionProperties();
                    }
                }
            }
        }

        private McaSpectrum CreateEmptySpectrumTemplate(McaSpectrum batch)
        {
            var emptyResult = new SimulationResult
            {
                Metadata = new SpectrumMetadata
                {
                    Physics = batch.Metadata.Physics,
                    SourceModelVersion = batch.Metadata.SourceModelVersion,
                    PhotonSource = batch.Metadata.PhotonSource,
                    PhotonEvaluation = batch.Metadata.PhotonEvaluation,
                    PrimaryPhotonHistories = batch.Metadata.PrimaryPhotonHistories == null ? null : new(),
                    SourceSignature = batch.Metadata.SourceSignature,
                    TimingPolicy = batch.Metadata.TimingPolicy,
                    DecayOwnershipPolicy = batch.Metadata.DecayOwnershipPolicy,
                    CoincidenceWindowSeconds = batch.Metadata.CoincidenceWindowSeconds,
                    TimingDiagnostics = batch.Metadata.TimingDiagnostics == null ? null : new(),
                    DecayPhotons = batch.Metadata.DecayPhotons == null ? null : new(),
                    TransportPolicy = batch.Metadata.TransportPolicy,
                    AcquisitionClockVersion = batch.Metadata.AcquisitionClockVersion,
                    Channels = batch.Channels,
                    MaxEnergyKeV = batch.MaxEnergyKeV,
                    KeVPerChannel = batch.KeVPerChannel,
                    TotalEvents = 0,
                    ScoredEvents = 0,
                    ElapsedSeconds = 0,
                    Threads = batch.Metadata.Threads,
                    Source = batch.Metadata.Source,
                    Detector = batch.Metadata.Detector,
                    Environment = batch.Metadata.Environment,
                    Atmosphere = batch.Metadata.Atmosphere
                },
                EdepRaw = new long[batch.Channels],
                EdepSmeared = new long[batch.Channels]
            };
            return new McaSpectrum(
                emptyResult,
                batch.CoeffA,
                batch.CoeffB,
                batch.CoeffC,
                batch.Nuclide,
                batch.ActivityKBq,
                batch.CoolingTimeSeconds,
                batch.LiveTimeSeconds,
                batch.StandoffDistanceMm,
                batch.EmissionMode,
                batch.NuclideMixture,
                batch.DiscreteLines,
                batch.SpectrumBins,
                (int)(Seed & 0x7FFFFFFF),
                batch.InitialEmissionRate, batch.Clock, 0
            );
        }

        private void DrainStreamTick(double dtSeconds)
        {
            lock (_continuousSyncLock)
            {
                var cancellationToken = _continuousCts?.Token ?? CancellationToken.None;
                cancellationToken.ThrowIfCancellationRequested();
                if (_activeDrainingState == null || _activeDrainingState.IsComplete)
                {
                    if (_incomingBatchQueue.TryPeek(out var nextItem))
                    {
                        var nextBatch = nextItem.Spectrum;
                        CurrentSpectrum?.EnsureCompatibleAcquisition(nextBatch);
                        if (CurrentSpectrum == null)
                        {
                            CurrentSpectrum = CreateEmptySpectrumTemplate(nextBatch);
                            UpdateRoiSeedingForCurrentMode();
                        }
                        _activeDrainingState = new ActiveBatchDrainingState(
                            nextBatch,
                            (int)(Seed & 0x7FFFFFFF),
                            CurrentSpectrum.RawCounts,
                            nextItem.EngineStatusBytes, cancellationToken);
                        _incomingBatchQueue.TryDequeue(out _);
                        if (nextItem.EngineStatusBytes != null)
                        {
                            _lastCommittedEngineStatusBytes = nextItem.EngineStatusBytes;
                        }
                    }
                    else
                    {
                        return;
                    }
                }

                if (_activeDrainingState == null || CurrentSpectrum == null) return;

                int totalHits = _activeDrainingState.Hits.Length;
                int remainingHits = totalHits - _activeDrainingState.DrainedHitIndex;

                if (totalHits == 0 && _activeDrainingState.PulseHistories == null)
                {
                    long remScored = _activeDrainingState.BatchSpectrum.Metadata.ScoredEvents - _activeDrainingState.PreviousDrainedScoredEvents;
                    CurrentSpectrum.Metadata.ScoredEvents += remScored;
                    long remEvents = _activeDrainingState.BatchSpectrum.Metadata.TotalEvents - _activeDrainingState.PreviousDrainedEvents;
                    CurrentSpectrum.Metadata.TotalEvents += remEvents;
                    MergePrimaryHistories(CurrentSpectrum, _activeDrainingState.BatchSpectrum);
                    CurrentSpectrum.Metadata.ElapsedSeconds += _activeDrainingState.BatchSpectrum.Metadata.ElapsedSeconds;
                    _activeDrainingState.DrainedHitIndex = 0;
                    _activeDrainingState.PreviousDrainedScoredEvents = _activeDrainingState.BatchSpectrum.Metadata.ScoredEvents;
                    _activeDrainingState.PreviousDrainedEvents = _activeDrainingState.BatchSpectrum.Metadata.TotalEvents;
                    return;
                }

                int hitsToDrain;
                long? timelineEventsTarget = null;
                double multiplier = PlaybackRateMultiplier;
                if (_activeDrainingState.PulseHistories != null)
                {
                    var batch = _activeDrainingState.BatchSpectrum;
                    _activeDrainingState.PacedElapsedSeconds = multiplier >= 500 ? batch.LiveTimeSeconds
                        : Math.Min(batch.LiveTimeSeconds, _activeDrainingState.PacedElapsedSeconds + dtSeconds * multiplier);
                    timelineEventsTarget = _activeDrainingState.PacedElapsedSeconds >= batch.LiveTimeSeconds
                        ? batch.TotalSimulatedHistories
                        : (long)Math.Clamp(Math.Floor(batch.Clock.ExpectedDuring(batch.Clock.TimeAtHistories(batch.AcquisitionHistoryOffset),
                            _activeDrainingState.PacedElapsedSeconds)), 0, batch.TotalSimulatedHistories);
                    hitsToDrain = 0;
                    while (hitsToDrain < remainingHits && _activeDrainingState.PulseHistories[_activeDrainingState.DrainedHitIndex + hitsToDrain] < timelineEventsTarget)
                        hitsToDrain++;
                }
                else if (multiplier >= 500.0) // "Uncapped"
                {
                    // No artificial pulse pacing: consume the ready batch this tick.
                    // The worker's production speed and display updates bound throughput.
                    hitsToDrain = remainingHits;
                }
                else // Physical rate with multiplier (0.5x, 1.0x, 2.0x, 5.0x, 10.0x, etc.)
                {
                    double activityBq = CurrentSpectrum.EffectiveEmissionRate;
                    if (activityBq > 0)
                    {
                        double batchEvents = _activeDrainingState.BatchSpectrum.Metadata.TotalEvents;
                        double hitRate = (batchEvents > 0)
                            ? (activityBq * ((double)totalHits / batchEvents)) * multiplier
                            : 0.0;
                        double expectedHits = hitRate * dtSeconds + _fractionalHitAccumulator;
                        hitsToDrain = (int)expectedHits;
                        _fractionalHitAccumulator = expectedHits - hitsToDrain;
                    }
                    else
                    {
                        hitsToDrain = 0;
                    }
                }

                hitsToDrain = Math.Clamp(hitsToDrain, 0, remainingHits);
                if (hitsToDrain == 0 && remainingHits > 0 && timelineEventsTarget == null) return;

                for (int i = 0; i < hitsToDrain; i++)
                {
                    var hit = _activeDrainingState.Hits[_activeDrainingState.DrainedHitIndex + i];
                    if (hit.RawChannel >= 0 && hit.RawChannel < CurrentSpectrum.RawCounts.Length)
                    {
                        CurrentSpectrum.RawCounts[hit.RawChannel]++;
                        if (CurrentSpectrum.FractionalRawCounts != null)
                        {
                            CurrentSpectrum.FractionalRawCounts[hit.RawChannel] = CurrentSpectrum.RawCounts[hit.RawChannel];
                        }
                    }
                    if (hit.SmearedChannel >= 0 && hit.SmearedChannel < CurrentSpectrum.SmearedCounts.Length)
                    {
                        CurrentSpectrum.SmearedCounts[hit.SmearedChannel]++;
                        if (CurrentSpectrum.FractionalSmearedCounts != null)
                        {
                            CurrentSpectrum.FractionalSmearedCounts[hit.SmearedChannel] = CurrentSpectrum.SmearedCounts[hit.SmearedChannel];
                        }
                    }
                }
                _activeDrainingState.DrainedHitIndex += hitsToDrain;
                bool completing = timelineEventsTarget.HasValue
                    ? timelineEventsTarget.Value == _activeDrainingState.BatchSpectrum.TotalSimulatedHistories
                    : _activeDrainingState.IsComplete;
                long drainedScoredTarget = completing
                    ? _activeDrainingState.BatchSpectrum.Metadata.ScoredEvents
                    : _activeDrainingState.DrainedHitIndex;
                long deltaScored = drainedScoredTarget - _activeDrainingState.PreviousDrainedScoredEvents;
                CurrentSpectrum.Metadata.ScoredEvents += deltaScored;
                _activeDrainingState.PreviousDrainedScoredEvents = drainedScoredTarget;

                long drainedEventsTarget = timelineEventsTarget ?? (completing
                    ? _activeDrainingState.BatchSpectrum.Metadata.TotalEvents
                    : (long)Math.Round((double)_activeDrainingState.DrainedHitIndex / totalHits * _activeDrainingState.BatchSpectrum.Metadata.TotalEvents));

                long deltaEvents = drainedEventsTarget - _activeDrainingState.PreviousDrainedEvents;
                CurrentSpectrum.Metadata.TotalEvents += deltaEvents;
                _activeDrainingState.PreviousDrainedEvents = drainedEventsTarget;

                if (_activeDrainingState.IsComplete)
                {
                    MergePrimaryHistories(CurrentSpectrum, _activeDrainingState.BatchSpectrum);
                    CurrentSpectrum.Metadata.ElapsedSeconds += _activeDrainingState.BatchSpectrum.Metadata.ElapsedSeconds;
                    if (_activeDrainingState.BatchSpectrum.Trajectories != null)
                    {
                        var trajs = CurrentSpectrum.Trajectories ?? new List<EventTrajectory>();
                        CurrentSpectrum.Trajectories = trajs;
                        foreach (var t in _activeDrainingState.BatchSpectrum.Trajectories)
                        {
                            if (trajs.Count >= 100) break;
                            trajs.Add(t);
                        }
                    }
                }

                CurrentSpectrum.ConvolvedCounts = McaSpectrum.ConvolveResolution(
                    CurrentSpectrum.RawCounts, 
                    CurrentSpectrum.KeVPerChannel, 
                    CurrentSpectrum.CoeffA, 
                    CurrentSpectrum.CoeffB, 
                    CurrentSpectrum.CoeffC, cancellationToken);
                if (CurrentSpectrum.FractionalConvolvedCounts != null)
                {
                    for (int i = 0; i < CurrentSpectrum.ConvolvedCounts.Length; i++)
                    {
                        CurrentSpectrum.FractionalConvolvedCounts[i] = CurrentSpectrum.ConvolvedCounts[i];
                    }
                }

                RecalculateRois();

                var spec = CurrentSpectrum;
                var nuclide = spec.Nuclide ?? SelectedNuclide;
                StatusText = $"Acquiring live... Total Events: {spec.Metadata.TotalEvents:N0} | Hits: {spec.TotalScoredEvents:N0} | Rate: {spec.TotalCPS:F1} CPS | Live Time: {spec.LiveTimeSeconds:F1} s";
                NotifyLiveAcquisitionProperties();
                SummaryText = $"Acquiring live pulses in Continuous Mode ({Threads} CPU threads)...\n" +
                              $"• Cumulative Histories: {spec.Metadata.TotalEvents:N0} • Scored Hits: {spec.TotalScoredEvents:N0} ({spec.AbsoluteEfficiencyPct:F2}% eff)\n" +
                              $"• Cumulative Effective Live Time: {spec.LiveTimeSeconds:G6} s • Count Rate: {spec.TotalCPS:F1} CPS\n" +
                              $"• {(spec.EmissionMode == SourceEmissionMode.RadioactiveDecay ? $"Sampled root activity: {spec.CurrentActivityKBq:G6} kBq" : $"Photon emission rate: {spec.EffectiveEmissionRate:G6} photons/s")} • Yield: {spec.TotalPhysicalCounts:N0} cts";

                if (Dispatcher.UIThread.CheckAccess())
                {
                    SpectrumUpdated?.Invoke(spec);
                }
                else
                {
                    Dispatcher.UIThread.Post(() => SpectrumUpdated?.Invoke(spec));
                }
            }
        }

        private async Task ContinuousProducerLoopAsync(CancellationToken cancelToken)
        {
            const long batchEvents = 25_000;
            var clock = ActiveAcquisitionClock;
            try
            {
                while (!cancelToken.IsCancellationRequested && IsContinuousAcquiring)
                {
                    // Headroom lead maintenance: keep up to 4 batches queued ahead of consumer
                    while (_incomingBatchQueue.Count >= 4 && !cancelToken.IsCancellationRequested)
                    {
                        await Task.Delay(20, cancelToken);
                    }
                    if (cancelToken.IsCancellationRequested || !IsContinuousAcquiring) break;

                    long batchSeed = Seed;

                    long available = clock.MaximumHistories - _totalProducedEvents;
                    if (available <= 0)
                    {
                        // Production can be ahead of playback. Report depletion only after
                        // the displayed acquisition has reached the end of its source inventory.
                        if ((CurrentSpectrum?.TotalSimulatedHistories ?? 0) >= clock.MaximumHistories)
                        {
                            IsContinuousInitializing = false;
                            IsEngineInitializing = false;
                            StatusText = "Source depleted below one remaining mean history. Acquisition remains open; press Stop to finish.";
                        }
                        await Task.Delay(250, cancelToken);
                        continue;
                    }
                    var batchConfig = CreateSimulationConfig(batchSeed, Math.Min(batchEvents, available),
                        acquisitionHistoryOffset: _totalProducedEvents, acquisitionClock: clock);
                    batchConfig.RecordPulses = true;
                    batchConfig.PreservePrngState = (_totalProducedEvents > 0);
                    batchConfig.SaveEngineStatusPath = null;
                    batchConfig.RestoreEngineStatusPath = null;
                    var batchSpectrum = await _simulationService.RunSimulationAsync(batchConfig, cancelToken);

                    lock (_continuousSyncLock)
                    {
                        _totalProducedEvents += batchSpectrum.Metadata.TotalEvents;
                        _incomingBatchQueue.Enqueue(new QueuedBatchItem(batchSpectrum, CaptureCommittedPrng()));

                        if (cancelToken.IsCancellationRequested || !IsContinuousAcquiring)
                        {
                            RestoreCommittedEngineStatus(_lastCommittedEngineStatusBytes);
                            break;
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                lock (_continuousSyncLock)
                {
                    RestoreCommittedEngineStatus(_lastCommittedEngineStatusBytes);
                }
            }
            catch (Exception ex)
            {
                lock (_continuousSyncLock)
                {
                    RestoreCommittedEngineStatus(_lastCommittedEngineStatusBytes);
                }
                StatusText = $"Continuous Mode Worker Error: {ex.Message}";
            }
        }

        private async Task RunContinuousUiUpdateAsync(Action update, CancellationToken cancellationToken = default)
        {
            if (_uiDispatcher == null || _uiDispatcher.CheckAccess())
            {
                cancellationToken.ThrowIfCancellationRequested();
                update();
            }
            else
            {
                // Await each update so ticks cannot queue up or outlive cancellation.
                // Input keeps priority over playback work and chart/table updates share one owner.
                await _uiDispatcher.InvokeAsync(update, DispatcherPriority.Background, cancellationToken);
            }
        }

        private async Task ContinuousConsumerLoopAsync(CancellationToken cancelToken)
        {
            const int targetBatches = 1;

            try
            {
                // Watermark pre-roll buffer: wait until target batches are available in the queue
                while (_incomingBatchQueue.Count < targetBatches && !cancelToken.IsCancellationRequested)
                {
                    if (_continuousProducerTask != null && _continuousProducerTask.IsCompleted)
                        break;
                    await Task.Delay(20, cancelToken);
                }
                await RunContinuousUiUpdateAsync(() => IsContinuousInitializing = false, cancelToken);

                long lastTickTime = Environment.TickCount64;

                while (!cancelToken.IsCancellationRequested)
                {
                    long now = Environment.TickCount64;
                    double dt = Math.Max(0.001, (now - lastTickTime) / 1000.0);
                    lastTickTime = now;

                    // DrainStreamTick also seeds/recalculates ROIs and expected-line tallies.
                    // Those bound collections must not change while the UI renders them.
                    await RunContinuousUiUpdateAsync(() => DrainStreamTick(dt), cancelToken);

                    // A healthy producer runs until Stop. Allow a failed producer to finish cleanly.
                    if (_continuousProducerTask?.IsCompleted == true && _incomingBatchQueue.IsEmpty &&
                        (_activeDrainingState == null || _activeDrainingState.IsComplete))
                        break;

                    try
                    {
                        await Task.Delay(33, cancelToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Clean cancellation
            }
            catch (Exception ex)
            {
                StatusText = $"Continuous Mode Consumer Error: {ex.Message}";
            }
            finally
            {
                await RunContinuousUiUpdateAsync(() => IsContinuousInitializing = false);
            }
        }

        public void StopContinuousAcquisition()
        {
            if (!IsContinuousAcquiring && _continuousCts == null) return;
            if (_continuousCts == null)
            {
                // No worker owns this state (for example, a UI preview).
                IsContinuousAcquiring = false;
                return;
            }
            if (_continuousCts.IsCancellationRequested) return;
            StatusText = "Stopping continuous acquisition...";
            // CancelAsync marks the token immediately, but runs process-kill callbacks
            // off the UI thread. Do not wait for the consumer's spectrum lock here.
            _continuousCancellationTask = _continuousCts.CancelAsync();
            IsContinuousInitializing = false;
            // The acquisition stays busy until both loops and finalization complete.
        }

        public void StopSimulation()
        {
            if (IsContinuousAcquiring)
            {
                StopContinuousAcquisition();
            }
            if (IsRunning && _cts != null)
            {
                StatusText = "Stopping simulation...";
                if (!_cts.IsCancellationRequested)
                    _batchCancellationTask = _cts.CancelAsync();
            }
            if (IsTracingTrajectories)
            {
                StopTrajectorySimulation();
            }
        }

        public async Task ToggleContinuousAcquisitionAsync()
        {
            if (IsContinuousAcquiring)
            {
                StopContinuousAcquisition();
                return;
            }

            if (IsRunning || IsTracingTrajectories) return;

            if (!ValidateAcquisitionRate()) return;
            if (!ValidateEnvironmentGeometryBeforeRun()) return;

            IsContinuousAcquiring = true;
            IsContinuousInitializing = true;
            _continuousCts = new CancellationTokenSource();
            var cancelToken = _continuousCts.Token;

            _pendingRunTargetHistories = null;
            bool canReuseExisting = (CurrentSpectrum != null && !IsSpectrumStale && IsAcquisitionConfigurationCompatible && CurrentSpectrum.TotalSimulatedHistories > 0);
            if (!canReuseExisting)
            {
                CurrentSpectrum = null;
                _rois.Clear();
                DeleteSharedEngineStatus();
            }
            else if (_lastCommittedEngineStatusBytes != null)
            {
                RestoreCommittedEngineStatus(_lastCommittedEngineStatusBytes);
            }

            ProgressValue = 0.0;
            IsEngineInitializing = true;
            StatusText = EngineInitializationStatus;
            LogOutput = string.Empty;

            lock (_continuousSyncLock)
            {
                while (_incomingBatchQueue.TryDequeue(out _)) { }
                _activeDrainingState = null;
                _fractionalHitAccumulator = 0.0;
                _totalProducedEvents = CurrentSpectrum?.Metadata.TotalEvents ?? 0;
            }

            try
            {
                _continuousProducerTask = Task.Run(() => ContinuousProducerLoopAsync(cancelToken), cancelToken);
                _continuousConsumerTask = Task.Run(() => ContinuousConsumerLoopAsync(cancelToken), cancelToken);

                await Task.WhenAll(_continuousProducerTask, _continuousConsumerTask);
            }
            catch (OperationCanceledException)
            {
                // Clean cancellation
            }
            catch (Exception ex)
            {
                StatusText = $"Continuous Mode Error: {ex.Message}";
                SummaryText = $"Continuous Acquisition stopped with error: {ex.Message}";
            }
            finally
            {
                await _continuousCancellationTask;
                _continuousCancellationTask = Task.CompletedTask;
                // Finalization can create the first spectrum and seed its bound collections.
                // Serialize it with rendering, after both loops and cancellation have completed.
                await RunContinuousUiUpdateAsync(() =>
                {
                    FinalizeContinuousData(refreshDisplay: false);
                    _continuousCts?.Dispose();
                    _continuousCts = null;
                    IsContinuousInitializing = false;
                    IsContinuousAcquiring = false;

                    if (CurrentSpectrum != null)
                    {
                        var nuclide = CurrentSpectrum.Nuclide ?? SelectedNuclide;
                        RecalculateRois();
                        NotifyLiveAcquisitionProperties();
                        StatusText = $"Continuous Acquisition Stopped ({CurrentSpectrum.Metadata.TotalEvents:N0} total events). Ready.";
                        SummaryText = $"✓ Continuous Acquisition Stopped: {CurrentSpectrum.Metadata.TotalEvents:N0} events ({CurrentSpectrum.TotalScoredEvents:N0} scored hits) " +
                                      $"in {CurrentSpectrum.Metadata.ElapsedSeconds:F2}s simulation time ({Threads} threads, {CurrentSpectrum.LiveTimeSeconds:G6}s cumulative effective live time, {CurrentSpectrum.TotalCPS:F1} CPS)\n" +
                                      $"• Source: {nuclide.DisplayName} (d={StandoffDistanceMm:F1} mm)\n" +
                                      $"• Physical Yield: {CurrentSpectrum.TotalPhysicalCounts:N0} counts\n" +
                                      $"• Absolute Efficiency: {CurrentSpectrum.AbsoluteEfficiencyPct:F2}%";
                        ProgressValue = 100.0;
                        Dispatcher.UIThread.Post(() => SpectrumUpdated?.Invoke(CurrentSpectrum));
                    }
                    else StatusText = "Continuous Acquisition Stopped. Ready.";

                    OnPropertyChanged(nameof(CanContinue));
                    OnPropertyChanged(nameof(CanClear));
                    OnPropertyChanged(nameof(ContinuousButtonText));
                });
            }
        }

        public string GenerateSpectrumCsv()
        {
            if (_currentSpectrum == null) return string.Empty;

            var sb = new StringBuilder();
            sb.AppendLine("# GammaSandbox MCA Spectrum Export");
            sb.AppendLine($"# Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"# Radionuclide: {_currentSpectrum.Nuclide?.DisplayName ?? _currentSpectrum.Metadata.Source}");
            sb.AppendLine($"# Initial Activity (A0): {_currentSpectrum.ActivityKBq:F3} kBq");
            sb.AppendLine($"# Activity at Measurement: {_currentSpectrum.CurrentActivityKBq:F3} kBq");
            sb.AppendLine($"# Elapsed Cooling Time: {_currentSpectrum.CoolingTimeSeconds:F1} s");
            sb.AppendLine($"# Acquisition clock: integrated mean exposure; no stochastic waiting-time or daughter-inventory evolution");
            sb.AppendLine($"# Current source composition: {AcquisitionMixtureText}");
            sb.AppendLine($"# Acquisition Live Time: {_currentSpectrum.LiveTimeSeconds:F1} s");
            sb.AppendLine($"# Standoff Distance: {_currentSpectrum.StandoffDistanceMm:F1} mm");
            sb.AppendLine($"# Expected Physical Decays: {_currentSpectrum.ExpectedDecays:F0}");
            sb.AppendLine($"# Total Primary MC Events: {_currentSpectrum.Metadata.TotalEvents}");
            sb.AppendLine($"# Scored Detector Hits: {_currentSpectrum.Metadata.ScoredEvents}");
            sb.AppendLine($"# Total Physical Counts: {_currentSpectrum.TotalPhysicalCounts:F1}");
            sb.AppendLine($"# Count Rate: {_currentSpectrum.TotalCPS:F2} CPS");
            sb.AppendLine($"# Absolute Detector Efficiency: {_currentSpectrum.AbsoluteEfficiencyPct:F3}%");
            sb.AppendLine($"# Simulation Time: {_currentSpectrum.Metadata.ElapsedSeconds:F3} s");
            sb.AppendLine($"# Worker Threads: {_currentSpectrum.Metadata.Threads}");
            sb.AppendLine($"# Detector: {_currentSpectrum.Metadata.Detector}");
            if(_currentSpectrum.Metadata.DetectorConfiguration is { } detector)
            {
                sb.AppendLine($"# Detector preset ID: {detector.DetectorPresetId}; category: {detector.DetectorFamily}; shape: {detector.CrystalShape}");
                sb.AppendLine($"# Detector provenance: {detector.DetectorProvenance}; Gaussian response range: {detector.ResolutionMinKeV:G6}–{detector.ResolutionMaxKeV:G6} keV");
                sb.AppendLine($"# Detector assumptions: {detector.DetectorAssumptions.Replace("\n", " | ")}");
            }
            sb.AppendLine($"# Physics: {_currentSpectrum.Metadata.Physics?.Summary ?? "Unknown (legacy spectrum)"}");
            sb.AppendLine($"# Resolution Model: FWHM(E_MeV) = a + b * sqrt(max(0, E + c * E^2))");
            sb.AppendLine($"# Coeff a: {_currentSpectrum.CoeffA:G6}");
            sb.AppendLine($"# Coeff b: {_currentSpectrum.CoeffB:G6}");
            sb.AppendLine($"# Coeff c: {_currentSpectrum.CoeffC:G6}");
            sb.AppendLine($"# FWHM @ 662 keV: {_currentSpectrum.FwhmKeV662:F2} keV ({_currentSpectrum.ResolutionPct662:F2}%)");
            sb.AppendLine($"# Total Channels: {_currentSpectrum.Channels}");
            sb.AppendLine($"# Energy Range: 0.0 - {_currentSpectrum.MaxEnergyKeV:F1} keV");
            sb.AppendLine($"# Calibration Slope: {_currentSpectrum.KeVPerChannel:F6} keV/channel");
            sb.AppendLine("# ====================================================================");
            sb.AppendLine("Channel,Energy_keV,Counts_Raw_Sim,Counts_Smeared_Sim,Counts_Physical,Counts_Physical_Smeared,Rate_CPS");

            double liveTime = _currentSpectrum.LiveTimeSeconds;

            for (int i = 0; i < _currentSpectrum.Channels; i++)
            {
                double energy = _currentSpectrum.GetChannelEnergy(i);
                long rawSim = i < _currentSpectrum.RawCounts.Length ? _currentSpectrum.RawCounts[i] : 0;
                long smearedSim = i < _currentSpectrum.SmearedCounts.Length ? _currentSpectrum.SmearedCounts[i] : 0;
                long rawPhys = rawSim;
                long smearedPhys = smearedSim;
                double cps = liveTime > 0 ? smearedPhys / liveTime : 0;

                sb.AppendLine($"{i},{energy:F3},{rawSim},{smearedSim},{rawPhys},{smearedPhys},{cps:F3}");
            }

            return sb.ToString();
        }

        public string GenerateSpectrumJson()
        {
            if (_currentSpectrum == null) return string.Empty;
            var data = new
            {
                metadata = _currentSpectrum.Metadata,
                source = string.IsNullOrEmpty(_currentSpectrum.Metadata.Source)
                    ? _currentSpectrum.Nuclide?.DisplayName : _currentSpectrum.Metadata.Source,
                initialActivityKBq = _currentSpectrum.ActivityKBq,
                currentActivityKBq = _currentSpectrum.CurrentActivityKBq,
                coolingTimeSeconds = _currentSpectrum.CoolingTimeSeconds,
                liveTimeSeconds = _currentSpectrum.LiveTimeSeconds,
                acquisitionClock = "integrated mean exposure",
                sourceComposition = _currentSpectrum.Clock.Components.Select(c => new { c.Id, c.ActivityBq,
                    activityModel = c.Support == null ? "independent_inventory" : "supported_equilibrium",
                    halfLifeSeconds = double.IsFinite(c.HalfLifeSeconds) ? c.HalfLifeSeconds : 0,
                    physicalHalfLifeSeconds = _currentSpectrum.NuclideMixture?.FirstOrDefault(n => n.Nuclide.Id == c.Id)?.Nuclide.HalfLifeSeconds,
                    c.Support }),
                currentSourceComposition = AcquisitionMixtureText,
                standoffDistanceMm = _currentSpectrum.StandoffDistanceMm,
                expectedDecays = _currentSpectrum.ExpectedDecays,
                totalPhysicalCounts = _currentSpectrum.TotalPhysicalCounts,
                countRateCPS = _currentSpectrum.TotalCPS,
                absoluteEfficiencyPct = _currentSpectrum.AbsoluteEfficiencyPct,
                channels = _currentSpectrum.Channels,
                maxEnergyKeV = _currentSpectrum.MaxEnergyKeV,
                keVPerChannel = _currentSpectrum.KeVPerChannel,
                resolutionCoefficients = new
                {
                    a = _currentSpectrum.CoeffA,
                    b = _currentSpectrum.CoeffB,
                    c = _currentSpectrum.CoeffC,
                    fwhmAt662KeV = _currentSpectrum.FwhmKeV662,
                    resolutionPctAt662 = _currentSpectrum.ResolutionPct662
                },
                rawCounts = _currentSpectrum.RawCounts,
                smearedCounts = _currentSpectrum.SmearedCounts,
                convolvedCounts = _currentSpectrum.ConvolvedCounts,
                rois = _rois.Select(r => new
                {
                    id = r.Id,
                    label = r.Label,
                    lowerEnergyKeV = r.LowerEnergyKeV,
                    upperEnergyKeV = r.UpperEnergyKeV,
                    centroidEnergyKeV = r.CentroidEnergyKeV,
                    fwhmKeV = r.FwhmKeV,
                    resolutionPercent = r.ResolutionPercent,
                    grossCounts = r.GrossCounts,
                    netCounts = r.NetCounts,
                    uncertainty = r.NetCountsUncertainty,
                    netCps = r.NetCPS,
                    netCpsUncertainty = r.NetCPSUncertainty,
                    hasIsolatedGammaLine = r.HasIsolatedGammaLine,
                    expectedPhotonsEmitted = r.ExpectedPhotonsEmitted,
                    fepe = r.Fepe,
                    fepeUncertainty = r.FepeUncertainty,
                    fepePercent = r.FepePercent,
                    fepePercentUncertainty = r.FepePercentUncertainty,
                    efficiencyType = r.EfficiencyKindDisplay,
                    efficiencyPercent = r.EfficiencyPercent,
                    efficiencyUncertaintyStatPercent = r.EfficiencyUncertaintyPercent,
                    efficiencyStatus = r.EfficiencyStatusDisplay,
                    efficiencyDetails = r.EfficiencyDetails,
                    efficiencyUncertaintyNote = r.Efficiency.CanCalculate ? EfficiencyAssessment.UncertaintyNote : string.Empty,
                    normalizationEnergyKeV = r.Efficiency.CanCalculate ? (double?)r.Efficiency.EnergyKeV : null
                }).ToList()
            };

            return System.Text.Json.JsonSerializer.Serialize(data, new System.Text.Json.JsonSerializerOptions
            {
                WriteIndented = true
            });
        }

        public List<NuclideDefinition> GetActiveNuclidesForRoiLabeling()
        {
            var list = new List<NuclideDefinition>();
            if (_currentSpectrum?.NuclideMixture != null && _currentSpectrum.NuclideMixture.Count > 0)
            {
                foreach (var item in _currentSpectrum.NuclideMixture)
                {
                    if (item.IsEnabled && item.Nuclide != null && !list.Any(x => x.Name == item.Nuclide.Name || x.Id == item.Nuclide.Id))
                    {
                        item.Nuclide.SynchronizeCollections();
                        list.Add(item.Nuclide);
                    }
                }
            }
            else if (ActiveNuclides.Count > 0 && ActiveNuclides.Any(n => n.IsEnabled))
            {
                foreach (var item in ActiveNuclides)
                {
                    if (item.IsEnabled && item.Nuclide != null && !list.Any(x => x.Name == item.Nuclide.Name || x.Id == item.Nuclide.Id))
                    {
                        item.Nuclide.SynchronizeCollections();
                        list.Add(item.Nuclide);
                    }
                }
            }
            else
            {
                var n = _currentSpectrum?.Nuclide ?? SelectedNuclide;
                if (n != null)
                {
                    n.SynchronizeCollections();
                    list.Add(n);
                }
            }

            if (list.Count == 0)
            {
                foreach (var n in RadionuclideLibrary.All)
                {
                    n.SynchronizeCollections();
                    list.Add(n);
                }
            }

            return list;
        }

        public string DetermineRoiLabel(RoiRecord roi)
        {
            var active = GetActiveNuclidesForRoiLabeling();
            var discrete = _currentSpectrum?.DiscreteLines ?? DiscreteLines.ToList();
            var mode = _currentSpectrum != null ? _currentSpectrum.EmissionMode : SelectedEmissionMode;
            return McaSpectrum.DetermineRoiLabel(roi, mode, active, discrete);
        }

        public void AddManualRoi()
        {
            if (_currentSpectrum == null) return;
            double minE = Math.Min(_roiStartEnergyKeV, _roiEndEnergyKeV);
            double maxE = Math.Max(_roiStartEnergyKeV, _roiEndEnergyKeV);
            if (minE >= maxE) return;

            var roi = _currentSpectrum.CalculateRoiByEnergy(
                minE,
                maxE,
                _roiBackgroundWidthChannels,
                useSmeared: true,
                snapToValleys: false);
            roi.IsManual = true;
            roi.SnapToValleys = false;
            int nextId = _rois.Count > 0 ? _rois.Max(r => r.Id) + 1 : 1;
            roi.Id = nextId;

            string[] palette = { "#38BDF8", "#F59E0B", "#10B981", "#A855F7", "#EC4899", "#06B6D4", "#F97316" };
            roi.ColorHex = palette[(nextId - 1) % palette.Length];
            roi.Label = DetermineRoiLabel(roi);

            _rois.Add(roi);
            OnPropertyChanged(nameof(HasRois));
            UpdateExpectedLinesMatchingRois();
            SpectrumDisplayOptionsChanged?.Invoke();
        }

        public void AutoFindPeaks(double sensitivitySigma = 2.0)
        {
            if (_currentSpectrum == null) return;
            var detected = _currentSpectrum.AutoFindPeaks(sensitivitySigma, useSmeared: true, bgWidth: _roiBackgroundWidthChannels);
            if (detected.Count == 0) return;

            string[] palette = { "#38BDF8", "#F59E0B", "#10B981", "#A855F7", "#EC4899", "#06B6D4", "#F97316" };

            if (_rois.Count == 0)
            {
                int id = 1;
                foreach (var r in detected)
                {
                    r.Id = id;
                    r.ColorHex = palette[(id - 1) % palette.Length];
                    _rois.Add(r);
                    id++;
                }
            }
            else
            {
                // Preserve existing ROIs (manual and existing library ROIs).
                // Add any newly discovered empirical peak not already covered by an existing ROI.
                foreach (var peak in detected)
                {
                    double peakCentroid = peak.CentroidEnergyKeV;
                    bool alreadyCovered = _rois.Any(r =>
                        (r.LowerEnergyKeV <= peakCentroid && peakCentroid <= r.UpperEnergyKeV) ||
                        Math.Abs(r.CentroidEnergyKeV - peakCentroid) < Math.Max(2.0, 0.5 * r.FwhmKeV));

                    if (!alreadyCovered)
                    {
                        _rois.Add(peak);
                    }
                }

                var sorted = _rois.OrderBy(r => r.LowerEnergyKeV).ToList();
                _rois.Clear();
                int id = 1;
                foreach (var r in sorted)
                {
                    r.Id = id;
                    r.ColorHex = palette[(id - 1) % palette.Length];
                    _rois.Add(r);
                    id++;
                }
            }

            OnPropertyChanged(nameof(HasRois));
            UpdateExpectedLinesMatchingRois();
            SpectrumDisplayOptionsChanged?.Invoke();
        }

        public void ClearRois()
        {
            _rois.Clear();
            SelectedRoi = null;
            OnPropertyChanged(nameof(HasRois));
            UpdateExpectedLinesMatchingRois();
            SpectrumDisplayOptionsChanged?.Invoke();
        }

        public void RemoveRoi(RoiRecord? roi)
        {
            if (roi == null) return;
            _rois.Remove(roi);
            if (SelectedRoi == roi) SelectedRoi = null;
            OnPropertyChanged(nameof(HasRois));
            UpdateExpectedLinesMatchingRois();
            SpectrumDisplayOptionsChanged?.Invoke();
        }

        public void UpdateRoiSeedingForCurrentMode()
        {
            if (_currentSpectrum == null)
            {
                _rois.Clear();
                SelectedRoi = null;
                OnPropertyChanged(nameof(HasRois));
                UpdateExpectedLinesMatchingRois();
                SpectrumDisplayOptionsChanged?.Invoke();
                return;
            }

            SeedRoisFromExpectedLines(preserveManual: true);
        }

        public void RecalculateRois()
        {
            if (_currentSpectrum == null) return;
            if (_rois.Count == 0)
            {
                UpdateRoiSeedingForCurrentMode();
                return;
            }

            for (int i = 0; i < _rois.Count; i++)
            {
                var old = _rois[i];
                // Keep the original valley updates for well-sampled peaks; preserve
                // fixed manual and narrow-response windows by channel index.
                bool snap = !old.IsManual && old.SnapToValleys;
                double low = old.LowerEnergyKeV;
                double high = old.UpperEnergyKeV;
                var updated = snap
                    ? _currentSpectrum.CalculateRoiByEnergy(old.NominalLowerEnergyKeV, old.NominalUpperEnergyKeV,
                        _roiBackgroundWidthChannels, useSmeared: true, snapToValleys: true)
                    : _currentSpectrum.CalculateRoi(old.LowerChannel, old.UpperChannel,
                        _roiBackgroundWidthChannels, useSmeared: true, snapToValleys: false,
                        backgroundGap: old.BackgroundGapChannels);
                updated.Id = old.Id;
                updated.ColorHex = old.ColorHex;
                updated.IsManual = old.IsManual;
                updated.SnapToValleys = snap;
                updated.NominalLowerEnergyKeV = old.NominalLowerEnergyKeV;
                updated.NominalUpperEnergyKeV = old.NominalUpperEnergyKeV;
                updated.LibraryLineEnergies = (double[])old.LibraryLineEnergies.Clone();
                if (!snap)
                {
                    updated.LowerEnergyKeV = low;
                    updated.UpperEnergyKeV = high;
                }
                _currentSpectrum.UpdatePeakDetection(updated);
                _currentSpectrum.EvaluateRoiFepe(updated);
                updated.Label = old.IsGroupedLibraryRegion ? old.Label : DetermineRoiLabel(updated);

                old.CopyFrom(updated);
            }

            OnPropertyChanged(nameof(HasRois));
            OnPropertyChanged(nameof(RoiSummaryBadge));
            UpdateExpectedEmissionLineCounts();
            SpectrumDisplayOptionsChanged?.Invoke();
        }

        public bool UpdateRoiBoundaries(RoiRecord? roi, double newLowerKeV, double newUpperKeV)
        {
            if (roi == null) return false;

            double maxEnergy = _currentSpectrum?.MaxEnergyKeV ?? MaxEnergyKeV;
            if (newLowerKeV < 0.0 || newLowerKeV >= newUpperKeV || newUpperKeV > maxEnergy)
            {
                return false;
            }

            RoiRecord updated;
            if (_currentSpectrum != null)
            {
                updated = _currentSpectrum.CalculateRoiByEnergy(
                    newLowerKeV,
                    newUpperKeV,
                    _roiBackgroundWidthChannels,
                    useSmeared: true,
                    snapToValleys: false);
            }
            else
            {
                updated = new RoiRecord
                {
                    LowerEnergyKeV = newLowerKeV,
                    UpperEnergyKeV = newUpperKeV,
                    NominalLowerEnergyKeV = newLowerKeV,
                    NominalUpperEnergyKeV = newUpperKeV,
                    CentroidEnergyKeV = (newLowerKeV + newUpperKeV) / 2.0
                };
            }

            updated.Id = roi.Id;
            updated.ColorHex = roi.ColorHex;
            updated.IsManual = true;
            updated.SnapToValleys = false;
            updated.NominalLowerEnergyKeV = newLowerKeV;
            updated.NominalUpperEnergyKeV = newUpperKeV;
            updated.LowerEnergyKeV = newLowerKeV;
            updated.UpperEnergyKeV = newUpperKeV;
            updated.Label = DetermineRoiLabel(updated);

            roi.CopyFrom(updated);

            int idx = _rois.IndexOf(roi);
            if (idx >= 0)
            {
                _rois[idx] = roi;
            }

            if (_selectedRoi == roi || _selectedRoi?.Id == roi.Id)
            {
                _selectedRoi = roi;
                OnPropertyChanged(nameof(SelectedRoi));
            }

            OnPropertyChanged(nameof(HasRois));
            UpdateExpectedEmissionLineCounts();
            SpectrumDisplayOptionsChanged?.Invoke();
            return true;
        }

        public void SeedRoisForNuclide(NuclideDefinition? nuclide = null)
        {
            UpdateRoiSeedingForCurrentMode();
        }

        public void RefreshRois()
        {
            RecalculateRois();
        }

        public string GenerateRoiReportCsv()
        {
            if (_currentSpectrum == null || _rois.Count == 0) return string.Empty;

            var sb = new StringBuilder();
            sb.AppendLine("# GammaSandbox MCA Quantitative ROI Spectrometry Report");
            sb.AppendLine($"# Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"# Source: {_currentSpectrum.Nuclide?.DisplayName ?? _currentSpectrum.Metadata.Source}");
            sb.AppendLine($"# Detector: {_currentSpectrum.Metadata.Detector}");
            if(_currentSpectrum.Metadata.DetectorConfiguration is { } detector)
            {
                sb.AppendLine($"# Detector preset ID: {detector.DetectorPresetId}; category: {detector.DetectorFamily}; shape: {detector.CrystalShape}");
                sb.AppendLine($"# Detector provenance: {detector.DetectorProvenance}; Gaussian response range: {detector.ResolutionMinKeV:G6}–{detector.ResolutionMaxKeV:G6} keV");
                sb.AppendLine($"# Detector assumptions: {detector.DetectorAssumptions.Replace("\n", " | ")}");
            }
            sb.AppendLine($"# Physics: {_currentSpectrum.Metadata.Physics?.Summary ?? "Unknown (legacy spectrum)"}");
            sb.AppendLine($"# Total Primary MC Events: {_currentSpectrum.Metadata.TotalEvents:N0}");
            sb.AppendLine($"# Scored Detector Hits: {_currentSpectrum.Metadata.ScoredEvents:N0} ({_currentSpectrum.AbsoluteEfficiencyPct:F2}% absolute efficiency)");
            sb.AppendLine($"# Initial Activity (A0): {_currentSpectrum.ActivityKBq:F3} kBq");
            sb.AppendLine($"# Activity at Measurement: {_currentSpectrum.CurrentActivityKBq:F3} kBq");
            sb.AppendLine($"# Acquisition clock: integrated mean exposure; no stochastic waiting-time or daughter-inventory evolution");
            sb.AppendLine($"# Current source composition: {AcquisitionMixtureText}");
            sb.AppendLine($"# Acquisition Live Time: {_currentSpectrum.LiveTimeSeconds:F1} s");
            sb.AppendLine($"# Resolution Model: FWHM(E_MeV) = {_currentSpectrum.CoeffA:G4} + {_currentSpectrum.CoeffB:G4}*sqrt(E + {_currentSpectrum.CoeffC:G4}*E^2)");
            sb.AppendLine($"# Calibration: {_currentSpectrum.KeVPerChannel:F6} keV/channel (0 - {_currentSpectrum.MaxEnergyKeV:F1} keV)");
            sb.AppendLine("# Efficiency uncertainty: " + EfficiencyAssessment.UncertaintyNote);
            sb.AppendLine("# Apparent efficiencies use the identified gamma's emitted-photon denominator and may contain other ROI contributions.");
            sb.AppendLine("# Continuum Subtraction: fixed external sidebands with a linear continuum; one-sided constant fallback at spectrum edges");
            sb.AppendLine("# ====================================================================");
            sb.AppendLine("ID,Label,LowerEnergy_keV,UpperEnergy_keV,CentroidEnergy_keV,CentroidChannel,FWHM_keV,Resolution_Pct,GrossCounts,BackgroundCounts,NetCounts,NetUncertainty_1Sigma,PhysicalNetCounts,PhysicalNetUncertainty,NetCPS,NetCPSUncertainty_1Sigma,ExpectedPhotonsEmitted,FEPE_Pct,FEPEUncertainty_Pct," + EfficiencyCsvColumns + ",LeftBackgroundStartChannel,LeftBackgroundEndChannel,RightBackgroundStartChannel,RightBackgroundEndChannel,BackgroundGapChannels,BackgroundStatus,PeakStatus,HasDetectedPeak,LibraryLineCount,LibraryEnergies_keV");

            foreach (var roi in _rois)
            {
                string photonsStr = roi.Efficiency.CanCalculate ? CsvNumber(roi.ExpectedPhotonsEmitted, "F2") : "";
                string fepeStr = roi.HasIsolatedGammaLine ? CsvNumber(roi.FepePercent) : "";
                string fepeUncStr = roi.HasIsolatedGammaLine ? CsvNumber(roi.FepePercentUncertainty) : "";
                string centroidStr = roi.CanShowPeakShape ? CsvNumber(roi.CentroidEnergyKeV, "F2") : "";
                string channelStr = roi.CanShowPeakShape ? CsvNumber(roi.CentroidChannel, "F2") : "";
                string widthStr = roi.CanShowPeakShape ? CsvNumber(roi.FwhmKeV, "F2") : "";
                string resolutionStr = roi.CanShowPeakShape ? CsvNumber(roi.ResolutionPercent, "F2") : "";
                sb.AppendLine(FormattableString.Invariant($"{roi.Id},{CsvField(roi.Label)},{roi.LowerEnergyKeV:F2},{roi.UpperEnergyKeV:F2},{centroidStr},{channelStr},{widthStr},{resolutionStr},{roi.GrossCounts:F0},{roi.BackgroundCounts:F1},{roi.NetCounts:F1},{roi.NetCountsUncertainty:F1},{roi.PhysicalNetCounts:F1},{roi.PhysicalNetUncertainty:F1},{roi.NetCPS:F2},{roi.NetCPSUncertainty:F2},{photonsStr},{fepeStr},{fepeUncStr},") +
                    EfficiencyCsvFields(roi.Efficiency, roi.NetCounts, roi.NetCountsUncertainty, roi.IsManual) +
                    FormattableString.Invariant($",{roi.LeftBackgroundStartChannel},{roi.LeftBackgroundEndChannel},{roi.RightBackgroundStartChannel},{roi.RightBackgroundEndChannel},{roi.BackgroundGapChannels},{CsvField(roi.BackgroundStatus)},{CsvField(roi.PeakStatusDisplay)},{roi.HasDetectedPeak},{roi.LibraryLineEnergies.Length},{CsvField(string.Join(";", roi.LibraryLineEnergies.Select(e => CsvNumber(e, "F3"))))}"));
            }

            return sb.ToString();
        }

        public ObservableCollection<ExpectedEmissionLineItem> ExpectedEmissionLines => _expectedEmissionLines;
        private ExpectedEmissionLineItem? _selectedExpectedLine;
        public ExpectedEmissionLineItem? SelectedExpectedLine
        {
            get => _selectedExpectedLine;
            set
            {
                if (SetField(ref _selectedExpectedLine, value))
                    SpectrumDisplayOptionsChanged?.Invoke();
            }
        }

        public bool HasExpectedLines => _expectedEmissionLines.Count > 0;

        public string ExpectedLinesSummaryBadge
        {
            get
            {
                int count = _expectedEmissionLines.Count;
                int detected = _expectedEmissionLines.Count(l => l.HasDetectedPeak);
                return $"{count} Line{(count == 1 ? "" : "s")} ({detected} detected)";
            }
        }

        public void UpdateExpectedLinesMatchingRois()
        {
            foreach (var line in _expectedEmissionLines)
            {
                RoiRecord? bestMatch = null;
                double minDiff = double.MaxValue;
                foreach (var roi in _rois)
                {
                    if (line.EnergyKeV >= roi.LowerEnergyKeV && line.EnergyKeV <= roi.UpperEnergyKeV)
                    {
                        double diff = Math.Abs(roi.CentroidEnergyKeV - line.EnergyKeV);
                        if (diff < minDiff)
                        {
                            minDiff = diff;
                            bestMatch = roi;
                        }
                    }
                }
                line.MatchingRoi = bestMatch;
            }
            OnPropertyChanged(nameof(ExpectedLinesSummaryBadge));
        }

        public void UpdateExpectedEmissionLineCounts()
        {
            if (_expectedEmissionLines.Count == 0)
            {
                RefreshExpectedEmissionLines();
                return;
            }

            if (_currentSpectrum == null || _currentSpectrum.TotalSimulatedHistories == 0)
            {
                foreach (var line in _expectedEmissionLines)
                {
                    line.HasAcquisition = false;
                    line.ExpectedDecays = 0;
                    line.EmittedPhotons = 0;
                    line.NotifyMetricsChanged();
                }
                UpdateExpectedLinesMatchingRois();
                return;
            }

            if (SelectedEmissionMode == SourceEmissionMode.RadioactiveDecay)
            {
                var enabledNuclides = ActiveNuclides.Where(n => n.IsEnabled).ToList();
                var decaysPerNuclide = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

                if (enabledNuclides.Count > 0)
                {
                    if (enabledNuclides.Count == 1)
                    {
                        var n = enabledNuclides[0].Nuclide;
                        double decays = 0;
                        if (_currentSpectrum != null)
                        {
                            if (_currentSpectrum.Metadata.PrimaryNuclideHistories.TryGetValue(n.Name, out var hist) && hist > 0)
                                decays = hist;
                            else if (_currentSpectrum.Metadata.PrimaryNuclideHistories.TryGetValue(n.Id, out var histId) && histId > 0)
                                decays = histId;
                            else
                                decays = _currentSpectrum.ExpectedDecays > 0 ? _currentSpectrum.ExpectedDecays : _currentSpectrum.TotalSimulatedHistories;
                        }
                        else
                        {
                            decays = TotalEvents;
                        }
                        decaysPerNuclide[n.Id] = decays;
                        decaysPerNuclide[n.Name] = decays;
                    }
                    else
                    {
                        foreach (var item in enabledNuclides)
                        {
                            double decays = 0;
                            if (_currentSpectrum != null)
                            {
                                if (_currentSpectrum.Metadata.PrimaryNuclideHistories.TryGetValue(item.Nuclide.Name, out var hist) && hist > 0)
                                    decays = hist;
                                else if (_currentSpectrum.Metadata.PrimaryNuclideHistories.TryGetValue(item.Nuclide.Id, out var histId) && histId > 0)
                                    decays = histId;
                            }

                            if (decays <= 0 && _currentSpectrum != null)
                            {
                                double t0 = _currentSpectrum.Clock.TimeAtHistories(_currentSpectrum.AcquisitionHistoryOffset);
                                double tLive = Math.Max(_currentSpectrum.LiveTimeSeconds, 1e-9);
                                double expectedDecaysTotal = _currentSpectrum.ExpectedDecays > 0 ? _currentSpectrum.ExpectedDecays : _currentSpectrum.TotalSimulatedHistories;

                                double weightSum = 0.0;
                                var weights = new double[enabledNuclides.Count];
                                for (int i = 0; i < enabledNuclides.Count; i++)
                                {
                                    weights[i] = NuclideDefinition.CalculateExpectedDecays(enabledNuclides[i].CurrentActivityKBq * 1000.0, enabledNuclides[i].ActivityHalfLifeSeconds, t0, tLive);
                                    weightSum += weights[i];
                                }
                                int idx = enabledNuclides.IndexOf(item);
                                double frac = weightSum > 0 ? weights[idx] / weightSum : 1.0 / enabledNuclides.Count;
                                decays = expectedDecaysTotal * frac;
                            }
                            else if (decays <= 0)
                            {
                                double sumAct = enabledNuclides.Sum(n => n.CurrentActivityKBq);
                                double frac = sumAct > 0 ? item.CurrentActivityKBq / sumAct : 1.0 / enabledNuclides.Count;
                                decays = TotalEvents * frac;
                            }

                            decaysPerNuclide[item.Nuclide.Id] = decays;
                            decaysPerNuclide[item.Nuclide.Name] = decays;
                        }
                    }
                }
                else if (_currentSpectrum != null)
                {
                    var n = SelectedNuclide;
                    double decays = _currentSpectrum.ExpectedDecays > 0 ? _currentSpectrum.ExpectedDecays : _currentSpectrum.TotalSimulatedHistories;
                    decaysPerNuclide[n.Id] = decays;
                    decaysPerNuclide[n.Name] = decays;
                }

                foreach (var line in _expectedEmissionLines)
                {
                    double decays = 0;
                    if (decaysPerNuclide.TryGetValue(line.NuclideId, out var d1))
                        decays = d1;
                    else if (decaysPerNuclide.TryGetValue(line.NuclideName, out var d2))
                        decays = d2;
                    else
                        decays = _currentSpectrum != null ? _currentSpectrum.TotalSimulatedHistories : TotalEvents;

                    line.ExpectedDecays = decays;
                    line.EmittedPhotons = (line.TransitionType == "Cascade Sum") ? 0.0 : (decays * (line.YieldPercent / 100.0));
                }
            }
            else if (SelectedEmissionMode == SourceEmissionMode.DiscreteLines)
            {
                double totalHistories = _currentSpectrum != null
                    ? (_currentSpectrum.ExpectedDecays > 0 ? _currentSpectrum.ExpectedDecays : _currentSpectrum.TotalSimulatedHistories)
                    : TotalEvents;

                foreach (var line in _expectedEmissionLines)
                {
                    line.ExpectedDecays = totalHistories;
                    line.EmittedPhotons = _currentSpectrum?.RecordedPhotonsAtEnergy(line.EnergyKeV) ??
                        totalHistories * (line.YieldPercent / 100.0);
                }
            }

            ApplyExpectedLineAcquisitionState();
            UpdateExpectedLinesMatchingRois();
            foreach (var line in _expectedEmissionLines)
            {
                line.NotifyMetricsChanged();
            }
            OnPropertyChanged(nameof(ExpectedLinesSummaryBadge));
        }

        // Native counters are authoritative, including explicit zeros. Legacy
        // files without a per-nuclide counter retain their exposure-based estimate.
        private void ApplyExpectedLineAcquisitionState()
        {
            bool acquired = _currentSpectrum?.TotalSimulatedHistories > 0;
            foreach (var line in _expectedEmissionLines)
            {
                line.HasAcquisition = acquired;
                if (!acquired)
                {
                    line.ExpectedDecays = 0;
                    line.EmittedPhotons = 0;
                }
                else if (SelectedEmissionMode == SourceEmissionMode.RadioactiveDecay &&
                    (_currentSpectrum!.Metadata.PrimaryNuclideHistories.TryGetValue(line.NuclideName, out long histories) ||
                     _currentSpectrum.Metadata.PrimaryNuclideHistories.TryGetValue(line.NuclideId, out histories)))
                {
                    line.ExpectedDecays = Math.Max(0, histories);
                    line.EmittedPhotons = line.TransitionType == "Cascade Sum" ? 0 : line.ExpectedDecays * line.YieldPercent / 100.0;
                }
            }
        }

        public void RefreshExpectedEmissionLines()
        {
            var previousSelection = SelectedExpectedLine;
            _expectedEmissionLines.Clear();

            double maxEnergy = _currentSpectrum?.MaxEnergyKeV ?? MaxEnergyKeV;

            if (SelectedEmissionMode == SourceEmissionMode.RadioactiveDecay)
            {
                var enabledNuclides = ActiveNuclides.Where(n => n.IsEnabled).ToList();
                var nuclideList = new List<(NuclideDefinition Nuclide, double ExpectedDecays)>();

                if (enabledNuclides.Count > 0)
                {
                    if (enabledNuclides.Count == 1)
                    {
                        double decays = 0;
                        if (_currentSpectrum != null)
                        {
                            if (_currentSpectrum.Metadata.PrimaryNuclideHistories.TryGetValue(enabledNuclides[0].Nuclide.Name, out var hist) && hist > 0)
                                decays = hist;
                            else if (_currentSpectrum.Metadata.PrimaryNuclideHistories.TryGetValue(enabledNuclides[0].Nuclide.Id, out var histId) && histId > 0)
                                decays = histId;
                            else
                                decays = _currentSpectrum.ExpectedDecays > 0 ? _currentSpectrum.ExpectedDecays : _currentSpectrum.TotalSimulatedHistories;
                        }
                        else
                        {
                            decays = TotalEvents;
                        }
                        nuclideList.Add((enabledNuclides[0].Nuclide, decays));
                    }
                    else
                    {
                        foreach (var item in enabledNuclides)
                        {
                            double decays = 0;
                            if (_currentSpectrum != null)
                            {
                                if (_currentSpectrum.Metadata.PrimaryNuclideHistories.TryGetValue(item.Nuclide.Name, out var hist) && hist > 0)
                                    decays = hist;
                                else if (_currentSpectrum.Metadata.PrimaryNuclideHistories.TryGetValue(item.Nuclide.Id, out var histId) && histId > 0)
                                    decays = histId;
                            }

                            if (decays <= 0 && _currentSpectrum != null)
                            {
                                double t0 = _currentSpectrum.Clock.TimeAtHistories(_currentSpectrum.AcquisitionHistoryOffset);
                                double tLive = Math.Max(_currentSpectrum.LiveTimeSeconds, 1e-9);
                                double expectedDecaysTotal = _currentSpectrum.ExpectedDecays > 0 ? _currentSpectrum.ExpectedDecays : _currentSpectrum.TotalSimulatedHistories;

                                double weightSum = 0.0;
                                var weights = new double[enabledNuclides.Count];
                                for (int i = 0; i < enabledNuclides.Count; i++)
                                {
                                    weights[i] = NuclideDefinition.CalculateExpectedDecays(enabledNuclides[i].CurrentActivityKBq * 1000.0, enabledNuclides[i].ActivityHalfLifeSeconds, t0, tLive);
                                    weightSum += weights[i];
                                }
                                int idx = enabledNuclides.IndexOf(item);
                                double frac = weightSum > 0 ? weights[idx] / weightSum : 1.0 / enabledNuclides.Count;
                                decays = expectedDecaysTotal * frac;
                            }
                            else if (decays <= 0)
                            {
                                double sumAct = enabledNuclides.Sum(n => n.CurrentActivityKBq);
                                double frac = sumAct > 0 ? item.CurrentActivityKBq / sumAct : 1.0 / enabledNuclides.Count;
                                decays = TotalEvents * frac;
                            }

                            nuclideList.Add((item.Nuclide, decays));
                        }
                    }
                }
                else if (_currentSpectrum != null)
                {
                    var n = SelectedNuclide;
                    double decays = _currentSpectrum.ExpectedDecays > 0 ? _currentSpectrum.ExpectedDecays : _currentSpectrum.TotalSimulatedHistories;
                    nuclideList.Add((n, decays));
                }

                var linesToAdd = new List<ExpectedEmissionLineItem>();

                foreach (var (nuclide, nuclideDecays) in nuclideList)
                {
                    nuclide.SynchronizeCollections();

                    var combined = new List<TargetLine>(nuclide.TargetLines);
                    foreach (var dl in nuclide.DiscreteLines)
                    {
                        if (!combined.Any(tl => Math.Abs(tl.EnergyKeV - dl.EnergyKeV) < 0.05))
                        {
                            combined.Add(new TargetLine(
                                dl.EnergyKeV,
                                dl.Yield * 100.0,
                                isSumPeak: !string.IsNullOrEmpty(dl.Description) && dl.Description.Contains("Sum", StringComparison.OrdinalIgnoreCase),
                                label: dl.Description,
                                isXRay: dl.IsXRay,
                                isAnnihilation: dl.IsAnnihilation));
                        }
                    }

                    foreach (var line in combined)
                    {
                        if (line.EnergyKeV <= 0.0 || line.EnergyKeV > maxEnergy) continue;

                        string lbl = line.Label ?? string.Empty;
                        bool isSum = line.IsSumPeak || lbl.Contains("Sum", StringComparison.OrdinalIgnoreCase);
                        bool isXRay = line.IsXRay || TargetLine.DetectXRayLabel(lbl);
                        bool isAnn = line.IsAnnihilation || TargetLine.DetectAnnihilationLine(line.EnergyKeV, lbl);

                        string transType = "Photopeak";
                        if (isAnn) transType = "Annihilation";
                        else if (isXRay) transType = "X-Ray";
                        else if (isSum) transType = "Cascade Sum";

                        double yieldPct = line.Intensity;
                        double emitted = (transType == "Cascade Sum") ? 0.0 : (nuclideDecays * (yieldPct / 100.0));

                        linesToAdd.Add(new ExpectedEmissionLineItem
                        {
                            NuclideId = nuclide.Id,
                            NuclideName = nuclide.Name,
                            EnergyKeV = line.EnergyKeV,
                            Label = lbl,
                            TransitionType = transType,
                            YieldPercent = yieldPct,
                            ExpectedDecays = nuclideDecays,
                            EmittedPhotons = emitted
                        });
                    }
                }

                var sorted = linesToAdd.OrderBy(l => l.EnergyKeV).ToList();
                int id = 1;
                foreach (var item in sorted)
                {
                    item.Id = id++;
                    _expectedEmissionLines.Add(item);
                }
            }
            else if (SelectedEmissionMode == SourceEmissionMode.DiscreteLines)
            {
                double totalHistories = _currentSpectrum != null
                    ? (_currentSpectrum.ExpectedDecays > 0 ? _currentSpectrum.ExpectedDecays : _currentSpectrum.TotalSimulatedHistories)
                    : TotalEvents;

                var linesToAdd = new List<ExpectedEmissionLineItem>();

                double totalWeight = DiscreteLines.Sum(l => l.SamplingWeight);
                foreach (var dl in DiscreteLines)
                {
                    if (dl.SamplingWeight <= 0 || dl.EnergyKeV > maxEnergy) continue;

                    string desc = dl.Description ?? string.Empty;
                    bool isAnn = TargetLine.DetectAnnihilationLine(dl.EnergyKeV, desc);
                    bool isXRay = TargetLine.DetectXRayLabel(desc);

                    string transType = isAnn ? "Annihilation" : (isXRay ? "X-Ray" : "Photopeak");
                    double yieldPct = 100.0 * dl.SamplingWeight / totalWeight;
                    double emitted = _currentSpectrum?.RecordedPhotonsAtEnergy(dl.EnergyKeV) ??
                        totalHistories * (yieldPct / 100.0);

                    linesToAdd.Add(new ExpectedEmissionLineItem
                    {
                        NuclideId = "Discrete",
                        NuclideName = "Discrete",
                        EnergyKeV = dl.EnergyKeV,
                        Label = !string.IsNullOrWhiteSpace(desc) ? desc : $"{dl.EnergyKeV:F1} keV Discrete Line",
                        TransitionType = transType,
                        YieldPercent = yieldPct,
                        ExpectedDecays = totalHistories,
                        EmittedPhotons = emitted
                    });
                }

                var sorted = linesToAdd.OrderBy(l => l.EnergyKeV).ToList();
                int id = 1;
                foreach (var item in sorted)
                {
                    item.Id = id++;
                    _expectedEmissionLines.Add(item);
                }
            }

            ApplyExpectedLineAcquisitionState();

            SelectedExpectedLine = previousSelection == null ? null : _expectedEmissionLines.FirstOrDefault(line =>
                line.NuclideId == previousSelection.NuclideId &&
                line.EnergyKeV == previousSelection.EnergyKeV &&
                line.TransitionType == previousSelection.TransitionType);
            UpdateExpectedLinesMatchingRois();
            OnPropertyChanged(nameof(HasExpectedLines));
            OnPropertyChanged(nameof(ExpectedLinesSummaryBadge));
        }

        public void SeedRoisFromExpectedLines(bool preserveManual = true)
        {
            if (_expectedEmissionLines.Count == 0)
            {
                RefreshExpectedEmissionLines();
            }
            if (_expectedEmissionLines.Count == 0) return;

            // Preserve any custom user-added manual ROIs
            var manualRois = preserveManual ? _rois.Where(r => r.IsManual).ToList() : new List<RoiRecord>();
            _rois.Clear();
            SelectedRoi = null;

            double coeffA = _currentSpectrum?.CoeffA ?? _coeffA;
            double coeffB = _currentSpectrum?.CoeffB ?? _coeffB;
            double coeffC = _currentSpectrum?.CoeffC ?? _coeffC;
            double maxEnergy = _currentSpectrum?.MaxEnergyKeV ?? MaxEnergyKeV;
            string[] palette = { "#38BDF8", "#F59E0B", "#10B981", "#A855F7", "#EC4899", "#06B6D4", "#F97316" };

            var lines = _expectedEmissionLines.Where(l => l.EnergyKeV > 0 && l.EnergyKeV <= maxEnergy)
                .OrderBy(l => l.EnergyKeV);
            var groups = new List<(RoiRecord Roi, List<ExpectedEmissionLineItem> Lines)>();

            foreach (var m in manualRois)
            {
                _rois.Add(m);
            }

            foreach (var item in lines)
            {
                double energy = item.EnergyKeV;

                // If an existing manual ROI already covers this library line, do not create a duplicate overlapping ROI
                if (manualRois.Any(m => m.LowerEnergyKeV <= energy && energy <= m.UpperEnergyKeV))
                {
                    continue;
                }

                double fwhm = McaSpectrum.CalculateFwhmKeV(energy, coeffA, coeffB, coeffC);
                if (fwhm <= 0) fwhm = 0.075 * energy;

                double deltaE = 1.25 * fwhm;
                double eMin = Math.Max(0.0, energy - deltaE);
                double eMax = Math.Min(maxEnergy, energy + deltaE);

                RoiRecord roi = (_currentSpectrum != null)
                    ? _currentSpectrum.CalculateAutomaticRoi(energy, _roiBackgroundWidthChannels)
                    : new RoiRecord
                    {
                        LowerEnergyKeV = eMin,
                        UpperEnergyKeV = eMax,
                        CentroidEnergyKeV = energy,
                        FwhmKeV = fwhm,
                        ResolutionPercent = (fwhm / energy) * 100.0
                    };

                // Group windows that overlap substantially. A shared valley bin in
                // the resolved NaI Co-60 doublet must not merge its two peaks.
                if (_currentSpectrum != null && groups.Count > 0)
                {
                    var previous = groups[^1];
                    int overlap = Math.Min(previous.Roi.UpperChannel, roi.UpperChannel)
                        - Math.Max(previous.Roi.LowerChannel, roi.LowerChannel) + 1;
                    int narrowerWidth = Math.Min(previous.Roi.UpperChannel - previous.Roi.LowerChannel + 1,
                        roi.UpperChannel - roi.LowerChannel + 1);
                    if (overlap >= Math.Max(2, 0.25 * narrowerWidth))
                    {
                        var merged = _currentSpectrum.CalculateRoi(Math.Min(previous.Roi.LowerChannel, roi.LowerChannel),
                            Math.Max(previous.Roi.UpperChannel, roi.UpperChannel), _roiBackgroundWidthChannels,
                            snapToValleys: false, backgroundGap: Math.Max(previous.Roi.BackgroundGapChannels, roi.BackgroundGapChannels));
                        previous.Lines.Add(item);
                        groups[^1] = (merged, previous.Lines);
                        continue;
                    }
                }
                groups.Add((roi, new List<ExpectedEmissionLineItem> { item }));
            }

            foreach (var group in groups)
            {
                var roi = group.Roi;
                roi.LibraryLineEnergies = group.Lines.Select(l => l.EnergyKeV).ToArray();
                _currentSpectrum?.UpdatePeakDetection(roi);
                _currentSpectrum?.EvaluateRoiFepe(roi);
                roi.Label = roi.IsGroupedLibraryRegion
                    ? $"{string.Join(", ", group.Lines.Select(l => l.NuclideName).Distinct())} ({group.Lines.Count} library lines)"
                    : DetermineRoiLabel(roi);
                _rois.Add(roi);
            }

            var sortedRois = _rois.OrderBy(r => r.LowerEnergyKeV).ToList();
            _rois.Clear();
            int id = 1;
            foreach (var r in sortedRois)
            {
                r.Id = id;
                r.ColorHex = palette[(id - 1) % palette.Length];
                _rois.Add(r);
                id++;
            }

            OnPropertyChanged(nameof(HasRois));
            UpdateExpectedLinesMatchingRois();
            SpectrumDisplayOptionsChanged?.Invoke();
        }

        public string GenerateExpectedLinesReportCsv()
        {
            if (_expectedEmissionLines.Count == 0) return string.Empty;

            var sb = new StringBuilder();
            sb.AppendLine("# GammaSandbox MCA Expected Emission Lines & Spectrometry Tally");
            sb.AppendLine($"# Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"# Source: {_currentSpectrum?.Nuclide?.DisplayName ?? _currentSpectrum?.Metadata.Source ?? SelectedNuclide.DisplayName}");
            sb.AppendLine($"# Physics: {_currentSpectrum?.Metadata.Physics?.Summary ?? "Unknown (legacy spectrum)"}");
            sb.AppendLine($"# Detector: {_currentSpectrum?.Metadata.Detector ?? (_selectedPresetIndex >= 0 && _selectedPresetIndex < Presets.Count ? Presets[_selectedPresetIndex].Name : "Detector")}");
            sb.AppendLine($"# Total Decays / MC Events: {_currentSpectrum?.TotalSimulatedHistories ?? 0:N0}");
            sb.AppendLine($"# Acquisition Live Time: {_currentSpectrum?.LiveTimeSeconds ?? 0.0:F1} s");
            sb.AppendLine("# Efficiency uncertainty: " + EfficiencyAssessment.UncertaintyNote);
            sb.AppendLine("# Apparent efficiencies are not interference-corrected FEPE values.");
            sb.AppendLine("# ====================================================================");
            sb.AppendLine("ID,Nuclide,Energy_keV,Label,Type,Yield_Pct,EmittedPhotons,MatchingROI,NetCounts,NetUncertainty_1Sigma,FEPE_Pct,FEPEUncertainty_Pct," + EfficiencyCsvColumns);

            foreach (var line in _expectedEmissionLines)
            {
                string roiStr = line.MatchingRoi != null ? CsvField(FormattableString.Invariant($"ROI #{line.MatchingRoi.Id} ({line.MatchingRoi.LowerEnergyKeV:F1}-{line.MatchingRoi.UpperEnergyKeV:F1} keV)")) : "\"—\"";
                string netStr = CsvNumber(line.DetectedNetCounts, "F1");
                string netUncStr = CsvNumber(line.DetectedNetCountsUncertainty, "F1");
                string fepeStr = CsvNumber(line.FepePercent);
                string fepeUncStr = CsvNumber(line.FepeUncertainty);

                sb.AppendLine(FormattableString.Invariant($"{line.Id},{CsvField(line.NuclideName)},{line.EnergyKeV:F2},{CsvField(line.Label)},{CsvField(line.TransitionType)},{line.YieldPercent:F2},{line.EmittedPhotons:F0},{roiStr},{netStr},{netUncStr},{fepeStr},{fepeUncStr},") +
                    EfficiencyCsvFields(line.Efficiency, line.MatchingRoi?.NetCounts ?? 0,
                        line.MatchingRoi?.NetCountsUncertainty ?? 0, line.MatchingRoi?.IsManual ?? false));
            }

            return sb.ToString();
        }

        private void OnWarmupStatusChanged(EngineWarmupStatus status)
        {
            void Apply()
            {
                if (status.State == EngineWarmupState.Failed)
                    AppendLog($"[EngineWarmup] Failed: {status.Error}");
                if (_warmupFeedbackSuppressed) return;

                IsEngineWarmingUp = status.State == EngineWarmupState.Warming;
                StatusText = status.State switch
                {
                    EngineWarmupState.Warming => "Warming up Geant4 engine & physics tables in the background... You can start a simulation at any time.",
                    EngineWarmupState.Ready => "Engine warm-up completed. Ready to simulate.",
                    EngineWarmupState.Cancelled => "Engine warm-up cancelled. Ready to simulate.",
                    _ => "Engine warm-up failed. You can still try a simulation; see Worker Logs."
                };
            }
            if (Dispatcher.UIThread.CheckAccess()) Apply();
            else Dispatcher.UIThread.Post(Apply);
        }

        private void OnEngineInitializationChanged(bool initializing)
        {
            void Apply()
            {
                if (!IsSimulationBusy || (IsContinuousAcquiring && !IsContinuousInitializing)) return;
                IsEngineInitializing = initializing;
                if (initializing) StatusText = EngineInitializationStatus;
            }
            if (Dispatcher.UIThread.CheckAccess()) Apply();
            else Dispatcher.UIThread.Post(Apply);
        }

        private void OnProgressChanged(double percent, double elapsedSec)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!IsSimulationBusy || _cts?.IsCancellationRequested == true ||
                    _continuousCts?.IsCancellationRequested == true || _trajectoryCts?.IsCancellationRequested == true) return;
                IsEngineInitializing = false;
                ProgressValue = IsRunning && _activeChunkHistories > 0
                    ? 100.0 * (_completedRequestHistories + _activeChunkHistories * percent / 100.0) / Math.Max(1, _requestedRunHistories)
                    : percent;
                if (IsContinuousInitializing)
                {
                    StatusText = $"Initializing baseline: {percent:F0}% ({elapsedSec:F1}s elapsed, {Threads} threads)";
                }
                else
                {
                    StatusText = $"Simulating: {ProgressValue:F1}% ({elapsedSec:F2}s elapsed in current chunk, {Threads} threads)";
                }
            });
        }

        private void OnLogReceived(string line)
        {
            _pendingLogLines.Enqueue(line);
            ScheduleLogUpdate();
        }

        private readonly ConcurrentQueue<string> _pendingLogLines = new();
        private int _logUpdatePending;
        private void ScheduleLogUpdate()
        {
            if (Interlocked.Exchange(ref _logUpdatePending, 1) != 0) return;
            Dispatcher.UIThread.Post(() =>
            {
                var text = new StringBuilder();
                for (int i = 0; i < 200 && _pendingLogLines.TryDequeue(out var line); i++)
                    text.AppendLine(line);
                AppendLog(text.ToString().TrimEnd('\r', '\n'));
                Interlocked.Exchange(ref _logUpdatePending, 0);
                if (!_pendingLogLines.IsEmpty) ScheduleLogUpdate();
            }, DispatcherPriority.Background);
        }

        private void AppendLog(string line)
        {
            if (LogOutput.Length > 20000)
            {
                LogOutput = LogOutput.Substring(LogOutput.Length - 15000);
            }
            LogOutput += line + Environment.NewLine;
        }

        protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        {
            if (!CanEditParameters && IsAcquisitionSetting(propertyName) && !(propertyName == nameof(TotalEvents) && _updatingBatchIncrement)) return false;
            if (System.Collections.Generic.EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            MarkDetectorEdited(propertyName);
            OnPropertyChanged(propertyName);
            return true;
        }

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
