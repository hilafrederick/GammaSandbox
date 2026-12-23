using System.Text.Json;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;

if (args.Length != 1)
    throw new ArgumentException("Supply a fresh fixture output directory.");
Directory.CreateDirectory(args[0]);

var vm = new MainViewModel();
var scope = SceneScopeId.ForMain();
var revision = new SceneRevisionId(scope, 1);
var policies = new[] { MeshDetailPolicy.Standard, MeshDetailPolicy.High, MeshDetailPolicy.Audit };
vm.SourceGeometry = "cylinder_vial";
vm.ContainerWallMm = 1;
vm.VialOuterRadiusMm = 11;
vm.VialHeightMm = 50;
vm.VialFillVolumeMl = .22;
vm.DetectorRadiusMm = 38.1;
vm.DetectorLengthMm = 76.2;
vm.DetectorYMm = 50;

var config = vm.CreateSimulationConfig(1, 1, threads: 1);
var measurement = SceneSnapshotAdapter.CreateGeometryRequest(config, scope, revision);
Require(measurement.IsValid, string.Join(", ", measurement.ValidationIssues));
foreach (var policy in policies)
{
    var requestId = Guid.NewGuid();
    byte[] bytes = GeometryExportRequest.Serialize(config, revision, requestId, policy);
    using var document = JsonDocument.Parse(bytes);
    var root = document.RootElement;
    var inputs = root.GetProperty("geometry");
    var source = inputs.GetProperty("source");
    Require(root.GetProperty("requestDigest").GetString() == measurement.Digest.Value, "Stage 01 digest");
    Require(root.GetProperty("requestId").GetString() == requestId.ToString("N"), "Request ID");
    Require(root.GetProperty("tessellation").GetProperty("rotationSteps").GetInt32() == policy.RotationSteps,
        "Tessellation steps");
    Require(inputs.EnumerateObject().Count() == 4, "Unexpected run or configuration inputs");
    foreach (string field in new[] { "source_mode", "nuclides", "seed", "record_pulses", "acquisition_history_offset" })
        Require(!source.TryGetProperty(field, out _), $"Transport-only field {field} in source request");
    Require(Math.Abs(source.GetProperty("matrix").GetProperty("fill_height_mm").GetDouble() - .70) < 1e-6, "Native fill input");
    File.WriteAllBytes(Path.Combine(args[0], $"vial-{policy.RotationSteps}.json"), bytes);
}
foreach (var (preset, index) in MainViewModel.Presets.Select((preset, index) => (preset, index)))
{
    vm.SelectedPresetIndex = index;
    vm.SourceGeometry = "point_disk";
    var bytes = GeometryExportRequest.Serialize(vm.CreateSimulationConfig(), revision, Guid.NewGuid(), MeshDetailPolicy.Standard);
    File.WriteAllBytes(Path.Combine(args[0], $"{preset.Id}.json"), bytes);
}

Console.WriteLine($"Stage 01 vial request {measurement.Digest.Value}, 3 tessellation policies, {MainViewModel.Presets.Count} preset requests.");

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
