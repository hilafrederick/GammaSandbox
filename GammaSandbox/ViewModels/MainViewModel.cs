using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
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
    public class MainViewModel : INotifyPropertyChanged
    {
        private readonly Geant4SimulationService _simulationService;
        private CancellationTokenSource? _cts;

        private readonly int _maxProcessors = Environment.ProcessorCount;
        private int _threads;
        private long _totalEvents = 100_000;
        private int _channels = 2048;
        private double _maxEnergyKeV = 3000.0;
        private long _seed = 12345;

        // Radionuclide Library & Activity Modeling
        private int _selectedNuclideIndex = 1; // Default: Co-60
        private double _activityKBq = 37.0;    // 37 kBq = 1.0 uCi
        private double _coolingTimeMinutes = 0.0;
        private double _liveTimeSeconds = 60.0;
        private double _standoffDistanceMm = 10.0;
        private double _sourceDiskRadiusMm = 2.5;
        private bool _scaleToPhysicalCounts = false;

        // Continuous Real-Time Simulation Mode
        private bool _isContinuousAcquiring = false;
        private CancellationTokenSource? _continuousCts = null;
        private long[]? _continuousMasterRawCounts = null;
        private long _continuousTotalEvents = 0;
        private long _continuousScoredEvents = 0;
        private double _continuousSimWallSeconds = 0.0;
        private double _continuousElapsedLiveTimeSeconds = 0.0;
        private readonly object _continuousBufferLock = new object();
        private double[]? _pendingBufferRaw = null;
        private double[]? _pendingBufferSmeared = null;
        private double[]? _streamedRawCounts = null;
        private double[]? _streamedSmearedCounts = null;
        private double _pendingEvents = 0;
        private double _pendingScoredEvents = 0;
        private double _pendingLiveTimeSeconds = 0;
        private double _streamedEvents = 0;
        private double _streamedScoredEvents = 0;
        private double _streamedLiveTimeSeconds = 0;
        private DispatcherTimer? _continuousPlaybackTimer = null;

        // Detector Preset & Topologies
        private int _selectedPresetIndex = 0;
        private string _topology = "solid_cylinder";
        private string _detectorMaterial = "G4_SODIUM_IODIDE";
        private double _detectorDensityGcm3 = 3.67;
        private double _detectorRadiusMm = 38.1;
        private double _detectorLengthMm = 76.2;
        private double _reflectorThicknessMm = 0.5;
        private double _casingThicknessMm = 0.8;

        // Well-Type Counter Dimensions
        private double _wellRadiusMm = 8.5;
        private double _wellDepthMm = 39.0;
        private double _wellLinerThicknessMm = 0.5;

        // Closed-End Coaxial HPGe Dimensions
        private double _coaxialCoreRadiusMm = 5.0;
        private double _coaxialCoreDepthMm = 50.0;
        private double _coaxialOuterDeadLayerMm = 0.7;
        private double _coaxialInnerDeadLayerMm = 0.3;

        // Source Placement
        private bool _sourceInWell = false;

        // Volumetric Container & Matrix Modeling
        private int _selectedContainerPresetIndex = 0;
        private string _sourceGeometry = "point_disk";
        private string _matrixMaterial = "G4_WATER";
        private double _matrixDensityGcm3 = 1.0;
        private double _matrixFillHeightMm = 40.0;
        private double _containerWallMm = 1.0;
        private double _vialOuterRadiusMm = 12.0;
        private double _vialHeightMm = 50.0;
        private double _marinelliOuterRadiusMm = 65.0;
        private double _marinelliTotalHeightMm = 100.0;
        private double _marinelliWellDepthMm = 65.0;
        private double _marinelliAnnularGapMm = 2.0;
        
        // Empirical resolution coefficients: FWHM(E_MeV) = a + b * sqrt(max(0, E + c * E^2))
        private double _coeffA = 0.0;
        private double _coeffB = 0.05599;
        private double _coeffC = 0.289452;

        private bool _isRunning;
        private double _progressValue;
        private string _statusText = "Ready to simulate";
        private string _summaryText = "No simulation run yet. Click 'Run Simulation' to execute.";
        private string _logOutput = string.Empty;

        private McaSpectrum? _currentSpectrum;
        private bool _showRawOverlay = true;
        private bool _isLogScale = false;

        // Quantitative MCA ROI Spectrometry & Peak Fitting
        private readonly ObservableCollection<RoiRecord> _rois = new();
        private RoiRecord? _selectedRoi;
        private double _roiStartEnergyKeV = 600.0;
        private double _roiEndEnergyKeV = 720.0;
        private int _roiBackgroundWidthChannels = 3;

        // 3D Particle Trajectory Visualization
        private bool _recordTrajectories = true;
        private int _maxRecordedTrajectories = 25;
        private readonly ObservableCollection<EventTrajectory> _trajectories = new();
        private EventTrajectory? _selectedTrajectoryEvent;
        private bool _showAllTrajectories = true;
        private bool _filterInteractingOnly = false;
        private string _trajectorySummaryText = "Run a simulation to generate and display 3D particle trajectories.";
        private List<EventTrajectory> _rawTrajectories = new();

        public event PropertyChangedEventHandler? PropertyChanged;
        public event Action<McaSpectrum>? SpectrumUpdated;
        public event Action? SpectrumDisplayOptionsChanged;
        public event Action? GeometryChanged;
        public event Action? TrajectoriesChanged;
        public event Action<RoiRecord?>? RoiSelected;

        public IReadOnlyList<NuclideDefinition> Nuclides => RadionuclideLibrary.All;

        public static readonly List<DetectorPreset> Presets = new()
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
                Well = new WellConfig
                {
                    RadiusMm = 8.5,
                    DepthMm = 39.0,
                    LinerThicknessMm = 0.5
                },
                CoeffA = 0.0,
                CoeffB = 0.05599,
                CoeffC = 0.289452
            },
            new DetectorPreset
            {
                Name = "Closed-End Coaxial HPGe",
                Topology = "coaxial",
                Material = "G4_Ge",
                DensityGcm3 = 5.323,
                RadiusMm = 30.0,
                LengthMm = 60.0,
                ReflectorThicknessMm = 0.0,
                CasingThicknessMm = 0.8,
                Coaxial = new CoaxialConfig
                {
                    CoreRadiusMm = 5.0,
                    CoreDepthMm = 50.0,
                    OuterDeadLayerMm = 0.7,
                    InnerDeadLayerMm = 0.3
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
                CoeffA = 3.29456e-7,
                CoeffB = 0.00245,
                CoeffC = 699.73183
            },
            new DetectorPreset
            {
                Name = "Custom Detector...",
                Topology = "solid_cylinder",
                Material = "G4_SODIUM_IODIDE",
                DensityGcm3 = 3.67,
                RadiusMm = 38.1,
                LengthMm = 76.2,
                ReflectorThicknessMm = 0.5,
                CasingThicknessMm = 0.8,
                CoeffA = 0.0,
                CoeffB = 0.05599,
                CoeffC = 0.289452
            }
        };

        public MainViewModel()
        {
            _threads = Math.Max(1, (int)Math.Floor(_maxProcessors * 0.80));
            _simulationService = new Geant4SimulationService();
            _simulationService.ProgressChanged += OnProgressChanged;
            _simulationService.LogReceived += OnLogReceived;

            ApplyPreset(0);
            ApplyContainerPreset(0);
            SeedRoisForNuclide(SelectedNuclide);
        }

        public int MaxProcessors => _maxProcessors;

        public int Threads
        {
            get => _threads;
            set
            {
                if (SetField(ref _threads, value))
                {
                    OnPropertyChanged(nameof(ThreadLoadText));
                }
            }
        }

        public string ThreadLoadText
        {
            get
            {
                int pct = (int)Math.Round((double)_threads / _maxProcessors * 100.0);
                return $"Threads: {_threads} / {_maxProcessors} ({pct}% load)";
            }
        }

        public int SelectedPresetIndex
        {
            get => _selectedPresetIndex;
            set
            {
                if (SetField(ref _selectedPresetIndex, value))
                {
                    ApplyPreset(value);
                    OnPropertyChanged(nameof(IsCustomPreset));
                }
            }
        }

        public bool IsCustomPreset => _selectedPresetIndex == Presets.Count - 1;

        public string Topology
        {
            get => _topology;
            set
            {
                if (SetField(ref _topology, value))
                {
                    OnPropertyChanged(nameof(TopologyIndex));
                    OnPropertyChanged(nameof(IsSolidCylinder));
                    OnPropertyChanged(nameof(IsWellType));
                    OnPropertyChanged(nameof(IsCoaxial));
                    GeometryChanged?.Invoke();
                }
            }
        }

        public int TopologyIndex
        {
            get => _topology switch
            {
                "well_type" => 1,
                "coaxial" => 2,
                _ => 0
            };
            set
            {
                string newTopo = value switch
                {
                    1 => "well_type",
                    2 => "coaxial",
                    _ => "solid_cylinder"
                };
                Topology = newTopo;
            }
        }

        public bool IsSolidCylinder => _topology == "solid_cylinder";
        public bool IsWellType => _topology == "well_type";
        public bool IsCoaxial => _topology == "coaxial";

        public double WellRadiusMm
        {
            get => _wellRadiusMm;
            set
            {
                if (SetField(ref _wellRadiusMm, value))
                    GeometryChanged?.Invoke();
            }
        }

        public double WellDepthMm
        {
            get => _wellDepthMm;
            set
            {
                if (SetField(ref _wellDepthMm, value))
                    GeometryChanged?.Invoke();
            }
        }

        public double WellLinerThicknessMm
        {
            get => _wellLinerThicknessMm;
            set
            {
                if (SetField(ref _wellLinerThicknessMm, value))
                    GeometryChanged?.Invoke();
            }
        }

        public double CoaxialCoreRadiusMm
        {
            get => _coaxialCoreRadiusMm;
            set
            {
                if (SetField(ref _coaxialCoreRadiusMm, value))
                    GeometryChanged?.Invoke();
            }
        }

        public double CoaxialCoreDepthMm
        {
            get => _coaxialCoreDepthMm;
            set
            {
                if (SetField(ref _coaxialCoreDepthMm, value))
                    GeometryChanged?.Invoke();
            }
        }

        public double CoaxialOuterDeadLayerMm
        {
            get => _coaxialOuterDeadLayerMm;
            set
            {
                if (SetField(ref _coaxialOuterDeadLayerMm, value))
                    GeometryChanged?.Invoke();
            }
        }

        public double CoaxialInnerDeadLayerMm
        {
            get => _coaxialInnerDeadLayerMm;
            set
            {
                if (SetField(ref _coaxialInnerDeadLayerMm, value))
                    GeometryChanged?.Invoke();
            }
        }

        public bool SourceInWell
        {
            get => _sourceInWell;
            set
            {
                if (SetField(ref _sourceInWell, value))
                    GeometryChanged?.Invoke();
            }
        }

        public string DetectorMaterial
        {
            get => _detectorMaterial;
            set
            {
                if (SetField(ref _detectorMaterial, value))
                    GeometryChanged?.Invoke();
            }
        }

        public double DetectorDensityGcm3
        {
            get => _detectorDensityGcm3;
            set
            {
                if (SetField(ref _detectorDensityGcm3, value))
                    GeometryChanged?.Invoke();
            }
        }

        public double DetectorRadiusMm
        {
            get => _detectorRadiusMm;
            set
            {
                if (SetField(ref _detectorRadiusMm, value))
                    GeometryChanged?.Invoke();
            }
        }

        public double DetectorLengthMm
        {
            get => _detectorLengthMm;
            set
            {
                if (SetField(ref _detectorLengthMm, value))
                    GeometryChanged?.Invoke();
            }
        }

        public double ReflectorThicknessMm
        {
            get => _reflectorThicknessMm;
            set
            {
                if (SetField(ref _reflectorThicknessMm, value))
                    GeometryChanged?.Invoke();
            }
        }

        public double CasingThicknessMm
        {
            get => _casingThicknessMm;
            set
            {
                if (SetField(ref _casingThicknessMm, value))
                    GeometryChanged?.Invoke();
            }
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

        private void OnResolutionCoefficientsChanged()
        {
            OnPropertyChanged(nameof(FwhmKeV662));
            OnPropertyChanged(nameof(ResolutionPct662));
            OnPropertyChanged(nameof(ResolutionReadoutText));
            OnPropertyChanged(nameof(ResolutionFormulaText));

            // Real-time re-convolution on existing spectrum without Geant4
            if (_currentSpectrum != null)
            {
                _currentSpectrum.ApplyResolutionBroadening(_coeffA, _coeffB, _coeffC);
                RefreshRois();
                SpectrumDisplayOptionsChanged?.Invoke();
            }
        }

        private void ApplyPreset(int index)
        {
            if (index < 0 || index >= Presets.Count) return;
            var p = Presets[index];
            if (index != Presets.Count - 1) // Not custom
            {
                Topology = p.Topology;
                DetectorMaterial = p.Material;
                DetectorDensityGcm3 = p.DensityGcm3;
                DetectorRadiusMm = p.RadiusMm;
                DetectorLengthMm = p.LengthMm;
                ReflectorThicknessMm = p.ReflectorThicknessMm;
                CasingThicknessMm = p.CasingThicknessMm;

                if (p.Topology == "well_type")
                {
                    WellRadiusMm = p.Well.RadiusMm;
                    WellDepthMm = p.Well.DepthMm;
                    WellLinerThicknessMm = p.Well.LinerThicknessMm;
                    SourceInWell = true;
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
                }

                _coeffA = p.CoeffA;
                _coeffB = p.CoeffB;
                _coeffC = p.CoeffC;
                OnPropertyChanged(nameof(CoeffA));
                OnPropertyChanged(nameof(CoeffB));
                OnPropertyChanged(nameof(CoeffC));
                OnResolutionCoefficientsChanged();
                GeometryChanged?.Invoke();
            }
        }

        // Volumetric Container & Matrix Properties
        public IReadOnlyList<ContainerPreset> ContainerPresets => ContainerPresetLibrary.Presets;

        public int SelectedContainerPresetIndex
        {
            get => _selectedContainerPresetIndex;
            set
            {
                if (SetField(ref _selectedContainerPresetIndex, value))
                {
                    ApplyContainerPreset(value);
                    OnPropertyChanged(nameof(IsCustomContainerPreset));
                }
            }
        }

        public bool IsCustomContainerPreset => _selectedContainerPresetIndex == ContainerPresets.Count - 1;

        public string SourceGeometry
        {
            get => _sourceGeometry;
            set
            {
                if (SetField(ref _sourceGeometry, value))
                {
                    OnPropertyChanged(nameof(ContainerGeometryIndex));
                    OnPropertyChanged(nameof(IsPointDisk));
                    OnPropertyChanged(nameof(IsVial));
                    OnPropertyChanged(nameof(IsMarinelli));
                    OnPropertyChanged(nameof(SampleVolumeMl));
                    OnPropertyChanged(nameof(SampleMassGrams));
                    OnPropertyChanged(nameof(ContainerInfoText));
                    GeometryChanged?.Invoke();
                }
            }
        }

        public int ContainerGeometryIndex
        {
            get => _sourceGeometry switch
            {
                "cylinder_vial" => 1,
                "marinelli" => 2,
                _ => 0
            };
            set
            {
                SourceGeometry = value switch
                {
                    1 => "cylinder_vial",
                    2 => "marinelli",
                    _ => "point_disk"
                };
            }
        }

        public bool IsPointDisk => _sourceGeometry == "point_disk";
        public bool IsVial => _sourceGeometry == "cylinder_vial";
        public bool IsMarinelli => _sourceGeometry == "marinelli";

        public string MatrixMaterial
        {
            get => _matrixMaterial;
            set
            {
                if (SetField(ref _matrixMaterial, value))
                {
                    OnPropertyChanged(nameof(ContainerInfoText));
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
                    OnPropertyChanged(nameof(SampleVolumeMl));
                    OnPropertyChanged(nameof(SampleMassGrams));
                    OnPropertyChanged(nameof(ContainerInfoText));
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
                    return "Point / Thin Disk check source (negligible self-absorption)";
                }
                string matName = _matrixMaterial switch
                {
                    "G4_WATER" => "Water",
                    "G4_SILICON_DIOXIDE" => "Soil / Sediment (SiO₂)",
                    "G4_AIR" => "Air",
                    _ => _matrixMaterial
                };
                return $"Volumetric Matrix: {matName} (ρ={_matrixDensityGcm3:F2} g/cm³)\n" +
                       $"Sample Fill: {_matrixFillHeightMm:F1} mm • Volume: {SampleVolumeMl:F1} mL • Mass: {SampleMassGrams:F1} g";
            }
        }

        public void ApplyContainerPreset(int index)
        {
            if (index < 0 || index >= ContainerPresets.Count) return;
            var cp = ContainerPresets[index];
            if (index != ContainerPresets.Count - 1) // Not custom
            {
                _sourceGeometry = cp.Geometry;
                _matrixMaterial = cp.MatrixMaterial;
                _matrixDensityGcm3 = cp.MatrixDensityGcm3;
                _matrixFillHeightMm = cp.MatrixFillHeightMm;
                _containerWallMm = cp.ContainerWallMm;
                _vialOuterRadiusMm = cp.VialOuterRadiusMm;
                _vialHeightMm = cp.VialHeightMm;
                _marinelliOuterRadiusMm = cp.MarinelliOuterRadiusMm;
                _marinelliTotalHeightMm = cp.MarinelliTotalHeightMm;
                _marinelliWellDepthMm = cp.MarinelliWellDepthMm;
                _marinelliAnnularGapMm = cp.MarinelliAnnularGapMm;

                OnPropertyChanged(nameof(SourceGeometry));
                OnPropertyChanged(nameof(ContainerGeometryIndex));
                OnPropertyChanged(nameof(IsPointDisk));
                OnPropertyChanged(nameof(IsVial));
                OnPropertyChanged(nameof(IsMarinelli));
                OnPropertyChanged(nameof(MatrixMaterial));
                OnPropertyChanged(nameof(MatrixDensityGcm3));
                OnPropertyChanged(nameof(MatrixFillHeightMm));
                OnPropertyChanged(nameof(ContainerWallMm));
                OnPropertyChanged(nameof(VialOuterRadiusMm));
                OnPropertyChanged(nameof(VialHeightMm));
                OnPropertyChanged(nameof(MarinelliOuterRadiusMm));
                OnPropertyChanged(nameof(MarinelliTotalHeightMm));
                OnPropertyChanged(nameof(MarinelliWellDepthMm));
                OnPropertyChanged(nameof(MarinelliAnnularGapMm));
                OnPropertyChanged(nameof(SampleVolumeMl));
                OnPropertyChanged(nameof(SampleMassGrams));
                OnPropertyChanged(nameof(ContainerInfoText));
                GeometryChanged?.Invoke();
            }
        }

        // Radionuclide Library Properties
        public int SelectedNuclideIndex
        {
            get => _selectedNuclideIndex;
            set
            {
                if (SetField(ref _selectedNuclideIndex, value))
                {
                    var nuclide = SelectedNuclide;
                    MaxEnergyKeV = nuclide.DefaultMaxEnergyKeV;
                    NotifyCalculatedActivityProperties();
                    SeedRoisForNuclide(nuclide);
                }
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
        }

        public string NuclideInfoText
        {
            get
            {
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
                    NotifyCalculatedActivityProperties();
                }
            }
        }

        public double CoolingTimeMinutes
        {
            get => _coolingTimeMinutes;
            set
            {
                if (SetField(ref _coolingTimeMinutes, value))
                {
                    NotifyCalculatedActivityProperties();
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
                    GeometryChanged?.Invoke();
                }
            }
        }

        public bool ScaleToPhysicalCounts
        {
            get => _scaleToPhysicalCounts;
            set
            {
                if (SetField(ref _scaleToPhysicalCounts, value))
                {
                    RefreshRois();
                    SpectrumDisplayOptionsChanged?.Invoke();
                }
            }
        }

        // Calculated Activity & Timing Metrics
        public string CurrentActivityText
        {
            get
            {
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
            OnPropertyChanged(nameof(CurrentActivityText));
            OnPropertyChanged(nameof(ExpectedDecaysText));
            OnPropertyChanged(nameof(PhysicalCountsMetricText));
            OnPropertyChanged(nameof(CpsRateMetricText));
            OnPropertyChanged(nameof(DetectorEfficiencyMetricText));
        }

        public long TotalEvents
        {
            get => _totalEvents;
            set => SetField(ref _totalEvents, value);
        }

        public int Channels
        {
            get => _channels;
            set => SetField(ref _channels, value);
        }

        public double MaxEnergyKeV
        {
            get => _maxEnergyKeV;
            set => SetField(ref _maxEnergyKeV, value);
        }

        public long Seed
        {
            get => _seed;
            set => SetField(ref _seed, value);
        }

        public bool IsRunning
        {
            get => _isRunning;
            set
            {
                if (SetField(ref _isRunning, value))
                {
                    OnPropertyChanged(nameof(CanRun));
                    OnPropertyChanged(nameof(CanEditParameters));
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
                    OnPropertyChanged(nameof(CanRun));
                    OnPropertyChanged(nameof(CanEditParameters));
                    OnPropertyChanged(nameof(ContinuousButtonText));
                }
            }
        }

        public bool CanRun => !IsRunning && !IsContinuousAcquiring;
        public bool CanEditParameters => !IsRunning && !IsContinuousAcquiring;
        public string ContinuousButtonText => IsContinuousAcquiring ? "⏹  Stop Continuous Acquisition" : "▶▶  Continuous Acquisition Mode";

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
                    OnPropertyChanged(nameof(HasSpectrum));
                    NotifyCalculatedActivityProperties();
                }
            }
        }

        public bool HasSpectrum => _currentSpectrum != null;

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

        public bool IsLogScale
        {
            get => _isLogScale;
            set
            {
                if (SetField(ref _isLogScale, value))
                {
                    SpectrumDisplayOptionsChanged?.Invoke();
                }
            }
        }

        // Quantitative ROI Properties
        public ObservableCollection<RoiRecord> Rois => _rois;
        public bool HasRois => _rois.Count > 0;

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
            set => SetField(ref _roiBackgroundWidthChannels, value);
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
            get => _showAllTrajectories;
            set
            {
                if (SetField(ref _showAllTrajectories, value))
                {
                    TrajectoriesChanged?.Invoke();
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

        public bool HasTrajectories => _trajectories.Count > 0;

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

        private void UpdateTrajectoryDisplayList()
        {
            _trajectories.Clear();
            var list = _filterInteractingOnly 
                ? _rawTrajectories.Where(t => t.TotalEdepKeV > 0).ToList()
                : _rawTrajectories;

            foreach (var t in list)
            {
                _trajectories.Add(t);
            }

            if (_selectedTrajectoryEvent != null && !_trajectories.Contains(_selectedTrajectoryEvent))
            {
                SelectedTrajectoryEvent = null;
                ShowAllTrajectories = true;
            }
        }

        public void SelectPreviousTrajectory()
        {
            if (_trajectories.Count == 0) return;
            if (ShowAllTrajectories || SelectedTrajectoryEvent == null)
            {
                ShowAllTrajectories = false;
                SelectedTrajectoryEvent = _trajectories[^1];
                return;
            }

            int idx = _trajectories.IndexOf(SelectedTrajectoryEvent);
            if (idx > 0)
            {
                SelectedTrajectoryEvent = _trajectories[idx - 1];
            }
            else
            {
                ShowAllTrajectories = true;
                SelectedTrajectoryEvent = null;
            }
        }

        public void SelectNextTrajectory()
        {
            if (_trajectories.Count == 0) return;
            if (ShowAllTrajectories || SelectedTrajectoryEvent == null)
            {
                ShowAllTrajectories = false;
                SelectedTrajectoryEvent = _trajectories[0];
                return;
            }

            int idx = _trajectories.IndexOf(SelectedTrajectoryEvent);
            if (idx >= 0 && idx < _trajectories.Count - 1)
            {
                SelectedTrajectoryEvent = _trajectories[idx + 1];
            }
            else
            {
                ShowAllTrajectories = true;
                SelectedTrajectoryEvent = null;
            }
        }

        public async Task RunSimulationAsync()
        {
            if (IsRunning) return;

            IsRunning = true;
            ProgressValue = 0.0;
            StatusText = "Initializing Geant4 worker...";
            LogOutput = string.Empty;
            _cts = new CancellationTokenSource();

            var nuclide = SelectedNuclide;

            var config = new SimulationConfig
            {
                TotalEvents = TotalEvents,
                Threads = Threads,
                Channels = Channels,
                MaxEnergyKeV = MaxEnergyKeV,
                Source = nuclide.Id,
                Nuclide = nuclide,
                ActivityKBq = ActivityKBq,
                CoolingTimeSeconds = CoolingTimeMinutes * 60.0,
                LiveTimeSeconds = LiveTimeSeconds,
                StandoffDistanceMm = StandoffDistanceMm,
                SourceDiskRadiusMm = SourceDiskRadiusMm,
                Seed = Seed,
                RecordTrajectories = RecordTrajectories,
                MaxRecordedTrajectories = MaxRecordedTrajectories,
                SourceGeometry = SourceGeometry,
                Matrix = new SourceMatrixConfig
                {
                    Material = MatrixMaterial,
                    DensityGcm3 = MatrixDensityGcm3,
                    FillHeightMm = MatrixFillHeightMm,
                    ContainerWallMm = ContainerWallMm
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
                Topology = Topology,
                DetectorMaterial = DetectorMaterial,
                DetectorDensityGcm3 = DetectorDensityGcm3,
                DetectorRadiusMm = DetectorRadiusMm,
                DetectorLengthMm = DetectorLengthMm,
                ReflectorThicknessMm = ReflectorThicknessMm,
                CasingThicknessMm = CasingThicknessMm,
                Well = new WellConfig
                {
                    RadiusMm = WellRadiusMm,
                    DepthMm = WellDepthMm,
                    LinerThicknessMm = WellLinerThicknessMm
                },
                Coaxial = new CoaxialConfig
                {
                    CoreRadiusMm = CoaxialCoreRadiusMm,
                    CoreDepthMm = CoaxialCoreDepthMm,
                    OuterDeadLayerMm = CoaxialOuterDeadLayerMm,
                    InnerDeadLayerMm = CoaxialInnerDeadLayerMm
                },
                SourceInWell = SourceInWell && IsWellType,
                ResolutionCoeffA = CoeffA,
                ResolutionCoeffB = CoeffB,
                ResolutionCoeffC = CoeffC
            };

            try
            {
                var spectrum = await _simulationService.RunSimulationAsync(config, _cts.Token);
                CurrentSpectrum = spectrum;
                PopulateTrajectories(spectrum.Trajectories);
                SeedRoisForNuclide(spectrum.Nuclide ?? SelectedNuclide);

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

                SummaryText = $"✓ Completed {spectrum.Metadata.TotalEvents:N0} events in {spectrum.Metadata.ElapsedSeconds:F2}s " +
                              $"({spectrum.Metadata.Threads} threads)\n" +
                              $"• Source: {nuclide.DisplayName} (d={StandoffDistanceMm:F1} mm)\n" +
                              $"• Container: {containerDesc}\n" +
                              $"• Detector: {spectrum.Metadata.Detector}\n" +
                              $"• Scored Hits: {spectrum.TotalScoredEvents:N0} ({efficiency:F2}% efficiency)\n" +
                              $"• Peak Channel: {maxChannel} (~{peakEnergy:F1} keV, {maxCount:N0} counts)\n" +
                              $"• Physical Activity: {spectrum.CurrentActivityKBq:N2} kBq ({spectrum.ActivityKBq:N2} kBq initial)\n" +
                              $"• Physical Yield: {spectrum.TotalPhysicalCounts:N0} counts ({spectrum.TotalCPS:N1} CPS in {spectrum.LiveTimeSeconds:F0}s)\n" +
                              $"• Scale Factor: {spectrum.ScaleFactor:E3} (Expected Decays: {spectrum.ExpectedDecays:N0})";

                StatusText = $"Completed in {spectrum.Metadata.ElapsedSeconds:F2} seconds!";
                ProgressValue = 100.0;

                Dispatcher.UIThread.Post(() => SpectrumUpdated?.Invoke(spectrum));
            }
            catch (Exception ex)
            {
                StatusText = $"Error: {ex.Message}";
                SummaryText = $"Simulation failed: {ex.Message}";
            }
            finally
            {
                IsRunning = false;
                _cts?.Dispose();
                _cts = null;
            }
        }

        private void OnContinuousPlaybackTick(object? sender, EventArgs e)
        {
            lock (_continuousBufferLock)
            {
                if (_pendingBufferRaw == null || _streamedRawCounts == null) return;
                if (_pendingEvents <= 0 && _continuousTotalEvents == 0) return;

                // 30-60 FPS: 25ms interval = 40 FPS
                // Drain ~12% per frame for smooth organic growth, or flush if stopping / almost empty
                double fraction;
                if (!IsContinuousAcquiring || _pendingEvents < 100)
                {
                    fraction = 1.0;
                }
                else
                {
                    fraction = 0.12;
                }

                double deltaEvents = _pendingEvents * fraction;
                double deltaScored = _pendingScoredEvents * fraction;
                double deltaLiveTime = _pendingLiveTimeSeconds * fraction;

                _pendingEvents -= deltaEvents;
                _pendingScoredEvents -= deltaScored;
                _pendingLiveTimeSeconds -= deltaLiveTime;

                _streamedEvents += deltaEvents;
                _streamedScoredEvents += deltaScored;
                _streamedLiveTimeSeconds += deltaLiveTime;

                int chCount = _pendingBufferRaw.Length;
                for (int i = 0; i < chCount; i++)
                {
                    double rDelta = _pendingBufferRaw[i] * fraction;
                    _pendingBufferRaw[i] -= rDelta;
                    _streamedRawCounts[i] += rDelta;

                    if (_pendingBufferSmeared != null && _streamedSmearedCounts != null && i < _pendingBufferSmeared.Length)
                    {
                        double sDelta = _pendingBufferSmeared[i] * fraction;
                        _pendingBufferSmeared[i] -= sDelta;
                        _streamedSmearedCounts[i] += sDelta;
                    }
                }

                UpdateContinuousLiveSpectrum();
            }
        }

        private void UpdateContinuousLiveSpectrum()
        {
            var nuclide = SelectedNuclide;
            double coolingSeconds = CoolingTimeMinutes * 60.0;

            long currentEvents = (long)Math.Round(_streamedEvents);
            long currentScored = (long)Math.Round(_streamedScoredEvents);
            double currentLiveTime = _streamedLiveTimeSeconds;

            int chCount = _streamedRawCounts != null ? _streamedRawCounts.Length : Channels;
            long[] rawCounts = new long[chCount];
            long[] smearedCounts = new long[chCount];
            double[] fracRaw = new double[chCount];
            double[] fracSmeared = new double[chCount];

            if (_streamedRawCounts != null)
            {
                for (int i = 0; i < chCount; i++)
                {
                    fracRaw[i] = _streamedRawCounts[i];
                    rawCounts[i] = (long)Math.Round(_streamedRawCounts[i]);
                }
            }

            if (_streamedSmearedCounts != null)
            {
                for (int i = 0; i < chCount; i++)
                {
                    fracSmeared[i] = _streamedSmearedCounts[i];
                    smearedCounts[i] = (long)Math.Round(_streamedSmearedCounts[i]);
                }
            }

            var simMetadata = new SpectrumMetadata
            {
                TotalEvents = Math.Max(1, currentEvents),
                ScoredEvents = currentScored,
                ElapsedSeconds = _continuousSimWallSeconds,
                Threads = Threads,
                Channels = chCount,
                MaxEnergyKeV = MaxEnergyKeV,
                KeVPerChannel = MaxEnergyKeV / chCount,
                Source = nuclide.DisplayName,
                Detector = Topology
            };

            var accumulatedResult = new SimulationResult
            {
                Metadata = simMetadata,
                EdepRaw = rawCounts
            };

            var liveSpectrum = new McaSpectrum(
                accumulatedResult,
                CoeffA,
                CoeffB,
                CoeffC,
                nuclide,
                ActivityKBq,
                coolingSeconds,
                currentLiveTime,
                StandoffDistanceMm)
            {
                SmearedCounts = smearedCounts,
                FractionalRawCounts = fracRaw,
                FractionalSmearedCounts = fracSmeared
            };

            CurrentSpectrum = liveSpectrum;

            StatusText = $"Acquiring... Total Events: {currentEvents:N0} | Live Time: {currentLiveTime:F1} s | CPS: {liveSpectrum.TotalCPS:F1}";
            SummaryText = $"Acquiring live pulses in Continuous Mode...\n" +
                          $"• Total Events: {currentEvents:N0} • Scored Hits: {currentScored:N0} ({liveSpectrum.AbsoluteEfficiencyPct:F2}% eff)\n" +
                          $"• Live Time: {currentLiveTime:F1} s • Count Rate: {liveSpectrum.TotalCPS:F1} CPS\n" +
                          $"• Physical Activity: {liveSpectrum.CurrentActivityKBq:N2} kBq • Yield: {liveSpectrum.TotalPhysicalCounts:N0} cts";

            if (Dispatcher.UIThread.CheckAccess())
            {
                SpectrumUpdated?.Invoke(liveSpectrum);
            }
            else
            {
                Dispatcher.UIThread.Post(() => SpectrumUpdated?.Invoke(liveSpectrum));
            }
        }

        public async Task ToggleContinuousAcquisitionAsync()
        {
            if (IsContinuousAcquiring)
            {
                StatusText = "Stopping continuous acquisition...";
                _continuousCts?.Cancel();
                return;
            }

            if (IsRunning) return;

            IsContinuousAcquiring = true;
            _continuousCts = new CancellationTokenSource();
            var cancelToken = _continuousCts.Token;

            lock (_continuousBufferLock)
            {
                _continuousMasterRawCounts = new long[Channels];
                _pendingBufferRaw = new double[Channels];
                _pendingBufferSmeared = new double[Channels];
                _streamedRawCounts = new double[Channels];
                _streamedSmearedCounts = new double[Channels];
                _pendingEvents = 0;
                _pendingScoredEvents = 0;
                _pendingLiveTimeSeconds = 0;
                _streamedEvents = 0;
                _streamedScoredEvents = 0;
                _streamedLiveTimeSeconds = 0;
                _continuousTotalEvents = 0;
                _continuousScoredEvents = 0;
                _continuousSimWallSeconds = 0.0;
                _continuousElapsedLiveTimeSeconds = 0.0;
            }

            ProgressValue = 0.0;
            StatusText = "Starting Continuous Real-Time Acquisition Mode...";
            LogOutput = string.Empty;
            _rois.Clear();

            Action startTimerAction = () =>
            {
                _continuousPlaybackTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(25) // ~40 FPS (smooth 30-60 FPS playback)
                };
                _continuousPlaybackTimer.Tick += OnContinuousPlaybackTick;
                _continuousPlaybackTimer.Start();
            };

            if (Dispatcher.UIThread.CheckAccess())
            {
                startTimerAction();
            }
            else
            {
                Dispatcher.UIThread.Post(startTimerAction);
            }

            var nuclide = SelectedNuclide;
            const long ChunkEvents = 25_000;
            double activityBq = ActivityKBq * 1000.0;
            double coolingSeconds = CoolingTimeMinutes * 60.0;
            double curActivityBq = NuclideDefinition.CalculateActivityAtTime(activityBq, nuclide.HalfLifeSeconds, coolingSeconds);

            try
            {
                while (!cancelToken.IsCancellationRequested)
                {
                    long chunkSeed = Math.Abs((DateTime.UtcNow.Ticks ^ (_continuousTotalEvents + 1) * 397) % 2_000_000_000L + 1L);

                    var chunkConfig = new SimulationConfig
                    {
                        TotalEvents = ChunkEvents,
                        Threads = Threads,
                        Channels = Channels,
                        MaxEnergyKeV = MaxEnergyKeV,
                        Source = nuclide.Id,
                        Nuclide = nuclide,
                        ActivityKBq = ActivityKBq,
                        CoolingTimeSeconds = coolingSeconds,
                        LiveTimeSeconds = LiveTimeSeconds,
                        StandoffDistanceMm = StandoffDistanceMm,
                        SourceDiskRadiusMm = SourceDiskRadiusMm,
                        Seed = chunkSeed,
                        SourceGeometry = SourceGeometry,
                        Matrix = new SourceMatrixConfig
                        {
                            Material = MatrixMaterial,
                            DensityGcm3 = MatrixDensityGcm3,
                            FillHeightMm = MatrixFillHeightMm,
                            ContainerWallMm = ContainerWallMm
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
                        Topology = Topology,
                        DetectorMaterial = DetectorMaterial,
                        DetectorDensityGcm3 = DetectorDensityGcm3,
                        DetectorRadiusMm = DetectorRadiusMm,
                        DetectorLengthMm = DetectorLengthMm,
                        ReflectorThicknessMm = ReflectorThicknessMm,
                        CasingThicknessMm = CasingThicknessMm,
                        Well = new WellConfig
                        {
                            RadiusMm = WellRadiusMm,
                            DepthMm = WellDepthMm,
                            LinerThicknessMm = WellLinerThicknessMm
                        },
                        Coaxial = new CoaxialConfig
                        {
                            CoreRadiusMm = CoaxialCoreRadiusMm,
                            CoreDepthMm = CoaxialCoreDepthMm,
                            OuterDeadLayerMm = CoaxialOuterDeadLayerMm,
                            InnerDeadLayerMm = CoaxialInnerDeadLayerMm
                        },
                        SourceInWell = SourceInWell && IsWellType,
                        ResolutionCoeffA = CoeffA,
                        ResolutionCoeffB = CoeffB,
                        ResolutionCoeffC = CoeffC
                    };

                    SimulationResult chunkResult;
                    try
                    {
                        var chunkSpectrum = await _simulationService.RunSimulationAsync(chunkConfig, cancelToken);
                        chunkResult = new SimulationResult
                        {
                            Metadata = chunkSpectrum.Metadata,
                            EdepRaw = chunkSpectrum.RawCounts
                        };
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    if (cancelToken.IsCancellationRequested) break;

                    // Convolve resolution on chunk raw counts for streaming buffer
                    var chunkSmeared = McaSpectrum.ConvolveResolution(
                        chunkResult.EdepRaw,
                        chunkResult.Metadata.KeVPerChannel,
                        CoeffA,
                        CoeffB,
                        CoeffC);

                    double chunkLiveTime = curActivityBq > 0.0
                        ? (double)chunkResult.Metadata.TotalEvents / curActivityBq
                        : (double)chunkResult.Metadata.TotalEvents / TotalEvents * LiveTimeSeconds;

                    lock (_continuousBufferLock)
                    {
                        for (int i = 0; i < Channels; i++)
                        {
                            if (i < chunkResult.EdepRaw.Length)
                            {
                                if (_continuousMasterRawCounts != null) _continuousMasterRawCounts[i] += chunkResult.EdepRaw[i];
                                if (_pendingBufferRaw != null) _pendingBufferRaw[i] += chunkResult.EdepRaw[i];
                            }
                            if (_pendingBufferSmeared != null && i < chunkSmeared.Length)
                            {
                                _pendingBufferSmeared[i] += chunkSmeared[i];
                            }
                        }

                        _pendingEvents += chunkResult.Metadata.TotalEvents;
                        _pendingScoredEvents += chunkResult.Metadata.ScoredEvents;
                        _pendingLiveTimeSeconds += chunkLiveTime;

                        _continuousTotalEvents += chunkResult.Metadata.TotalEvents;
                        _continuousScoredEvents += chunkResult.Metadata.ScoredEvents;
                        _continuousSimWallSeconds += chunkResult.Metadata.ElapsedSeconds;
                        _continuousElapsedLiveTimeSeconds += chunkLiveTime;

                        // For headless / IPC test mode or before timer starts ticking,
                        // immediately tick so CurrentSpectrum is available
                        if (CurrentSpectrum == null || _continuousPlaybackTimer == null || !_continuousPlaybackTimer.IsEnabled)
                        {
                            OnContinuousPlaybackTick(null, EventArgs.Empty);
                        }
                    }
                }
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
                IsContinuousAcquiring = false;

                Action stopTimerAction = () =>
                {
                    _continuousPlaybackTimer?.Stop();
                    _continuousPlaybackTimer = null;
                };

                if (Dispatcher.UIThread.CheckAccess())
                {
                    stopTimerAction();
                }
                else
                {
                    Dispatcher.UIThread.Post(stopTimerAction);
                }

                lock (_continuousBufferLock)
                {
                    if (_pendingBufferRaw != null && _streamedRawCounts != null)
                    {
                        for (int i = 0; i < Channels; i++)
                        {
                            _streamedRawCounts[i] += _pendingBufferRaw[i];
                            _pendingBufferRaw[i] = 0;
                            if (_pendingBufferSmeared != null && _streamedSmearedCounts != null && i < _pendingBufferSmeared.Length)
                            {
                                _streamedSmearedCounts[i] += _pendingBufferSmeared[i];
                                _pendingBufferSmeared[i] = 0;
                            }
                        }
                    }

                    _streamedEvents = _continuousTotalEvents;
                    _streamedScoredEvents = _continuousScoredEvents;
                    _streamedLiveTimeSeconds = _continuousElapsedLiveTimeSeconds;
                    _pendingEvents = 0;
                    _pendingScoredEvents = 0;
                    _pendingLiveTimeSeconds = 0;

                    if (_continuousTotalEvents > 0)
                    {
                        UpdateContinuousLiveSpectrum();
                    }
                }

                _continuousCts?.Dispose();
                _continuousCts = null;

                if (CurrentSpectrum != null)
                {
                    SeedRoisForNuclide(nuclide);
                    StatusText = $"Continuous Acquisition Stopped ({_continuousTotalEvents:N0} total events). Ready.";
                    SummaryText = $"✓ Continuous Acquisition Stopped: {_continuousTotalEvents:N0} events ({_continuousScoredEvents:N0} scored hits) " +
                                  $"in {_continuousSimWallSeconds:F2}s simulation time ({_continuousElapsedLiveTimeSeconds:F1}s live time, {CurrentSpectrum.TotalCPS:F1} CPS)\n" +
                                  $"• Source: {nuclide.DisplayName} (d={StandoffDistanceMm:F1} mm)\n" +
                                  $"• Physical Yield: {CurrentSpectrum.TotalPhysicalCounts:N0} counts\n" +
                                  $"• Absolute Efficiency: {CurrentSpectrum.AbsoluteEfficiencyPct:F2}%";
                    ProgressValue = 100.0;
                    if (Dispatcher.UIThread.CheckAccess())
                    {
                        SpectrumUpdated?.Invoke(CurrentSpectrum);
                    }
                    else
                    {
                        Dispatcher.UIThread.Post(() => SpectrumUpdated?.Invoke(CurrentSpectrum));
                    }
                }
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
            sb.AppendLine($"# Acquisition Live Time: {_currentSpectrum.LiveTimeSeconds:F1} s");
            sb.AppendLine($"# Standoff Distance: {_currentSpectrum.StandoffDistanceMm:F1} mm");
            sb.AppendLine($"# Expected Physical Decays: {_currentSpectrum.ExpectedDecays:F0}");
            sb.AppendLine($"# Total Primary MC Events: {_currentSpectrum.Metadata.TotalEvents}");
            sb.AppendLine($"# Scored Detector Hits: {_currentSpectrum.Metadata.ScoredEvents}");
            sb.AppendLine($"# Scale Factor (Decays/Events): {_currentSpectrum.ScaleFactor:E6}");
            sb.AppendLine($"# Total Physical Counts: {_currentSpectrum.TotalPhysicalCounts:F1}");
            sb.AppendLine($"# Count Rate: {_currentSpectrum.TotalCPS:F2} CPS");
            sb.AppendLine($"# Absolute Detector Efficiency: {_currentSpectrum.AbsoluteEfficiencyPct:F3}%");
            sb.AppendLine($"# Simulation Time: {_currentSpectrum.Metadata.ElapsedSeconds:F3} s");
            sb.AppendLine($"# Worker Threads: {_currentSpectrum.Metadata.Threads}");
            sb.AppendLine($"# Detector: {_currentSpectrum.Metadata.Detector}");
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

            double scale = _currentSpectrum.ScaleFactor;
            double liveTime = Math.Max(0.001, _currentSpectrum.LiveTimeSeconds);

            for (int i = 0; i < _currentSpectrum.Channels; i++)
            {
                double energy = _currentSpectrum.GetChannelEnergy(i);
                long rawSim = i < _currentSpectrum.RawCounts.Length ? _currentSpectrum.RawCounts[i] : 0;
                long smearedSim = i < _currentSpectrum.SmearedCounts.Length ? _currentSpectrum.SmearedCounts[i] : 0;
                double rawPhys = rawSim * scale;
                double smearedPhys = smearedSim * scale;
                double cps = smearedPhys / liveTime;

                sb.AppendLine($"{i},{energy:F3},{rawSim},{smearedSim},{rawPhys:F2},{smearedPhys:F2},{cps:F3}");
            }

            return sb.ToString();
        }

        public void AddManualRoi()
        {
            if (_currentSpectrum == null) return;
            if (_roiStartEnergyKeV >= _roiEndEnergyKeV) return;

            var roi = _currentSpectrum.CalculateRoiByEnergy(_roiStartEnergyKeV, _roiEndEnergyKeV, _roiBackgroundWidthChannels);
            int nextId = _rois.Count > 0 ? _rois.Max(r => r.Id) + 1 : 1;
            roi.Id = nextId;

            string[] palette = { "#38BDF8", "#F59E0B", "#10B981", "#A855F7", "#EC4899", "#06B6D4", "#F97316" };
            roi.ColorHex = palette[(nextId - 1) % palette.Length];

            // Match with known nuclide line if available
            string label = $"ROI {roi.Id} ({roi.CentroidEnergyKeV:F1} keV)";
            var nuclide = _currentSpectrum.Nuclide ?? SelectedNuclide;
            if (nuclide != null)
            {
                double bestDelta = double.MaxValue;
                string? matchedName = null;
                foreach (var cp in nuclide.CharacteristicPeaks)
                {
                    double d = Math.Abs(cp.EnergyKeV - roi.CentroidEnergyKeV);
                    if (d < bestDelta && d <= Math.Max(25.0, roi.FwhmKeV * 1.5))
                    {
                        bestDelta = d;
                        matchedName = $"{nuclide.Name} ({cp.EnergyKeV:F1} keV)";
                    }
                }
                if (matchedName != null)
                {
                    label = matchedName;
                }
                else
                {
                    foreach (var line in nuclide.DiscreteLines)
                    {
                        double d = Math.Abs(line.EnergyKeV - roi.CentroidEnergyKeV);
                        if (d < bestDelta && d <= Math.Max(25.0, roi.FwhmKeV * 1.5))
                        {
                            bestDelta = d;
                            label = $"{nuclide.Name} ({line.EnergyKeV:F1} keV)";
                        }
                    }
                }
            }
            roi.Label = label;

            _rois.Add(roi);
            OnPropertyChanged(nameof(HasRois));
            SpectrumDisplayOptionsChanged?.Invoke();
        }

        public void AutoFindPeaks(double sensitivitySigma = 2.0)
        {
            if (_currentSpectrum == null) return;
            var detected = _currentSpectrum.AutoFindPeaks(sensitivitySigma, useSmeared: true);
            _rois.Clear();
            foreach (var r in detected)
            {
                _rois.Add(r);
            }
            OnPropertyChanged(nameof(HasRois));
            SpectrumDisplayOptionsChanged?.Invoke();
        }

        public void ClearRois()
        {
            _rois.Clear();
            SelectedRoi = null;
            OnPropertyChanged(nameof(HasRois));
            SpectrumDisplayOptionsChanged?.Invoke();
        }

        public void RemoveRoi(RoiRecord? roi)
        {
            if (roi == null) return;
            _rois.Remove(roi);
            if (SelectedRoi == roi) SelectedRoi = null;
            OnPropertyChanged(nameof(HasRois));
            SpectrumDisplayOptionsChanged?.Invoke();
        }

        public void SeedRoisForNuclide(NuclideDefinition? nuclide = null)
        {
            nuclide ??= CurrentSpectrum?.Nuclide ?? SelectedNuclide;
            if (nuclide == null) return;

            nuclide.SynchronizeCollections();
            if (nuclide.TargetLines.Count == 0) return;

            _rois.Clear();
            string[] palette = { "#38BDF8", "#F59E0B", "#10B981", "#A855F7", "#EC4899", "#06B6D4", "#F97316" };

            double coeffA = _currentSpectrum?.CoeffA ?? _coeffA;
            double coeffB = _currentSpectrum?.CoeffB ?? _coeffB;
            double coeffC = _currentSpectrum?.CoeffC ?? _coeffC;
            double maxEnergy = _currentSpectrum?.MaxEnergyKeV ?? MaxEnergyKeV;

            int id = 1;
            foreach (var line in nuclide.TargetLines)
            {
                if (line.EnergyKeV <= 0 || line.EnergyKeV > maxEnergy) continue;

                double fwhm = McaSpectrum.CalculateFwhmKeV(line.EnergyKeV, coeffA, coeffB, coeffC);
                if (fwhm <= 0) fwhm = 0.075 * line.EnergyKeV;

                // ΔE = ±1.25 * FWHM(E_0), E_min = E_0 - ΔE, E_max = E_0 + ΔE
                double deltaE = 1.25 * fwhm;
                double eMin = Math.Max(0.0, line.EnergyKeV - deltaE);
                double eMax = Math.Min(maxEnergy, line.EnergyKeV + deltaE);

                RoiRecord roi;
                if (_currentSpectrum != null)
                {
                    roi = _currentSpectrum.CalculateRoiByEnergy(eMin, eMax, _roiBackgroundWidthChannels);
                }
                else
                {
                    roi = new RoiRecord
                    {
                        LowerEnergyKeV = eMin,
                        UpperEnergyKeV = eMax,
                        CentroidEnergyKeV = line.EnergyKeV,
                        FwhmKeV = fwhm,
                        ResolutionPercent = (fwhm / line.EnergyKeV) * 100.0
                    };
                }

                roi.Id = id;
                roi.Label = !string.IsNullOrEmpty(line.Label) ? line.Label : $"{line.EnergyKeV:F1} keV";
                roi.ColorHex = palette[(id - 1) % palette.Length];
                _rois.Add(roi);
                id++;
            }

            OnPropertyChanged(nameof(HasRois));
            SpectrumDisplayOptionsChanged?.Invoke();
        }

        public void RefreshRois()
        {
            if (_currentSpectrum == null) return;
            if (_rois.Count == 0)
            {
                SeedRoisForNuclide(_currentSpectrum.Nuclide ?? SelectedNuclide);
                return;
            }

            for (int i = 0; i < _rois.Count; i++)
            {
                var old = _rois[i];
                var updated = _currentSpectrum.CalculateRoiByEnergy(old.LowerEnergyKeV, old.UpperEnergyKeV, _roiBackgroundWidthChannels);
                updated.Id = old.Id;
                updated.Label = old.Label;
                updated.ColorHex = old.ColorHex;
                _rois[i] = updated;
            }
            OnPropertyChanged(nameof(HasRois));
        }

        public string GenerateRoiReportCsv()
        {
            if (_currentSpectrum == null || _rois.Count == 0) return string.Empty;

            var sb = new StringBuilder();
            sb.AppendLine("# GammaSandbox MCA Quantitative ROI Spectrometry Report");
            sb.AppendLine($"# Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"# Source: {_currentSpectrum.Nuclide?.DisplayName ?? _currentSpectrum.Metadata.Source}");
            sb.AppendLine($"# Detector: {_currentSpectrum.Metadata.Detector}");
            sb.AppendLine($"# Total Primary MC Events: {_currentSpectrum.Metadata.TotalEvents:N0}");
            sb.AppendLine($"# Scored Detector Hits: {_currentSpectrum.Metadata.ScoredEvents:N0} ({_currentSpectrum.AbsoluteEfficiencyPct:F2}% absolute efficiency)");
            sb.AppendLine($"# Initial Activity (A0): {_currentSpectrum.ActivityKBq:F3} kBq");
            sb.AppendLine($"# Activity at Measurement: {_currentSpectrum.CurrentActivityKBq:F3} kBq");
            sb.AppendLine($"# Acquisition Live Time: {_currentSpectrum.LiveTimeSeconds:F1} s");
            sb.AppendLine($"# Scale Factor: {_currentSpectrum.ScaleFactor:E6}");
            sb.AppendLine($"# Resolution Model: FWHM(E_MeV) = {_currentSpectrum.CoeffA:G4} + {_currentSpectrum.CoeffB:G4}*sqrt(E + {_currentSpectrum.CoeffC:G4}*E^2)");
            sb.AppendLine($"# Calibration: {_currentSpectrum.KeVPerChannel:F6} keV/channel (0 - {_currentSpectrum.MaxEnergyKeV:F1} keV)");
            sb.AppendLine("# Continuum Subtraction: ANSI N42.14 Trapezoidal Linear Step Baseline");
            sb.AppendLine("# ====================================================================");
            sb.AppendLine("ID,Label,LowerEnergy_keV,UpperEnergy_keV,CentroidEnergy_keV,CentroidChannel,FWHM_keV,Resolution_Pct,GrossCounts,BackgroundCounts,NetCounts,NetUncertainty_1Sigma,PhysicalNetCounts,PhysicalNetUncertainty,NetCPS");

            foreach (var roi in _rois)
            {
                sb.AppendLine($"{roi.Id},\"{roi.Label}\",{roi.LowerEnergyKeV:F2},{roi.UpperEnergyKeV:F2},{roi.CentroidEnergyKeV:F2},{roi.CentroidChannel:F2},{roi.FwhmKeV:F2},{roi.ResolutionPercent:F2},{roi.GrossCounts:F0},{roi.BackgroundCounts:F1},{roi.NetCounts:F1},{roi.NetCountsUncertainty:F1},{roi.PhysicalNetCounts:F1},{roi.PhysicalNetUncertainty:F1},{roi.NetCPS:F2}");
            }

            return sb.ToString();
        }

        private void OnProgressChanged(double percent, double elapsedSec)
        {
            Dispatcher.UIThread.Post(() =>
            {
                ProgressValue = percent;
                StatusText = $"Simulating: {percent:F1}% ({elapsedSec:F2}s elapsed)";
            });
        }

        private void OnLogReceived(string line)
        {
            Dispatcher.UIThread.Post(() => AppendLog(line));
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
            if (System.Collections.Generic.EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
