using System;
using System.Collections.Generic;
using System.Linq;
using GammaSandbox.Models;

namespace GammaSandbox.ViewModels;

internal sealed record MaterialAssignment(SetupSection Section, string Field, string Label,
    string Material, bool Active, string? ObjectId = null)
{
    internal string Caption => $"{Section} · {Label}" +
        (ObjectId == null ? "" : $" ({ObjectId})") + (Active ? "" : " · inactive");
}

public partial class MainViewModel
{
    // Read stored assignments, never the drop-down's display fallback. Inactive
    // assignments still survive a round trip and must protect their definitions.
    private IEnumerable<MaterialAssignment> ComponentMaterials()
    {
        const SetupSection source = SetupSection.Source, detector = SetupSection.Detector, room = SetupSection.Environment;
        yield return new(source, nameof(SelectedMatrixMaterialItem), "Sample matrix", MatrixMaterial, !IsPointDisk);
        yield return new(source, nameof(SelectedContainerWallMaterialItem), "Container wall", ContainerWallMaterial, !IsPointDisk);
        yield return new(source, nameof(SelectedEncapsulationBodyMaterialItem), "Capsule body", EncapsulationBodyMaterial, EncapsulationEnabled);
        yield return new(source, nameof(SelectedEncapsulationPlugMaterialItem), "Capsule plug", EncapsulationPlugMaterial, EncapsulationEnabled);
        yield return new(source, nameof(SelectedEncapsulationWindowMaterialItem), "Capsule window", EncapsulationWindowMaterial, EncapsulationEnabled);
        yield return new(source, nameof(SelectedEncapsulationBackingMaterialItem), "Capsule backing", EncapsulationBackingMaterial, EncapsulationEnabled);
        yield return new(detector, nameof(SelectedDetectorMaterialItem), "Crystal", DetectorMaterial, true);
        yield return new(detector, nameof(SelectedWindowMaterialItem), "Housing window", WindowMaterial, true);
        yield return new(detector, nameof(SelectedWellLinerMaterialItem), "Well liner", WellLinerMaterial, IsWellType);
        yield return new(detector, nameof(SelectedOpticalWindowMaterialItem), "Optical window", OpticalWindowMaterial, ShowScintillatorOpticalControls);
        yield return new(room, nameof(SelectedShieldMaterialItem), "Shield", EnvironmentShieldMaterial, IsShieldEnclosure);
        yield return new(room, nameof(SelectedTinLinerMaterialItem), "Intermediate liner", EnvironmentTinLinerMaterial, IsShieldEnclosure && EnvironmentTinThicknessMm > 0);
        yield return new(room, nameof(SelectedCopperLinerMaterialItem), "Inner liner", EnvironmentCopperLinerMaterial, IsShieldEnclosure && EnvironmentCopperThicknessMm > 0);
        yield return new(room, nameof(SelectedTableMaterialItem), "Bench", EnvironmentTableMaterial, SurroundingsMode != "open_atmosphere");
        yield return new(room, nameof(SelectedWallMaterialItem), "Room walls", EnvironmentWallMaterial, SurroundingsMode == "counting_room");
    }

    internal IEnumerable<MaterialAssignment> MaterialUses(MaterialLibraryEntry entry)
    {
        bool Matches(string token) => string.Equals(token?.Trim(), entry.Id, StringComparison.OrdinalIgnoreCase) ||
            entry.Custom != null && string.Equals(token?.Trim(), entry.Name, StringComparison.OrdinalIgnoreCase)
            && !CustomMaterials.Any(m => string.Equals(m.Id, token?.Trim(), StringComparison.OrdinalIgnoreCase))
            && !BuiltinMaterials.Any(m => string.Equals(m.Id, token?.Trim(), StringComparison.OrdinalIgnoreCase));

        foreach (var use in ComponentMaterials())
            if (Matches(use.Material)) yield return use;
        foreach (var obj in EnvironmentCustomObjects)
            if (obj != null && Matches(obj.MaterialId))
                yield return new(SetupSection.Environment, nameof(SelectedCustomObjectMaterialItem),
                    obj.Name, obj.MaterialId, obj.IsEnabled, obj.Id);
    }
}
