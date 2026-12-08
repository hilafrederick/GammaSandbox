using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace GammaSandbox.Models;

public sealed record DetectorMaterialInfo(string Id, string Label, string Family, double Density, string Fill, string Outline, bool Scintillator);

/// <summary>Explicit transport identities. Colors are display conventions.</summary>
public static class DetectorLibrary
{
    public static readonly string[] Categories = { "HPGe Detectors", "Advanced Halide and Oxide Scintillators", "Standard NaI / CsI Scintillators", "Room-Temperature Semiconductors", "Plastic Scintillators" };
    public static readonly IReadOnlyDictionary<string, DetectorMaterialInfo> Materials = new Dictionary<string, DetectorMaterialInfo>
    {
        ["G4_Ge"] = new("G4_Ge", "HPGe", Categories[0], 5.323, "#7C3AED", "#C084FC", false),
        ["G4_SODIUM_IODIDE"] = new("G4_SODIUM_IODIDE", "NaI(Tl)", Categories[2], 3.67, "#0284C7", "#7DD3FC", true),
        ["G4_LANTHANUM_BROMIDE"] = new("G4_LANTHANUM_BROMIDE", "LaBr₃(Ce), legacy", Categories[1], 5.08, "#059669", "#34D399", true),
        ["GS_LaBr3_Host"] = new("GS_LaBr3_Host", "LaBr₃(Ce), host approximation", Categories[1], 5.08, "#059669", "#34D399", true),
        ["G4_CERIUM_BROMIDE"] = new("G4_CERIUM_BROMIDE", "CeBr₃", Categories[1], 5.10, "#059669", "#34D399", true),
        ["G4_BGO"] = new("G4_BGO", "BGO", Categories[1], 7.13, "#D97706", "#FBBF24", true),
        ["GS_GAGG_Host"] = new("GS_GAGG_Host", "GAGG(Ce), host approximation", Categories[1], 6.63, "#0D9488", "#2DD4BF", true),
        ["GS_SrI2_Host"] = new("GS_SrI2_Host", "SrI₂(Eu), host approximation", Categories[1], 4.55, "#0D9488", "#2DD4BF", true),
        ["GS_CsI_Host"] = new("GS_CsI_Host", "CsI(Tl), host approximation", Categories[2], 4.51, "#4F46E5", "#A5B4FC", true),
        ["GS_CZT"] = new("GS_CZT", "CZT (Cd₀.₉Zn₀.₁Te)", Categories[3], 5.78, "#9A3412", "#FB923C", false),
        ["GS_CdTe"] = new("GS_CdTe", "CdTe", Categories[3], 5.85, "#9A3412", "#FB923C", false),
        ["GS_PVT"] = new("GS_PVT", "PVT (C₉H₁₀ host)", Categories[4], 1.023, "#7DD3FC", "#0284C7", true)
    };
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DetectorMaterialInfo> _customMaterials = new();

    public static void RegisterCustomMaterial(CustomMaterialDefinition custom)
    {
        var info = new DetectorMaterialInfo(
            custom.Id,
            custom.Name,
            custom.Category ?? "Custom Materials",
            custom.DensityGcm3,
            "#6366F1",
            "#A5B4FC",
            custom.Category?.Contains("Scintillator", StringComparison.OrdinalIgnoreCase) == true);
        _customMaterials[custom.Id] = info;
        if (!string.IsNullOrEmpty(custom.Name)) _customMaterials[custom.Name] = info;
    }

    public static bool TryGetMaterial(string id, out DetectorMaterialInfo material)
    {
        string canonical=id switch { "NaI" or "NaI_Tl"=>"G4_SODIUM_IODIDE", "HPGe" or "Ge"=>"G4_Ge", "LaBr3" or "LaBr3_Ce"=>"G4_LANTHANUM_BROMIDE", "CeBr3"=>"G4_CERIUM_BROMIDE", "BGO" or "Bi4Ge3O12"=>"G4_BGO", _=>id };
        if (Materials.TryGetValue(canonical,out material!)) return true;
        if (_customMaterials.TryGetValue(canonical, out material!)) return true;
        return false;
    }
    public static DetectorMaterialInfo GetMaterial(string id) => TryGetMaterial(id, out var m) ? m : throw new ArgumentException($"Unsupported detector material '{id}'.");
    public static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;

    // Called once on the existing list: original positions and serialized material/topology IDs remain valid.
    public static void Expand(List<DetectorPreset> presets)
    {
        string[] ids = { "nai-3x3", "nai-2x2", "nai-well-3x3", "hpge-bulletized", "labr3-2x2", "bgo-2x2", "nai-well-2x2", "hpge-well", "cebr3-2x2" };
        for (int i = 0; i < ids.Length; i++)
        {
            var p = presets[i];
            p.Id = ids[i];
            p.Family = GetMaterial(p.Material).Family;
            p.Provenance = "representative";
            p.ResolutionProvenance = "Existing empirical coefficients; calibration source not recorded.";
            p.Assumptions = "Existing geometry retained; energy deposition plus empirical Gaussian response. Passive interfaces only.";
        }
        var nai3x3 = presets.First(p => p.Id == "nai-3x3");
        var nai2x2 = presets.First(p => p.Id == "nai-2x2");
        var naiWell3x3 = presets.First(p => p.Id == "nai-well-3x3");
        var hpgeBullet = presets.First(p => p.Id == "hpge-bulletized");
        var labr3 = presets.First(p => p.Id == "labr3-2x2");
        var bgo = presets.First(p => p.Id == "bgo-2x2");
        var naiWell2x2 = presets.First(p => p.Id == "nai-well-2x2");
        var hpgeWell = presets.First(p => p.Id == "hpge-well");
        var cebr3 = presets.First(p => p.Id == "cebr3-2x2");

        nai3x3.Provenance = hpgeBullet.Provenance = "legacy authoritative; original benchmark citation not recorded";
        nai3x3.Assumptions = "Protected implementation: Tl 0.005 mass fraction (native definition); legacy name retained for compatibility. MgO reflector, Al can, Pyrex rear window and effective PMT mass.";
        hpgeBullet.Assumptions = "Protected bulletized active crystal, rounded rear bore, dead layers, copper contact/cup, vacuum, Al cryostat and graphite entrance window. Dimensions describe the existing active-cylinder convention.";
        // Integrate the existing unprotected LaBr3 entry into the requested 2-inch library.
        labr3.Name = "LaBr₃(Ce) — 50.8 × 50.8 mm (representative)";
        labr3.Material = "GS_LaBr3_Host";
        labr3.LengthMm = 50.8;
        labr3.Assumptions = "Representative 2-inch cylinder, 0.8 mm Al can/window, 0.5 mm MgO reflector, 3 mm passive Pyrex rear window, 20 mm effective PMT mass at 0.6 g/cm³. LaBr3 undoped host; Ce concentration unspecified, intrinsic backgrounds excluded.";
        SetSinglePoint(labr3, 2.8);
        SetSinglePoint(bgo, 9.5);
        foreach (var p in new[] { nai2x2, naiWell3x3, naiWell2x2 }) p.Assumptions = "Existing NaI geometry and empirical curve retained (about 7.5% at 662 keV). Native Tl mass fraction is 0.005, despite legacy display names. MgO 0.5 mm, Al can/window 0.8 mm, rear Pyrex 3 mm, effective PMT mass 20 mm at 0.6 g/cm³. Wells specify clear cavity dimensions before a 0.5 mm Al liner.";
        cebr3.ResolutionProvenance = "Representative existing a=0.0002, b=0.032, c=0.05; 4.03% at 662 keV.";
        hpgeWell.UseIndependentGeometry = true;
        hpgeWell.FrontDeadLayerMm = 0.0003;
        hpgeWell.SideDeadLayerMm = hpgeWell.RearDeadLayerMm = 0.7;
        DisableScintillator(hpgeWell);
        hpgeWell.Assumptions = "Representative HPGe well: 8 mm clear cavity radius, 40 mm clear depth, 0.5 mm Al liner; 0.7 mm side/rear and 0.0003 mm front inactive Ge. High solid angle for an inserted source; no exact 4π claim.";

        var large = Make("hpge-large-coaxial", "Representative coaxial HPGe — 75 × 75 mm", "G4_Ge", 36.8, 74.3, 0);
        large.Topology = "coaxial";
        large.UseExpandedCoaxial = true;
        large.CoeffA = 0.0004; large.CoeffB = (0.0019 - large.CoeffA) / Math.Sqrt(1.332); large.CoeffC = 0;
        large.Coaxial = new() { CoreRadiusMm = 5, CoreDepthMm = 55, OuterDeadLayerMm = 0.7, InnerDeadLayerMm = 0.3, BulletRadiusMm = 8, BoreTipRadiusMm = 6, ContactPinRadiusMm = 1.2, ContactPinLengthMm = 54 };
        large.ReflectorThicknessMm = large.LightGuideThicknessMm = 0; large.WindowMaterial = "G4_Be"; large.WindowThicknessMm = 0.5;
        DisableScintillator(large);
        large.ReferenceEnergyKeV = 1332; large.ResolutionProvenance = "Representative constrained curve: a=0.4 keV, c=0, b chosen for 1.9 keV at 1332 keV; no efficiency specification.";
        large.WindowMaterial="G4_GRAPHITE"; large.WindowThicknessMm=0.9;
        large.Assumptions="Representative 75 mm outer Ge diameter/length; legacy coaxial inputs are 36.8 mm active-base radius and 74.3 mm active-base length plus 0.7 mm mantle/front dead layer (no rear outer layer in this convention). 5 mm rear bore radius, 55 mm depth, 0.3 mm inner dead layer, 54 mm Cu pin, 105 mm Cu cup, vacuum, 0.9 mm graphite window. No relative-efficiency claim.";
        presets.Add(large);
        var broad = Make("hpge-broad-energy", "Generic broad-energy HPGe — Ø69.56 × 30 mm", "G4_Ge", Math.Sqrt(3800 / Math.PI), 30, 0);
        broad.UseIndependentGeometry = true;
        broad.FrontDeadLayerMm = 0.0003; broad.SideDeadLayerMm = broad.RearDeadLayerMm = 0.7;
        broad.ReflectorThicknessMm = broad.LightGuideThicknessMm = 0; broad.WindowThicknessMm = 0.5; broad.WindowMaterial = "G4_Be";
        DisableScintillator(broad);
        broad.CoeffC = 0; broad.CoeffB = (0.00190 - 0.00072) / (Math.Sqrt(1.332) - Math.Sqrt(0.122)); broad.CoeffA = 0.00072 - broad.CoeffB * Math.Sqrt(0.122);
        broad.ReferenceEnergyKeV = 122; broad.Provenance = "manufacturer-based response; representative geometry";
        broad.ResolutionProvenance = "Constrained c=0 fit to BE3830 specification limits: 0.72 keV at 122, 1.90 keV at 1332; specifications are not calibration measurements.";
        broad.Assumptions = "Mirion BE3830 response reference only. Modeled outer radius derived from 38 cm² active area; physical dimensions unknown, inactive side layer reduces modeled active area. Generic cylinder with 0.5 mm Be window, 0.0003 mm front contact, 0.7 mm side/rear inactive Ge; no field/charge collection model.";
        presets.Add(broad);
        presets.Add(Make("sri2-1p5x1p5", "SrI₂(Eu) — 38.1 × 38.1 mm", "GS_SrI2_Host", 19.05, 38.1, 3));
        presets.Add(Make("bgo-3x3", "BGO — 76.2 × 76.2 mm", "G4_BGO", 38.1, 76.2, 9.5));
        presets.Add(Make("gagg-2x2", "GAGG(Ce) — 50.8 × 50.8 mm", "GS_GAGG_Host", 25.4, 50.8, 5.2));
        var csi = Make("csi-2x2", "CsI(Tl) — 50.8 × 50.8 mm", "GS_CsI_Host", 25.4, 50.8, 7.5);
        csi.Scintillator.EnablePmtBackscatter = false; csi.Scintillator.PmtLengthMm = 0;
        presets.Add(csi);
        foreach (var (id, w, h, t) in new[] { ("czt-15", 15.0, 15.0, 10.0), ("czt-20", 20.0, 20.0, 15.0), ("cdte-planar", 10.0, 10.0, 2.0) })
        {
            bool cdte = id == "cdte-planar";
            var p = Make(id, $"{(cdte ? "CdTe planar" : "CZT") } — {w} × {h} × {t} mm", cdte ? "GS_CdTe" : "GS_CZT", Math.Sqrt(w*w+h*h)/2, t, 2);
            p.Shape = "rectangular"; p.WidthMm = w; p.HeightMm = h; p.ThicknessMm = t; p.UseIndependentGeometry = true;
            p.FrontDeadLayerMm = p.RearDeadLayerMm = 0.001; p.SideDeadLayerMm = 0;
            p.ReflectorThicknessMm = p.LightGuideThicknessMm = 0; p.WindowThicknessMm = 0.1; p.WindowMaterial = "G4_Be"; p.CasingThicknessMm = 0.5;
            DisableScintillator(p);
            p.CoeffA = cdte ? 0 : 0.0003; p.CoeffB = cdte ? 0.0015 / Math.Sqrt(0.122) : 0.015; p.CoeffC = cdte ? 0 : 0.02;
            p.ReferenceEnergyKeV = cdte ? 122 : 662;
            p.ResolutionProvenance = cdte ? "Representative a=c=0 approximation anchored to Amptek <1.5 keV at 122 keV specification for a different device; not a calibration of this 10×10×2 mm package." : "Representative proposed a=0.0003, b=0.015, c=0.02: 1.90% at 662 keV.";
            p.Assumptions = "Representative Al box, 0.1 mm Be window, 1 µm front/rear inactive semiconductor contact-equivalent layers, no optical window/PMT. Local x=width, y=height, z=thickness; front=+z. No electrodes, charge transport, trapping, pixel or coplanar-grid electronics simulated.";
            presets.Add(p);
        }
        foreach (double size in new[] { 76.2, 127.0 })
        {
            var p = Make(size == 76.2 ? "pvt-3x3" : "pvt-5x5", $"PVT host — {size} × {size} mm", "GS_PVT", size/2, size, 20);
            p.Scintillator.EnablePmtBackscatter = false; p.Scintillator.PmtLengthMm = 0;
            p.ResolutionProvenance = "Representative response broadening at 662 keV: 20%, a=c=0. Illustrative constrained model, not a measured photopeak resolution.";
            p.Assumptions += " Compton-dominated gamma response, weak full-energy absorption. C9H10 host only, not a proprietary EJ-200/BC-408 formulation.";
            presets.Add(p);
        }
    }
    private static DetectorPreset Make(string id, string name, string material, double radius, double length, double percent)
    {
        var m = GetMaterial(material);
        var p = new DetectorPreset { Id=id, Name=name, Material=material, Family=m.Family, DensityGcm3=m.Density, RadiusMm=radius, LengthMm=length, UseMaterialDensityOverride=true,
            WindowThicknessMm=0.8, Scintillator = new() { OpticalWindowMaterial = "G4_Pyrex_Glass" }, Provenance="representative", Assumptions="Representative Al encapsulation, 0.5 mm MgO reflector, 3 mm passive Pyrex rear window. Effective PMT mass only where enabled. Doped labels use undoped transport hosts when concentration is unspecified. Intrinsic backgrounds, optical collection and nonproportionality excluded." };
        SetSinglePoint(p, percent);
        return p;
    }
    private static void DisableScintillator(DetectorPreset p) => p.Scintillator = new() { OpticalWindowThicknessMm=0, EnablePmtBackscatter=false, PmtLengthMm=0 };
    private static void SetSinglePoint(DetectorPreset p, double percent)
    {
        p.CoeffA=0; p.CoeffC=0; p.CoeffB=percent/100 * Math.Sqrt(0.662);
        p.ResolutionProvenance=$"Representative constrained a=c=0 approximation to {percent}% at 662 keV; single reference point, not a multi-energy calibration.";
    }
}

public static class DetectorValidation
{
    public static void Validate(SimulationConfig c)
    {
        bool isCustom = c.CustomMaterials?.Any(m => m.Id == c.DetectorMaterial || m.Name == c.DetectorMaterial) == true ||
                        DetectorLibrary.TryGetMaterial(c.DetectorMaterial, out _);
        if (!isCustom)
        {
            DetectorLibrary.GetMaterial(c.DetectorMaterial);
        }
        if (c.CrystalShape is not ("cylindrical" or "rectangular")) throw new ArgumentException("Unsupported crystal shape.");
        if (c.Topology is not ("solid_cylinder" or "coaxial" or "well_type")) throw new ArgumentException("Unsupported detector topology.");
        static void Positive(double x, string name) { if (!double.IsFinite(x) || x <= 0) throw new ArgumentException(name + " must be finite and positive."); }
        static void Layer(double x) { if (!double.IsFinite(x) || x < 0) throw new ArgumentException("Layer thickness must be finite and nonnegative."); }
        Positive(c.DetectorDensityGcm3, "Density"); Positive(c.DetectorRadiusMm, "Radius"); Positive(c.DetectorLengthMm, "Length");
        foreach (var x in new[] {c.ReflectorThicknessMm,c.CasingThicknessMm,c.LightGuideThicknessMm,c.FrontDeadLayerMm,c.SideDeadLayerMm,c.RearDeadLayerMm,c.Scintillator.OpticalWindowThicknessMm,c.Scintillator.PmtLengthMm}) Layer(x);
        if (c.WindowThicknessMm != -1) Layer(c.WindowThicknessMm);
        if ((c.UseIndependentGeometry || c.CrystalShape=="rectangular") && (c.ReflectorThicknessMm != 0 || c.LightGuideThicknessMm != 0 || c.Scintillator.OpticalWindowThicknessMm != 0 || c.Scintillator.EnablePmtBackscatter)) throw new ArgumentException("Independent semiconductor geometry requires zero reflector/optical window/light guide and disabled PMT.");
        if(c.Scintillator.EnablePmtBackscatter) Positive(c.Scintillator.PmtDensityGcm3,"PMT effective density");
        if (c.UseIndependentGeometry && c.Topology=="coaxial") throw new ArgumentException("Rear coaxial bores use the existing coaxial dead-layer fields; independent front/side/rear layers support solid and front-well topologies.");
        if (c.CrystalShape == "rectangular")
        {
            Positive(c.WidthMm,"Width"); Positive(c.HeightMm,"Height"); Positive(c.ThicknessMm,"Thickness");
            if (c.Topology != "solid_cylinder") throw new ArgumentException("Rectangular crystals support solid topology only.");
            if (2*c.SideDeadLayerMm >= Math.Min(c.WidthMm,c.HeightMm) || c.FrontDeadLayerMm+c.RearDeadLayerMm >= c.ThicknessMm) throw new ArgumentException("Dead layers leave no active rectangular volume.");
        }
        if (c.UseIndependentGeometry && (c.SideDeadLayerMm >= c.DetectorRadiusMm || c.FrontDeadLayerMm+c.RearDeadLayerMm >= c.DetectorLengthMm)) throw new ArgumentException("Dead layers leave no active volume.");
        if (c.Topology == "well_type")
        {
            Positive(c.Well.RadiusMm,"Well radius"); Positive(c.Well.DepthMm,"Well depth"); Layer(c.Well.LinerThicknessMm);
            if (c.Well.RadiusMm+c.Well.LinerThicknessMm+c.ReflectorThicknessMm >= c.DetectorRadiusMm-c.SideDeadLayerMm || c.Well.DepthMm+c.Well.LinerThicknessMm+c.ReflectorThicknessMm >= c.DetectorLengthMm-c.RearDeadLayerMm) throw new ArgumentException("Well does not fit inside the active crystal.");
        }
        if (c.Topology == "coaxial")
        {
            Positive(c.Coaxial.CoreRadiusMm,"Bore radius"); Positive(c.Coaxial.CoreDepthMm,"Bore depth"); Layer(c.Coaxial.OuterDeadLayerMm); Layer(c.Coaxial.InnerDeadLayerMm);
            Layer(c.Coaxial.BulletRadiusMm); Positive(c.Coaxial.BoreTipRadiusMm,"Bore rounding"); Positive(c.Coaxial.ContactPinRadiusMm,"Contact radius"); Positive(c.Coaxial.ContactPinLengthMm,"Contact length");
            Layer(c.Coaxial.CopperCupThicknessMm); Layer(c.Coaxial.CopperCupLengthMm); Layer(c.Coaxial.CopperCupBottomMm);
            double rRound = Math.Max(c.Coaxial.CoreRadiusMm, c.Coaxial.BoreTipRadiusMm);
            double capHeightOuter = rRound - Math.Sqrt(Math.Max(0.0, rRound * rRound - c.Coaxial.CoreRadiusMm * c.Coaxial.CoreRadiusMm));
            double rCoreAct = c.Coaxial.CoreRadiusMm + c.Coaxial.InnerDeadLayerMm;
            double rRoundAct = rRound + c.Coaxial.InnerDeadLayerMm;
            double capHeightAct = rRoundAct - Math.Sqrt(Math.Max(0.0, rRoundAct * rRoundAct - rCoreAct * rCoreAct));
            double maxPinLength = (c.Coaxial.CoreDepthMm - rRound) + Math.Sqrt(Math.Max(0.0, rRound * rRound - c.Coaxial.ContactPinRadiusMm * c.Coaxial.ContactPinRadiusMm));
            if (c.Coaxial.CoreRadiusMm + c.Coaxial.InnerDeadLayerMm >= c.DetectorRadiusMm ||
                c.Coaxial.CoreDepthMm + c.Coaxial.InnerDeadLayerMm >= c.DetectorLengthMm ||
                c.Coaxial.BoreTipRadiusMm < c.Coaxial.CoreRadiusMm ||
                c.Coaxial.CoreDepthMm <= capHeightOuter ||
                c.Coaxial.CoreDepthMm + c.Coaxial.InnerDeadLayerMm <= capHeightAct ||
                c.Coaxial.ContactPinRadiusMm >= c.Coaxial.CoreRadiusMm ||
                c.Coaxial.ContactPinLengthMm >= maxPinLength)
            {
                throw new ArgumentException("Invalid rear bore or contact dimensions.");
            }
        }
        // Protected/legacy curves retain their historical extrapolation behavior.
        if ((c.DetectorPresetId=="nai-3x3" && c.ResolutionCoeffA==0 && c.ResolutionCoeffB==0.05599 && c.ResolutionCoeffC==0.289452) ||
            (c.DetectorPresetId=="hpge-bulletized" && c.ResolutionCoeffA==0.000579606 && c.ResolutionCoeffB==0.00077485 && c.ResolutionCoeffC==0.814114194)) return;
        ValidateResolution(c.ResolutionCoeffA,c.ResolutionCoeffB,c.ResolutionCoeffC,c.ResolutionMinKeV,Math.Max(c.ResolutionMaxKeV,c.MaxEnergyKeV));
    }
    public static void ValidateResolution(double a,double b,double c,double min,double max)
    {
        if (!double.IsFinite(a+b+c+min+max) || min <= 0 || max < min) throw new ArgumentException("Invalid resolution coefficients or energy range.");
        // Quadratic radicand and monotonic square-root width reach minima at endpoints or the quadratic vertex.
        foreach (double e in new[] { min/1000, max/1000, c == 0 ? min/1000 : -1/(2*c) }.Where(e => e >= min/1000 && e <= max/1000))
            if (e+c*e*e < 0 || !double.IsFinite(a+b*Math.Sqrt(e+c*e*e)) || a+b*Math.Sqrt(e+c*e*e) <= 0) throw new ArgumentException("Resolution curve has a nonpositive/invalid width in the configured energy range.");
    }
}
