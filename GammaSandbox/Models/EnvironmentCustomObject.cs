using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace GammaSandbox.Models;

/// <summary>
/// Canonical shape discriminators for user-defined 3D primitive environment objects.
/// </summary>
public static class EnvironmentObjectShapes
{
    public const string Cylinder = "cylinder";
    public const string Tube = "tube";
    public const string Cone = "cone";
    public const string Sphere = "sphere";
    public const string Box = "box";
    public const string HollowBox = "hollow_box";

    public static readonly IReadOnlyList<string> All = new[]
    {
        Cylinder,
        Tube,
        Cone,
        Sphere,
        Box,
        HollowBox
    };

    public static string Normalize(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim().ToLowerInvariant();

    public static bool IsKnown(string? value)
    {
        string normalized = Normalize(value);
        return normalized is Cylinder or Tube or Cone or Sphere or Box or HollowBox;
    }
}

/// <summary>
/// Open-end wall topologies for <see cref="EnvironmentObjectShapes.HollowBox"/>.
/// </summary>
public static class EnvironmentObjectOpenEnds
{
    public const string None = "none";
    public const string ZEnds = "z_ends";

    public static readonly IReadOnlyList<string> All = new[]
    {
        None,
        ZEnds
    };

    public static string Normalize(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim().ToLowerInvariant();

    public static bool IsKnown(string? value)
    {
        string normalized = Normalize(value);
        return normalized is None or ZEnds;
    }
}

/// <summary>
/// Structured parameter validation failure for an <see cref="EnvironmentCustomObject"/>.
/// </summary>
public sealed record EnvironmentObjectValidationError(string PropertyName, string Message);

/// <summary>
/// Arbitrary 3D primitive obstacle, collimator, mount, or shielding piece placed in the Geant4 world volume.
/// </summary>
/// <remarks>
/// Canonical coordinate &amp; transform convention:
/// - World units are mm and degrees.
/// - Local solid is centered at (0, 0, 0) with cylinder/tube/cone axis along local +Z.
/// - Active local-to-world transform applies intrinsic Euler Z-Y-X rotation
///   <c>R = Rz(RotZDeg) * Ry(RotYDeg) * Rx(RotXDeg)</c>, followed by translation <c>(XMm, YMm, ZMm)</c>.
/// </remarks>
public sealed class EnvironmentCustomObject : INotifyPropertyChanged
{
    private string _id = string.Empty;
    private string _name = string.Empty;
    private bool _isEnabled = true;
    private string _colorHex = "#64748B";
    private string _shape = EnvironmentObjectShapes.Cylinder;
    private string _materialId = "G4_Pb";

    private double _radiusMm;
    private double _innerRadiusMm;
    private double _outerRadiusMm;
    private double _heightMm;
    private double _startPhiDeg;
    private double _deltaPhiDeg = 360.0;

    private double _innerRadiusBottomMm;
    private double _outerRadiusBottomMm;
    private double _innerRadiusTopMm;
    private double _outerRadiusTopMm;

    private double _sizeXMm;
    private double _sizeYMm;
    private double _sizeZMm;
    private double _outerSizeXMm;
    private double _outerSizeYMm;
    private double _outerSizeZMm;
    private double _wallThicknessMm;
    private string _openEnds = EnvironmentObjectOpenEnds.None;

    private double _xMm;
    private double _yMm;
    private double _zMm;
    private double _rotXDeg;
    private double _rotYDeg;
    private double _rotZDeg;

    public event PropertyChangedEventHandler? PropertyChanged;

    [JsonPropertyName("preset_object")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsPresetObject { get; set; }

    [JsonPropertyName("accessory_object")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsAccessoryObject { get; set; }

    [JsonPropertyName("id")]
    public string Id
    {
        get => _id;
        set => SetField(ref _id, value ?? string.Empty);
    }

    [JsonPropertyName("name")]
    public string Name
    {
        get => _name;
        set => SetField(ref _name, value ?? string.Empty);
    }

    [JsonPropertyName("enabled")]
    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetField(ref _isEnabled, value);
    }

    [JsonPropertyName("color_hex")]
    public string ColorHex
    {
        get => _colorHex;
        set
        {
            if (SetField(ref _colorHex, value ?? string.Empty))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SafeColorHex)));
            }
        }
    }

    [JsonIgnore]
    public string SafeColorHex
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_colorHex))
            {
                string trimmed = _colorHex.Trim();
                if (trimmed.StartsWith('#') && (trimmed.Length == 4 || trimmed.Length == 7 || trimmed.Length == 9))
                {
                    bool validHex = true;
                    for (int i = 1; i < trimmed.Length; i++)
                    {
                        if (!Uri.IsHexDigit(trimmed[i]))
                        {
                            validHex = false;
                            break;
                        }
                    }
                    if (validHex) return trimmed;
                }
            }
            return "#64748B";
        }
    }

    [JsonPropertyName("shape")]
    public string Shape
    {
        get => _shape;
        set => SetField(ref _shape, value ?? string.Empty);
    }

    [JsonPropertyName("material")]
    public string MaterialId
    {
        get => _materialId;
        set => SetField(ref _materialId, value ?? string.Empty);
    }

    [JsonPropertyName("radius_mm")]
    public double RadiusMm
    {
        get => _radiusMm;
        set => SetDoubleField(ref _radiusMm, value);
    }

    [JsonPropertyName("inner_radius_mm")]
    public double InnerRadiusMm
    {
        get => _innerRadiusMm;
        set => SetDoubleField(ref _innerRadiusMm, value);
    }

    [JsonPropertyName("outer_radius_mm")]
    public double OuterRadiusMm
    {
        get => _outerRadiusMm;
        set => SetDoubleField(ref _outerRadiusMm, value);
    }

    [JsonPropertyName("height_mm")]
    public double HeightMm
    {
        get => _heightMm;
        set => SetDoubleField(ref _heightMm, value);
    }

    [JsonPropertyName("start_phi_deg")]
    public double StartPhiDeg
    {
        get => _startPhiDeg;
        set => SetDoubleField(ref _startPhiDeg, value);
    }

    [JsonPropertyName("delta_phi_deg")]
    public double DeltaPhiDeg
    {
        get => _deltaPhiDeg;
        set => SetDoubleField(ref _deltaPhiDeg, value);
    }

    [JsonPropertyName("inner_radius_bottom_mm")]
    public double InnerRadiusBottomMm
    {
        get => _innerRadiusBottomMm;
        set => SetDoubleField(ref _innerRadiusBottomMm, value);
    }

    [JsonPropertyName("outer_radius_bottom_mm")]
    public double OuterRadiusBottomMm
    {
        get => _outerRadiusBottomMm;
        set => SetDoubleField(ref _outerRadiusBottomMm, value);
    }

    [JsonPropertyName("inner_radius_top_mm")]
    public double InnerRadiusTopMm
    {
        get => _innerRadiusTopMm;
        set => SetDoubleField(ref _innerRadiusTopMm, value);
    }

    [JsonPropertyName("outer_radius_top_mm")]
    public double OuterRadiusTopMm
    {
        get => _outerRadiusTopMm;
        set => SetDoubleField(ref _outerRadiusTopMm, value);
    }

    [JsonPropertyName("size_x_mm")]
    public double SizeXMm
    {
        get => _sizeXMm;
        set => SetDoubleField(ref _sizeXMm, value);
    }

    [JsonPropertyName("size_y_mm")]
    public double SizeYMm
    {
        get => _sizeYMm;
        set => SetDoubleField(ref _sizeYMm, value);
    }

    [JsonPropertyName("size_z_mm")]
    public double SizeZMm
    {
        get => _sizeZMm;
        set => SetDoubleField(ref _sizeZMm, value);
    }

    [JsonPropertyName("outer_size_x_mm")]
    public double OuterSizeXMm
    {
        get => _outerSizeXMm;
        set => SetDoubleField(ref _outerSizeXMm, value);
    }

    [JsonPropertyName("outer_size_y_mm")]
    public double OuterSizeYMm
    {
        get => _outerSizeYMm;
        set => SetDoubleField(ref _outerSizeYMm, value);
    }

    [JsonPropertyName("outer_size_z_mm")]
    public double OuterSizeZMm
    {
        get => _outerSizeZMm;
        set => SetDoubleField(ref _outerSizeZMm, value);
    }

    [JsonPropertyName("wall_thickness_mm")]
    public double WallThicknessMm
    {
        get => _wallThicknessMm;
        set => SetDoubleField(ref _wallThicknessMm, value);
    }

    [JsonPropertyName("open_ends")]
    public string OpenEnds
    {
        get => _openEnds;
        set => SetField(ref _openEnds, value ?? string.Empty);
    }

    [JsonPropertyName("x_mm")]
    public double XMm
    {
        get => _xMm;
        set => SetDoubleField(ref _xMm, value);
    }

    [JsonPropertyName("y_mm")]
    public double YMm
    {
        get => _yMm;
        set => SetDoubleField(ref _yMm, value);
    }

    [JsonPropertyName("z_mm")]
    public double ZMm
    {
        get => _zMm;
        set => SetDoubleField(ref _zMm, value);
    }

    [JsonPropertyName("rot_x_deg")]
    public double RotXDeg
    {
        get => _rotXDeg;
        set => SetDoubleField(ref _rotXDeg, value);
    }

    [JsonPropertyName("rot_y_deg")]
    public double RotYDeg
    {
        get => _rotYDeg;
        set => SetDoubleField(ref _rotYDeg, value);
    }

    [JsonPropertyName("rot_z_deg")]
    public double RotZDeg
    {
        get => _rotZDeg;
        set => SetDoubleField(ref _rotZDeg, value);
    }

    /// <summary>
    /// Returns true if the property only changes UI presentation (labels/colors) without affecting Geant4 physics geometry.
    /// </summary>
    public static bool IsCosmeticPropertyName(string? propertyName)
        => propertyName is nameof(Name) or nameof(ColorHex);

    /// <summary>
    /// Resolves effective inner and outer radii for <see cref="EnvironmentObjectShapes.Sphere"/>,
    /// supporting either <see cref="OuterRadiusMm"/> or solid-convenience <see cref="RadiusMm"/>.
    /// </summary>
    public (double InnerRadiusMm, double OuterRadiusMm) ResolveEffectiveSphereRadii()
    {
        double outer = OuterRadiusMm > 0.0 ? OuterRadiusMm : RadiusMm;
        return (InnerRadiusMm, outer);
    }

    public EnvironmentCustomObject Clone() => new()
    {
        IsPresetObject = IsPresetObject,
        IsAccessoryObject = IsAccessoryObject,
        _id = _id,
        _name = _name,
        _isEnabled = _isEnabled,
        _colorHex = _colorHex,
        _shape = _shape,
        _materialId = _materialId,
        _radiusMm = _radiusMm,
        _innerRadiusMm = _innerRadiusMm,
        _outerRadiusMm = _outerRadiusMm,
        _heightMm = _heightMm,
        _startPhiDeg = _startPhiDeg,
        _deltaPhiDeg = _deltaPhiDeg,
        _innerRadiusBottomMm = _innerRadiusBottomMm,
        _outerRadiusBottomMm = _outerRadiusBottomMm,
        _innerRadiusTopMm = _innerRadiusTopMm,
        _outerRadiusTopMm = _outerRadiusTopMm,
        _sizeXMm = _sizeXMm,
        _sizeYMm = _sizeYMm,
        _sizeZMm = _sizeZMm,
        _outerSizeXMm = _outerSizeXMm,
        _outerSizeYMm = _outerSizeYMm,
        _outerSizeZMm = _outerSizeZMm,
        _wallThicknessMm = _wallThicknessMm,
        _openEnds = _openEnds,
        _xMm = _xMm,
        _yMm = _yMm,
        _zMm = _zMm,
        _rotXDeg = _rotXDeg,
        _rotYDeg = _rotYDeg,
        _rotZDeg = _rotZDeg
    };

    /// <summary>
    /// Compares all Geant4-significant geometry, dimension, material, and transform fields.
    /// Explicitly ignores visual metadata (<see cref="Id"/>, <see cref="Name"/>, <see cref="ColorHex"/>).
    /// </summary>
    public bool GeometryAndMaterialEquals(EnvironmentCustomObject? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;

        return string.Equals(EnvironmentObjectShapes.Normalize(_shape), EnvironmentObjectShapes.Normalize(other._shape), StringComparison.Ordinal) &&
               string.Equals(_materialId, other._materialId, StringComparison.Ordinal) &&
               DoubleEquals(_radiusMm, other._radiusMm) &&
               DoubleEquals(_innerRadiusMm, other._innerRadiusMm) &&
               DoubleEquals(_outerRadiusMm, other._outerRadiusMm) &&
               DoubleEquals(_heightMm, other._heightMm) &&
               DoubleEquals(_startPhiDeg, other._startPhiDeg) &&
               DoubleEquals(_deltaPhiDeg, other._deltaPhiDeg) &&
               DoubleEquals(_innerRadiusBottomMm, other._innerRadiusBottomMm) &&
               DoubleEquals(_outerRadiusBottomMm, other._outerRadiusBottomMm) &&
               DoubleEquals(_innerRadiusTopMm, other._innerRadiusTopMm) &&
               DoubleEquals(_outerRadiusTopMm, other._outerRadiusTopMm) &&
               DoubleEquals(_sizeXMm, other._sizeXMm) &&
               DoubleEquals(_sizeYMm, other._sizeYMm) &&
               DoubleEquals(_sizeZMm, other._sizeZMm) &&
               DoubleEquals(_outerSizeXMm, other._outerSizeXMm) &&
               DoubleEquals(_outerSizeYMm, other._outerSizeYMm) &&
               DoubleEquals(_outerSizeZMm, other._outerSizeZMm) &&
               DoubleEquals(_wallThicknessMm, other._wallThicknessMm) &&
               string.Equals(EnvironmentObjectOpenEnds.Normalize(_openEnds), EnvironmentObjectOpenEnds.Normalize(other._openEnds), StringComparison.Ordinal) &&
               DoubleEquals(_xMm, other._xMm) &&
               DoubleEquals(_yMm, other._yMm) &&
               DoubleEquals(_zMm, other._zMm) &&
               DoubleEquals(_rotXDeg, other._rotXDeg) &&
               DoubleEquals(_rotYDeg, other._rotYDeg) &&
               DoubleEquals(_rotZDeg, other._rotZDeg);
    }

    public bool FullEquals(EnvironmentCustomObject? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;

        return IsPresetObject == other.IsPresetObject && IsAccessoryObject == other.IsAccessoryObject && _isEnabled == other._isEnabled &&
               string.Equals(_id, other._id, StringComparison.Ordinal) &&
               string.Equals(_name, other._name, StringComparison.Ordinal) &&
               string.Equals(_colorHex, other._colorHex, StringComparison.Ordinal) &&
               GeometryAndMaterialEquals(other);
    }

    /// <summary>
    /// Validates shape, dimensions, transforms, angular sector, and material identity.
    /// When <paramref name="knownMaterials"/> is supplied, <see cref="MaterialId"/> must belong to it.
    /// </summary>
    public IReadOnlyList<EnvironmentObjectValidationError> ValidateParameters(IReadOnlySet<string>? knownMaterials = null)
    {
        var errors = new List<EnvironmentObjectValidationError>();
        string label = !string.IsNullOrWhiteSpace(_name)
            ? _name.Trim()
            : (!string.IsNullOrWhiteSpace(_id) ? _id.Trim() : "Custom object");

        void CheckFinite(string propName, double value, string desc)
        {
            if (!double.IsFinite(value))
                errors.Add(new(propName, $"{label}: {desc} must be finite."));
        }

        void CheckPositive(string propName, double value, string desc)
        {
            if (!double.IsFinite(value) || value <= 0.0)
                errors.Add(new(propName, $"{label}: {desc} must be finite and greater than 0."));
        }

        void CheckNonNegative(string propName, double value, string desc)
        {
            if (!double.IsFinite(value) || value < 0.0)
                errors.Add(new(propName, $"{label}: {desc} must be finite and non-negative."));
        }

        CheckFinite(nameof(XMm), _xMm, "X position (mm)");
        CheckFinite(nameof(YMm), _yMm, "Y position (mm)");
        CheckFinite(nameof(ZMm), _zMm, "Z position (mm)");
        CheckFinite(nameof(RotXDeg), _rotXDeg, "RotX (deg)");
        CheckFinite(nameof(RotYDeg), _rotYDeg, "RotY (deg)");
        CheckFinite(nameof(RotZDeg), _rotZDeg, "RotZ (deg)");
        CheckFinite(nameof(StartPhiDeg), _startPhiDeg, "StartPhi (deg)");

        if (!double.IsFinite(_deltaPhiDeg) || _deltaPhiDeg <= 0.0 || _deltaPhiDeg > 360.0)
        {
            errors.Add(new(nameof(DeltaPhiDeg), $"{label}: DeltaPhiDeg must be finite and within (0, 360]."));
        }

        if (string.IsNullOrWhiteSpace(_materialId))
        {
            errors.Add(new(nameof(MaterialId), $"{label}: select a material."));
        }
        else if (knownMaterials != null && !knownMaterials.Contains(_materialId.Trim()))
        {
            errors.Add(new(nameof(MaterialId), $"{label}: material '{_materialId}' is not a known NIST or custom material."));
        }

        string shape = EnvironmentObjectShapes.Normalize(_shape);
        switch (shape)
        {
            case EnvironmentObjectShapes.Cylinder:
                CheckPositive(nameof(RadiusMm), _radiusMm, "radius (mm)");
                CheckPositive(nameof(HeightMm), _heightMm, "height (mm)");
                break;

            case EnvironmentObjectShapes.Tube:
                CheckNonNegative(nameof(InnerRadiusMm), _innerRadiusMm, "inner radius (mm)");
                CheckPositive(nameof(OuterRadiusMm), _outerRadiusMm, "outer radius (mm)");
                if (double.IsFinite(_innerRadiusMm) && double.IsFinite(_outerRadiusMm) &&
                    _innerRadiusMm >= 0.0 && _outerRadiusMm > 0.0 &&
                    _innerRadiusMm >= _outerRadiusMm)
                {
                    errors.Add(new(nameof(InnerRadiusMm),
                        $"{label}: inner radius ({_innerRadiusMm:G} mm) must be strictly less than outer radius ({_outerRadiusMm:G} mm)."));
                }
                CheckPositive(nameof(HeightMm), _heightMm, "height (mm)");
                break;

            case EnvironmentObjectShapes.Cone:
                CheckNonNegative(nameof(InnerRadiusBottomMm), _innerRadiusBottomMm, "bottom inner radius (mm)");
                CheckNonNegative(nameof(OuterRadiusBottomMm), _outerRadiusBottomMm, "bottom outer radius (mm)");
                CheckNonNegative(nameof(InnerRadiusTopMm), _innerRadiusTopMm, "top inner radius (mm)");
                CheckNonNegative(nameof(OuterRadiusTopMm), _outerRadiusTopMm, "top outer radius (mm)");
                CheckPositive(nameof(HeightMm), _heightMm, "height (mm)");

                if (double.IsFinite(_outerRadiusBottomMm) && double.IsFinite(_outerRadiusTopMm) &&
                    _outerRadiusBottomMm <= 0.0 && _outerRadiusTopMm <= 0.0)
                {
                    errors.Add(new(nameof(OuterRadiusBottomMm),
                        $"{label}: cone must have a positive outer radius on at least one end."));
                }

                if (double.IsFinite(_innerRadiusBottomMm) && double.IsFinite(_outerRadiusBottomMm) &&
                    _innerRadiusBottomMm >= 0.0 && _outerRadiusBottomMm >= 0.0)
                {
                    if (_outerRadiusBottomMm > 0.0 && _innerRadiusBottomMm >= _outerRadiusBottomMm)
                    {
                        errors.Add(new(nameof(InnerRadiusBottomMm),
                            $"{label}: bottom inner radius ({_innerRadiusBottomMm:G} mm) must be less than bottom outer radius ({_outerRadiusBottomMm:G} mm)."));
                    }
                    else if (_outerRadiusBottomMm == 0.0 && _innerRadiusBottomMm > 0.0)
                    {
                        errors.Add(new(nameof(InnerRadiusBottomMm),
                            $"{label}: bottom inner radius must be 0 when bottom outer radius is 0."));
                    }
                }

                if (double.IsFinite(_innerRadiusTopMm) && double.IsFinite(_outerRadiusTopMm) &&
                    _innerRadiusTopMm >= 0.0 && _outerRadiusTopMm >= 0.0)
                {
                    if (_outerRadiusTopMm > 0.0 && _innerRadiusTopMm >= _outerRadiusTopMm)
                    {
                        errors.Add(new(nameof(InnerRadiusTopMm),
                            $"{label}: top inner radius ({_innerRadiusTopMm:G} mm) must be less than top outer radius ({_outerRadiusTopMm:G} mm)."));
                    }
                    else if (_outerRadiusTopMm == 0.0 && _innerRadiusTopMm > 0.0)
                    {
                        errors.Add(new(nameof(InnerRadiusTopMm),
                            $"{label}: top inner radius must be 0 when top outer radius is 0."));
                    }
                }
                break;

            case EnvironmentObjectShapes.Sphere:
                CheckNonNegative(nameof(InnerRadiusMm), _innerRadiusMm, "inner radius (mm)");
                CheckNonNegative(nameof(OuterRadiusMm), _outerRadiusMm, "outer radius (mm)");
                CheckNonNegative(nameof(RadiusMm), _radiusMm, "radius (mm)");
                var (_, sphereOuter) = ResolveEffectiveSphereRadii();
                if (!double.IsFinite(sphereOuter) || sphereOuter <= 0.0)
                {
                    errors.Add(new(nameof(OuterRadiusMm),
                        $"{label}: sphere outer radius must be finite and greater than 0."));
                }
                else if (double.IsFinite(_innerRadiusMm) && _innerRadiusMm >= 0.0 && _innerRadiusMm >= sphereOuter)
                {
                    errors.Add(new(nameof(InnerRadiusMm),
                        $"{label}: sphere inner radius ({_innerRadiusMm:G} mm) must be less than outer radius ({sphereOuter:G} mm)."));
                }
                break;

            case EnvironmentObjectShapes.Box:
                CheckPositive(nameof(SizeXMm), _sizeXMm, "SizeX (mm)");
                CheckPositive(nameof(SizeYMm), _sizeYMm, "SizeY (mm)");
                CheckPositive(nameof(SizeZMm), _sizeZMm, "SizeZ (mm)");
                break;

            case EnvironmentObjectShapes.HollowBox:
                CheckPositive(nameof(OuterSizeXMm), _outerSizeXMm, "OuterSizeX (mm)");
                CheckPositive(nameof(OuterSizeYMm), _outerSizeYMm, "OuterSizeY (mm)");
                CheckPositive(nameof(OuterSizeZMm), _outerSizeZMm, "OuterSizeZ (mm)");
                CheckPositive(nameof(WallThicknessMm), _wallThicknessMm, "wall thickness (mm)");

                if (!EnvironmentObjectOpenEnds.IsKnown(_openEnds))
                {
                    errors.Add(new(nameof(OpenEnds),
                        $"{label}: OpenEnds must be 'none' or 'z_ends' (got '{_openEnds}')."));
                }

                if (double.IsFinite(_outerSizeXMm) && double.IsFinite(_outerSizeYMm) && double.IsFinite(_outerSizeZMm) &&
                    double.IsFinite(_wallThicknessMm) &&
                    _outerSizeXMm > 0.0 && _outerSizeYMm > 0.0 && _outerSizeZMm > 0.0 && _wallThicknessMm > 0.0)
                {
                    double minHalfSpan = 0.5 * Math.Min(_outerSizeXMm, Math.Min(_outerSizeYMm, _outerSizeZMm));
                    if (_wallThicknessMm >= minHalfSpan)
                    {
                        errors.Add(new(nameof(WallThicknessMm),
                            $"{label}: wall thickness ({_wallThicknessMm:G} mm) must be less than half of the smallest outer size ({minHalfSpan:G} mm)."));
                    }
                }
                break;

            default:
                errors.Add(new(nameof(Shape),
                    $"{label}: unsupported shape '{_shape}'. Expected one of: {string.Join(", ", EnvironmentObjectShapes.All)}."));
                break;
        }

        return errors;
    }

    private static bool DoubleEquals(double a, double b)
        => a == b || (double.IsNaN(a) && double.IsNaN(b));

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }

    private bool SetDoubleField(ref double field, double value, [CallerMemberName] string? propertyName = null)
    {
        if (field.Equals(value))
            return false;

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }
}
