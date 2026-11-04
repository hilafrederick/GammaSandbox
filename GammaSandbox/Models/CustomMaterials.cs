using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace GammaSandbox.Models
{
    public sealed record ElementItem(string Symbol, string Name, int Z, double AtomicWeight)
    {
        public string DisplayText => $"{Symbol} — {Name} (Z={Z})";
        public override string ToString() => DisplayText;
    }

    public static class PeriodicTable
    {
        public static readonly IReadOnlyList<ElementItem> Elements = new List<ElementItem>
        {
            new("H", "Hydrogen", 1, 1.008),
            new("He", "Helium", 2, 4.0026),
            new("Li", "Lithium", 3, 6.94),
            new("Be", "Beryllium", 4, 9.0122),
            new("B", "Boron", 5, 10.81),
            new("C", "Carbon", 6, 12.011),
            new("N", "Nitrogen", 7, 14.007),
            new("O", "Oxygen", 8, 15.999),
            new("F", "Fluorine", 9, 18.998),
            new("Ne", "Neon", 10, 20.180),
            new("Na", "Sodium", 11, 22.990),
            new("Mg", "Magnesium", 12, 24.305),
            new("Al", "Aluminum", 13, 26.982),
            new("Si", "Silicon", 14, 28.085),
            new("P", "Phosphorus", 15, 30.974),
            new("S", "Sulfur", 16, 32.06),
            new("Cl", "Chlorine", 17, 35.45),
            new("Ar", "Argon", 18, 39.948),
            new("K", "Potassium", 19, 39.098),
            new("Ca", "Calcium", 20, 40.078),
            new("Sc", "Scandium", 21, 44.956),
            new("Ti", "Titanium", 22, 47.867),
            new("V", "Vanadium", 23, 50.942),
            new("Cr", "Chromium", 24, 51.996),
            new("Mn", "Manganese", 25, 54.938),
            new("Fe", "Iron", 26, 55.845),
            new("Co", "Cobalt", 27, 58.933),
            new("Ni", "Nickel", 28, 58.693),
            new("Cu", "Copper", 29, 63.546),
            new("Zn", "Zinc", 30, 65.38),
            new("Ga", "Gallium", 31, 69.723),
            new("Ge", "Germanium", 32, 72.630),
            new("As", "Arsenic", 33, 74.922),
            new("Se", "Selenium", 34, 78.971),
            new("Br", "Bromine", 35, 79.904),
            new("Kr", "Krypton", 36, 83.798),
            new("Rb", "Rubidium", 37, 85.468),
            new("Sr", "Strontium", 38, 87.62),
            new("Y", "Yttrium", 39, 88.906),
            new("Zr", "Zirconium", 40, 91.224),
            new("Nb", "Niobium", 41, 92.906),
            new("Mo", "Molybdenum", 42, 95.95),
            new("Tc", "Technetium", 43, 98.0),
            new("Ru", "Ruthenium", 44, 101.07),
            new("Rh", "Rhodium", 45, 102.91),
            new("Pd", "Palladium", 46, 106.42),
            new("Ag", "Silver", 47, 107.87),
            new("Cd", "Cadmium", 48, 112.41),
            new("In", "Indium", 49, 114.82),
            new("Sn", "Tin", 50, 118.71),
            new("Sb", "Antimony", 51, 121.76),
            new("Te", "Tellurium", 52, 127.60),
            new("I", "Iodine", 53, 126.90),
            new("Xe", "Xenon", 54, 131.29),
            new("Cs", "Cesium", 55, 132.91),
            new("Ba", "Barium", 56, 137.33),
            new("La", "Lanthanum", 57, 138.91),
            new("Ce", "Cerium", 58, 140.12),
            new("Pr", "Praseodymium", 59, 140.91),
            new("Nd", "Neodymium", 60, 144.24),
            new("Pm", "Promethium", 61, 145.0),
            new("Sm", "Samarium", 62, 150.36),
            new("Eu", "Europium", 63, 151.96),
            new("Gd", "Gadolinium", 64, 157.25),
            new("Tb", "Terbium", 65, 158.93),
            new("Dy", "Dysprosium", 66, 162.50),
            new("Ho", "Holmium", 67, 164.93),
            new("Er", "Erbium", 68, 167.26),
            new("Tm", "Thulium", 69, 168.93),
            new("Yb", "Ytterbium", 70, 173.05),
            new("Lu", "Lutetium", 71, 174.97),
            new("Hf", "Hafnium", 72, 178.49),
            new("Ta", "Tantalum", 73, 180.95),
            new("W", "Tungsten", 74, 183.84),
            new("Re", "Rhenium", 75, 186.21),
            new("Os", "Osmium", 76, 190.23),
            new("Ir", "Iridium", 77, 192.22),
            new("Pt", "Platinum", 78, 195.08),
            new("Au", "Gold", 79, 196.97),
            new("Hg", "Mercury", 80, 200.59),
            new("Tl", "Thallium", 81, 204.38),
            new("Pb", "Lead", 82, 207.2),
            new("Bi", "Bismuth", 83, 208.98),
            new("Po", "Polonium", 84, 209.0),
            new("At", "Astatine", 85, 210.0),
            new("Rn", "Radon", 86, 222.0),
            new("Fr", "Francium", 87, 223.0),
            new("Ra", "Radium", 88, 226.0),
            new("Ac", "Actinium", 89, 227.0),
            new("Th", "Thorium", 90, 232.04),
            new("Pa", "Protactinium", 91, 231.04),
            new("U", "Uranium", 92, 238.03)
        };

        private static readonly Dictionary<string, ElementItem> BySymbol =
            Elements.ToDictionary(e => e.Symbol, StringComparer.OrdinalIgnoreCase);

        public static bool TryGetElement(string symbol, out ElementItem item)
        {
            if (symbol != null && BySymbol.TryGetValue(symbol.Trim(), out var el))
            {
                item = el;
                return true;
            }
            item = null!;
            return false;
        }

        public static ElementItem? Find(string symbol) =>
            TryGetElement(symbol, out var item) ? item : null;
    }

    public class MaterialElementFraction : INotifyPropertyChanged
    {
        private double? _effectiveMassFractionPercent;
        [JsonIgnore]
        public string EffectiveMassFractionText => _effectiveMassFractionPercent is double value ? value.ToString("0.######") + "%" : "—";
        [JsonIgnore]
        public double? EffectiveMassFractionPercent => _effectiveMassFractionPercent;
        internal void SetEffectiveMassFraction(double? value)
        {
            if (Nullable.Equals(_effectiveMassFractionPercent, value)) return;
            _effectiveMassFractionPercent = value;
            OnPropertyChanged(nameof(EffectiveMassFractionPercent));
            OnPropertyChanged(nameof(EffectiveMassFractionText));
        }
        private string _elementSymbol = "H";
        private double _massFractionPercent = 100.0;

        public event PropertyChangedEventHandler? PropertyChanged;

        [JsonPropertyName("elementSymbol")]
        public string ElementSymbol
        {
            get => _elementSymbol;
            set
            {
                if (_elementSymbol != value)
                {
                    _elementSymbol = value ?? string.Empty;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(DisplayName));
                    OnPropertyChanged(nameof(SelectedElement));
                }
            }
        }

        [JsonPropertyName("massFractionPercent")]
        public double MassFractionPercent
        {
            get => _massFractionPercent;
            set
            {
                if (!_massFractionPercent.Equals(value))
                {
                    _massFractionPercent = value;
                    OnPropertyChanged();
                }
            }
        }

        [JsonIgnore]
        public ElementItem? SelectedElement => PeriodicTable.Find(_elementSymbol);

        [JsonIgnore]
        public string DisplayName
        {
            get
            {
                if (PeriodicTable.TryGetElement(_elementSymbol, out var el))
                    return el.DisplayText;
                return _elementSymbol;
            }
        }

        public MaterialElementFraction() { }

        public MaterialElementFraction(string symbol, double massFractionPercent)
        {
            _elementSymbol = symbol;
            _massFractionPercent = massFractionPercent;
        }

        public MaterialElementFraction Clone() => new(_elementSymbol, _massFractionPercent);

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public class CustomMaterialDefinition : INotifyPropertyChanged
    {
        private string _id = string.Empty;
        private string _name = string.Empty;
        private double _densityGcm3 = 1.0;
        private string _category = "General";
        private ObservableCollection<MaterialElementFraction> _elements = new();

        public event PropertyChangedEventHandler? PropertyChanged;

        [JsonPropertyName("id")]
        public string Id
        {
            get => _id;
            set
            {
                if (_id != value)
                {
                    _id = value ?? string.Empty;
                    OnPropertyChanged();
                }
            }
        }

        [JsonPropertyName("name")]
        public string Name
        {
            get => _name;
            set
            {
                if (_name != value)
                {
                    _name = value ?? string.Empty;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(SummaryText));
                }
            }
        }

        [JsonPropertyName("densityGcm3")]
        public double DensityGcm3
        {
            get => _densityGcm3;
            set
            {
                if (!_densityGcm3.Equals(value))
                {
                    _densityGcm3 = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(SummaryText));
                }
            }
        }

        [JsonPropertyName("category")]
        public string Category
        {
            get => _category;
            set
            {
                if (_category != value)
                {
                    _category = value ?? "General";
                    OnPropertyChanged();
                }
            }
        }

        [JsonPropertyName("elements")]
        public ObservableCollection<MaterialElementFraction> Elements
        {
            get => _elements;
            set
            {
                if (_elements != value)
                {
                    if (_elements != null)
                    {
                        _elements.CollectionChanged -= OnElementsCollectionChanged;
                        foreach (var el in _elements) el.PropertyChanged -= OnElementPropertyChanged;
                    }
                    _elements = value ?? new ObservableCollection<MaterialElementFraction>();
                    if (_elements != null)
                    {
                        _elements.CollectionChanged += OnElementsCollectionChanged;
                        foreach (var el in _elements) el.PropertyChanged += OnElementPropertyChanged;
                    }
                    OnPropertyChanged();
                    NotifyCalculated();
                }
            }
        }

        public CustomMaterialDefinition()
        {
            _elements.CollectionChanged += OnElementsCollectionChanged;
        }

        public CustomMaterialDefinition(string id, string name, double density, string category, IEnumerable<MaterialElementFraction>? elements = null)
        {
            _id = id;
            _name = name;
            _densityGcm3 = density;
            _category = category;
            _elements.CollectionChanged += OnElementsCollectionChanged;
            if (elements != null)
            {
                foreach (var el in elements)
                {
                    AddElement(el.Clone());
                }
            }
        }

        private void OnElementsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.OldItems != null)
            {
                foreach (MaterialElementFraction item in e.OldItems)
                    item.PropertyChanged -= OnElementPropertyChanged;
            }
            if (e.NewItems != null)
            {
                foreach (MaterialElementFraction item in e.NewItems)
                    item.PropertyChanged += OnElementPropertyChanged;
            }
            NotifyCalculated();
        }

        private void OnElementPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(MaterialElementFraction.MassFractionPercent) or nameof(MaterialElementFraction.ElementSymbol)) NotifyCalculated();
        }

        public void AddElement(MaterialElementFraction element)
        {
            _elements.Add(element);
            NotifyCalculated();
        }

        public void RemoveElement(MaterialElementFraction element)
        {
            _elements.Remove(element);
            NotifyCalculated();
        }

        [JsonIgnore]
        public double TotalFractionPercent => _elements.Sum(e => e.MassFractionPercent);

        [JsonIgnore]
        public const double NormalizationTolerancePercent = 0.000001;
        [JsonIgnore]
        public bool CanNormalize => _elements.Count > 0 && double.IsFinite(TotalFractionPercent) && TotalFractionPercent > 0 &&
            _elements.All(e => double.IsFinite(e.MassFractionPercent) && e.MassFractionPercent >= 0);
        public bool IsNormalized => _elements.Count > 0 && _elements.All(e => double.IsFinite(e.MassFractionPercent) && e.MassFractionPercent >= 0)
            && Math.Abs(TotalFractionPercent - 100.0) <= NormalizationTolerancePercent;

        [JsonIgnore]
        public string TotalFractionDisplay
        {
            get
            {
                double tot = TotalFractionPercent;
                return IsNormalized ? $"Total: {tot:G10}% ✓" : $"Total: {tot:G10}% (Click Normalize)";
            }
        }

        [JsonIgnore]
        public string SummaryText => $"{Name} · {DensityGcm3:F2} g/cm³ · {Category} ({_elements.Count} elements)";

        [JsonIgnore]
        public string ElementalFormulaText
        {
            get
            {
                if (_elements.Count == 0) return "No elements defined";
                return string.Join(", ", _elements.Select(e => $"{e.ElementSymbol}: {e.MassFractionPercent:F1}%"));
            }
        }

        public void AutoNormalize()
        {
            double tot = TotalFractionPercent;
            if (!double.IsFinite(tot) || tot <= 0.0 || _elements.Count == 0 ||
                _elements.Any(e => !double.IsFinite(e.MassFractionPercent) || e.MassFractionPercent < 0)) return;
            foreach (var el in _elements)
            {
                el.MassFractionPercent = (el.MassFractionPercent / tot) * 100.0;
            }
            NotifyCalculated();
        }

        public IEnumerable<string> ValidationErrors(bool allowNormalization = false)
        {
            if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Name)) yield return "A material ID and name are required.";
            if (!double.IsFinite(DensityGcm3) || DensityGcm3 <= 0) yield return "Density must be positive and finite.";
            if (_elements.Count == 0) yield return "Add at least one element.";
            if (_elements.Any(e => !PeriodicTable.TryGetElement(e.ElementSymbol, out _))) yield return "Choose valid element symbols.";
            if (_elements.GroupBy(e => e.ElementSymbol, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) yield return "Combine duplicate element rows.";
            if (_elements.Any(e => !double.IsFinite(e.MassFractionPercent) || e.MassFractionPercent < 0)) yield return "Mass amounts must be finite and nonnegative.";
            if (_elements.Count > 0 && !CanNormalize) yield return "Enter finite, nonnegative mass amounts with a positive total.";
            if (!allowNormalization && CanNormalize && !IsNormalized) yield return "Stored mass fractions must total 100%.";
        }

        public void NormalizeFractions() => AutoNormalize();

        public void NotifyCalculated()
        {
            double total = TotalFractionPercent;
            bool valid = CanNormalize;
            foreach (var element in _elements)
                element.SetEffectiveMassFraction(valid ? element.MassFractionPercent / total * 100.0 : null);
            OnPropertyChanged(nameof(CanNormalize));
            OnPropertyChanged(nameof(TotalFractionPercent));
            OnPropertyChanged(nameof(IsNormalized));
            OnPropertyChanged(nameof(TotalFractionDisplay));
            OnPropertyChanged(nameof(ElementalFormulaText));
            OnPropertyChanged(nameof(SummaryText));
        }

        public CustomMaterialDefinition Clone()
        {
            var copy = new CustomMaterialDefinition
            {
                Id = Id,
                Name = Name,
                DensityGcm3 = DensityGcm3,
                Category = Category
            };
            foreach (var el in Elements)
            {
                copy.AddElement(el.Clone());
            }
            return copy;
        }

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public sealed class MaterialDropdownItem : IEquatable<MaterialDropdownItem>
    {
        public string Id { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public string Subtitle { get; init; } = string.Empty;
        public string GroupName { get; init; } = string.Empty;
        public bool IsHeader { get; init; }
        public bool IsCustom { get; init; }
        public double DensityGcm3 { get; init; }

        public override string ToString() => DisplayName;

        public bool Equals(MaterialDropdownItem? other)
        {
            if (other is null) return false;
            if (ReferenceEquals(this, other)) return true;
            return IsHeader == other.IsHeader && string.Equals(Id, other.Id, StringComparison.OrdinalIgnoreCase);
        }

        public override bool Equals(object? obj) => Equals(obj as MaterialDropdownItem);

        public override int GetHashCode() => HashCode.Combine(IsHeader, Id?.ToUpperInvariant());

        public static MaterialDropdownItem Header(string title) => new()
        {
            Id = string.Empty,
            Name = title,
            DisplayName = title,
            Subtitle = string.Empty,
            GroupName = title,
            IsHeader = true,
            IsCustom = false
        };

        public static MaterialDropdownItem Builtin(string id, string name, double density, string? formula = null) => new()
        {
            Id = id,
            Name = name,
            DisplayName = $"{name} ({density:F2} g/cm³)",
            Subtitle = string.IsNullOrEmpty(formula) ? $"ρ = {density:F2} g/cm³" : $"{formula} · ρ = {density:F2} g/cm³",
            GroupName = "Built-in / NIST Materials",
            IsHeader = false,
            IsCustom = false,
            DensityGcm3 = density
        };

        public static MaterialDropdownItem Custom(CustomMaterialDefinition custom) => new()
        {
            Id = custom.Id,
            Name = custom.Name,
            DisplayName = $"{custom.Name} ({custom.DensityGcm3:F2} g/cm³)",
            Subtitle = $"{custom.Category} · ρ = {custom.DensityGcm3:F2} g/cm³ · {custom.Elements.Count} el",
            GroupName = "Custom Materials",
            IsHeader = false,
            IsCustom = true,
            DensityGcm3 = custom.DensityGcm3
        };
    }

    public sealed record BuiltinMaterialReference(string Id, string Name, string Formula, double DensityGcm3, string Category, string Description);

    public static class CustomMaterialLibrary
    {
        public static readonly string[] Categories =
        {
            "Shielding",
            "Scintillator/Crystal",
            "Sample Matrix",
            "General"
        };

        public static readonly IReadOnlyList<BuiltinMaterialReference> BuiltinMaterials = new List<BuiltinMaterialReference>
        {
            new("G4_SODIUM_IODIDE", "NaI(Tl)", "NaI:Tl (0.5%)", 3.67, "Scintillator/Crystal", "Standard scintillation detector crystal"),
            new("G4_Ge", "HPGe", "Ge (100%)", 5.32, "Scintillator/Crystal", "High-purity germanium semiconductor"),
            new("G4_BGO", "BGO", "Bi₄Ge₃O₁₂", 7.13, "Scintillator/Crystal", "High-density bismuth germanate crystal"),
            new("GS_LaBr3_Host", "LaBr₃(Ce)", "LaBr₃:Ce", 5.08, "Scintillator/Crystal", "Lanthanum bromide high-resolution scintillator"),
            new("GS_CZT", "CZT", "Cd₀.₉Zn₀.₁Te", 5.78, "Scintillator/Crystal", "Cadmium zinc telluride room-temp semiconductor"),
            new("GS_PVT", "PVT", "(C₉H₁₀)ₙ", 1.02, "Scintillator/Crystal", "Polyvinyltoluene plastic scintillator"),
            new("G4_Pb", "Lead", "Pb (100%)", 11.35, "Shielding", "High-Z lead gamma shield castle"),
            new("G4_Cu", "Copper", "Cu (100%)", 8.96, "Shielding", "Low-Z graded shield inner liner (absorbs tin X-rays)"),
            new("G4_Sn", "Tin", "Sn (100%)", 7.31, "Shielding", "Graded shield intermediate liner (absorbs lead X-rays)"),
            new("G4_Al", "Aluminum", "Al (100%)", 2.70, "General", "Standard housing, counting table, and entrance window"),
            new("G4_Be", "Beryllium", "Be (100%)", 1.85, "General", "Low-Z entrance window for low-energy gamma/X-rays"),
            new("G4_GRAPHITE", "Graphite", "C (100%)", 1.70, "General", "Carbon composite cryostat entrance window"),
            new("G4_WATER", "Water", "H₂O", 1.00, "Sample Matrix", "Standard aqueous calibration sample matrix"),
            new("G4_CONCRETE", "NIST Concrete", "SiO₂ / CaCO₃ / Al₂O₃", 2.30, "General", "Counting room walls, floor, and ceiling"),
            new("G4_POLYETHYLENE", "Polyethylene", "(C₂H₄)ₙ", 0.94, "Sample Matrix", "Sample vials, bottles, and well liner"),
            new("G4_AIR", "Air (Sea Level)", "78% N₂, 21% O₂, 1% Ar", 0.0012, "General", "Cavity atmosphere at standard temperature/pressure")
        };

        public static List<CustomMaterialDefinition> CreateDefaultLibrary()
        {
            return new List<CustomMaterialDefinition>
            {
                new("Custom_StainlessSteel_304", "Stainless Steel 304", 8.00, "Shielding", new[]
                {
                    new MaterialElementFraction("Fe", 70.0),
                    new MaterialElementFraction("Cr", 19.0),
                    new MaterialElementFraction("Ni", 9.0),
                    new MaterialElementFraction("Mn", 2.0)
                }),
                new("Custom_Borated_PE_5pct", "Borated Polyethylene (5% B)", 0.95, "Shielding", new[]
                {
                    new MaterialElementFraction("C", 76.5),
                    new MaterialElementFraction("H", 18.5),
                    new MaterialElementFraction("B", 5.0)
                }),
                new("Custom_LeadGlass_SF6", "Heavy Lead Glass (SF-6)", 5.18, "Shielding", new[]
                {
                    new MaterialElementFraction("Pb", 65.0),
                    new MaterialElementFraction("O", 18.0),
                    new MaterialElementFraction("Si", 13.0),
                    new MaterialElementFraction("K", 4.0)
                }),
                new("Custom_Pyrex_Glass", "Pyrex Borosilicate Glass", 2.23, "General", new[]
                {
                    new MaterialElementFraction("O", 54.0),
                    new MaterialElementFraction("Si", 38.0),
                    new MaterialElementFraction("B", 4.0),
                    new MaterialElementFraction("Na", 3.0),
                    new MaterialElementFraction("Al", 1.0)
                }),
                new("Custom_Soil_Sediment", "Environmental Soil / Sediment", 1.52, "Sample Matrix", new[]
                {
                    new MaterialElementFraction("O", 51.0),
                    new MaterialElementFraction("Si", 33.0),
                    new MaterialElementFraction("Al", 7.0),
                    new MaterialElementFraction("Fe", 4.0),
                    new MaterialElementFraction("Ca", 3.0),
                    new MaterialElementFraction("K", 2.0)
                })
            };
        }
    }
}
