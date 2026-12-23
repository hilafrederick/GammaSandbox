using System.Text.Json;
using System.Text.Json.Nodes;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Services;

var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
if (args is ["--export-preset-catalogs", var directory])
{
    PresetCatalogSet.CreateDefaults().WriteFiles(directory);
    return;
}
if (args is ["--preset-probe", var outputPath, ..])
{
    PresetCatalogRegression.RunProbe(outputPath, args.Contains("--native"));
    return;
}
PresetCatalogRegression.Run(verifyNative: args.Contains("--native") && !args.Contains("--capture"));
var baseline = Path.Combine(root, "tests/DetectorLibraryRegression/baseline");
Directory.CreateDirectory(baseline);
bool capture = args.Contains("--capture");
if(args.Contains("--catalog"))
{
    var text=new System.Text.StringBuilder("# Detector preset catalog\n\nGenerated from the built-in definitions. Full dimensions are mm; resolution coefficients use MeV. New response curves are representative approximations except the constrained manufacturer-specification fit described below.\n\n");
    foreach(string category in DetectorLibrary.Categories)
    {
        text.AppendLine("## " + category + "\n");
        text.AppendLine("| Stable ID | Material / density (g/cm³) | Dimensions / topology | a, b, c | Reference FWHM | Provenance |\n|---|---|---|---|---|---|");
        foreach(var p in MainViewModel.Presets.Where(p=>p.Family==category)) text.AppendLine(FormattableString.Invariant($"| `{p.Id}` | {p.Material} / {p.DensityGcm3:G6} | {p.DimensionsLabel}; {p.Topology} | {p.CoeffA:G10}, {p.CoeffB:G10}, {p.CoeffC:G10} | {p.CalculateFwhmKeV(p.ReferenceEnergyKeV):F3} keV at {p.ReferenceEnergyKeV:G6} keV | {p.Provenance} |"));
        text.AppendLine();
        foreach(var p in MainViewModel.Presets.Where(p=>p.Family==category)) text.AppendLine($"- **{p.Id}** — {p.ResolutionProvenance} Supported range: {p.ResolutionMinKeV:G6}–{p.ResolutionMaxKeV:G6} keV. {p.Assumptions}");
        text.AppendLine();
    }
    File.WriteAllText(Path.Combine(root,"docs/detector-presets.md"),text.ToString()); return;
}
if (args.Contains("--render"))
{
    RenderChecks.Run(root, capture, args is ["--render", var renderDirectory] ? renderDirectory : null);
    return;
}
foreach (int index in new[] { 0, 3 })
{
    var vm = new MainViewModel();
    vm.ApplyPreset(index);
    var config = vm.CreateSimulationConfig(24680, 4096, threads: 1);
    config.EmissionMode = SourceEmissionMode.DiscreteLines;
    config.DiscreteLines = new() { new() { EnergyKeV = 661.657, Intensity = 1 } };
    var snapshot = new { preset = MainViewModel.Presets[index], config,
        widths = new[] { 59.5, 122.0, 661.657, 1332.5, 3000.0 }.Select(e => MainViewModel.Presets[index].CalculateFwhmKeV(e)).ToArray() };
    var path = Path.Combine(baseline, $"protected-{index}.json");
    if (capture) File.WriteAllText(path, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
    else
    {
        var expected = JsonNode.Parse(File.ReadAllText(path))!;
        UpdateHistoricalCo60Metadata(expected);
        Compare(expected, JsonSerializer.SerializeToNode(snapshot)!, "protected " + index);
    }
    if (args.Contains("--native") || capture)
    {
        var service = new Geant4SimulationService();
        var spectrum = await service.RunSimulationAsync(config);
        var native = Path.Combine(baseline, $"raw-{index}.json");
        if (capture) File.WriteAllText(native, JsonSerializer.Serialize(spectrum.RawCounts));
        else Require(spectrum.RawCounts.SequenceEqual(JsonSerializer.Deserialize<long[]>(File.ReadAllText(native))!), "Fixed-seed protected raw spectrum changed");
    }
}
Console.WriteLine(capture ? "Protected baselines captured before implementation." : "Protected baseline checks passed.");

if (!capture)
{
    Require(MainViewModel.Presets.Select(p=>p.Id).Distinct().Count()==MainViewModel.Presets.Count,"Duplicate stable IDs");
    var vm = new MainViewModel();
    foreach (var p in MainViewModel.Presets)
    {
        vm.SelectedDetectorPresetId=p.Id;
        var config=vm.CreateSimulationConfig(24680,4096,threads:1);
        DetectorValidation.Validate(config);
        Require(config.DetectorMaterial==p.Material && config.CrystalShape==p.Shape && config.DetectorDensityGcm3==p.DensityGcm3,"Incomplete preset application");
        Require(!string.IsNullOrEmpty(p.Assumptions) && !string.IsNullOrEmpty(p.ResolutionProvenance),"Missing provenance");
        var roundTrip=JsonSerializer.Deserialize<SimulationConfig>(JsonSerializer.Serialize(config))!;
        Require(JsonNode.DeepEquals(Geant4SimulationService.DetectorPayload(config),Geant4SimulationService.DetectorPayload(roundTrip)),"IPC persistence round trip");
        vm.LoadDetectorConfiguration(DetectorConfigurationPersistence.Save(config));
        Require(JsonNode.DeepEquals(Geant4SimulationService.DetectorPayload(config),Geant4SimulationService.DetectorPayload(vm.CreateSimulationConfig())),"Loading a saved detector changed geometry");
        var trajectory=vm.CreateSimulationConfig(24680,4096,recordTrajectories:true,maxTrajectories:100,threads:1);
        Require(JsonNode.DeepEquals(Geant4SimulationService.DetectorPayload(config),Geant4SimulationService.DetectorPayload(trajectory)),"Trajectory payload mismatch");
        foreach(int protectedIndex in new[]{0,3})
        {
            vm.ApplyPreset(protectedIndex);
            var original=JsonNode.Parse(File.ReadAllText(Path.Combine(baseline,$"protected-{protectedIndex}.json")))!["config"]!;
            var previous=JsonSerializer.Deserialize<SimulationConfig>(original.ToJsonString())!;
            vm.LoadDetectorConfiguration(original.ToJsonString());
            Require(JsonNode.DeepEquals(Geant4SimulationService.DetectorPayload(previous),Geant4SimulationService.DetectorPayload(vm.CreateSimulationConfig())),"Legacy saved configuration changed IPC");
            vm.ApplyPreset(protectedIndex);
            var restored=vm.CreateSimulationConfig(24680,4096,threads:1);
            Require(JsonNode.DeepEquals(Geant4SimulationService.DetectorPayload(previous),Geant4SimulationService.DetectorPayload(restored)),"Switching back changed protected IPC after " + p.Id);
        }
    }
    vm.SelectedDetectorPresetId="czt-15";
    vm.WidthMm=16;
    Require(vm.SelectedDetectorPresetId=="custom" && MainViewModel.Presets.Single(p=>p.Id=="czt-15").WidthMm==15,"Editing mutated a builtin");
    foreach(var mutate in new Action<SimulationConfig>[] {c=>c.DetectorMaterial="typo",c=>c.CrystalShape="sphere",c=>c.DetectorDensityGcm3=double.NaN,c=>c.WidthMm=0,c=>c.FrontDeadLayerMm=10,c=>c.ResolutionCoeffC=-100})
    {
        var c=vm.CreateSimulationConfig(); mutate(c);
        bool rejected=false; try { DetectorValidation.Validate(c); } catch(ArgumentException) {rejected=true;}
        Require(rejected,"Invalid detector accepted");
    }
    var broad=MainViewModel.Presets.Single(p=>p.Id=="hpge-broad-energy");
    Require(Math.Abs(broad.CalculateFwhmKeV(122)-0.72)<1e-10 && Math.Abs(broad.CalculateFwhmKeV(1332)-1.90)<1e-10,"BEGe specification fit");
    var withClock=vm.CreateSimulationConfig(); withClock.AcquisitionClock=new AcquisitionClock(new[]{new DecayComponent("photon",1000,double.PositiveInfinity)});
    Require(DetectorConfigurationPersistence.Load(DetectorConfigurationPersistence.Save(withClock)).AcquisitionClock==null,"Detector snapshot retained source-clock state");

    var cupSource = new MainViewModel(); cupSource.SelectedDetectorPresetId = "hpge-bulletized";
    var cupConfig = cupSource.CreateSimulationConfig();
    cupConfig.Coaxial.CopperCupThicknessMm = 1.7;
    cupConfig.Coaxial.CopperCupLengthMm = 123;
    cupConfig.Coaxial.CopperCupBottomMm = 4.5;
    foreach (string saved in new[] { DetectorConfigurationPersistence.Save(cupConfig), JsonSerializer.Serialize(cupConfig) })
    {
        var loaded = new MainViewModel(); loaded.LoadDetectorConfiguration(saved);
        Require(loaded.CoaxialCopperCupThicknessMm == 1.7 && loaded.CoaxialCopperCupLengthMm == 123 &&
            loaded.CoaxialCopperCupBottomMm == 4.5, "Loading dropped nondefault copper-cup VM state");
        var expectedCup = Geant4SimulationService.DetectorPayload(cupConfig)["coaxial"]!;
        Require(JsonNode.DeepEquals(expectedCup, Geant4SimulationService.DetectorPayload(loaded.CreateSimulationConfig())["coaxial"]),
            "Loading dropped copper-cup execution fields");
        Require(expectedCup["copper_cup_thickness_mm"]!.GetValue<double>() == 1.7 &&
            expectedCup["copper_cup_length_mm"]!.GetValue<double>() == 123 &&
            expectedCup["copper_cup_bottom_mm"]!.GetValue<double>() == 4.5, "Copper-cup JSON fields missing or incorrect");
        var second = new MainViewModel(); second.LoadDetectorConfiguration(loaded.SaveDetectorConfiguration());
        Require(JsonNode.DeepEquals(expectedCup, Geant4SimulationService.DetectorPayload(second.CreateSimulationConfig())["coaxial"]),
            "Copper-cup values changed after UI save/load");

        foreach (var edit in new Action<MainViewModel>[] {
            c => c.CoaxialCopperCupThicknessMm += .1,
            c => c.CoaxialCopperCupLengthMm += 1,
            c => c.CoaxialCopperCupBottomMm += .1 })
        {
            var before = loaded.CreateConfigurationSnapshot();
            var working = loaded.CreateConfigurationWorkingCopy();
            Require(JsonNode.DeepEquals(Geant4SimulationService.DetectorPayload(loaded.CreateSimulationConfig()),
                Geant4SimulationService.DetectorPayload(working.CreateSimulationConfig())), "Working copy dropped copper-cup fields");
            edit(working);
            var changed = working.CreateConfigurationSnapshot();
            Require(changed.HasGeometryChanges(before) && changed.HasSpectrumAffectingChanges(before),
                "Copper-cup edit did not invalidate geometry/acquisition compatibility");
            Require(!loaded.CreateConfigurationSnapshot().HasGeometryChanges(before), "Cancelled working edit changed live geometry");
            loaded.CommitConfigurationFromWorkingCopy(working);
            Require(JsonNode.DeepEquals(Geant4SimulationService.DetectorPayload(loaded.CreateSimulationConfig()),
                Geant4SimulationService.DetectorPayload(working.CreateSimulationConfig())), "Save dropped copper-cup edits");
        }
        var historical = JsonSerializer.SerializeToNode(loaded.CreateConfigurationSnapshot())!.AsObject();
        foreach (string key in new[] { "CoaxialCopperCupThicknessMm", "CoaxialCopperCupLengthMm", "CoaxialCopperCupBottomMm" }) historical.Remove(key);
        var oldSnapshot = new MainViewModel(); oldSnapshot.ApplyConfigurationSnapshot(historical.Deserialize<ExperimentSetupSnapshot>()!);
        Require(oldSnapshot.CoaxialCopperCupThicknessMm == .8 && oldSnapshot.CoaxialCopperCupLengthMm == 105 &&
            oldSnapshot.CoaxialCopperCupBottomMm == 3, "Historical snapshot changed original copper-cup defaults");
        loaded.SelectedDetectorPresetId = "nai-3x3";
        loaded.SelectedDetectorPresetId = "hpge-bulletized";
        Require(loaded.CoaxialCopperCupThicknessMm == .8 && loaded.CoaxialCopperCupLengthMm == 105 &&
            loaded.CoaxialCopperCupBottomMm == 3, "Preset switching retained custom copper-cup dimensions");
    }
    Console.WriteLine("Passed nondefault copper-cup payload, legacy/envelope persistence, working-copy commit/cancel, compatibility and preset resets.");
    Console.WriteLine($"Passed {MainViewModel.Presets.Count} IDs, preset application, family switching, IPC/persistence, custom isolation, and invalid-input checks.");

    foreach (string state in new[] { nameof(MainViewModel.IsContinuousAcquiring), nameof(MainViewModel.IsRunning), nameof(MainViewModel.IsTracingTrajectories) })
    {
        var locked=new MainViewModel();
        locked.SelectedDetectorPresetId="czt-15";
        locked.WidthMm=16; // Reselecting this preset would otherwise reset the custom edit.
        var original=JsonSerializer.Serialize(locked.CreateSimulationConfig());
        int selected=locked.SelectedPresetIndex;
        var other=new MainViewModel(); other.SelectedDetectorPresetId="hpge-bulletized";
        string saved=other.SaveDetectorConfiguration();
        int geometryChanges=0;
        locked.GeometryChanged+=()=>geometryChanges++;
        typeof(MainViewModel).GetProperty(state)!.SetValue(locked,true);
        Require(!locked.CanEditParameters,"Detector controls remain editable: " + state);
        foreach(var attempt in new Action[] {
            ()=>locked.SelectedPresetIndex=3,
            ()=>locked.SelectedPresetIndex=selected,
            ()=>locked.ApplyPreset(0),
            ()=>locked.ApplyPreset(selected),
            ()=>locked.BrowserDetectorPreset=MainViewModel.Presets[3],
            ()=>locked.DetectorCategory=DetectorLibrary.Categories[0],
            ()=>locked.SelectedDetectorPresetChoice=other.DetectorPresetChoices.First(c=>c.Preset!=null),
            ()=>locked.SelectedDetectorPresetId="nai-3x3",
            ()=>locked.LoadDetectorConfiguration(saved),
            ()=>locked.CoaxialCopperCupThicknessMm=1.7,
            ()=>locked.CoaxialCopperCupLengthMm=123,
            ()=>locked.CoaxialCopperCupBottomMm=4.5
        })
        {
            attempt();
            Require(locked.SelectedPresetIndex==selected && JsonSerializer.Serialize(locked.CreateSimulationConfig())==original && geometryChanges==0,"Running detector changed: " + state);
        }
        typeof(MainViewModel).GetProperty(state)!.SetValue(locked,false);
        Require(locked.CanEditParameters,"Detector controls did not unlock: " + state);
        locked.SelectedDetectorPresetId="nai-3x3";
        Require(locked.SelectedDetectorPresetId=="nai-3x3" && geometryChanges>0,"Preset remained locked after acquisition: " + state);
        locked.LoadDetectorConfiguration(saved);
        Require(locked.SelectedDetectorPresetId=="hpge-bulletized","Configuration loading remained locked after acquisition: " + state);
    }
    Console.WriteLine("Passed detector selection/application/load freeze during continuous, batch and trajectory runs, and editing after completion.");
}
if(args.Contains("--smoke"))
{
    var reports=new List<object>();
    Environment.SetEnvironmentVariable("GS_GEOMETRY_AUDIT","1");
    foreach(var p in MainViewModel.Presets.Where(p=>!p.IsCustom))
    {
        using var service=new Geant4SimulationService();
        var log=new System.Text.StringBuilder();
        service.LogReceived += line => { lock(log) log.AppendLine(line); };
        var vm=new MainViewModel(); vm.SelectedDetectorPresetId=p.Id;
        foreach(double energy in p.Material is "G4_Ge" or "GS_CdTe" ? new[]{59.5,1332.0} : new[]{661.657})
        {
            var c=vm.CreateSimulationConfig(13579,4096,threads:1);
            c.EmissionMode=SourceEmissionMode.DiscreteLines; c.DiscreteLines=new() {new(){EnergyKeV=energy,Intensity=1}};
            c.StandoffDistanceMm=10; c.SourceDiskRadiusMm=2.5; c.SourceInWell=p.Topology=="well_type";
            c.RecordTrajectories=true; c.MaxRecordedTrajectories=32;
            var spectrum=await service.RunSimulationAsync(c);
            Require(spectrum.Trajectories?.Count>0,"Trajectory request returned no events");
            Require(spectrum.RawCounts.Sum()>0,"No energy deposition: " + p.Id);
            Require(spectrum.RawCounts.Skip((int)Math.Ceiling(energy/spectrum.KeVPerChannel)+1).Sum()==0,"Energy exceeds monoenergetic source");
            string logText; lock(log) logText=log.ToString();
            Require(logText.Contains("GEOMETRY_AUDIT"),"Missing native geometry audit");
            var report=new {p.Id,energyKeV=energy,config=c,counts=spectrum.RawCounts.Sum(),audit=logText.Split('\n').Where(l=>l.Contains("GEOMETRY_AUDIT")).Last(),physics=spectrum.Metadata.Physics};
            var audit=JsonNode.Parse(report.audit[report.audit.IndexOf('{')..])!;
            Require(audit["sensitive_logical"]!.GetValue<string>()=="Crystal_Log","Wrong sensitive volume");
            Require(Math.Abs(audit["density"]!.GetValue<double>()-p.DensityGcm3)<1e-10,"Native density differs from preset");
            var stoichiometry=p.Material switch
            {
                "GS_CZT"=>new Dictionary<string,int>{{"Cd",9},{"Zn",1},{"Te",10}},
                "GS_CdTe"=>new(){{"Cd",1},{"Te",1}},
                "GS_LaBr3_Host"=>new(){{"La",1},{"Br",3}},
                "G4_CERIUM_BROMIDE"=>new(){{"Ce",1},{"Br",3}},
                "G4_BGO"=>new(){{"Bi",4},{"Ge",3},{"O",12}},
                "GS_GAGG_Host"=>new(){{"Gd",3},{"Al",2},{"Ga",3},{"O",12}},
                "GS_SrI2_Host"=>new(){{"Sr",1},{"I",2}},
                "GS_CsI_Host"=>new(){{"Cs",1},{"I",1}},
                "GS_PVT"=>new(){{"C",9},{"H",10}},
                _=>null
            };
            if(stoichiometry!=null)
            {
                var ratios=audit["elements"]!.AsArray().Select(e=>e!["mass_fraction"]!.GetValue<double>()/e["atomic_mass"]!.GetValue<double>()/stoichiometry[e["symbol"]!.GetValue<string>()]).ToArray();
                Require(ratios.All(r=>Math.Abs(r/ratios[0]-1)<1e-10),"Wrong native stoichiometry for " + p.Id);
            }
            Require(!audit["overlap"]!.GetValue<bool>(),"Unexpected native overlap in " + p.Id);
            if(p.UseIndependentGeometry) Require(Math.Abs(audit["active_volume_mm3"]!.GetValue<double>()-vm.IndependentActiveVolumeMm3)/vm.IndependentActiveVolumeMm3<0.005,"Native active volume differs from display");
            if(p.Material=="GS_CZT")
            {
                var atoms=audit["elements"]!.AsArray().Select(e=>e!["mass_fraction"]!.GetValue<double>()/e["atomic_mass"]!.GetValue<double>()).ToArray();
                Require(Math.Abs(atoms[0]/atoms[1]-9)<1e-10 && Math.Abs(atoms[2]/atoms[1]-10)<1e-10,"CZT is not Cd:Zn:Te=9:1:10");
            }
            reports.Add(report);
            Directory.CreateDirectory(Path.Combine(root,"artifacts/phase2"));
            using(var writer=new StreamWriter(Path.Combine(root,"artifacts/phase2",$"{p.Id}-{energy}.csv")))
            {
                writer.WriteLine("Energy_keV,Raw_counts,Gaussian_counts");
                for(int bin=0;bin<spectrum.Channels;bin++) writer.WriteLine(FormattableString.Invariant($"{spectrum.GetChannelEnergy(bin):G17},{spectrum.RawCounts[bin]},{spectrum.SmearedCounts[bin]}"));
            }
            Console.WriteLine($"SMOKE {p.Id} {energy} keV: {spectrum.RawCounts.Sum()} hits; overlap={audit["overlap"]}; volume={audit["active_volume_mm3"]} mm³");
        }
        Directory.CreateDirectory(Path.Combine(root,"artifacts/phase2"));
        File.WriteAllText(Path.Combine(root,"artifacts/phase2",p.Id+".log"),log.ToString());
    }
    File.WriteAllText(Path.Combine(root,"artifacts/phase2/smoke.json"),JsonSerializer.Serialize(reports,new JsonSerializerOptions{WriteIndented=true}));
    Environment.SetEnvironmentVariable("GS_GEOMETRY_AUDIT",null);
}
if(args.Contains("--density"))
{
    Environment.SetEnvironmentVariable("GS_GEOMETRY_AUDIT","1");
    using var service=new Geant4SimulationService();
    string? latest=null;
    service.LogReceived+=line=>{if(line.Contains("GEOMETRY_AUDIT")) latest=line;};
    foreach(var id in new[]{"hpge-broad-energy","czt-15","bgo-2x2","cebr3-2x2"})
    {
        var vm=new MainViewModel(); vm.SelectedDetectorPresetId=id;
        var c=vm.CreateSimulationConfig(24680,64,threads:1);
        c.EmissionMode=SourceEmissionMode.DiscreteLines; c.DiscreteLines=new(){new(){EnergyKeV=661.657,Intensity=1}};
        foreach(var factor in new[]{1.01,1.0,1.01})
        {
            c.DetectorDensityGcm3=vm.DetectorDensityGcm3*factor;
            await service.RunSimulationAsync(c);
            var audit=JsonNode.Parse(latest![latest!.IndexOf('{')..])!;
            Require(Math.Abs(audit["density"]!.GetValue<double>()-c.DetectorDensityGcm3)<1e-10,"Density override/cache failed: " + id);
        }
    }
    // Check protected definitions in the same process after creating density variants.
    foreach(int i in new[]{0,3})
    {
        var c=JsonSerializer.Deserialize<SimulationConfig>(JsonNode.Parse(File.ReadAllText(Path.Combine(baseline,$"protected-{i}.json")))!["config"]!.ToJsonString())!;
        c.TotalEvents=64;
        await service.RunSimulationAsync(c);
        var audit=JsonNode.Parse(latest![latest!.IndexOf('{')..])!;
        Require(Math.Abs(audit["density"]!.GetValue<double>()-c.DetectorDensityGcm3)<1e-10,"Protected material cache was changed");
    }
    Environment.SetEnvironmentVariable("GS_GEOMETRY_AUDIT",null);
    // Fresh processes disable audit sampling before exact transport comparisons.
    foreach(int i in new[]{0,3})
    {
        using var cleanService=new Geant4SimulationService();
        var c=JsonSerializer.Deserialize<SimulationConfig>(JsonNode.Parse(File.ReadAllText(Path.Combine(baseline,$"protected-{i}.json")))!["config"]!.ToJsonString())!;
        var spectrum=await cleanService.RunSimulationAsync(c);
        Require(spectrum.RawCounts.SequenceEqual(JsonSerializer.Deserialize<long[]>(File.ReadAllText(Path.Combine(baseline,$"raw-{i}.json")))!),"Density variants changed protected transport");
    }
    Console.WriteLine("Passed density overrides, nominal restoration, repeated material cache reuse, and protected fixed-seed transport.");
}

// Bug Cluster #4 validation, optical window 0/material preservation, and native Marinelli cup-thickness checks
{
    var vmVal = new MainViewModel();
    vmVal.SelectedDetectorPresetId = "hpge-bulletized";
    Require(Math.Abs(vmVal.CoaxialContactPinLengthMm - 32.0) < 1e-6, "hpge-bulletized ContactPinLengthMm should clear rounded bore tip at 32.0 mm");
    var validCoax = vmVal.CreateSimulationConfig();
    DetectorValidation.Validate(validCoax);

    static void ExpectValidationError(Action action, string label)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new Exception("Expected DetectorValidation.Validate failure for: " + label);
    }

    ExpectValidationError(() =>
    {
        var bad = vmVal.CreateSimulationConfig();
        bad.Coaxial.ContactPinLengthMm = 32.6;
        DetectorValidation.Validate(bad);
    }, "rounded bore-tip axial pin overlap (32.6 mm)");

    ExpectValidationError(() =>
    {
        var bad = vmVal.CreateSimulationConfig();
        bad.Coaxial.CoreDepthMm = 46.4;
        bad.Coaxial.InnerDeadLayerMm = 0.3;
        bad.Coaxial.ContactPinLengthMm = 20.0;
        DetectorValidation.Validate(bad);
    }, "CoreDepthMm + InnerDeadLayerMm >= DetectorLengthMm");

    ExpectValidationError(() =>
    {
        var bad = vmVal.CreateSimulationConfig();
        bad.Coaxial.CoreDepthMm = 2.0;
        bad.Coaxial.ContactPinLengthMm = 1.0;
        DetectorValidation.Validate(bad);
    }, "CoreDepthMm <= rounded bore cap height");

    ExpectValidationError(() =>
    {
        var bad = vmVal.CreateSimulationConfig();
        bad.Coaxial.ContactPinRadiusMm = bad.Coaxial.CoreRadiusMm;
        bad.Coaxial.ContactPinLengthMm = 10.0;
        DetectorValidation.Validate(bad);
    }, "ContactPinRadiusMm == CoreRadiusMm zero radial clearance");

    var presetZeroOpt = DetectorLibrary.Clone(MainViewModel.Presets.First(p => p.Id == "nai-3x3"));
    presetZeroOpt.Id = "test-zero-optwin";
    presetZeroOpt.Scintillator.OpticalWindowThicknessMm = 0.0;
    presetZeroOpt.Scintillator.OpticalWindowMaterial = "G4_Pyrex_Glass";
    presetZeroOpt.LightGuideThicknessMm = 3.0;
    MainViewModel.Presets.Add(presetZeroOpt);
    try
    {
        vmVal.ApplyPreset(MainViewModel.Presets.Count - 1);
        Require(Math.Abs(vmVal.OpticalWindowThicknessMm) < 1e-9, "ApplyPreset must preserve explicit 0 OpticalWindowThicknessMm");
    }
    finally
    {
        MainViewModel.Presets.RemoveAt(MainViewModel.Presets.Count - 1);
    }

    if (args.Contains("--native"))
    {
        Environment.SetEnvironmentVariable("GS_GEOMETRY_AUDIT", "1");
        try
        {
            using var clusterSvc = new Geant4SimulationService();
            string? auditLine = null;
            clusterSvc.LogReceived += line => { if (line.Contains("GEOMETRY_AUDIT")) auditLine = line; };

            // Coaxial + Marinelli with non-default CopperCupThicknessMm = 2.5
            var coaxVm = new MainViewModel();
            coaxVm.SelectedDetectorPresetId = "hpge-bulletized";
            coaxVm.CoaxialCopperCupThicknessMm = 2.5;
            coaxVm.SourceGeometry = "marinelli";
            var coaxCfg = coaxVm.CreateSimulationConfig(10101, 64, threads: 1);
            await clusterSvc.RunSimulationAsync(coaxCfg);
            var coaxAudit = JsonNode.Parse(auditLine![auditLine!.IndexOf('{')..])!;
            Require(!coaxAudit["overlap"]!.GetValue<bool>(), "Coaxial Marinelli with custom CopperCupThicknessMm must have zero native overlaps");

            // Solid cylinder with explicit optical_window_thickness_mm = 0
            var naiVm = new MainViewModel();
            naiVm.SelectedDetectorPresetId = "nai-3x3";
            Require(naiVm.OpticalWindowMaterial == "G4_Pyrex_Glass", "nai-3x3 OpticalWindowMaterial must match stated Pyrex design");
            naiVm.OpticalWindowThicknessMm = 0.0;
            var naiZeroCfg = naiVm.CreateSimulationConfig(10102, 64, threads: 1);
            await clusterSvc.RunSimulationAsync(naiZeroCfg);
            var naiAudit = JsonNode.Parse(auditLine![auditLine!.IndexOf('{')..])!;
            Require(!naiAudit["overlap"]!.GetValue<bool>(), "Solid cylinder optical window = 0 must have zero native overlaps");

            // Well-type with explicit optical_window_material = G4_PLEXIGLASS
            var wellVm = new MainViewModel();
            wellVm.SelectedDetectorPresetId = "nai-well-3x3";
            wellVm.OpticalWindowMaterial = "G4_PLEXIGLASS";
            var wellCfg = wellVm.CreateSimulationConfig(10103, 64, threads: 1);
            await clusterSvc.RunSimulationAsync(wellCfg);
            var wellAudit = JsonNode.Parse(auditLine![auditLine!.IndexOf('{')..])!;
            Require(!wellAudit["overlap"]!.GetValue<bool>(), "Well-type with G4_PLEXIGLASS optical window must have zero native overlaps");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GS_GEOMETRY_AUDIT", null);
        }
    }
    Console.WriteLine("Passed Bug Cluster #4 C# validation, zero optical window preservation, and native Marinelli checks.");
}

static void Require(bool value, string message) { if (!value) throw new Exception(message); }
static void UpdateHistoricalCo60Metadata(JsonNode node)
{
    // The radionuclide catalog expanded Co-60's display label and corrected two X-ray
    // yields after these detector fixtures were captured. All detector fields still compare.
    if (node is JsonObject obj)
    {
        if (obj["id"] is JsonValue id && id.TryGetValue<string>(out var value) && value == "Co60")
        {
            if (obj["displayName"]?.GetValue<string>() == "Co-60 (1173.2 + 1332.5 keV Cascade)")
                obj["displayName"] = "Co-60 (1173.2 + 1332.5 keV Cascade; 5.27 y)";
            if (obj["halfLifeDisplay"]?.GetValue<string>() == "5.27 years")
                obj["halfLifeDisplay"] = "5.27 y";
            if (obj["discreteLines"] is JsonArray lines)
                foreach (var line in lines)
                {
                    double energy = line!["EnergyKeV"]!.GetValue<double>();
                    if (energy == 7.47 || energy == 8.30)
                    {
                        double oldYield = energy == 7.47 ? .01 : .001;
                        double newYield = oldYield / 100;
                        double curYield = line["Yield"]!.GetValue<double>();
                        if (curYield == oldYield) line["Yield"] = newYield;
                        else Require(Math.Abs(curYield - newYield) < 1e-12, "Historical source-unit fixture unexpectedly changed");
                    }
                }
        }
        foreach (var child in obj.ToList()) if (child.Value != null) UpdateHistoricalCo60Metadata(child.Value);
    }
    else if (node is JsonArray array)
        foreach (var child in array) if (child != null) UpdateHistoricalCo60Metadata(child);
}
static void Compare(JsonNode expected, JsonNode actual, string path)
{
    // Added metadata is allowed; every pre-existing field must remain equivalent.
    if (expected is JsonObject obj)
        foreach (var kv in obj) { Require(actual.AsObject().ContainsKey(kv.Key), path + "." + kv.Key); Compare(kv.Value!, actual[kv.Key]!, path + "." + kv.Key); }
    else if (expected is JsonArray array)
    {
        Require(actual is JsonArray actualArray && actualArray.Count == array.Count, path + " array length changed");
        for (int i = 0; i < array.Count; i++) Compare(array[i]!, actual[i]!, $"{path}[{i}]");
    }
    else Require(JsonNode.DeepEquals(expected, actual), path + " changed");
}
