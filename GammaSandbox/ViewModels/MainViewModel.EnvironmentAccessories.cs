using System.Collections.Generic;
using System.IO;
using System.Linq;
using GammaSandbox.Models;
using GammaSandbox.Services;

namespace GammaSandbox.ViewModels;

public partial class MainViewModel
{
    internal EnvironmentSetupLayout? ActiveEnvironmentAccessory { get; set; }

    public IReadOnlyList<EnvironmentAccessoryOption> EnvironmentAccessories => EnvironmentAccessoryLibrary.Options;
    public int SelectedEnvironmentAccessoryIndex => EnvironmentAccessoryLibrary.IndexOf(ActiveEnvironmentAccessory);
    public EnvironmentAccessoryOption SelectedEnvironmentAccessory => EnvironmentAccessories[SelectedEnvironmentAccessoryIndex];
    public bool IsAttenuationPlateSelected => ActiveEnvironmentAccessory == EnvironmentSetupLayout.AttenuationPlate;
    public bool NarrowBeamApertureEnabled => FindNarrowBeamAperture()?.IsEnabled == true;

    internal SetupTemplateApplyResult ApplyEnvironmentAccessorySelection(int index)
    {
        if (!CanEditParameters || index < 0 || index >= EnvironmentAccessories.Count)
            return new SetupTemplateApplyResult { ErrorMessage = "The experiment accessory cannot be applied right now." };

        var option = EnvironmentAccessories[index];
        if (option.Layout == ActiveEnvironmentAccessory && option.Layout == null)
            return new SetupTemplateApplyResult { Succeeded = true };
        if (option.Layout != ActiveEnvironmentAccessory && option.Template is { } template)
            return ApplySetupTemplate(template, new SetupTemplateApplyOptions { AllowGeometryWarnings = true });

        var candidate = CreateConfigurationWorkingCopy();
        candidate.ActiveEnvironmentAccessory = option.Layout;
        return ApplyComposedEnvironment(candidate);
    }

    internal SetupTemplateApplyResult ApplyNarrowBeamAperture(bool enabled)
    {
        if (!CanEditParameters || !IsAttenuationPlateSelected)
            return new SetupTemplateApplyResult { ErrorMessage = "Apply the attenuation plate before fitting its aperture." };

        var candidate = CreateConfigurationWorkingCopy();
        var aperture = candidate.FindNarrowBeamAperture();
        if (aperture == null)
            return new SetupTemplateApplyResult { ErrorMessage = "Reapply the attenuation plate to restore its aperture." };
        aperture.IsEnabled = enabled;
        return ApplyComposedEnvironment(candidate);
    }

    internal void NotifyEnvironmentAccessorySelection()
    {
        OnPropertyChanged(nameof(SelectedEnvironmentAccessoryIndex));
        OnPropertyChanged(nameof(SelectedEnvironmentAccessory));
        OnPropertyChanged(nameof(IsAttenuationPlateSelected));
        OnPropertyChanged(nameof(NarrowBeamApertureEnabled));
    }

    private EnvironmentCustomObject? FindNarrowBeamAperture() =>
        _environmentCustomObjects.FirstOrDefault(obj => obj.IsPresetObject && obj.IsAccessoryObject
            && obj.Id.StartsWith("attenuation_aperture", System.StringComparison.Ordinal));

    private SetupTemplateApplyResult ApplyComposedEnvironment(MainViewModel candidate)
    {
        double? adjustedStandoff;
        try
        {
            adjustedStandoff = EnvironmentSetupFitter.Compose(candidate);
        }
        catch (InvalidDataException ex)
        {
            return new SetupTemplateApplyResult { ErrorMessage = ex.Message };
        }

        var issues = candidate.ValidateConfiguration(allowMaterialNormalization: true);
        if (issues.Count > 0)
        {
            var geometryMessages = candidate.GetGeometryWarningSummary().Messages.ToHashSet(System.StringComparer.Ordinal);
            var blocking = issues.Where(issue => !geometryMessages.Contains(issue.Message)).ToArray();
            if (blocking.Length > 0)
                return new SetupTemplateApplyResult { ErrorMessage = string.Join("; ", blocking.Select(issue => issue.Message)) };
        }

        var snapshot = candidate.CreateConfigurationSnapshot();
        if (IsWorkingCopy)
        {
            ApplyConfigurationSnapshot(snapshot);
            NotifyGeometryChanged();
        }
        else
        {
            CommitConfigurationSnapshot(snapshot);
        }
        return new SetupTemplateApplyResult { Succeeded = true, AdjustedSourceStandoffMm = adjustedStandoff };
    }
}
