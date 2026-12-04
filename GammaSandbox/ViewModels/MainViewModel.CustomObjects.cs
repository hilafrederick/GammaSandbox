using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using Avalonia.Media;
using GammaSandbox.Models;

namespace GammaSandbox.ViewModels;

public sealed record CustomObjectShapeOption(string Id, string Label);

public sealed record CustomObjectOpenEndOption(string Id, string Label);

public partial class MainViewModel
{
    private static readonly string[] CustomObjectDefaultPalette =
    {
        "#3B82F6", // Blue
        "#10B981", // Emerald
        "#F59E0B", // Amber
        "#EC4899", // Pink
        "#8B5CF6", // Violet
        "#06B6D4", // Cyan
        "#64748B"  // Slate
    };

    private static readonly IReadOnlyList<CustomObjectShapeOption> s_customObjectShapeOptions = new List<CustomObjectShapeOption>
    {
        new(EnvironmentObjectShapes.Cylinder, "Cylinder (Solid)"),
        new(EnvironmentObjectShapes.Tube, "Tube / Annulus"),
        new(EnvironmentObjectShapes.Cone, "Cone / Frustum"),
        new(EnvironmentObjectShapes.Sphere, "Sphere / Shell"),
        new(EnvironmentObjectShapes.Box, "Box (Rectangular)"),
        new(EnvironmentObjectShapes.HollowBox, "Hollow Box (Shield / Collar)")
    };

    private static readonly IReadOnlyList<CustomObjectOpenEndOption> s_customObjectOpenEndOptions = new List<CustomObjectOpenEndOption>
    {
        new(EnvironmentObjectOpenEnds.None, "Closed (All 6 Walls)"),
        new(EnvironmentObjectOpenEnds.ZEnds, "Open ±Z Ends (Channel)")
    };

    private static readonly BuiltinMaterialOption[] s_customObjectBuiltinMaterials =
    {
        new("G4_Pb", "Lead (Pb)", 11.35, "Pb (100%)"),
        new("G4_Cu", "Copper (Cu)", 8.96, "Cu (100%)"),
        new("G4_Sn", "Tin (Sn)", 7.31, "Sn (100%)"),
        new("G4_W", "Tungsten (W)", 19.30, "W (100%)"),
        new("G4_Fe", "Iron / Steel", 7.87, "Fe (100%)"),
        new("G4_STAINLESS-STEEL", "Stainless Steel", 8.00, "Fe-Cr-Ni"),
        new("G4_Al", "Aluminum (Al)", 2.70, "Al (100%)"),
        new("G4_Cd", "Cadmium (Cd)", 8.65, "Cd (100%)"),
        new("G4_Zn", "Zinc (Zn)", 7.14, "Zn (100%)"),
        new("G4_Ni", "Nickel (Ni)", 8.90, "Ni (100%)"),
        new("G4_Be", "Beryllium (Be)", 1.85, "Be (100%)"),
        new("G4_GRAPHITE", "Graphite / Carbon", 1.70, "C (100%)"),
        new("G4_POLYETHYLENE", "Polyethylene (PE)", 0.94, "(C₂H₄)ₙ"),
        new("G4_PLEXIGLASS", "Acrylic / Plexiglas", 1.19, "(C₅O₂H₈)ₙ"),
        new("G4_WATER", "Water", 1.00, "H₂O"),
        new("G4_Pyrex_Glass", "Borosilicate / Pyrex Glass", 2.23, "SiO₂-B₂O₃"),
        new("G4_TEFLON", "PTFE / Teflon", 2.20, "(C₂F₄)ₙ"),
        new("G4_MYLAR", "Mylar Film", 1.40, "(C₁₀H₈O₄)ₙ"),
        new("G4_KAPTON", "Kapton Polyimide", 1.42, "C₂₂H₁₀N₂O₅"),
        new("G4_Pt", "Platinum (Pt)", 21.45, "Pt (100%)"),
        new("G4_CONCRETE", "Concrete", 2.30, "SiO₂-CaO-Al₂O₃"),
        new("G4_AIR", "Air (STP)", 0.0012, "N₂-O₂"),
        new("Epoxy", "Epoxy Resin", 1.15, "Bisphenol A"),
        new("FilterPaper", "Filter Paper / Cellulose", 0.85, "(C₆H₁₀O₅)ₙ")
    };

    private EnvironmentCustomObject? _selectedCustomObject;

    public IReadOnlyList<CustomObjectShapeOption> CustomObjectShapeOptions => s_customObjectShapeOptions;
    public IReadOnlyList<CustomObjectOpenEndOption> CustomObjectOpenEndOptions => s_customObjectOpenEndOptions;

    public EnvironmentCustomObject? SelectedCustomObject
    {
        get => _selectedCustomObject;
        set
        {
            if (ReferenceEquals(_selectedCustomObject, value)) return;
            if (_selectedCustomObject != null)
                _selectedCustomObject.PropertyChanged -= OnSelectedCustomObjectPropertyChanged;

            _selectedCustomObject = value;
            if (_selectedCustomObject != null)
                _selectedCustomObject.PropertyChanged += OnSelectedCustomObjectPropertyChanged;

            NotifySelectedCustomObjectChanged();
        }
    }

    public bool HasSelectedCustomObject => _selectedCustomObject != null;
    public bool HasCustomObjects => _environmentCustomObjects.Count > 0;

    public string CustomObjectsCountText
    {
        get
        {
            int total = _environmentCustomObjects.Count;
            int enabled = _environmentCustomObjects.Count(o => o != null && o.IsEnabled);
            return total == 0
                ? "0 objects (optional)"
                : $"{total} object{(total == 1 ? "" : "s")} ({enabled} enabled)";
        }
    }

    private string NormalizedSelectedObjectShape =>
        _selectedCustomObject == null
            ? string.Empty
            : EnvironmentObjectShapes.Normalize(_selectedCustomObject.Shape);

    public bool IsCustomCylinderSelected => NormalizedSelectedObjectShape == EnvironmentObjectShapes.Cylinder;
    public bool IsCustomTubeSelected => NormalizedSelectedObjectShape == EnvironmentObjectShapes.Tube;
    public bool IsCustomConeSelected => NormalizedSelectedObjectShape == EnvironmentObjectShapes.Cone;
    public bool IsCustomSphereSelected => NormalizedSelectedObjectShape == EnvironmentObjectShapes.Sphere;
    public bool IsCustomBoxSelected => NormalizedSelectedObjectShape == EnvironmentObjectShapes.Box;
    public bool IsCustomHollowBoxSelected => NormalizedSelectedObjectShape == EnvironmentObjectShapes.HollowBox;

    public bool IsCustomPhiSectorSupported =>
        IsCustomCylinderSelected || IsCustomTubeSelected || IsCustomConeSelected || IsCustomSphereSelected;

    public bool IsCustomHollowBoxOpenEnds => IsCustomHollowBoxSelected;

    public CustomObjectShapeOption? SelectedCustomObjectShapeOption
    {
        get
        {
            if (_selectedCustomObject == null) return null;
            string shape = EnvironmentObjectShapes.Normalize(_selectedCustomObject.Shape);
            return s_customObjectShapeOptions.FirstOrDefault(s => string.Equals(s.Id, shape, StringComparison.OrdinalIgnoreCase))
                   ?? s_customObjectShapeOptions[0];
        }
        set
        {
            if (!CanEditParameters || _selectedCustomObject == null || value == null) return;
            string next = EnvironmentObjectShapes.Normalize(value.Id);
            string current = EnvironmentObjectShapes.Normalize(_selectedCustomObject.Shape);
            if (string.Equals(current, next, StringComparison.Ordinal)) return;

            _selectedCustomObject.Shape = next;
            EnsureSensibleShapeDefaults(_selectedCustomObject, next);
            NotifySelectedCustomObjectChanged();
            GeometryChanged?.Invoke();
        }
    }

    public CustomObjectOpenEndOption? SelectedCustomObjectOpenEndOption
    {
        get
        {
            if (_selectedCustomObject == null) return null;
            string openEnds = EnvironmentObjectOpenEnds.Normalize(_selectedCustomObject.OpenEnds);
            return s_customObjectOpenEndOptions.FirstOrDefault(o => string.Equals(o.Id, openEnds, StringComparison.OrdinalIgnoreCase))
                   ?? s_customObjectOpenEndOptions[0];
        }
        set
        {
            if (!CanEditParameters || _selectedCustomObject == null || value == null) return;
            string next = EnvironmentObjectOpenEnds.Normalize(value.Id);
            string current = EnvironmentObjectOpenEnds.Normalize(_selectedCustomObject.OpenEnds);
            if (string.Equals(current, next, StringComparison.Ordinal)) return;

            _selectedCustomObject.OpenEnds = next;
            OnPropertyChanged(nameof(SelectedCustomObjectOpenEndOption));
            OnPropertyChanged(nameof(SelectedCustomObjectSummaryText));
            GeometryChanged?.Invoke();
        }
    }

    public IReadOnlyList<MaterialDropdownItem> AvailableCustomObjectMaterialOptions =>
        BuildDropdownOptions(s_customObjectBuiltinMaterials, "Shielding");

    public MaterialDropdownItem? SelectedCustomObjectMaterialItem
    {
        get
        {
            if (_selectedCustomObject == null || string.IsNullOrWhiteSpace(_selectedCustomObject.MaterialId))
                return null;

            string rawId = _selectedCustomObject.MaterialId.Trim();
            var options = AvailableCustomObjectMaterialOptions;

            // Match exact ID or custom material name, intentionally returning null when unresolved
            // so validation flags missing/deleted custom materials instead of silently coercing.
            return options.FirstOrDefault(x =>
                       !x.IsHeader &&
                       string.Equals(x.Id, rawId, StringComparison.OrdinalIgnoreCase))
                   ?? options.FirstOrDefault(x =>
                       !x.IsHeader && x.IsCustom &&
                       string.Equals(x.Name, rawId, StringComparison.OrdinalIgnoreCase));
        }
        set
        {
            if (!CanEditParameters || _selectedCustomObject == null) return;
            ApplySelectedMaterialDropdownChoice(
                value,
                () => _selectedCustomObject.MaterialId,
                id => _selectedCustomObject.MaterialId = id,
                nameof(SelectedCustomObjectMaterialItem),
                _ =>
                {
                    OnPropertyChanged(nameof(HasUnresolvedCustomObjectMaterial));
                    OnPropertyChanged(nameof(SelectedCustomObjectUnresolvedMaterialText));
                    OnPropertyChanged(nameof(SelectedCustomObjectSummaryText));
                });
        }
    }

    public bool HasUnresolvedCustomObjectMaterial =>
        _selectedCustomObject != null && SelectedCustomObjectMaterialItem == null;

    public string SelectedCustomObjectUnresolvedMaterialText
    {
        get
        {
            if (_selectedCustomObject == null || SelectedCustomObjectMaterialItem != null)
                return string.Empty;

            if (string.IsNullOrWhiteSpace(_selectedCustomObject.MaterialId))
                return "No material selected. Choose a NIST or custom material.";

            return $"Material '{_selectedCustomObject.MaterialId}' is not defined in NIST built-ins or Custom Materials. Select a replacement or recreate it under Materials & Media.";
        }
    }

    public string SelectedCustomObjectSwatchColorHex =>
        Color.TryParse(_selectedCustomObject?.ColorHex, out _)
            ? _selectedCustomObject!.ColorHex
            : "#64748B";

    public string SelectedCustomObjectSummaryText
    {
        get
        {
            if (_selectedCustomObject == null)
                return "Select or add a custom 3D primitive.";

            string shape = NormalizedSelectedObjectShape;
            string dims = shape switch
            {
                EnvironmentObjectShapes.Cylinder => $"R {_selectedCustomObject.RadiusMm:0.#} mm · H {_selectedCustomObject.HeightMm:0.#} mm",
                EnvironmentObjectShapes.Tube => $"R {_selectedCustomObject.InnerRadiusMm:0.#}–{_selectedCustomObject.OuterRadiusMm:0.#} mm · H {_selectedCustomObject.HeightMm:0.#} mm",
                EnvironmentObjectShapes.Cone => $"Bot {_selectedCustomObject.InnerRadiusBottomMm:0.#}–{_selectedCustomObject.OuterRadiusBottomMm:0.#}, Top {_selectedCustomObject.InnerRadiusTopMm:0.#}–{_selectedCustomObject.OuterRadiusTopMm:0.#} · H {_selectedCustomObject.HeightMm:0.#} mm",
                EnvironmentObjectShapes.Sphere => $"R {_selectedCustomObject.InnerRadiusMm:0.#}–{_selectedCustomObject.OuterRadiusMm:0.#} mm",
                EnvironmentObjectShapes.Box => $"{_selectedCustomObject.SizeXMm:0.#} × {_selectedCustomObject.SizeYMm:0.#} × {_selectedCustomObject.SizeZMm:0.#} mm",
                EnvironmentObjectShapes.HollowBox => $"{_selectedCustomObject.OuterSizeXMm:0.#} × {_selectedCustomObject.OuterSizeYMm:0.#} × {_selectedCustomObject.OuterSizeZMm:0.#} mm · Wall {_selectedCustomObject.WallThicknessMm:0.#} mm ({(_selectedCustomObject.OpenEnds == EnvironmentObjectOpenEnds.ZEnds ? "open ±Z" : "closed")})",
                _ => _selectedCustomObject.Shape
            };
            return $"{dims} · Pos ({_selectedCustomObject.XMm:0.#}, {_selectedCustomObject.YMm:0.#}, {_selectedCustomObject.ZMm:0.#}) mm";
        }
    }

    public EnvironmentCustomObject? AddCustomObject(string shape = EnvironmentObjectShapes.Cylinder)
    {
        if (!CanEditParameters) return null;

        string normalized = EnvironmentObjectShapes.Normalize(shape);
        if (!EnvironmentObjectShapes.IsKnown(normalized))
            normalized = EnvironmentObjectShapes.Cylinder;

        int ordinal = _environmentCustomObjects.Count + 1;
        string defaultLabel = normalized switch
        {
            EnvironmentObjectShapes.Cylinder => "Cylinder",
            EnvironmentObjectShapes.Tube => "Tube",
            EnvironmentObjectShapes.Cone => "Cone",
            EnvironmentObjectShapes.Sphere => "Sphere",
            EnvironmentObjectShapes.Box => "Box",
            EnvironmentObjectShapes.HollowBox => "Hollow Box",
            _ => "Object"
        };

        string color = CustomObjectDefaultPalette[_environmentCustomObjects.Count % CustomObjectDefaultPalette.Length];
        var obj = new EnvironmentCustomObject
        {
            Id = GenerateUniqueCustomObjectId("obj"),
            Name = $"Custom {defaultLabel} {ordinal}",
            IsEnabled = true,
            ColorHex = color,
            Shape = normalized,
            MaterialId = "G4_Pb",
            StartPhiDeg = 0.0,
            DeltaPhiDeg = 360.0
        };

        EnsureSensibleShapeDefaults(obj, normalized);
        AssignInitialClearPlacement(obj);

        _environmentCustomObjects.Add(obj);
        SelectedCustomObject = obj;
        return obj;
    }

    public EnvironmentCustomObject? DuplicateSelectedCustomObject()
    {
        if (!CanEditParameters || _selectedCustomObject == null) return null;

        var copy = _selectedCustomObject.Clone();
        copy.IsPresetObject = false;
        copy.IsAccessoryObject = false;
        copy.Id = GenerateUniqueCustomObjectId("obj");
        string baseName = string.IsNullOrWhiteSpace(_selectedCustomObject.Name)
            ? "Custom Object"
            : _selectedCustomObject.Name.Trim();
        copy.Name = $"{baseName} Copy";

        // Nudge along +X past its own extent first, or search for an overlap-free slot.
        double origX = copy.XMm;
        double nudge = Math.Max(60.0, EnvironmentObjectGeometry.GetBoundingRadiusMm(copy) * 2.2);
        copy.XMm = origX + nudge;
        if (EnvironmentObjectGeometry.WouldOverlap(this, copy))
        {
            copy.XMm = origX;
            AssignInitialClearPlacement(copy, preferredStartX: origX + nudge);
        }

        _environmentCustomObjects.Add(copy);
        SelectedCustomObject = copy;
        return copy;
    }

    public bool DeleteSelectedCustomObject()
    {
        if (!CanEditParameters || _selectedCustomObject == null) return false;

        int idx = _environmentCustomObjects.IndexOf(_selectedCustomObject);
        if (idx < 0) return false;

        _environmentCustomObjects.RemoveAt(idx);
        SelectedCustomObject = _environmentCustomObjects.Count > 0
            ? _environmentCustomObjects[Math.Clamp(idx, 0, _environmentCustomObjects.Count - 1)]
            : null;
        return true;
    }

    public void SetSelectedCustomObjectColor(string colorHex)
    {
        if (!CanEditParameters || _selectedCustomObject == null || string.IsNullOrWhiteSpace(colorHex))
            return;

        if (!string.Equals(_selectedCustomObject.ColorHex, colorHex, StringComparison.OrdinalIgnoreCase))
        {
            _selectedCustomObject.ColorHex = colorHex.Trim();
        }
    }

    private string GenerateUniqueCustomObjectId(string prefix)
    {
        int n = _environmentCustomObjects.Count + 1;
        string candidate = $"{prefix}_{n}";
        while (_environmentCustomObjects.Any(o => o != null && string.Equals(o.Id, candidate, StringComparison.OrdinalIgnoreCase)))
        {
            n++;
            candidate = $"{prefix}_{n}";
        }
        return candidate;
    }

    private void AssignInitialClearPlacement(EnvironmentCustomObject obj, double? preferredStartX = null)
    {
        double objRadius = EnvironmentObjectGeometry.GetBoundingRadiusMm(obj);
        double clearanceR = objRadius + Math.Max(DetectorRadiusMm, Math.Max(0.5 * WidthMm, 0.5 * HeightMm)) + 60.0;
        double step = Math.Max(90.0, objRadius * 2.1);
        double baseX = preferredStartX ?? Math.Max(140.0, clearanceR);
        double baseZ = 40.0;

        var candidates = new List<(double X, double Y, double Z)>();
        for (int ring = 0; ring < 5; ring++)
        {
            double dist = baseX + ring * step;
            candidates.Add((dist, 0.0, baseZ));
            candidates.Add((-dist, 0.0, baseZ));
            candidates.Add((0.0, dist, baseZ));
            candidates.Add((0.0, -dist, baseZ));
        }

        double origX = obj.XMm;
        double origY = obj.YMm;
        double origZ = obj.ZMm;
        foreach (var (x, y, z) in candidates)
        {
            obj.XMm = x;
            obj.YMm = y;
            obj.ZMm = z;
            if (!EnvironmentObjectGeometry.WouldOverlap(this, obj))
                return;
        }

        obj.XMm = candidates[0].X;
        obj.YMm = candidates[0].Y;
        obj.ZMm = candidates[0].Z;
    }

    private static void EnsureSensibleShapeDefaults(EnvironmentCustomObject obj, string shape)
    {
        switch (shape)
        {
            case EnvironmentObjectShapes.Cylinder:
                if (!double.IsFinite(obj.RadiusMm) || obj.RadiusMm <= 0) obj.RadiusMm = 25.0;
                if (!double.IsFinite(obj.HeightMm) || obj.HeightMm <= 0) obj.HeightMm = 60.0;
                break;

            case EnvironmentObjectShapes.Tube:
                if (!double.IsFinite(obj.OuterRadiusMm) || obj.OuterRadiusMm <= 0) obj.OuterRadiusMm = 40.0;
                if (!double.IsFinite(obj.InnerRadiusMm) || obj.InnerRadiusMm < 0 || obj.InnerRadiusMm >= obj.OuterRadiusMm)
                    obj.InnerRadiusMm = Math.Round(obj.OuterRadiusMm * 0.5, 2);
                if (!double.IsFinite(obj.HeightMm) || obj.HeightMm <= 0) obj.HeightMm = 80.0;
                break;

            case EnvironmentObjectShapes.Cone:
                if (!double.IsFinite(obj.OuterRadiusBottomMm) || obj.OuterRadiusBottomMm < 0) obj.OuterRadiusBottomMm = 35.0;
                if (!double.IsFinite(obj.OuterRadiusTopMm) || obj.OuterRadiusTopMm < 0) obj.OuterRadiusTopMm = 20.0;
                if (obj.OuterRadiusBottomMm <= 0 && obj.OuterRadiusTopMm <= 0)
                {
                    obj.OuterRadiusBottomMm = 35.0;
                    obj.OuterRadiusTopMm = 20.0;
                }
                if (!double.IsFinite(obj.InnerRadiusBottomMm) || obj.InnerRadiusBottomMm < 0 ||
                    (obj.OuterRadiusBottomMm > 0 && obj.InnerRadiusBottomMm >= obj.OuterRadiusBottomMm))
                    obj.InnerRadiusBottomMm = 0.0;
                if (!double.IsFinite(obj.InnerRadiusTopMm) || obj.InnerRadiusTopMm < 0 ||
                    (obj.OuterRadiusTopMm > 0 && obj.InnerRadiusTopMm >= obj.OuterRadiusTopMm))
                    obj.InnerRadiusTopMm = 0.0;
                if (!double.IsFinite(obj.HeightMm) || obj.HeightMm <= 0) obj.HeightMm = 70.0;
                break;

            case EnvironmentObjectShapes.Sphere:
                if (!double.IsFinite(obj.OuterRadiusMm) || obj.OuterRadiusMm <= 0)
                    obj.OuterRadiusMm = obj.RadiusMm > 0 ? obj.RadiusMm : 25.0;
                if (!double.IsFinite(obj.InnerRadiusMm) || obj.InnerRadiusMm < 0 || obj.InnerRadiusMm >= obj.OuterRadiusMm)
                    obj.InnerRadiusMm = 0.0;
                break;

            case EnvironmentObjectShapes.Box:
                if (!double.IsFinite(obj.SizeXMm) || obj.SizeXMm <= 0) obj.SizeXMm = 60.0;
                if (!double.IsFinite(obj.SizeYMm) || obj.SizeYMm <= 0) obj.SizeYMm = 60.0;
                if (!double.IsFinite(obj.SizeZMm) || obj.SizeZMm <= 0) obj.SizeZMm = 60.0;
                break;

            case EnvironmentObjectShapes.HollowBox:
                if (!double.IsFinite(obj.OuterSizeXMm) || obj.OuterSizeXMm <= 0) obj.OuterSizeXMm = 90.0;
                if (!double.IsFinite(obj.OuterSizeYMm) || obj.OuterSizeYMm <= 0) obj.OuterSizeYMm = 90.0;
                if (!double.IsFinite(obj.OuterSizeZMm) || obj.OuterSizeZMm <= 0) obj.OuterSizeZMm = 90.0;
                double maxWall = 0.5 * Math.Min(obj.OuterSizeXMm, Math.Min(obj.OuterSizeYMm, obj.OuterSizeZMm));
                if (!double.IsFinite(obj.WallThicknessMm) || obj.WallThicknessMm <= 0 || obj.WallThicknessMm >= maxWall)
                    obj.WallThicknessMm = Math.Max(1.0, Math.Round(maxWall * 0.2, 2));
                obj.OpenEnds = EnvironmentObjectOpenEnds.Normalize(obj.OpenEnds);
                break;
        }

        if (!double.IsFinite(obj.DeltaPhiDeg) || obj.DeltaPhiDeg <= 0 || obj.DeltaPhiDeg > 360.0)
            obj.DeltaPhiDeg = 360.0;
        if (!double.IsFinite(obj.StartPhiDeg))
            obj.StartPhiDeg = 0.0;
        if (string.IsNullOrWhiteSpace(obj.MaterialId))
            obj.MaterialId = "G4_Pb";
        if (string.IsNullOrWhiteSpace(obj.ColorHex))
            obj.ColorHex = "#64748B";
    }

    private void OnSelectedCustomObjectPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EnvironmentCustomObject.Shape))
        {
            NotifySelectedCustomObjectChanged();
        }
        else if (e.PropertyName is nameof(EnvironmentCustomObject.MaterialId))
        {
            _materialDropdownWritebackSuppressDepth++;
            try
            {
                OnPropertyChanged(nameof(SelectedCustomObjectMaterialItem));
                OnPropertyChanged(nameof(HasUnresolvedCustomObjectMaterial));
                OnPropertyChanged(nameof(SelectedCustomObjectUnresolvedMaterialText));
                OnPropertyChanged(nameof(SelectedCustomObjectSummaryText));
            }
            finally
            {
                _materialDropdownWritebackSuppressDepth--;
            }
        }
        else if (e.PropertyName is nameof(EnvironmentCustomObject.OpenEnds))
        {
            OnPropertyChanged(nameof(SelectedCustomObjectOpenEndOption));
            OnPropertyChanged(nameof(SelectedCustomObjectSummaryText));
        }
        else if (e.PropertyName is nameof(EnvironmentCustomObject.ColorHex))
        {
            OnPropertyChanged(nameof(SelectedCustomObjectSwatchColorHex));
        }
        else if (e.PropertyName is nameof(EnvironmentCustomObject.IsEnabled))
        {
            OnPropertyChanged(nameof(CustomObjectsCountText));
            OnPropertyChanged(nameof(SelectedCustomObjectSummaryText));
        }
        else
        {
            OnPropertyChanged(nameof(SelectedCustomObjectSummaryText));
        }
    }

    private void NotifyEnvironmentCustomObjectsListChanged()
    {
        if (_selectedCustomObject == null || !_environmentCustomObjects.Contains(_selectedCustomObject))
        {
            SelectedCustomObject = _environmentCustomObjects.FirstOrDefault();
        }
        OnPropertyChanged(nameof(HasCustomObjects));
        OnPropertyChanged(nameof(CustomObjectsCountText));
        OnPropertyChanged(nameof(SelectedCustomObjectSummaryText));
    }

    private void NotifySelectedCustomObjectChanged()
    {
        OnPropertyChanged(nameof(SelectedCustomObject));
        OnPropertyChanged(nameof(HasSelectedCustomObject));
        OnPropertyChanged(nameof(HasCustomObjects));
        OnPropertyChanged(nameof(CustomObjectsCountText));
        OnPropertyChanged(nameof(SelectedCustomObjectShapeOption));
        OnPropertyChanged(nameof(SelectedCustomObjectOpenEndOption));
        OnPropertyChanged(nameof(IsCustomCylinderSelected));
        OnPropertyChanged(nameof(IsCustomTubeSelected));
        OnPropertyChanged(nameof(IsCustomConeSelected));
        OnPropertyChanged(nameof(IsCustomSphereSelected));
        OnPropertyChanged(nameof(IsCustomBoxSelected));
        OnPropertyChanged(nameof(IsCustomHollowBoxSelected));
        OnPropertyChanged(nameof(IsCustomPhiSectorSupported));
        OnPropertyChanged(nameof(IsCustomHollowBoxOpenEnds));
        _materialDropdownWritebackSuppressDepth++;
        try
        {
            OnPropertyChanged(nameof(AvailableCustomObjectMaterialOptions));
            OnPropertyChanged(nameof(SelectedCustomObjectMaterialItem));
        }
        finally
        {
            _materialDropdownWritebackSuppressDepth--;
        }
        OnPropertyChanged(nameof(HasUnresolvedCustomObjectMaterial));
        OnPropertyChanged(nameof(SelectedCustomObjectUnresolvedMaterialText));
        OnPropertyChanged(nameof(SelectedCustomObjectSwatchColorHex));
        OnPropertyChanged(nameof(SelectedCustomObjectSummaryText));
    }
}
