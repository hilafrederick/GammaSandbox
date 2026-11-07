using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;

namespace GammaSandbox.Models;

public enum DisplayThemePreset
{
    CyberSlate,
    HighContrastLab,
    Geant4Classic,
    LightPublication,
    ColorblindSafe,
    SynthwaveNeon,
    TechnicalBlueprint,
    DarkObsidian,
    Custom,
    PaperJournal,
    NordFrost,
    LightBlueprint,
    LightLaboratory
}

public sealed class EventDisplayColorSettings : INotifyPropertyChanged
{
    // Shared with empty/loading viewports so startup uses the same palette as Reset.
    public const string DefaultBackgroundHex = "#020617";
    public const string DefaultGridHex = "#0F172A";
    public const string DefaultCrystalHex = "#3B82F6";

    public EventDisplayColorSettings() => ApplyPreset(DisplayThemePreset.CyberSlate);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    public static readonly IReadOnlyList<string> PresetOptions = new[]
    {
        "Cyber Slate (Default)",
        "High-Contrast Lab",
        "Geant4 / ROOT Classic",
        "Technical Manuscript (Drafting Light)",
        "Colorblind-Safe (Okabe-Ito)",
        "Synthwave Neon",
        "Technical Blueprint",
        "Dark Obsidian",
        "Custom Palette",
        "Academic Monograph (Warm Vellum)",
        "Laboratory Cleanroom (Cool Ice)",
        "Technical Drafting (Blue Ink)",
        "Monochrome Print (High-Contrast)"
    };

    public IReadOnlyList<string> AvailablePresets => PresetOptions;

    private bool _monochrome;
    private DisplayThemePreset _preset = DisplayThemePreset.CyberSlate;
    public DisplayThemePreset Preset
    {
        get => _preset;
        set
        {
            if (Enum.IsDefined(value) && SetField(ref _preset, value))
            {
                OnPropertyChanged(nameof(SelectedPresetIndex));
                if (value != DisplayThemePreset.Custom)
                {
                    ApplyPreset(value);
                }
            }
        }
    }

    public int SelectedPresetIndex
    {
        get => (int)_preset;
        set
        {
            if (value >= 0 && value < PresetOptions.Count && (int)_preset != value)
            {
                Preset = (DisplayThemePreset)value;
            }
        }
    }

    // Geometry Volumes / Cells
    private string _crystalColorHex = string.Empty;
    public string CrystalColorHex
    {
        get => _crystalColorHex;
        set { if (SetColorField(ref _crystalColorHex, value)) { OnPropertyChanged(nameof(CrystalColor)); OnPropertyChanged(nameof(CrystalOutlineColor)); } }
    }

    private string _housingColorHex = string.Empty;
    public string HousingColorHex
    {
        get => _housingColorHex;
        set { if (SetColorField(ref _housingColorHex, value)) OnPropertyChanged(nameof(HousingColor)); }
    }

    private string _cryostatColorHex = string.Empty;
    public string CryostatColorHex
    {
        get => _cryostatColorHex;
        set { if (SetColorField(ref _cryostatColorHex, value)) OnPropertyChanged(nameof(CryostatColor)); }
    }

    private string _shieldLeadColorHex = string.Empty;
    public string ShieldLeadColorHex
    {
        get => _shieldLeadColorHex;
        set { if (SetColorField(ref _shieldLeadColorHex, value)) OnPropertyChanged(nameof(ShieldLeadColor)); }
    }

    private string _shieldCopperColorHex = string.Empty;
    public string ShieldCopperColorHex
    {
        get => _shieldCopperColorHex;
        set { if (SetColorField(ref _shieldCopperColorHex, value)) OnPropertyChanged(nameof(ShieldCopperColor)); }
    }

    private string _shieldTinColorHex = string.Empty;
    public string ShieldTinColorHex
    {
        get => _shieldTinColorHex;
        set { if (SetColorField(ref _shieldTinColorHex, value)) OnPropertyChanged(nameof(ShieldTinColor)); }
    }

    private string _sourceContainerColorHex = string.Empty;
    public string SourceContainerColorHex
    {
        get => _sourceContainerColorHex;
        set { if (SetColorField(ref _sourceContainerColorHex, value)) OnPropertyChanged(nameof(SourceContainerColor)); }
    }

    private string _sourceActiveColorHex = string.Empty;
    public string SourceActiveColorHex
    {
        get => _sourceActiveColorHex;
        set { if (SetColorField(ref _sourceActiveColorHex, value)) OnPropertyChanged(nameof(SourceActiveColor)); }
    }

    private string _wellCavityColorHex = string.Empty;
    public string WellCavityColorHex
    {
        get => _wellCavityColorHex;
        set { if (SetColorField(ref _wellCavityColorHex, value)) OnPropertyChanged(nameof(WellCavityColor)); }
    }

    // Particle Trajectories & Hits
    private string _gammaTrackColorHex = string.Empty;
    public string GammaTrackColorHex
    {
        get => _gammaTrackColorHex;
        set { if (SetColorField(ref _gammaTrackColorHex, value)) OnPropertyChanged(nameof(GammaTrackColor)); }
    }

    private string _electronTrackColorHex = string.Empty;
    public string ElectronTrackColorHex
    {
        get => _electronTrackColorHex;
        set { if (SetColorField(ref _electronTrackColorHex, value)) OnPropertyChanged(nameof(ElectronTrackColor)); }
    }

    private string _positronTrackColorHex = string.Empty;
    public string PositronTrackColorHex
    {
        get => _positronTrackColorHex;
        set { if (SetColorField(ref _positronTrackColorHex, value)) OnPropertyChanged(nameof(PositronTrackColor)); }
    }

    private string _alphaTrackColorHex = string.Empty;
    public string AlphaTrackColorHex
    {
        get => _alphaTrackColorHex;
        set { if (SetColorField(ref _alphaTrackColorHex, value)) OnPropertyChanged(nameof(AlphaTrackColor)); }
    }

    private string _hitMarkerColorHex = string.Empty;
    public string HitMarkerColorHex
    {
        get => _hitMarkerColorHex;
        set { if (SetColorField(ref _hitMarkerColorHex, value)) OnPropertyChanged(nameof(HitMarkerColor)); }
    }

    private string _sourcePointColorHex = string.Empty;
    public string SourcePointColorHex
    {
        get => _sourcePointColorHex;
        set { if (SetColorField(ref _sourcePointColorHex, value)) OnPropertyChanged(nameof(SourcePointColor)); }
    }

    // Particle Track Line Thicknesses (pixels, 0.5 to 8.0)
    private double _gammaTrackThickness;
    public double GammaTrackThickness
    {
        get => _gammaTrackThickness;
        set => SetThicknessField(ref _gammaTrackThickness, value);
    }

    private double _electronTrackThickness;
    public double ElectronTrackThickness
    {
        get => _electronTrackThickness;
        set => SetThicknessField(ref _electronTrackThickness, value);
    }

    private double _positronTrackThickness;
    public double PositronTrackThickness
    {
        get => _positronTrackThickness;
        set => SetThicknessField(ref _positronTrackThickness, value);
    }

    private double _alphaTrackThickness;
    public double AlphaTrackThickness
    {
        get => _alphaTrackThickness;
        set => SetThicknessField(ref _alphaTrackThickness, value);
    }

    // Viewport & Grid
    private string _backgroundColorHex = string.Empty;
    public string BackgroundColorHex
    {
        get => _backgroundColorHex;
        set { if (SetColorField(ref _backgroundColorHex, value)) OnPropertyChanged(nameof(BackgroundColor)); OnPropertyChanged(nameof(CrystalOutlineColor)); }
    }

    private string _gridFloorColorHex = string.Empty;
    public string GridFloorColorHex
    {
        get => _gridFloorColorHex;
        set { if (SetColorField(ref _gridFloorColorHex, value)) OnPropertyChanged(nameof(GridFloorColor)); }
    }

    private bool SetColorField(ref string field, string value, [CallerMemberName] string? propertyName = null)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        string clean = value.Trim();
        if (!clean.StartsWith('#')) clean = "#" + clean;
        if (!Color.TryParse(clean, out var parsed)) return false;
        clean = ToHexRgb(parsed);
        if (field.Equals(clean, StringComparison.OrdinalIgnoreCase)) return false;
        field = clean;
        OnPropertyChanged(propertyName);
        if (_preset != DisplayThemePreset.Custom)
        {
            _preset = DisplayThemePreset.Custom;
            OnPropertyChanged(nameof(Preset));
            OnPropertyChanged(nameof(SelectedPresetIndex));
        }
        return true;
    }

    private bool SetThicknessField(ref double field, double value, [CallerMemberName] string? propertyName = null)
    {
        if (!double.IsFinite(value)) return false;
        double clamped = Math.Round(Math.Clamp(value, 0.5, 8.0), 1);
        if (Math.Abs(field - clamped) < 0.05) return false;
        field = clamped;
        OnPropertyChanged(propertyName);
        if (_preset != DisplayThemePreset.Custom)
        {
            _preset = DisplayThemePreset.Custom;
            OnPropertyChanged(nameof(Preset));
            OnPropertyChanged(nameof(SelectedPresetIndex));
        }
        return true;
    }

    private static string ToHexRgb(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    // Helper Color Objects with Two-Way Setters
    public Color BackgroundColor
    {
        get => ParseColor(_backgroundColorHex);
        set => BackgroundColorHex = ToHexRgb(value);
    }
    public Color GridFloorColor
    {
        get => ParseColor(_gridFloorColorHex);
        set => GridFloorColorHex = ToHexRgb(value);
    }
    public Color CrystalColor
    {
        get => ParseColor(_crystalColorHex);
        set => CrystalColorHex = ToHexRgb(value);
    }
    public Color CrystalOutlineColor
    {
        get
        {
            var c = CrystalColor;
            var bg = BackgroundColor;
            bool light = bg.R * 0.299 + bg.G * 0.587 + bg.B * 0.114 > 130;
            return light
                ? Color.FromRgb((byte)(c.R * 0.65), (byte)(c.G * 0.65), (byte)(c.B * 0.65))
                : Color.FromRgb((byte)Math.Min(255, c.R + 45), (byte)Math.Min(255, c.G + 45), (byte)Math.Min(255, c.B + 45));
        }
    }
    public Color HousingColor
    {
        get => ParseColor(_housingColorHex);
        set => HousingColorHex = ToHexRgb(value);
    }
    public Color CryostatColor
    {
        get => ParseColor(_cryostatColorHex);
        set => CryostatColorHex = ToHexRgb(value);
    }
    public Color ShieldLeadColor
    {
        get => ParseColor(_shieldLeadColorHex);
        set => ShieldLeadColorHex = ToHexRgb(value);
    }
    public Color ShieldCopperColor
    {
        get => ParseColor(_shieldCopperColorHex);
        set => ShieldCopperColorHex = ToHexRgb(value);
    }
    public Color ShieldTinColor
    {
        get => ParseColor(_shieldTinColorHex);
        set => ShieldTinColorHex = ToHexRgb(value);
    }
    public Color SourceContainerColor
    {
        get => ParseColor(_sourceContainerColorHex);
        set => SourceContainerColorHex = ToHexRgb(value);
    }
    public Color SourceActiveColor
    {
        get => ParseColor(_sourceActiveColorHex);
        set => SourceActiveColorHex = ToHexRgb(value);
    }
    public Color WellCavityColor
    {
        get => ParseColor(_wellCavityColorHex);
        set => WellCavityColorHex = ToHexRgb(value);
    }

    public Color GammaTrackColor
    {
        get => ParseColor(_gammaTrackColorHex);
        set => GammaTrackColorHex = ToHexRgb(value);
    }
    public Color ElectronTrackColor
    {
        get => ParseColor(_electronTrackColorHex);
        set => ElectronTrackColorHex = ToHexRgb(value);
    }
    public Color PositronTrackColor
    {
        get => ParseColor(_positronTrackColorHex);
        set => PositronTrackColorHex = ToHexRgb(value);
    }
    public Color AlphaTrackColor
    {
        get => ParseColor(_alphaTrackColorHex);
        set => AlphaTrackColorHex = ToHexRgb(value);
    }
    public Color HitMarkerColor
    {
        get => ParseColor(_hitMarkerColorHex);
        set => HitMarkerColorHex = ToHexRgb(value);
    }
    public Color SourcePointColor
    {
        get => ParseColor(_sourcePointColorHex);
        set => SourcePointColorHex = ToHexRgb(value);
    }

    public static Color ParseColor(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return Colors.White;
        hex = hex.Trim();
        if (!hex.StartsWith('#')) hex = "#" + hex;
        try
        {
            return Color.Parse(hex);
        }
        catch
        {
            return Colors.Gray;
        }
    }

    public void ApplyPreset(DisplayThemePreset preset)
    {
        if (preset == DisplayThemePreset.Custom || !Enum.IsDefined(preset)) return;
        _preset = preset;
        _monochrome = preset == DisplayThemePreset.LightLaboratory;
        switch (preset)
        {
            case DisplayThemePreset.CyberSlate:
                // Hero: electric sapphire, titanium and restrained mint/coral tracks on Slate-950.
                _crystalColorHex = DefaultCrystalHex;
                _housingColorHex = "#94A3B8";
                _cryostatColorHex = "#60A5FA";
                _shieldLeadColorHex = "#334155";
                _shieldCopperColorHex = "#C28B55";
                _shieldTinColorHex = "#CBD5E1";
                _sourceContainerColorHex = "#2DD4BF";
                _sourceActiveColorHex = "#FB7185";
                _wellCavityColorHex = "#E7B66C";
                _gammaTrackColorHex = "#4ADE80";
                _electronTrackColorHex = "#FB7185";
                _positronTrackColorHex = "#7DD3FC";
                _alphaTrackColorHex = "#FBBF24";
                _hitMarkerColorHex = "#FDE68A";
                _sourcePointColorHex = "#C4B5FD";
                _backgroundColorHex = DefaultBackgroundHex;
                _gridFloorColorHex = DefaultGridHex;
                _gammaTrackThickness = 2.0;
                _electronTrackThickness = 1.8;
                _positronTrackThickness = 1.8;
                _alphaTrackThickness = 2.4;
                break;

            case DisplayThemePreset.HighContrastLab:
                // Maximum signal: sulfur-yellow crystal, white casing and heavier tracks on black.
                _crystalColorHex = "#FACC15";
                _housingColorHex = "#E2E8F0";
                _cryostatColorHex = "#38BDF8";
                _shieldLeadColorHex = "#475569";
                _shieldCopperColorHex = "#F97316";
                _shieldTinColorHex = "#E2E8F0";
                _sourceContainerColorHex = "#34D399";
                _sourceActiveColorHex = "#FF0055";
                _wellCavityColorHex = "#FACC15";
                _gammaTrackColorHex = "#00FF66";
                _electronTrackColorHex = "#FF0055";
                _positronTrackColorHex = "#00E5FF";
                _alphaTrackColorHex = "#FFAA00";
                _hitMarkerColorHex = "#FFFF00";
                _sourcePointColorHex = "#FF00FF";
                _backgroundColorHex = "#000000";
                _gridFloorColorHex = "#1F2937";
                _gammaTrackThickness = 2.8;
                _electronTrackThickness = 2.2;
                _positronTrackThickness = 2.2;
                _alphaTrackThickness = 3.2;
                break;

            case DisplayThemePreset.Geant4Classic:
                // Geant4 charge/particle convention: neutral green, negative red, positive blue.
                _crystalColorHex = "#0284C7";
                _housingColorHex = "#94A3B8";
                _cryostatColorHex = "#64748B";
                _shieldLeadColorHex = "#334155";
                _shieldCopperColorHex = "#EA580C";
                _shieldTinColorHex = "#D4D4D8";
                _sourceContainerColorHex = "#475569";
                _sourceActiveColorHex = "#EF4444";
                _wellCavityColorHex = "#F59E0B";
                _gammaTrackColorHex = "#00FF00";
                _electronTrackColorHex = "#FF0000";
                _positronTrackColorHex = "#0000FF";
                _alphaTrackColorHex = "#F97316"; // Application ion accent
                _hitMarkerColorHex = "#FFFF00";
                _sourcePointColorHex = "#9333EA";
                _backgroundColorHex = "#000000"; // Classic black canvas
                _gridFloorColorHex = "#1E293B";
                _gammaTrackThickness = 2.0;
                _electronTrackThickness = 1.8;
                _positronTrackThickness = 1.8;
                _alphaTrackThickness = 2.4;
                break;

            case DisplayThemePreset.LightPublication:
                _crystalColorHex = "#3B82F6";
                _housingColorHex = "#64748B";
                _cryostatColorHex = "#0284C7";
                _shieldLeadColorHex = "#475569";
                _shieldCopperColorHex = "#B45309";
                _shieldTinColorHex = "#94A3B8";
                _sourceContainerColorHex = "#059669";
                _sourceActiveColorHex = "#DC2626";
                _wellCavityColorHex = "#D97706";
                _gammaTrackColorHex = "#15803D";
                _electronTrackColorHex = "#B91C1C";
                _positronTrackColorHex = "#0284C7";
                _alphaTrackColorHex = "#C2410C";
                _hitMarkerColorHex = "#D97706";
                _sourcePointColorHex = "#7E22CE";
                _backgroundColorHex = "#F8FAFC";
                _gridFloorColorHex = "#E2E8F0";
                _gammaTrackThickness = 2.2;
                _electronTrackThickness = 1.8;
                _positronTrackThickness = 1.8;
                _alphaTrackThickness = 2.6;
                break;

            case DisplayThemePreset.ColorblindSafe:
                // Neutral graphite framing; retain the Okabe-Ito particle hues exactly.
                _crystalColorHex = "#CC79A7";
                _housingColorHex = "#A7B0B8";
                _cryostatColorHex = "#56B4E9";
                _shieldLeadColorHex = "#3B434A";
                _shieldCopperColorHex = "#E69F00";
                _shieldTinColorHex = "#CBD5E1";
                _sourceContainerColorHex = "#009E73";
                _sourceActiveColorHex = "#D55E00";
                _wellCavityColorHex = "#E69F00";
                _gammaTrackColorHex = "#56B4E9"; // Sky Blue
                _electronTrackColorHex = "#E69F00"; // Orange
                _positronTrackColorHex = "#009E73"; // Bluish Green
                _alphaTrackColorHex = "#D55E00"; // Vermillion
                _hitMarkerColorHex = "#F0E442"; // Yellow
                _sourcePointColorHex = "#CC79A7"; // Reddish Purple
                _backgroundColorHex = "#151A1E";
                _gridFloorColorHex = "#29313A";
                _gammaTrackThickness = 2.2;
                _electronTrackThickness = 2.0;
                _positronTrackThickness = 2.0;
                _alphaTrackThickness = 2.8;
                break;

            case DisplayThemePreset.SynthwaveNeon:
                // Electric cyan and ultraviolet geometry, laser green/hot-pink tracks.
                _crystalColorHex = "#06B6D4";
                _housingColorHex = "#C026FF";
                _cryostatColorHex = "#38BDF8";
                _shieldLeadColorHex = "#2E1065";
                _shieldCopperColorHex = "#F97316";
                _shieldTinColorHex = "#CBD5E1";
                _sourceContainerColorHex = "#14B8A6";
                _sourceActiveColorHex = "#FF007F";
                _wellCavityColorHex = "#EC4899";
                _gammaTrackColorHex = "#39FF88";
                _electronTrackColorHex = "#FF3B8D";
                _positronTrackColorHex = "#00F0FF";
                _alphaTrackColorHex = "#FBBF24";
                _hitMarkerColorHex = "#FFFFFF";
                _sourcePointColorHex = "#D946EF";
                _backgroundColorHex = "#0A0718";
                _gridFloorColorHex = "#160F2E";
                _gammaTrackThickness = 2.2;
                _electronTrackThickness = 2.0;
                _positronTrackThickness = 2.0;
                _alphaTrackThickness = 2.6;
                break;

            case DisplayThemePreset.TechnicalBlueprint:
                // Deep drafting navy, steel-blue structures and cyan construction lines.
                _crystalColorHex = "#38BDF8";
                _housingColorHex = "#718EA8";
                _cryostatColorHex = "#497BA3";
                _shieldLeadColorHex = "#1E293B";
                _shieldCopperColorHex = "#B38B59";
                _shieldTinColorHex = "#A6BFD1";
                _sourceContainerColorHex = "#0EA5E9";
                _sourceActiveColorHex = "#EF4444";
                _wellCavityColorHex = "#F59E0B";
                _gammaTrackColorHex = "#22C55E";
                _electronTrackColorHex = "#F97316";
                _positronTrackColorHex = "#38BDF8";
                _alphaTrackColorHex = "#FACC15";
                _hitMarkerColorHex = "#38BDF8";
                _sourcePointColorHex = "#C084FC";
                _backgroundColorHex = "#0B192C";
                _gridFloorColorHex = "#183B5E";
                _gammaTrackThickness = 2.0;
                _electronTrackThickness = 1.8;
                _positronTrackThickness = 1.8;
                _alphaTrackThickness = 2.4;
                break;

            // Stable enum IDs retain saved selections; labels describe the new personas.
            case DisplayThemePreset.PaperJournal:
                ApplyLightPalette("#FAF7F0", "#E5DDCE", "#8B7355", "#62594E", "#403B35",
                    "#365B35", "#9A3E2B", "#69518A", "#845119");
                _cryostatColorHex = "#786B58";
                _shieldCopperColorHex = "#995C30";
                _shieldTinColorHex = "#8C8374";
                _sourceContainerColorHex = "#756448";
                _sourceActiveColorHex = "#9A3E2B";
                _sourcePointColorHex = "#79554C";
                _wellCavityColorHex = "#795A30";
                break;
            case DisplayThemePreset.NordFrost:
                ApplyLightPalette("#F1F5F9", "#DCE6ED", "#4D8196", "#778693", "#34414C",
                    "#007C5C", "#C02455", "#006AB3", "#7741A6");
                _sourceContainerColorHex = "#087E8B";
                _sourceActiveColorHex = "#BC2150";
                _cryostatColorHex = "#5E8A9D";
                _shieldTinColorHex = "#8C9DA8";
                _wellCavityColorHex = "#006C82";
                break;
            case DisplayThemePreset.LightBlueprint:
                ApplyLightPalette("#F3F7FC", "#D5E1EF", "#245A85", "#334E68", "#183B56",
                    "#136B46", "#B4233D", "#175CD3", "#93451A");
                _sourceContainerColorHex = "#246A84";
                _cryostatColorHex = "#254B70";
                break;
            case DisplayThemePreset.LightLaboratory:
                ApplyLightPalette("#FFFFFF", "#E0E0E0", "#707070", "#444444", "#303030",
                    "#000000", "#333333", "#555555", "#181818");
                _cryostatColorHex = "#505050";
                _shieldCopperColorHex = "#656565";
                _shieldTinColorHex = "#999999";
                _sourceContainerColorHex = "#777777";
                _sourceActiveColorHex = "#111111";
                _wellCavityColorHex = "#333333";
                _hitMarkerColorHex = "#000000";
                _sourcePointColorHex = "#202020";
                _gammaTrackThickness = 2.8;
                _electronTrackThickness = _positronTrackThickness = 2.4;
                _alphaTrackThickness = 3.2;
                break;

            case DisplayThemePreset.DarkObsidian:
                // Warm volcanic charcoal: amethyst, stone and ember copper, without icy blue casing.
                _crystalColorHex = "#A855F7";
                _housingColorHex = "#A8A29E";
                _cryostatColorHex = "#B78A62";
                _shieldLeadColorHex = "#292524";
                _shieldCopperColorHex = "#D38A52";
                _shieldTinColorHex = "#A8A29E";
                _sourceContainerColorHex = "#9B85B9";
                _sourceActiveColorHex = "#FB7185";
                _wellCavityColorHex = "#D99B5E";
                _gammaTrackColorHex = "#86CFA5";
                _electronTrackColorHex = "#FB7185";
                _positronTrackColorHex = "#C4B5FD";
                _alphaTrackColorHex = "#FDBA74";
                _hitMarkerColorHex = "#FDE68A";
                _sourcePointColorHex = "#D8B4FE";
                _backgroundColorHex = "#121113";
                _gridFloorColorHex = "#292125";
                _gammaTrackThickness = 2.0;
                _electronTrackThickness = 1.8;
                _positronTrackThickness = 1.8;
                _alphaTrackThickness = 2.4;
                break;
        }

        OnPropertyChanged(nameof(Preset));
        OnPropertyChanged(nameof(SelectedPresetIndex));
        NotifyAllProperties();
    }

    private void ApplyLightPalette(string background, string grid, string crystal, string housing,
        string lead, string gamma, string electron, string positron, string alpha)
    {
        _backgroundColorHex = background;
        _gridFloorColorHex = grid;
        _crystalColorHex = crystal;
        _housingColorHex = housing;
        _cryostatColorHex = "#365E7D";
        _shieldLeadColorHex = lead;
        _shieldCopperColorHex = "#8B4513";
        _shieldTinColorHex = "#64748B";
        _sourceContainerColorHex = "#0E6775";
        _sourceActiveColorHex = "#B91C1C";
        _wellCavityColorHex = "#8A5800";
        _gammaTrackColorHex = gamma;
        _electronTrackColorHex = electron;
        _positronTrackColorHex = positron;
        _alphaTrackColorHex = alpha;
        _hitMarkerColorHex = "#8A5800";
        _sourcePointColorHex = "#752B90";
        _gammaTrackThickness = 2.2;
        _electronTrackThickness = _positronTrackThickness = 2.0;
        _alphaTrackThickness = 2.6;
    }

    public bool IsMonochrome => _monochrome;

    public bool UsesWarmPaper => BackgroundColor.R > BackgroundColor.B + 4 && BackgroundColor.R > 200;

    public Color RenderTextColor(Color color) => UsesWarmPaper
        ? Color.FromArgb(color.A, 70, 60, 49) : RenderColor(color);

    // Decorations, material cues and axis labels must also print in grayscale.
    public Color RenderColor(Color color)
    {
        if (!IsMonochrome) return color;
        byte gray = (byte)Math.Round(0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B);
        return Color.FromArgb(color.A, gray, gray, gray);
    }

    public void ResetToDefaults()
    {
        ApplyPreset(DisplayThemePreset.CyberSlate);
    }

    // Empty property name refreshes all bindings and schedules one geometry update,
    // instead of dozens of invalidations for a single preset selection.
    private void NotifyAllProperties() => OnPropertyChanged(string.Empty);

    public EventDisplayColorSettings Clone()
    {
        return new EventDisplayColorSettings
        {
            _preset = this._preset,
            _monochrome = this._monochrome,
            _crystalColorHex = this._crystalColorHex,
            _housingColorHex = this._housingColorHex,
            _cryostatColorHex = this._cryostatColorHex,
            _shieldLeadColorHex = this._shieldLeadColorHex,
            _shieldCopperColorHex = this._shieldCopperColorHex,
            _shieldTinColorHex = this._shieldTinColorHex,
            _sourceContainerColorHex = this._sourceContainerColorHex,
            _sourceActiveColorHex = this._sourceActiveColorHex,
            _wellCavityColorHex = this._wellCavityColorHex,
            _gammaTrackColorHex = this._gammaTrackColorHex,
            _electronTrackColorHex = this._electronTrackColorHex,
            _positronTrackColorHex = this._positronTrackColorHex,
            _alphaTrackColorHex = this._alphaTrackColorHex,
            _hitMarkerColorHex = this._hitMarkerColorHex,
            _sourcePointColorHex = this._sourcePointColorHex,
            _backgroundColorHex = this._backgroundColorHex,
            _gridFloorColorHex = this._gridFloorColorHex,
            _gammaTrackThickness = this._gammaTrackThickness,
            _electronTrackThickness = this._electronTrackThickness,
            _positronTrackThickness = this._positronTrackThickness,
            _alphaTrackThickness = this._alphaTrackThickness
        };
    }
}
