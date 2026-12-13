using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using GammaSandbox.Models;

namespace GammaSandbox.ViewModels
{
    public partial class MainViewModel
    {
        // Custom Materials Collection & Active Selection
        private readonly ObservableCollection<CustomMaterialDefinition> _customMaterials = new();
        public ObservableCollection<CustomMaterialDefinition> CustomMaterials => _customMaterials;

        private DetectorMaterialInfo? CurrentDetectorMaterialInfo
        {
            get
            {
                var custom = CustomMaterials.FirstOrDefault(m => m.Id == DetectorMaterial || m.Name == DetectorMaterial);
                if (custom != null) return new(custom.Id, custom.Name, custom.Category, custom.DensityGcm3, "#6366F1", "#A5B4FC", custom.Category.Contains("Scintillator", StringComparison.OrdinalIgnoreCase));
                return DetectorLibrary.TryGetMaterial(DetectorMaterial, out var builtin) ? builtin : null;
            }
        }

        private CustomMaterialDefinition? _selectedCustomMaterial;
        public CustomMaterialDefinition? SelectedCustomMaterial
        {
            get => _selectedCustomMaterial;
            set
            {
                if (ReferenceEquals(_selectedCustomMaterial, value)) return;
                if (_selectedCustomMaterial != null)
                {
                    _selectedCustomMaterial.PropertyChanged -= OnSelectedCustomMaterialPropertyChanged;
                }
                if (SetField(ref _selectedCustomMaterial, value))
                {
                    if (value != null) _selectedBuiltinMaterial = null;
                    if (_selectedCustomMaterial != null)
                    {
                        _selectedCustomMaterial.PropertyChanged += OnSelectedCustomMaterialPropertyChanged;
                    }
                    OnPropertyChanged(nameof(SelectedCustomMaterialTotalDisplay));
                    OnPropertyChanged(nameof(IsSelectedCustomMaterialNormalized));
                    OnPropertyChanged(nameof(SelectedCustomMaterialBadgeBackground));
                    OnPropertyChanged(nameof(SelectedCustomMaterialBadgeForeground));
                    NotifyMaterialLibrarySelection();
                }
            }
        }

        public string SelectedCustomMaterialTotalDisplay => _selectedCustomMaterial?.TotalFractionDisplay ?? "Total: 0.0%";
        public bool IsSelectedCustomMaterialNormalized => _selectedCustomMaterial?.IsNormalized ?? false;
        public string SelectedCustomMaterialBadgeBackground => IsSelectedCustomMaterialNormalized ? "#065F46" : "#78350F";
        public string SelectedCustomMaterialBadgeForeground => IsSelectedCustomMaterialNormalized ? "#A7F3D0" : "#FDE68A";

        // Environment & Shielding Component Materials
        private string _environmentShieldMaterial = "G4_Pb";
        public string EnvironmentShieldMaterial
        {
            get => _environmentShieldMaterial;
            set
            {
                if (SetField(ref _environmentShieldMaterial, value))
                {
                    OnPropertyChanged(nameof(SelectedShieldMaterialItem));
                    _environmentEdited = true;
                    GeometryChanged?.Invoke();
                }
            }
        }

        private string _environmentTinLinerMaterial = "G4_Sn";
        public string EnvironmentTinLinerMaterial
        {
            get => _environmentTinLinerMaterial;
            set
            {
                if (SetField(ref _environmentTinLinerMaterial, value))
                {
                    OnPropertyChanged(nameof(SelectedTinLinerMaterialItem));
                    _environmentEdited = true;
                    GeometryChanged?.Invoke();
                }
            }
        }

        private string _environmentCopperLinerMaterial = "G4_Cu";
        public string EnvironmentCopperLinerMaterial
        {
            get => _environmentCopperLinerMaterial;
            set
            {
                if (SetField(ref _environmentCopperLinerMaterial, value))
                {
                    OnPropertyChanged(nameof(SelectedCopperLinerMaterialItem));
                    _environmentEdited = true;
                    GeometryChanged?.Invoke();
                }
            }
        }

        private string _environmentTableMaterial = "G4_Al";
        public string EnvironmentTableMaterial
        {
            get => _environmentTableMaterial;
            set
            {
                if (SetField(ref _environmentTableMaterial, value))
                {
                    OnPropertyChanged(nameof(SelectedTableMaterialItem));
                    _environmentEdited = true;
                    GeometryChanged?.Invoke();
                }
            }
        }

        private string _environmentWallMaterial = "G4_CONCRETE";
        public string EnvironmentWallMaterial
        {
            get => _environmentWallMaterial;
            set
            {
                if (SetField(ref _environmentWallMaterial, value))
                {
                    OnPropertyChanged(nameof(SelectedWallMaterialItem));
                    _environmentEdited = true;
                    GeometryChanged?.Invoke();
                }
            }
        }

        // Reference Catalogs
        public IReadOnlyList<ElementItem> PeriodicElements => PeriodicTable.Elements;
        public IReadOnlyList<string> MaterialCategories => CustomMaterialLibrary.Categories;
        public IReadOnlyList<BuiltinMaterialReference> BuiltinMaterials => CustomMaterialLibrary.BuiltinMaterials;

        public void InitializeCustomMaterials()
        {
            if (_customMaterials.Count == 0)
            {
                foreach (var def in CustomMaterialLibrary.CreateDefaultLibrary())
                {
                    _customMaterials.Add(def);
                }
            }

            foreach (var mat in _customMaterials)
            {
                if (!_isWorkingCopy) DetectorLibrary.RegisterCustomMaterial(mat);
            }

            _customMaterials.CollectionChanged += OnCustomMaterialsCollectionChanged;
            _selectedCustomMaterial = _customMaterials.FirstOrDefault();
            if (_selectedCustomMaterial != null)
            {
                _selectedCustomMaterial.PropertyChanged += OnSelectedCustomMaterialPropertyChanged;
            }
        }

        private bool _suppressMaterialCollectionRefresh;
        private int _materialDropdownWritebackSuppressDepth;

        private static readonly (string OptionsProperty, string SelectedProperty)[] MaterialDropdownPropertyPairs =
        {
            (nameof(AvailableDetectorMaterialOptions), nameof(SelectedDetectorMaterialItem)),
            (nameof(AvailableWindowMaterialOptions), nameof(SelectedWindowMaterialItem)),
            (nameof(AvailableOpticalWindowMaterialOptions), nameof(SelectedOpticalWindowMaterialItem)),
            (nameof(AvailableWellLinerMaterialOptions), nameof(SelectedWellLinerMaterialItem)),
            (nameof(AvailableShieldMaterialOptions), nameof(SelectedShieldMaterialItem)),
            (nameof(AvailableTinLinerMaterialOptions), nameof(SelectedTinLinerMaterialItem)),
            (nameof(AvailableCopperLinerMaterialOptions), nameof(SelectedCopperLinerMaterialItem)),
            (nameof(AvailableTableMaterialOptions), nameof(SelectedTableMaterialItem)),
            (nameof(AvailableWallMaterialOptions), nameof(SelectedWallMaterialItem)),
            (nameof(AvailableMatrixMaterialOptions), nameof(SelectedMatrixMaterialItem)),
            (nameof(AvailableContainerWallMaterialOptions), nameof(SelectedContainerWallMaterialItem)),
            (nameof(AvailableEncapsulationBodyMaterialOptions), nameof(SelectedEncapsulationBodyMaterialItem)),
            (nameof(AvailableEncapsulationWindowMaterialOptions), nameof(SelectedEncapsulationWindowMaterialItem)),
            (nameof(AvailableEncapsulationPlugMaterialOptions), nameof(SelectedEncapsulationPlugMaterialItem)),
            (nameof(AvailableEncapsulationBackingMaterialOptions), nameof(SelectedEncapsulationBackingMaterialItem)),
            (nameof(AvailableCustomObjectMaterialOptions), nameof(SelectedCustomObjectMaterialItem)),
        };

        private void OnCustomMaterialsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.NewItems != null)
            {
                foreach (CustomMaterialDefinition mat in e.NewItems)
                {
                    if (!_isWorkingCopy) DetectorLibrary.RegisterCustomMaterial(mat);
                }
            }
            if (_suppressMaterialCollectionRefresh) return;
            RefreshAllMaterialDropdowns();
            RefreshMaterialLibrary();
        }

        private void OnSelectedCustomMaterialPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            OnPropertyChanged(nameof(MaterialCompositionStatus));
            if (e.PropertyName is nameof(CustomMaterialDefinition.Name) or nameof(CustomMaterialDefinition.Id) or nameof(CustomMaterialDefinition.ElementalFormulaText)) RefreshMaterialLibrary();
            if (e.PropertyName == nameof(CustomMaterialDefinition.IsNormalized) ||
                e.PropertyName == nameof(CustomMaterialDefinition.TotalFractionDisplay) ||
                e.PropertyName == nameof(CustomMaterialDefinition.TotalFractionPercent))
            {
                OnPropertyChanged(nameof(SelectedCustomMaterialTotalDisplay));
                OnPropertyChanged(nameof(IsSelectedCustomMaterialNormalized));
                OnPropertyChanged(nameof(SelectedCustomMaterialBadgeBackground));
                OnPropertyChanged(nameof(SelectedCustomMaterialBadgeForeground));
            }
            if (sender is CustomMaterialDefinition custom)
            {
                if (!_isWorkingCopy) DetectorLibrary.RegisterCustomMaterial(custom);
                RefreshAllMaterialDropdowns();
            }
        }

        // Custom Material Actions & Commands
        public void AddCustomMaterial()
        {
            int nextIndex = _customMaterials.Count + 1;
            string id = $"Custom_Material_{nextIndex}";
            while (_customMaterials.Any(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)))
            {
                nextIndex++;
                id = $"Custom_Material_{nextIndex}";
            }

            var newMat = new CustomMaterialDefinition(
                id: id,
                name: $"Custom Material {nextIndex}",
                density: 2.0,
                category: "General",
                elements: new[] { new MaterialElementFraction("Fe", 100.0) }
            );

            _customMaterials.Add(newMat);
            if (!_isWorkingCopy) DetectorLibrary.RegisterCustomMaterial(newMat);
            SelectedCustomMaterial = newMat;
            MaterialSearchText = "";
            RefreshAllMaterialDropdowns();
        }

        public void DuplicateCustomMaterial()
        {
            if (SelectedCustomMaterial == null) return;
            var clone = SelectedCustomMaterial.Clone();
            clone.Id = $"{SelectedCustomMaterial.Id}_copy";
            int suffix = 2;
            while (_customMaterials.Any(m => string.Equals(m.Id, clone.Id, StringComparison.OrdinalIgnoreCase)))
                clone.Id = $"{SelectedCustomMaterial.Id}_copy_{suffix++}";
            clone.Name = $"{SelectedCustomMaterial.Name} (Copy)";
            _customMaterials.Add(clone);
            if (!_isWorkingCopy) DetectorLibrary.RegisterCustomMaterial(clone);
            SelectedCustomMaterial = clone;
            MaterialSearchText = "";
            RefreshAllMaterialDropdowns();
        }

        public void DeleteCustomMaterial()
        {
            if (SelectedCustomMaterial == null) return;
            if (SelectedMaterialLibraryEntry is { } entry && MaterialUses(entry).Any()) return;
            int idx = _customMaterials.IndexOf(SelectedCustomMaterial);
            _customMaterials.Remove(SelectedCustomMaterial);
            if (_customMaterials.Count > 0)
            {
                int next = Math.Clamp(idx, 0, _customMaterials.Count - 1);
                SelectedCustomMaterial = _customMaterials[next];
            }
            else
            {
                SelectedCustomMaterial = null;
            }
            RefreshAllMaterialDropdowns();
        }

        public void AddElementToCustomMaterial()
        {
            if (SelectedCustomMaterial == null) return;
            double currentSum = SelectedCustomMaterial.TotalFractionPercent;
            double remaining = Math.Max(0.0, 100.0 - currentSum);
            double initialPct = remaining > 0.05 ? remaining : 10.0;

            var existingSymbols = SelectedCustomMaterial.Elements.Select(e => e.ElementSymbol).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string[] defaults = { "Fe", "C", "O", "Si", "Al", "Pb", "H", "N", "Cu", "Sn" };
            var candidate = defaults.Concat(PeriodicTable.Elements.Select(e => e.Symbol))
                .FirstOrDefault(symbol => !existingSymbols.Contains(symbol));
            if (candidate == null) return;

            SelectedCustomMaterial.AddElement(new MaterialElementFraction(candidate, initialPct));
            SelectedCustomMaterial.NotifyCalculated();
            OnPropertyChanged(nameof(SelectedCustomMaterialTotalDisplay));
            OnPropertyChanged(nameof(IsSelectedCustomMaterialNormalized));
        }

        public void RemoveElementFromCustomMaterial(MaterialElementFraction? element)
        {
            if (SelectedCustomMaterial == null || element == null) return;
            SelectedCustomMaterial.RemoveElement(element);
            SelectedCustomMaterial.NotifyCalculated();
            OnPropertyChanged(nameof(SelectedCustomMaterialTotalDisplay));
            OnPropertyChanged(nameof(IsSelectedCustomMaterialNormalized));
        }

        public void NormalizeCustomMaterial()
        {
            SelectedCustomMaterial?.AutoNormalize();
            OnPropertyChanged(nameof(SelectedCustomMaterialTotalDisplay));
            OnPropertyChanged(nameof(IsSelectedCustomMaterialNormalized));
        }

        private void ApplySelectedMaterialDropdownChoice(
            MaterialDropdownItem? value,
            Func<string> getter,
            Action<string> setter,
            string itemPropertyName,
            Action<MaterialDropdownItem>? onApplied = null)
        {
            // Ignore transient writebacks from TwoWay ComboBox bindings while ItemsSource/snapshots refresh.
            if (_materialDropdownWritebackSuppressDepth > 0 || value == null || value.IsHeader) return;
            if (!string.Equals(getter(), value.Id, StringComparison.OrdinalIgnoreCase))
            {
                setter(value.Id);
                onApplied?.Invoke(value);
                OnPropertyChanged(itemPropertyName);
            }
        }

        public void RefreshAllMaterialDropdowns()
        {
            _materialDropdownWritebackSuppressDepth++;
            try
            {
                foreach (var (optionsProperty, _) in MaterialDropdownPropertyPairs)
                {
                    OnPropertyChanged(optionsProperty);
                }

                foreach (var (_, selectedProperty) in MaterialDropdownPropertyPairs)
                {
                    OnPropertyChanged(selectedProperty);
                }

                OnPropertyChanged(nameof(HasUnresolvedCustomObjectMaterial));
                OnPropertyChanged(nameof(SelectedCustomObjectUnresolvedMaterialText));
            }
            finally
            {
                _materialDropdownWritebackSuppressDepth--;
            }
        }

        private readonly record struct BuiltinMaterialOption(string Id, string Name, double Density, string? Formula = null);

        private List<MaterialDropdownItem> BuildDropdownOptions(
            IEnumerable<BuiltinMaterialOption> builtins,
            string? preferredCategory = null)
        {
            var list = new List<MaterialDropdownItem>
            {
                MaterialDropdownItem.Header("── Standard / NIST Materials ──")
            };
            foreach (var b in builtins)
            {
                list.Add(MaterialDropdownItem.Builtin(b.Id, b.Name, b.Density, b.Formula));
            }

            list.Add(MaterialDropdownItem.Header("── Custom Materials ──"));
            var customList = _customMaterials.ToList();
            if (customList.Count == 0)
            {
                list.Add(MaterialDropdownItem.Header("   (No custom materials defined)"));
            }
            else
            {
                if (!string.IsNullOrEmpty(preferredCategory))
                {
                    customList = customList
                        .OrderByDescending(c => string.Equals(c.Category, preferredCategory, StringComparison.OrdinalIgnoreCase))
                        .ThenBy(c => c.Name)
                        .ToList();
                }
                foreach (var c in customList)
                {
                    list.Add(MaterialDropdownItem.Custom(c));
                }
            }
            return list;
        }

        // 1. Detector Crystal
        public IReadOnlyList<MaterialDropdownItem> AvailableDetectorMaterialOptions => BuildDropdownOptions(new BuiltinMaterialOption[]
        {
            new("G4_SODIUM_IODIDE", "NaI(Tl)", 3.67, "NaI:Tl"),
            new("G4_Ge", "HPGe", 5.32, "Ge"),
            new("GS_LaBr3_Host", "LaBr₃(Ce)", 5.08, "LaBr₃:Ce"),
            new("G4_CERIUM_BROMIDE", "CeBr₃", 5.10, "CeBr₃"),
            new("G4_BGO", "BGO", 7.13, "Bi₄Ge₃O₁₂"),
            new("GS_CZT", "CZT", 5.78, "Cd₀.₉Zn₀.₁Te"),
            new("GS_CdTe", "CdTe", 5.85, "CdTe"),
            new("GS_PVT", "PVT Plastic", 1.02, "(C₉H₁₀)ₙ"),
            new("GS_GAGG_Host", "GAGG(Ce)", 6.63, "Gd₃Al₂Ga₃O₁₂"),
            new("GS_SrI2_Host", "SrI₂(Eu)", 4.55, "SrI₂:Eu"),
            new("GS_CsI_Host", "CsI(Tl)", 4.51, "CsI:Tl")
        }, "Scintillator/Crystal");

        public MaterialDropdownItem? SelectedDetectorMaterialItem
        {
            get => AvailableDetectorMaterialOptions.FirstOrDefault(x => !x.IsHeader && string.Equals(x.Id, DetectorMaterial, StringComparison.OrdinalIgnoreCase))
                   ?? AvailableDetectorMaterialOptions.FirstOrDefault(x => !x.IsHeader);
            set => ApplySelectedMaterialDropdownChoice(
                value,
                () => DetectorMaterial,
                id => DetectorMaterial = id,
                nameof(SelectedDetectorMaterialItem),
                v =>
                {
                    if (v.IsCustom && !_useMaterialDensityOverride)
                    {
                        DetectorDensityGcm3 = v.DensityGcm3;
                    }
                });
        }

        // 2. Window Material
        public IReadOnlyList<MaterialDropdownItem> AvailableWindowMaterialOptions => BuildDropdownOptions(new BuiltinMaterialOption[]
        {
            new("G4_Al", "Aluminum", 2.70, "Al (100%)"),
            new("G4_Be", "Beryllium", 1.85, "Be (100%)"),
            new("G4_GRAPHITE", "Graphite / Carbon", 1.70, "C (100%)"),
            new("G4_KAPTON", "Kapton Polyimide", 1.42, "C₂₂H₁₀N₂O₅"),
            new("G4_MYLAR", "Mylar Film", 1.39, "C₁₀H₈O₄")
        }, "General");

        public MaterialDropdownItem? SelectedWindowMaterialItem
        {
            get => AvailableWindowMaterialOptions.FirstOrDefault(x => !x.IsHeader && string.Equals(x.Id, WindowMaterial, StringComparison.OrdinalIgnoreCase))
                   ?? AvailableWindowMaterialOptions.FirstOrDefault(x => !x.IsHeader);
            set => ApplySelectedMaterialDropdownChoice(value, () => WindowMaterial, id => WindowMaterial = id, nameof(SelectedWindowMaterialItem));
        }

        // 2b. Scintillator Rear Optical Window Material
        public IReadOnlyList<MaterialDropdownItem> AvailableOpticalWindowMaterialOptions => BuildDropdownOptions(new BuiltinMaterialOption[]
        {
            new("G4_Pyrex_Glass", "Borosilicate / Pyrex Glass", 2.23, "SiO₂-B₂O₃"),
            new("G4_SILICON_DIOXIDE", "Fused Silica / Quartz", 2.32, "SiO₂"),
            new("G4_PLEXIGLASS", "PMMA / Acrylic Light Guide", 1.19, "(C₅O₂H₈)ₙ"),
            new("G4_MYLAR", "Mylar Film", 1.39, "C₁₀H₈O₄"),
            new("G4_Al", "Aluminum", 2.70, "Al (100%)")
        }, "General");

        public MaterialDropdownItem? SelectedOpticalWindowMaterialItem
        {
            get => AvailableOpticalWindowMaterialOptions.FirstOrDefault(x => !x.IsHeader && string.Equals(x.Id, OpticalWindowMaterial, StringComparison.OrdinalIgnoreCase))
                   ?? AvailableOpticalWindowMaterialOptions.FirstOrDefault(x => !x.IsHeader);
            set => ApplySelectedMaterialDropdownChoice(value, () => OpticalWindowMaterial, id => OpticalWindowMaterial = id, nameof(SelectedOpticalWindowMaterialItem));
        }

        // 3. Well Liner Material
        public IReadOnlyList<MaterialDropdownItem> AvailableWellLinerMaterialOptions => BuildDropdownOptions(new BuiltinMaterialOption[]
        {
            new("G4_Al", "Aluminum", 2.70, "Al (100%)"),
            new("G4_POLYETHYLENE", "Polyethylene", 0.94, "(C₂H₄)ₙ"),
            new("G4_Be", "Beryllium", 1.85, "Be (100%)"),
            new("G4_STAINLESS-STEEL", "Stainless Steel", 8.00, "Fe-Cr-Ni")
        }, "General");

        public MaterialDropdownItem? SelectedWellLinerMaterialItem
        {
            get => AvailableWellLinerMaterialOptions.FirstOrDefault(x => !x.IsHeader && string.Equals(x.Id, WellLinerMaterial, StringComparison.OrdinalIgnoreCase))
                   ?? AvailableWellLinerMaterialOptions.FirstOrDefault(x => !x.IsHeader);
            set => ApplySelectedMaterialDropdownChoice(value, () => WellLinerMaterial, id => WellLinerMaterial = id, nameof(SelectedWellLinerMaterialItem));
        }

        // 4. Shield Enclosure Material
        public IReadOnlyList<MaterialDropdownItem> AvailableShieldMaterialOptions => BuildDropdownOptions(new BuiltinMaterialOption[]
        {
            new("G4_Pb", "Lead (Pb)", 11.35, "Pb (100%)"),
            new("G4_W", "Tungsten (W)", 19.30, "W (100%)"),
            new("G4_Fe", "Iron / Steel", 7.87, "Fe (100%)"),
            new("G4_Cu", "Copper (Cu)", 8.96, "Cu (100%)"),
            new("G4_POLYETHYLENE", "Polyethylene (PE)", 0.94, "(C₂H₄)ₙ")
        }, "Shielding");

        public MaterialDropdownItem? SelectedShieldMaterialItem
        {
            get => AvailableShieldMaterialOptions.FirstOrDefault(x => !x.IsHeader && string.Equals(x.Id, EnvironmentShieldMaterial, StringComparison.OrdinalIgnoreCase))
                   ?? AvailableShieldMaterialOptions.FirstOrDefault(x => !x.IsHeader);
            set => ApplySelectedMaterialDropdownChoice(value, () => EnvironmentShieldMaterial, id => EnvironmentShieldMaterial = id, nameof(SelectedShieldMaterialItem));
        }

        // 5. Graded Liner 1 (Intermediate - Sn)
        public IReadOnlyList<MaterialDropdownItem> AvailableTinLinerMaterialOptions => BuildDropdownOptions(new BuiltinMaterialOption[]
        {
            new("G4_Sn", "Tin (Sn)", 7.31, "Sn (100%)"),
            new("G4_Cd", "Cadmium (Cd)", 8.65, "Cd (100%)"),
            new("G4_Zn", "Zinc (Zn)", 7.14, "Zn (100%)")
        }, "Shielding");

        public MaterialDropdownItem? SelectedTinLinerMaterialItem
        {
            get => AvailableTinLinerMaterialOptions.FirstOrDefault(x => !x.IsHeader && string.Equals(x.Id, EnvironmentTinLinerMaterial, StringComparison.OrdinalIgnoreCase))
                   ?? AvailableTinLinerMaterialOptions.FirstOrDefault(x => !x.IsHeader);
            set => ApplySelectedMaterialDropdownChoice(value, () => EnvironmentTinLinerMaterial, id => EnvironmentTinLinerMaterial = id, nameof(SelectedTinLinerMaterialItem));
        }

        // 6. Graded Liner 2 (Inner - Cu)
        public IReadOnlyList<MaterialDropdownItem> AvailableCopperLinerMaterialOptions => BuildDropdownOptions(new BuiltinMaterialOption[]
        {
            new("G4_Cu", "Copper (Cu)", 8.96, "Cu (100%)"),
            new("G4_Ni", "Nickel (Ni)", 8.90, "Ni (100%)"),
            new("G4_Al", "Aluminum (Al)", 2.70, "Al (100%)")
        }, "Shielding");

        public MaterialDropdownItem? SelectedCopperLinerMaterialItem
        {
            get => AvailableCopperLinerMaterialOptions.FirstOrDefault(x => !x.IsHeader && string.Equals(x.Id, EnvironmentCopperLinerMaterial, StringComparison.OrdinalIgnoreCase))
                   ?? AvailableCopperLinerMaterialOptions.FirstOrDefault(x => !x.IsHeader);
            set => ApplySelectedMaterialDropdownChoice(value, () => EnvironmentCopperLinerMaterial, id => EnvironmentCopperLinerMaterial = id, nameof(SelectedCopperLinerMaterialItem));
        }

        // 7. Table / Bench Material
        public IReadOnlyList<MaterialDropdownItem> AvailableTableMaterialOptions => BuildDropdownOptions(new BuiltinMaterialOption[]
        {
            new("G4_Al", "Aluminum Plate", 2.70, "Al (100%)"),
            new("G4_STAINLESS-STEEL", "Stainless Steel", 8.00, "Fe-Cr-Ni"),
            new("G4_CELLULOSE_CELLOPHANE", "Wood / Cellulose", 1.42, "C₆H₁₀O₅"),
            new("G4_POLYETHYLENE", "Polyethylene", 0.94, "(C₂H₄)ₙ")
        }, "General");

        public MaterialDropdownItem? SelectedTableMaterialItem
        {
            get => AvailableTableMaterialOptions.FirstOrDefault(x => !x.IsHeader && string.Equals(x.Id, EnvironmentTableMaterial, StringComparison.OrdinalIgnoreCase))
                   ?? AvailableTableMaterialOptions.FirstOrDefault(x => !x.IsHeader);
            set => ApplySelectedMaterialDropdownChoice(value, () => EnvironmentTableMaterial, id => EnvironmentTableMaterial = id, nameof(SelectedTableMaterialItem));
        }

        // 8. Room Wall Material
        public IReadOnlyList<MaterialDropdownItem> AvailableWallMaterialOptions => BuildDropdownOptions(new BuiltinMaterialOption[]
        {
            new("G4_CONCRETE", "NIST Concrete", 2.30, "SiO₂-CaO-Al₂O₃"),
            new("G4_CALCIUM_SULFATE", "Gypsum / Drywall", 2.32, "CaSO₄·2H₂O"),
            new("G4_SILICON_DIOXIDE", "Silica / Brick", 2.32, "SiO₂")
        }, "General");

        public MaterialDropdownItem? SelectedWallMaterialItem
        {
            get => AvailableWallMaterialOptions.FirstOrDefault(x => !x.IsHeader && string.Equals(x.Id, EnvironmentWallMaterial, StringComparison.OrdinalIgnoreCase))
                   ?? AvailableWallMaterialOptions.FirstOrDefault(x => !x.IsHeader);
            set => ApplySelectedMaterialDropdownChoice(value, () => EnvironmentWallMaterial, id => EnvironmentWallMaterial = id, nameof(SelectedWallMaterialItem));
        }

        // 9. Sample Matrix Material
        public IReadOnlyList<MaterialDropdownItem> AvailableMatrixMaterialOptions => BuildDropdownOptions(new BuiltinMaterialOption[]
        {
            new("G4_WATER", "Water / Aqueous", 1.00, "H₂O"),
            new("G4_SILICON_DIOXIDE", "Soil / Sand / Sediment", 1.50, "SiO₂"),
            new("Epoxy", "Standard Epoxy Matrix", 1.15, "Bisphenol A"),
            new("G4_AIR", "Air / Gas / Void", 0.0012, "Air STP"),
            new("G4_POLYETHYLENE", "Polyethylene Matrix", 0.94, "(C₂H₄)ₙ"),
            new("G4_CELLULOSE_CELLOPHANE", "Cellulose / Biomass / Organic", 0.60, "C₆H₁₀O₅"),
            new("G4_CONCRETE", "Concrete / Mineral Aggregate", 2.30, "NIST Concrete")
        }, "Sample Matrix");

        public MaterialDropdownItem? SelectedMatrixMaterialItem
        {
            get => AvailableMatrixMaterialOptions.FirstOrDefault(x => !x.IsHeader && string.Equals(x.Id, MatrixMaterial, StringComparison.OrdinalIgnoreCase))
                   ?? AvailableMatrixMaterialOptions.FirstOrDefault(x => !x.IsHeader);
            set => ApplySelectedMaterialDropdownChoice(
                value,
                () => MatrixMaterial,
                id => MatrixMaterial = id,
                nameof(SelectedMatrixMaterialItem),
                v =>
                {
                    if (v.DensityGcm3 > 0)
                    {
                        MatrixDensityGcm3 = v.DensityGcm3;
                    }
                });
        }

        // 10. Container Wall Material (for Vials & Marinelli Beakers)
        public IReadOnlyList<MaterialDropdownItem> AvailableContainerWallMaterialOptions => BuildDropdownOptions(new BuiltinMaterialOption[]
        {
            new("G4_POLYETHYLENE", "Polyethylene (PE)", 0.94, "(C₂H₄)ₙ"),
            new("G4_PLEXIGLASS", "Acrylic / Plexiglas", 1.19, "(C₅O₂H₈)ₙ"),
            new("G4_Pyrex_Glass", "Borosilicate / Pyrex Glass", 2.23, "SiO₂-B₂O₃"),
            new("G4_Al", "Aluminum (Al)", 2.70, "Al"),
            new("G4_TEFLON", "PTFE / Teflon", 2.20, "(C₂F₄)ₙ")
        }, "General");

        public MaterialDropdownItem? SelectedContainerWallMaterialItem
        {
            get => AvailableContainerWallMaterialOptions.FirstOrDefault(x => !x.IsHeader && string.Equals(x.Id, ContainerWallMaterial, StringComparison.OrdinalIgnoreCase))
                   ?? AvailableContainerWallMaterialOptions.FirstOrDefault(x => !x.IsHeader);
            set => ApplySelectedMaterialDropdownChoice(value, () => ContainerWallMaterial, id => ContainerWallMaterial = id, nameof(SelectedContainerWallMaterialItem));
        }

        // 11. Encapsulation Mount: Body / Ring Material
        public IReadOnlyList<MaterialDropdownItem> AvailableEncapsulationBodyMaterialOptions => BuildDropdownOptions(new BuiltinMaterialOption[]
        {
            new("G4_PLEXIGLASS", "Acrylic / Plexiglas", 1.19, "(C₅O₂H₈)ₙ"),
            new("G4_Al", "Aluminum", 2.70, "Al"),
            new("G4_POLYETHYLENE", "Polyethylene / Plastic", 0.94, "(C₂H₄)ₙ"),
            new("G4_STAINLESS-STEEL", "Stainless Steel", 8.00, "Fe-Cr-Ni"),
            new("G4_TEFLON", "PTFE / Teflon", 2.20, "(C₂F₄)ₙ")
        }, "General");

        public MaterialDropdownItem? SelectedEncapsulationBodyMaterialItem
        {
            get => AvailableEncapsulationBodyMaterialOptions.FirstOrDefault(x => !x.IsHeader && string.Equals(x.Id, EncapsulationBodyMaterial, StringComparison.OrdinalIgnoreCase))
                   ?? AvailableEncapsulationBodyMaterialOptions.FirstOrDefault(x => !x.IsHeader);
            set => ApplySelectedMaterialDropdownChoice(value, () => EncapsulationBodyMaterial, id => EncapsulationBodyMaterial = id, nameof(SelectedEncapsulationBodyMaterialItem));
        }

        // 12. Encapsulation Mount: Window / Cover Material
        public IReadOnlyList<MaterialDropdownItem> AvailableEncapsulationWindowMaterialOptions => BuildDropdownOptions(new BuiltinMaterialOption[]
        {
            new("G4_PLEXIGLASS", "Acrylic (Plexiglas)", 1.19, "(C₅O₂H₈)ₙ"),
            new("G4_MYLAR", "Mylar Foil", 1.40, "(C₁₀H₈O₄)ₙ"),
            new("G4_KAPTON", "Kapton Polyimide", 1.42, "C₂₂H₁₀N₂O₅"),
            new("G4_Al", "Aluminum Foil", 2.70, "Al"),
            new("G4_POLYETHYLENE", "Polyethylene Film", 0.94, "(C₂H₄)ₙ")
        }, "General");

        public MaterialDropdownItem? SelectedEncapsulationWindowMaterialItem
        {
            get => AvailableEncapsulationWindowMaterialOptions.FirstOrDefault(x => !x.IsHeader && string.Equals(x.Id, EncapsulationWindowMaterial, StringComparison.OrdinalIgnoreCase))
                   ?? AvailableEncapsulationWindowMaterialOptions.FirstOrDefault(x => !x.IsHeader);
            set => ApplySelectedMaterialDropdownChoice(value, () => EncapsulationWindowMaterial, id => EncapsulationWindowMaterial = id, nameof(SelectedEncapsulationWindowMaterialItem));
        }

        // 13. Encapsulation Mount: Plug / Core Matrix Material
        public IReadOnlyList<MaterialDropdownItem> AvailableEncapsulationPlugMaterialOptions => BuildDropdownOptions(new BuiltinMaterialOption[]
        {
            new("Epoxy", "Epoxy Resin Plug", 1.18, "Bisphenol A"),
            new("Air", "Air (Void / Gas Gap)", 0.0012, "Air STP"),
            new("G4_POLYETHYLENE", "Polyethylene Plug", 0.94, "(C₂H₄)ₙ"),
            new("G4_PLEXIGLASS", "Acrylic Plug", 1.19, "(C₅O₂H₈)ₙ")
        }, "General");

        public MaterialDropdownItem? SelectedEncapsulationPlugMaterialItem
        {
            get => AvailableEncapsulationPlugMaterialOptions.FirstOrDefault(x => !x.IsHeader && string.Equals(x.Id, EncapsulationPlugMaterial, StringComparison.OrdinalIgnoreCase))
                   ?? AvailableEncapsulationPlugMaterialOptions.FirstOrDefault(x => !x.IsHeader);
            set => ApplySelectedMaterialDropdownChoice(value, () => EncapsulationPlugMaterial, id => EncapsulationPlugMaterial = id, nameof(SelectedEncapsulationPlugMaterialItem));
        }

        // 14. Encapsulation Mount: Backing Substrate Material
        public IReadOnlyList<MaterialDropdownItem> AvailableEncapsulationBackingMaterialOptions => BuildDropdownOptions(new BuiltinMaterialOption[]
        {
            new("G4_PLEXIGLASS", "Acrylic Base", 1.19, "(C₅O₂H₈)ₙ"),
            new("G4_STAINLESS-STEEL", "Stainless Steel", 8.00, "Fe-Cr-Ni"),
            new("G4_Al", "Aluminum", 2.70, "Al"),
            new("G4_Pt", "Platinum Disc", 21.45, "Pt"),
            new("G4_MYLAR", "Mylar Film", 1.40, "(C₁₀H₈O₄)ₙ"),
            new("FilterPaper", "Filter Paper / Cellulose", 0.85, "(C₆H₁₀O₅)ₙ")
        }, "General");

        public MaterialDropdownItem? SelectedEncapsulationBackingMaterialItem
        {
            get => AvailableEncapsulationBackingMaterialOptions.FirstOrDefault(x => !x.IsHeader && string.Equals(x.Id, EncapsulationBackingMaterial, StringComparison.OrdinalIgnoreCase))
                   ?? AvailableEncapsulationBackingMaterialOptions.FirstOrDefault(x => !x.IsHeader);
            set => ApplySelectedMaterialDropdownChoice(value, () => EncapsulationBackingMaterial, id => EncapsulationBackingMaterial = id, nameof(SelectedEncapsulationBackingMaterialItem));
        }
    }
}
