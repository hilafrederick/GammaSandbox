using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;

namespace GammaSandbox.Models;

public enum AppAppearanceMode
{
    FollowSpectrum,
    Light,
    Dark,
    System
}

public enum SpectrumThemePreset
{
    CleanWhite,
    PaperJournal,
    CoolLabSlate,
    MonochromePrint,
    ColorblindSafeLight,
    DarkObsidian,
    DeepNavyBlueprint,
    PureBlackClassic,
    CyberSlate,
    ColorblindSafeDark,
    Custom,
    SolidMcaNavy,
    ClassicNimCrtGreen,
    ClassicNimCrtAmber,
    CleanOutlineTechnical,
    SolidMcaLight,
    StudioIndigo
}

/// <summary>
/// Observable multi-theme palette and line-style configuration for the MCA Spectrum plot.
/// Mirrors <see cref="EventDisplayColorSettings"/> cleanly without triggering simulation invalidations.
/// </summary>
public sealed class SpectrumColorSettings : INotifyPropertyChanged
{
    public const SpectrumThemePreset DefaultPreset = SpectrumThemePreset.StudioIndigo;

    public static readonly IReadOnlyList<string> AppearanceModeOptions = new[]
    {
        "Follow MCA Spectrum (Auto)",
        "Light Mode",
        "Dark Mode",
        "Follow System (OS)"
    };

    public static readonly IReadOnlyList<string> PresetOptions = new[]
    {
        "Clean White (Laboratory Light)",
        "Paper Journal (Warm Vellum)",
        "Cool Lab Slate (Soft Frost)",
        "Monochrome Print (High-Contrast)",
        "Colorblind-Safe Light (Okabe-Ito)",
        "Dark Obsidian / Charcoal",
        "Deep Navy Blueprint",
        "Pure Black Classic (Lab)",
        "Cyber Slate (Midnight Studio)",
        "Colorblind-Safe Dark (Okabe-Ito)",
        "Custom Palette",
        "Solid-Fill MCA Navy (Cyan / Red)",
        "Classic NIM CRT (Phosphor Green)",
        "Classic NIM CRT (Phosphor Amber)",
        "Clean Outline Technical (No Fill)",
        "Solid-Fill MCA Light (Blue / Red)",
        "Modern Light (Indigo / Teal)"
    };

    public SpectrumColorSettings() => ApplyPreset(DefaultPreset);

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

    private SpectrumThemePreset _preset = DefaultPreset;
    public SpectrumThemePreset Preset
    {
        get => _preset;
        set
        {
            if (Enum.IsDefined(value) && SetField(ref _preset, value))
            {
                OnPropertyChanged(nameof(SelectedPresetIndex));
                if (value != SpectrumThemePreset.Custom)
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
                Preset = (SpectrumThemePreset)value;
            }
        }
    }

    private bool _monochrome;
    public bool IsMonochrome => _monochrome;

    // Canvas, Axes, Grid & Legend
    private string _figureBackgroundColorHex = "#FFFFFF";
    public string FigureBackgroundColorHex
    {
        get => _figureBackgroundColorHex;
        set { if (SetColorField(ref _figureBackgroundColorHex, value)) OnPropertyChanged(nameof(FigureBackgroundColor)); }
    }

    private string _dataBackgroundColorHex = "#FFFFFF";
    public string DataBackgroundColorHex
    {
        get => _dataBackgroundColorHex;
        set { if (SetColorField(ref _dataBackgroundColorHex, value)) OnPropertyChanged(nameof(DataBackgroundColor)); }
    }

    private string _axisColorHex = "#334155";
    public string AxisColorHex
    {
        get => _axisColorHex;
        set { if (SetColorField(ref _axisColorHex, value)) OnPropertyChanged(nameof(AxisColor)); }
    }

    private string _axisTextColorHex = "#0F172A";
    public string AxisTextColorHex
    {
        get => _axisTextColorHex;
        set { if (SetColorField(ref _axisTextColorHex, value)) OnPropertyChanged(nameof(AxisTextColor)); }
    }

    private bool _showGridlines = false;
    public bool ShowGridlines
    {
        get => _showGridlines;
        set
        {
            if (SetField(ref _showGridlines, value))
            {
                PromoteToCustom();
            }
        }
    }

    private string _gridColorHex = "#CBD5E1";
    public string GridColorHex
    {
        get => _gridColorHex;
        set { if (SetColorField(ref _gridColorHex, value)) OnPropertyChanged(nameof(GridColor)); }
    }

    private double _gridOpacity = 0.45;
    public double GridOpacity
    {
        get => _gridOpacity;
        set => SetSliderField(ref _gridOpacity, value, 0.05, 0.85, 2);
    }

    private string _legendBackgroundColorHex = "#FFFFFF";
    public string LegendBackgroundColorHex
    {
        get => _legendBackgroundColorHex;
        set { if (SetColorField(ref _legendBackgroundColorHex, value)) OnPropertyChanged(nameof(LegendBackgroundColor)); }
    }

    private string _legendBorderColorHex = "#CBD5E1";
    public string LegendBorderColorHex
    {
        get => _legendBorderColorHex;
        set { if (SetColorField(ref _legendBorderColorHex, value)) OnPropertyChanged(nameof(LegendBorderColor)); }
    }

    private string _legendTextColorHex = "#0F172A";
    public string LegendTextColorHex
    {
        get => _legendTextColorHex;
        set { if (SetColorField(ref _legendTextColorHex, value)) OnPropertyChanged(nameof(LegendTextColor)); }
    }

    // Series & Interactive Overlays
    private string _broadenedStrokeColorHex = "#0369A1";
    public string BroadenedStrokeColorHex
    {
        get => _broadenedStrokeColorHex;
        set { if (SetColorField(ref _broadenedStrokeColorHex, value)) OnPropertyChanged(nameof(BroadenedStrokeColor)); }
    }

    private string _broadenedFillColorHex = "#0EA5E9";
    public string BroadenedFillColorHex
    {
        get => _broadenedFillColorHex;
        set { if (SetColorField(ref _broadenedFillColorHex, value)) OnPropertyChanged(nameof(BroadenedFillColor)); }
    }

    private double _broadenedFillOpacity = 0.15;
    public double BroadenedFillOpacity
    {
        get => _broadenedFillOpacity;
        set => SetSliderField(ref _broadenedFillOpacity, value, 0.0, 1.0, 2);
    }

    private double _broadenedLineWidth = 1.4;
    public double BroadenedLineWidth
    {
        get => _broadenedLineWidth;
        set => SetSliderField(ref _broadenedLineWidth, value, 0.0, 5.0, 1);
    }

    private string _rawStrokeColorHex = "#3B82F6";
    public string RawStrokeColorHex
    {
        get => _rawStrokeColorHex;
        set { if (SetColorField(ref _rawStrokeColorHex, value)) OnPropertyChanged(nameof(RawStrokeColor)); }
    }

    private double _rawLineWidth = 1.0;
    public double RawLineWidth
    {
        get => _rawLineWidth;
        set => SetSliderField(ref _rawLineWidth, value, 0.5, 5.0, 1);
    }

    private string _cursorColorHex = "#EF4444";
    public string CursorColorHex
    {
        get => _cursorColorHex;
        set { if (SetColorField(ref _cursorColorHex, value)) OnPropertyChanged(nameof(CursorColor)); }
    }

    private double _gaussianFitLineWidth = 2.0;
    public double GaussianFitLineWidth
    {
        get => _gaussianFitLineWidth;
        set => SetSliderField(ref _gaussianFitLineWidth, value, 1.0, 5.0, 1);
    }

    private double _gaussianFitOpacity = 0.95;
    public double GaussianFitOpacity
    {
        get => _gaussianFitOpacity;
        set => SetSliderField(ref _gaussianFitOpacity, value, 0.25, 1.0, 2);
    }

    private string _roiLabelTextColorHex = "#0F172A";
    public string RoiLabelTextColorHex
    {
        get => _roiLabelTextColorHex;
        set { if (SetColorField(ref _roiLabelTextColorHex, value)) OnPropertyChanged(nameof(RoiLabelTextColor)); }
    }

    private double _roiSpanFillOpacity = 0.12;
    public double RoiSpanFillOpacity
    {
        get => _roiSpanFillOpacity;
        set => SetSliderField(ref _roiSpanFillOpacity, value, 0.03, 0.40, 2);
    }

    private bool _useUniformRoiColor;
    public bool UseUniformRoiColor
    {
        get => _useUniformRoiColor;
        set
        {
            if (SetField(ref _useUniformRoiColor, value))
            {
                PromoteToCustom();
            }
        }
    }

    private string _roiPeakColorHex = "#FF3344";
    public string RoiPeakColorHex
    {
        get => _roiPeakColorHex;
        set { if (SetColorField(ref _roiPeakColorHex, value)) OnPropertyChanged(nameof(RoiPeakColor)); }
    }

    private string _expectedLineColorHex = "#0284C7";
    public string ExpectedLineColorHex
    {
        get => _expectedLineColorHex;
        set { if (SetColorField(ref _expectedLineColorHex, value)) OnPropertyChanged(nameof(ExpectedLineColor)); }
    }

    private string _expectedBadgeBackgroundColorHex = "#F0F9FF";
    public string ExpectedBadgeBackgroundColorHex
    {
        get => _expectedBadgeBackgroundColorHex;
        set { if (SetColorField(ref _expectedBadgeBackgroundColorHex, value)) OnPropertyChanged(nameof(ExpectedBadgeBackgroundColor)); }
    }

    private string _expectedBadgeTextColorHex = "#0F172A";
    public string ExpectedBadgeTextColorHex
    {
        get => _expectedBadgeTextColorHex;
        set { if (SetColorField(ref _expectedBadgeTextColorHex, value)) OnPropertyChanged(nameof(ExpectedBadgeTextColor)); }
    }

    private double _expectedLineOpacity = 0.80;
    public double ExpectedLineOpacity
    {
        get => _expectedLineOpacity;
        set => SetSliderField(ref _expectedLineOpacity, value, 0.25, 1.0, 2);
    }

    private double _overlayMinContrast = 4.8;
    public double OverlayMinContrast
    {
        get => _overlayMinContrast;
        set => SetSliderField(ref _overlayMinContrast, value, 3.0, 7.5, 1);
    }

    // Resolved Avalonia Colors
    public Color FigureBackgroundColor
    {
        get => ParseColor(_figureBackgroundColorHex, Colors.White);
        set => FigureBackgroundColorHex = ToHexRgb(value);
    }
    public Color DataBackgroundColor
    {
        get => ParseColor(_dataBackgroundColorHex, Colors.White);
        set => DataBackgroundColorHex = ToHexRgb(value);
    }
    public Color AxisColor
    {
        get => ParseColor(_axisColorHex, Color.Parse("#334155"));
        set => AxisColorHex = ToHexRgb(value);
    }
    public Color AxisTextColor
    {
        get => ParseColor(_axisTextColorHex, Color.Parse("#0F172A"));
        set => AxisTextColorHex = ToHexRgb(value);
    }
    public Color GridColor
    {
        get => ParseColor(_gridColorHex, Color.Parse("#CBD5E1"));
        set => GridColorHex = ToHexRgb(value);
    }
    public Color LegendBackgroundColor
    {
        get => ParseColor(_legendBackgroundColorHex, Colors.White);
        set => LegendBackgroundColorHex = ToHexRgb(value);
    }
    public Color LegendBorderColor
    {
        get => ParseColor(_legendBorderColorHex, Color.Parse("#CBD5E1"));
        set => LegendBorderColorHex = ToHexRgb(value);
    }
    public Color LegendTextColor
    {
        get => ParseColor(_legendTextColorHex, Color.Parse("#0F172A"));
        set => LegendTextColorHex = ToHexRgb(value);
    }
    public Color BroadenedStrokeColor
    {
        get => ParseColor(_broadenedStrokeColorHex, Color.Parse("#0284C7"));
        set => BroadenedStrokeColorHex = ToHexRgb(value);
    }
    public Color BroadenedFillColor
    {
        get => ParseColor(_broadenedFillColorHex, Color.Parse("#0EA5E9"));
        set => BroadenedFillColorHex = ToHexRgb(value);
    }
    public Color RawStrokeColor
    {
        get => ParseColor(_rawStrokeColorHex, Color.Parse("#3B82F6"));
        set => RawStrokeColorHex = ToHexRgb(value);
    }
    public Color CursorColor
    {
        get => ParseColor(_cursorColorHex, Color.Parse("#EF4444"));
        set => CursorColorHex = ToHexRgb(value);
    }
    public Color RoiLabelTextColor
    {
        get => ParseColor(_roiLabelTextColorHex, Color.Parse("#0F172A"));
        set => RoiLabelTextColorHex = ToHexRgb(value);
    }
    public Color RoiPeakColor
    {
        get => ParseColor(_roiPeakColorHex, Color.Parse("#FF3344"));
        set => RoiPeakColorHex = ToHexRgb(value);
    }
    public Color ExpectedLineColor
    {
        get => ParseColor(_expectedLineColorHex, Color.Parse("#0284C7"));
        set => ExpectedLineColorHex = ToHexRgb(value);
    }
    public Color ExpectedBadgeBackgroundColor
    {
        get => ParseColor(_expectedBadgeBackgroundColorHex, Color.Parse("#F0F9FF"));
        set => ExpectedBadgeBackgroundColorHex = ToHexRgb(value);
    }
    public Color ExpectedBadgeTextColor
    {
        get => ParseColor(_expectedBadgeTextColorHex, Color.Parse("#0F172A"));
        set => ExpectedBadgeTextColorHex = ToHexRgb(value);
    }

    public bool IsLightCanvas => IsLightColor(DataBackgroundColor);
    public bool IsLightFigure => IsLightColor(FigureBackgroundColor);
    public bool UsesWarmPaper => DataBackgroundColor.R > DataBackgroundColor.B + 4 && DataBackgroundColor.R > 200;

    public void ApplyPreset(SpectrumThemePreset preset)
    {
        if (preset == SpectrumThemePreset.Custom)
        {
            _preset = SpectrumThemePreset.Custom;
            OnPropertyChanged(nameof(Preset));
            OnPropertyChanged(nameof(SelectedPresetIndex));
            return;
        }

        _preset = preset;
        _monochrome = false;
        _showGridlines = false;
        _useUniformRoiColor = false;
        _roiPeakColorHex = "#FF3344";
        _broadenedLineWidth = 1.6;
        _rawLineWidth = 1.1;
        _gaussianFitLineWidth = 2.0;
        _gaussianFitOpacity = 0.95;
        _roiSpanFillOpacity = 0.13;
        _expectedLineOpacity = 0.80;
        _overlayMinContrast = 4.8;

        switch (preset)
        {
            case SpectrumThemePreset.CleanWhite:
                _figureBackgroundColorHex = "#FFFFFF";
                _dataBackgroundColorHex = "#FFFFFF";
                _axisColorHex = "#748196";
                _axisTextColorHex = "#0F172A";
                _gridColorHex = "#E2E8F0";
                _gridOpacity = 0.75;
                _legendBackgroundColorHex = "#FAFBFC";
                _legendBorderColorHex = "#E2E8F0";
                _legendTextColorHex = "#0F172A";
                _broadenedStrokeColorHex = "#1F5FBF";
                _broadenedFillColorHex = "#3B82F6";
                _broadenedFillOpacity = 0.12;
                _broadenedLineWidth = 1.0;
                _rawStrokeColorHex = "#04776C";
                _rawLineWidth = 1.0;
                _cursorColorHex = "#E11D48";
                _roiLabelTextColorHex = "#0F172A";
                _gaussianFitLineWidth = 1.6;
                _roiSpanFillOpacity = 0.09;
                _expectedLineColorHex = "#475569";
                _expectedBadgeBackgroundColorHex = "#F8FAFC";
                _expectedBadgeTextColorHex = "#0F172A";
                break;

            case SpectrumThemePreset.PaperJournal:
                _figureBackgroundColorHex = "#FAF4E8";
                _dataBackgroundColorHex = "#FBF7EE";
                _axisColorHex = "#57473A";
                _axisTextColorHex = "#2A2118";
                _gridColorHex = "#D8CBB8";
                _gridOpacity = 0.55;
                _legendBackgroundColorHex = "#FAF4E8";
                _legendBorderColorHex = "#BFA98E";
                _legendTextColorHex = "#2A2118";
                _broadenedStrokeColorHex = "#1D4ED8";
                _broadenedFillColorHex = "#3B82F6";
                _broadenedFillOpacity = 0.14;
                _rawStrokeColorHex = "#B45309";
                _cursorColorHex = "#B91C1C";
                _roiLabelTextColorHex = "#2A2118";
                _expectedLineColorHex = "#0F766E";
                _expectedBadgeBackgroundColorHex = "#F3EADF";
                _expectedBadgeTextColorHex = "#2A2118";
                break;

            case SpectrumThemePreset.CoolLabSlate:
                _figureBackgroundColorHex = "#F1F5F9";
                _dataBackgroundColorHex = "#F8FAFC";
                _axisColorHex = "#475569";
                _axisTextColorHex = "#0F172A";
                _gridColorHex = "#CBD5E1";
                _gridOpacity = 0.50;
                _legendBackgroundColorHex = "#FFFFFF";
                _legendBorderColorHex = "#94A3B8";
                _legendTextColorHex = "#0F172A";
                _broadenedStrokeColorHex = "#0F766E";
                _broadenedFillColorHex = "#14B8A6";
                _broadenedFillOpacity = 0.16;
                _rawStrokeColorHex = "#4338CA";
                _cursorColorHex = "#E11D48";
                _roiLabelTextColorHex = "#0F172A";
                _expectedLineColorHex = "#0369A1";
                _expectedBadgeBackgroundColorHex = "#EFF6FF";
                _expectedBadgeTextColorHex = "#0F172A";
                break;

            case SpectrumThemePreset.MonochromePrint:
                _monochrome = true;
                _figureBackgroundColorHex = "#FFFFFF";
                _dataBackgroundColorHex = "#FFFFFF";
                _axisColorHex = "#000000";
                _axisTextColorHex = "#000000";
                _gridColorHex = "#D4D4D4";
                _gridOpacity = 0.45;
                _legendBackgroundColorHex = "#FFFFFF";
                _legendBorderColorHex = "#171717";
                _legendTextColorHex = "#000000";
                _broadenedStrokeColorHex = "#171717";
                _broadenedFillColorHex = "#737373";
                _broadenedFillOpacity = 0.16;
                _broadenedLineWidth = 1.8;
                _rawStrokeColorHex = "#525252";
                _cursorColorHex = "#000000";
                _roiLabelTextColorHex = "#000000";
                _expectedLineColorHex = "#262626";
                _expectedBadgeBackgroundColorHex = "#F5F5F5";
                _expectedBadgeTextColorHex = "#000000";
                _overlayMinContrast = 5.5;
                break;

            case SpectrumThemePreset.ColorblindSafeLight:
                _figureBackgroundColorHex = "#FFFFFF";
                _dataBackgroundColorHex = "#F8FAFC";
                _axisColorHex = "#1E293B";
                _axisTextColorHex = "#0F172A";
                _gridColorHex = "#CBD5E1";
                _gridOpacity = 0.58;
                _legendBackgroundColorHex = "#FFFFFF";
                _legendBorderColorHex = "#94A3B8";
                _legendTextColorHex = "#0F172A";
                _broadenedStrokeColorHex = "#0072B2";
                _broadenedFillColorHex = "#56B4E9";
                _broadenedFillOpacity = 0.18;
                _broadenedLineWidth = 1.8;
                _rawStrokeColorHex = "#D55E00";
                _cursorColorHex = "#8E2463";
                _roiLabelTextColorHex = "#0F172A";
                _expectedLineColorHex = "#0072B2";
                _expectedBadgeBackgroundColorHex = "#EFF6FF";
                _expectedBadgeTextColorHex = "#0F172A";
                break;

            case SpectrumThemePreset.DarkObsidian:
                _figureBackgroundColorHex = "#121316";
                _dataBackgroundColorHex = "#181A20";
                _axisColorHex = "#64748B";
                _axisTextColorHex = "#E2E8F0";
                _gridColorHex = "#334155";
                _gridOpacity = 0.45;
                _legendBackgroundColorHex = "#1E2430";
                _legendBorderColorHex = "#475569";
                _legendTextColorHex = "#F1F5F9";
                _broadenedStrokeColorHex = "#38BDF8";
                _broadenedFillColorHex = "#0284C7";
                _broadenedFillOpacity = 0.22;
                _broadenedLineWidth = 1.7;
                _rawStrokeColorHex = "#F59E0B";
                _cursorColorHex = "#F87171";
                _roiLabelTextColorHex = "#F1F5F9";
                _expectedLineColorHex = "#22D3EE";
                _expectedBadgeBackgroundColorHex = "#1E293B";
                _expectedBadgeTextColorHex = "#F1F5F9";
                break;

            case SpectrumThemePreset.DeepNavyBlueprint:
                _figureBackgroundColorHex = "#071324";
                _dataBackgroundColorHex = "#0B192C";
                _axisColorHex = "#5D87B8";
                _axisTextColorHex = "#E0F2FE";
                _gridColorHex = "#1E3A5F";
                _gridOpacity = 0.55;
                _legendBackgroundColorHex = "#0F233D";
                _legendBorderColorHex = "#3B6699";
                _legendTextColorHex = "#E0F2FE";
                _broadenedStrokeColorHex = "#22D3EE";
                _broadenedFillColorHex = "#0891B2";
                _broadenedFillOpacity = 0.22;
                _broadenedLineWidth = 1.7;
                _rawStrokeColorHex = "#FBBF24";
                _cursorColorHex = "#FB7185";
                _roiLabelTextColorHex = "#E0F2FE";
                _expectedLineColorHex = "#38BDF8";
                _expectedBadgeBackgroundColorHex = "#102A49";
                _expectedBadgeTextColorHex = "#E0F2FE";
                break;

            case SpectrumThemePreset.PureBlackClassic:
                _figureBackgroundColorHex = "#000000";
                _dataBackgroundColorHex = "#000000";
                _axisColorHex = "#94A3B8";
                _axisTextColorHex = "#F8FAFC";
                _gridColorHex = "#262626";
                _gridOpacity = 0.65;
                _legendBackgroundColorHex = "#0F172A";
                _legendBorderColorHex = "#475569";
                _legendTextColorHex = "#F8FAFC";
                _broadenedStrokeColorHex = "#4ADE80";
                _broadenedFillColorHex = "#22C55E";
                _broadenedFillOpacity = 0.20;
                _broadenedLineWidth = 1.8;
                _rawStrokeColorHex = "#FBBF24";
                _cursorColorHex = "#F87171";
                _roiLabelTextColorHex = "#F8FAFC";
                _expectedLineColorHex = "#22D3EE";
                _expectedBadgeBackgroundColorHex = "#111827";
                _expectedBadgeTextColorHex = "#F8FAFC";
                _overlayMinContrast = 5.2;
                break;

            case SpectrumThemePreset.CyberSlate:
                _figureBackgroundColorHex = "#020617";
                _dataBackgroundColorHex = "#0F172A";
                _axisColorHex = "#64748B";
                _axisTextColorHex = "#F1F5F9";
                _gridColorHex = "#1E293B";
                _gridOpacity = 0.55;
                _legendBackgroundColorHex = "#172033";
                _legendBorderColorHex = "#475569";
                _legendTextColorHex = "#F1F5F9";
                _broadenedStrokeColorHex = "#60A5FA";
                _broadenedFillColorHex = "#2563EB";
                _broadenedFillOpacity = 0.22;
                _broadenedLineWidth = 1.7;
                _rawStrokeColorHex = "#34D399";
                _cursorColorHex = "#FB7185";
                _roiLabelTextColorHex = "#F8FAFC";
                _expectedLineColorHex = "#38BDF8";
                _expectedBadgeBackgroundColorHex = "#1E293B";
                _expectedBadgeTextColorHex = "#F8FAFC";
                break;

            case SpectrumThemePreset.ColorblindSafeDark:
                _figureBackgroundColorHex = "#0F1419";
                _dataBackgroundColorHex = "#161B22";
                _axisColorHex = "#8B949E";
                _axisTextColorHex = "#F0F6FC";
                _gridColorHex = "#30363D";
                _gridOpacity = 0.55;
                _legendBackgroundColorHex = "#1C2128";
                _legendBorderColorHex = "#484F58";
                _legendTextColorHex = "#F0F6FC";
                _broadenedStrokeColorHex = "#56B4E9";
                _broadenedFillColorHex = "#0072B2";
                _broadenedFillOpacity = 0.22;
                _broadenedLineWidth = 1.8;
                _rawStrokeColorHex = "#E69F00";
                _cursorColorHex = "#F0E442";
                _roiLabelTextColorHex = "#F0F6FC";
                _expectedLineColorHex = "#56B4E9";
                _expectedBadgeBackgroundColorHex = "#21262D";
                _expectedBadgeTextColorHex = "#F0F6FC";
                break;

            case SpectrumThemePreset.SolidMcaNavy:
                _figureBackgroundColorHex = "#030B2E";
                _dataBackgroundColorHex = "#061447";
                _axisColorHex = "#93C5FD";
                _axisTextColorHex = "#F8FAFC";
                _gridColorHex = "#60A5FA";
                _gridOpacity = 0.28;
                _legendBackgroundColorHex = "#071852";
                _legendBorderColorHex = "#60A5FA";
                _legendTextColorHex = "#F8FAFC";
                _broadenedStrokeColorHex = "#00E5FF";
                _broadenedFillColorHex = "#00E5FF";
                _broadenedFillOpacity = 1.0;
                _broadenedLineWidth = 0.0;
                _rawStrokeColorHex = "#FDE047";
                _rawLineWidth = 1.3;
                _cursorColorHex = "#FF3344";
                _useUniformRoiColor = true;
                _roiPeakColorHex = "#FF3344";
                _roiLabelTextColorHex = "#FFFFFF";
                _roiSpanFillOpacity = 0.16;
                _gaussianFitLineWidth = 2.4;
                _gaussianFitOpacity = 1.0;
                _expectedLineColorHex = "#E0F2FE";
                _expectedBadgeBackgroundColorHex = "#0B2163";
                _expectedBadgeTextColorHex = "#F8FAFC";
                break;

            case SpectrumThemePreset.ClassicNimCrtGreen:
                _figureBackgroundColorHex = "#000000";
                _dataBackgroundColorHex = "#000000";
                _axisColorHex = "#4ADE80";
                _axisTextColorHex = "#DCFCE7";
                _gridColorHex = "#22C55E";
                _gridOpacity = 0.30;
                _legendBackgroundColorHex = "#051209";
                _legendBorderColorHex = "#22C55E";
                _legendTextColorHex = "#DCFCE7";
                _broadenedStrokeColorHex = "#22E55A";
                _broadenedFillColorHex = "#22E55A";
                _broadenedFillOpacity = 1.0;
                _broadenedLineWidth = 0.0;
                _rawStrokeColorHex = "#38BDF8";
                _rawLineWidth = 1.3;
                _cursorColorHex = "#FF453A";
                _useUniformRoiColor = true;
                _roiPeakColorHex = "#FF8A00";
                _roiLabelTextColorHex = "#F0FDF4";
                _roiSpanFillOpacity = 0.16;
                _gaussianFitLineWidth = 2.3;
                _gaussianFitOpacity = 1.0;
                _expectedLineColorHex = "#A7F3D0";
                _expectedBadgeBackgroundColorHex = "#061C0E";
                _expectedBadgeTextColorHex = "#ECFDF5";
                break;

            case SpectrumThemePreset.ClassicNimCrtAmber:
                _figureBackgroundColorHex = "#050300";
                _dataBackgroundColorHex = "#000000";
                _axisColorHex = "#F59E0B";
                _axisTextColorHex = "#FEF3C7";
                _gridColorHex = "#D97706";
                _gridOpacity = 0.30;
                _legendBackgroundColorHex = "#120B02";
                _legendBorderColorHex = "#D97706";
                _legendTextColorHex = "#FEF3C7";
                _broadenedStrokeColorHex = "#FFB000";
                _broadenedFillColorHex = "#FFB000";
                _broadenedFillOpacity = 1.0;
                _broadenedLineWidth = 0.0;
                _rawStrokeColorHex = "#38BDF8";
                _rawLineWidth = 1.3;
                _cursorColorHex = "#38BDF8";
                _useUniformRoiColor = true;
                _roiPeakColorHex = "#FF2E4C";
                _roiLabelTextColorHex = "#FFFBEB";
                _roiSpanFillOpacity = 0.16;
                _gaussianFitLineWidth = 2.3;
                _gaussianFitOpacity = 1.0;
                _expectedLineColorHex = "#FDE68A";
                _expectedBadgeBackgroundColorHex = "#1C1204";
                _expectedBadgeTextColorHex = "#FFFBEB";
                break;

            case SpectrumThemePreset.CleanOutlineTechnical:
                _figureBackgroundColorHex = "#FFFFFF";
                _dataBackgroundColorHex = "#FFFFFF";
                _axisColorHex = "#1E293B";
                _axisTextColorHex = "#0F172A";
                _gridColorHex = "#CBD5E1";
                _gridOpacity = 0.48;
                _legendBackgroundColorHex = "#FFFFFF";
                _legendBorderColorHex = "#94A3B8";
                _legendTextColorHex = "#0F172A";
                _broadenedStrokeColorHex = "#004C99";
                _broadenedFillColorHex = "#3B82F6";
                _broadenedFillOpacity = 0.0;
                _broadenedLineWidth = 1.8;
                _rawStrokeColorHex = "#DC2626";
                _rawLineWidth = 1.1;
                _cursorColorHex = "#DC2626";
                _useUniformRoiColor = false;
                _roiPeakColorHex = "#DC2626";
                _roiLabelTextColorHex = "#0F172A";
                _roiSpanFillOpacity = 0.09;
                _gaussianFitLineWidth = 2.1;
                _gaussianFitOpacity = 0.95;
                _expectedLineColorHex = "#0369A1";
                _expectedBadgeBackgroundColorHex = "#F8FAFC";
                _expectedBadgeTextColorHex = "#0F172A";
                break;

            case SpectrumThemePreset.SolidMcaLight:
                _figureBackgroundColorHex = "#F8FAFC";
                _dataBackgroundColorHex = "#FFFFFF";
                _axisColorHex = "#334155";
                _axisTextColorHex = "#0F172A";
                _gridColorHex = "#CBD5E1";
                _gridOpacity = 0.48;
                _legendBackgroundColorHex = "#FFFFFF";
                _legendBorderColorHex = "#94A3B8";
                _legendTextColorHex = "#0F172A";
                _broadenedStrokeColorHex = "#006EC7";
                _broadenedFillColorHex = "#006EC7";
                _broadenedFillOpacity = 1.0;
                _broadenedLineWidth = 0.0;
                _rawStrokeColorHex = "#B45309";
                _rawLineWidth = 1.3;
                _cursorColorHex = "#DC2626";
                _useUniformRoiColor = true;
                _roiPeakColorHex = "#D61F34";
                _roiLabelTextColorHex = "#0F172A";
                _roiSpanFillOpacity = 0.14;
                _gaussianFitLineWidth = 2.4;
                _gaussianFitOpacity = 1.0;
                _expectedLineColorHex = "#0369A1";
                _expectedBadgeBackgroundColorHex = "#EFF6FF";
                _expectedBadgeTextColorHex = "#0F172A";
                break;

            case SpectrumThemePreset.StudioIndigo:
                _figureBackgroundColorHex = "#FFFFFF";
                _dataBackgroundColorHex = "#FFFFFF";
                _axisColorHex = "#64748B";
                _axisTextColorHex = "#0F172A";
                _gridColorHex = "#E2E8F0";
                _gridOpacity = 0.75;
                _legendBackgroundColorHex = "#F8FAFC";
                _legendBorderColorHex = "#CBD5E1";
                _legendTextColorHex = "#0F172A";
                _broadenedStrokeColorHex = "#4F46E5";
                _broadenedFillColorHex = "#6366F1";
                _broadenedFillOpacity = 0.22;
                _broadenedLineWidth = 1.8;
                _rawStrokeColorHex = "#0D9488";
                _rawLineWidth = 1.2;
                _cursorColorHex = "#E11D48";
                _roiLabelTextColorHex = "#0F172A";
                _expectedLineColorHex = "#0284C7";
                _expectedBadgeBackgroundColorHex = "#F0F9FF";
                _expectedBadgeTextColorHex = "#0F172A";
                break;
        }

        OnPropertyChanged(nameof(Preset));
        OnPropertyChanged(nameof(SelectedPresetIndex));
        NotifyAllProperties();
    }

    public void ResetToDefaults() => ApplyPreset(DefaultPreset);

    public Color EnsureReadableAgainstData(Color candidate, double? minContrastOverride = null)
    {
        double target = minContrastOverride ?? _overlayMinContrast;
        Color mapped = IsMonochrome ? Gray(candidate) : candidate;
        return EnsureContrast(mapped, DataBackgroundColor, target);
    }

    public Color EnsureContrast(Color foreground, Color background, double minContrast)
    {
        if (ContrastRatio(foreground, background) >= minContrast) return foreground;

        // Move monotonically toward white on dark canvases or deep slate-black on light canvases
        // while preserving hue as much as possible.
        Color anchor = IsLightColor(background) ? Color.FromRgb(12, 18, 28) : Colors.White;
        if (ContrastRatio(anchor, background) < minContrast)
        {
            anchor = IsLightColor(background) ? Colors.Black : Colors.White;
        }

        double lo = 0.0, hi = 1.0;
        Color best = anchor;
        for (int iter = 0; iter < 12; iter++)
        {
            double mid = (lo + hi) * 0.5;
            Color probe = Color.FromRgb(
                (byte)Math.Round(foreground.R + (anchor.R - foreground.R) * mid),
                (byte)Math.Round(foreground.G + (anchor.G - foreground.G) * mid),
                (byte)Math.Round(foreground.B + (anchor.B - foreground.B) * mid));
            if (ContrastRatio(probe, background) >= minContrast)
            {
                best = probe;
                hi = mid;
            }
            else
            {
                lo = mid;
            }
        }
        return best;
    }

    public static bool IsLightColor(Color c) => (c.R * 0.299 + c.G * 0.587 + c.B * 0.114) > 130.0;

    public static double ContrastRatio(Color a, Color b)
    {
        static double Ch(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        static double Lum(Color c) => 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        double l1 = Lum(a);
        double l2 = Lum(b);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    public static ScottPlot.Color ToScottPlot(Color c, double alpha = 1.0)
    {
        byte a = (byte)Math.Round(Math.Clamp(alpha, 0.0, 1.0) * c.A);
        return new ScottPlot.Color(c.R, c.G, c.B, a);
    }

    public static Color Gray(Color color)
    {
        byte gray = (byte)Math.Round(0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B);
        return Color.FromArgb(color.A, gray, gray, gray);
    }

    public SpectrumColorSettings Clone()
    {
        return new SpectrumColorSettings
        {
            _preset = _preset,
            _monochrome = _monochrome,
            _figureBackgroundColorHex = _figureBackgroundColorHex,
            _dataBackgroundColorHex = _dataBackgroundColorHex,
            _axisColorHex = _axisColorHex,
            _axisTextColorHex = _axisTextColorHex,
            _showGridlines = _showGridlines,
            _gridColorHex = _gridColorHex,
            _gridOpacity = _gridOpacity,
            _legendBackgroundColorHex = _legendBackgroundColorHex,
            _legendBorderColorHex = _legendBorderColorHex,
            _legendTextColorHex = _legendTextColorHex,
            _broadenedStrokeColorHex = _broadenedStrokeColorHex,
            _broadenedFillColorHex = _broadenedFillColorHex,
            _broadenedFillOpacity = _broadenedFillOpacity,
            _broadenedLineWidth = _broadenedLineWidth,
            _rawStrokeColorHex = _rawStrokeColorHex,
            _rawLineWidth = _rawLineWidth,
            _cursorColorHex = _cursorColorHex,
            _gaussianFitLineWidth = _gaussianFitLineWidth,
            _gaussianFitOpacity = _gaussianFitOpacity,
            _roiLabelTextColorHex = _roiLabelTextColorHex,
            _roiSpanFillOpacity = _roiSpanFillOpacity,
            _useUniformRoiColor = _useUniformRoiColor,
            _roiPeakColorHex = _roiPeakColorHex,
            _expectedLineColorHex = _expectedLineColorHex,
            _expectedBadgeBackgroundColorHex = _expectedBadgeBackgroundColorHex,
            _expectedBadgeTextColorHex = _expectedBadgeTextColorHex,
            _expectedLineOpacity = _expectedLineOpacity,
            _overlayMinContrast = _overlayMinContrast
        };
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
        PromoteToCustom();
        return true;
    }

    private bool SetSliderField(ref double field, double value, double min, double max, int decimals, [CallerMemberName] string? propertyName = null)
    {
        if (!double.IsFinite(value)) return false;
        double clamped = Math.Round(Math.Clamp(value, min, max), decimals);
        if (Math.Abs(field - clamped) < Math.Pow(10, -decimals) * 0.25) return false;
        field = clamped;
        OnPropertyChanged(propertyName);
        PromoteToCustom();
        return true;
    }

    private void PromoteToCustom()
    {
        if (_preset != SpectrumThemePreset.Custom)
        {
            _preset = SpectrumThemePreset.Custom;
            OnPropertyChanged(nameof(Preset));
            OnPropertyChanged(nameof(SelectedPresetIndex));
        }
    }

    private void NotifyAllProperties() => OnPropertyChanged(string.Empty);

    private static Color ParseColor(string hex, Color fallback)
    {
        try { return string.IsNullOrWhiteSpace(hex) ? fallback : Color.Parse(hex); }
        catch { return fallback; }
    }

    private static string ToHexRgb(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
