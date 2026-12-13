using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace GammaSandbox;

public partial class MainWindow
{
    private sealed record CatalogEntry(string Id, string Label, ShellCommand Command)
    {
        public override string ToString() => Label;
    }

    private void PopulateCatalogMenus()
    {
        var vm = _viewModel;
        ShellCommand Preset(string group, string id, string label, Action<MainViewModel> select, Func<bool> selected,
            bool geometry = false, bool source = false) =>
            new(group + "." + id, label, async () =>
            {
                if (!await ApplyPresetAsync("Apply " + label, select, geometry, source)) return;
                vm.StatusText = vm.HasGeometryWarning ? "Geometry clash · " + vm.GeometryWarningBannerText : "Applied " + label;
            }, () => Busy, Selected: selected);

        Add(SourceMenu, SetupCommand(SetupSection.Source, "Source settings…"));
        SourceMenu.Items.Add(new Separator());
        var single = Group(SourceMenu, "Single nuclide");
        var nuclides = vm.Nuclides.Where(n => n.Id is not ("Th232_series" or "U238_series"))
            .Select(n =>
            {
                string label = string.IsNullOrWhiteSpace(n.DisplayName) ? n.Name : n.DisplayName;
                return new CatalogEntry(n.Id, label, Preset("Nuclide", n.Id, label,
                    copy => copy.SelectedNuclideIndex = copy.Nuclides.ToList().FindIndex(x => x.Id == n.Id),
                    () => vm.IsRadioactiveDecayMode && vm.ActiveNuclides is [{ IsEnabled: true, Support: null } active]
                        && active.Nuclide.Id == n.Id, source: true));
            }).ToArray();
        foreach (string id in new[] { "Cs137", "Co60", "Na22", "Na24", "Bi207", "Ba133", "Am241", "Eu152" })
        {
            var entry = nuclides.FirstOrDefault(n => n.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (entry != null) Add(single, entry.Command, entry.Id);
        }
        single.Items.Add(new Separator());
        Add(single, new("BrowseNuclides", "Browse all…", () => BrowseAsync("Replace with a single nuclide", nuclides), () => Busy));

        var mixtures = Group(SourceMenu, "Decay mixtures");
        foreach (var preset in vm.CocktailPresets)
            Add(mixtures, Preset("Mixture", preset.Id, preset.Name, copy => copy.ApplyCocktailPresetById(preset.Id),
                () => vm.IsRadioactiveDecayMode && vm.CocktailPresets.ElementAtOrDefault(vm.SelectedCocktailPresetIndex)?.Id == preset.Id
                    && vm.ActiveNuclides.Count == preset.Components.Count && vm.ActiveNuclides.Zip(preset.Components).All(pair =>
                        pair.First.IsEnabled && pair.First.Support == preset.Support && pair.First.Nuclide.Id == pair.Second.NuclideId
                        && pair.First.ActivityKBq == pair.Second.ActivityKBq), source: true), preset.Id);

        var photons = Group(SourceMenu, "Independent photon lines");
        foreach (var preset in vm.DiscreteLinePresets)
            Add(photons, Preset("Lines", preset.Id, preset.Name, copy => copy.ApplyDiscreteLinesPresetById(preset.Id),
                () => vm.IsDiscreteLinesMode && vm.DiscreteLinePresets.ElementAtOrDefault(vm.SelectedDiscretePresetIndex)?.Id == preset.Id
                    && vm.DiscreteLines.Select(l => (l.EnergyKeV, l.Intensity))
                        .SequenceEqual(preset.Lines.Select(l => (l.EnergyKeV, l.Intensity))), source: true), preset.Id);

        var bins = Group(SourceMenu, "Continuous spectrum");
        foreach (var preset in vm.SpectrumBinPresets)
            Add(bins, Preset("Bins", preset.Id, preset.Name, copy =>
            {
                copy.SelectedEmissionMode = SourceEmissionMode.HistogramSpectrum;
                int index = copy.SpectrumBinPresets.ToList().FindIndex(p => p.Id == preset.Id);
                if (index == copy.SelectedSpectrumPresetIndex) copy.ApplySpectrumBinPreset(preset);
                else copy.SelectedSpectrumPresetIndex = index;
            }, () => vm.IsHistogramSpectrumMode && vm.SpectrumBinPresets.ElementAtOrDefault(vm.SelectedSpectrumPresetIndex)?.Id == preset.Id
                && vm.SpectrumBins.Select(b => (b.EMinKeV, b.EMaxKeV, b.Weight))
                    .SequenceEqual(preset.Bins.Select(b => (b.EMinKeV, b.EMaxKeV, b.Weight))), source: true), preset.Id);

        SourceMenu.Items.Add(new Separator());
        var containers = Group(SourceMenu, "Container");
        foreach (var (id, label) in new[] { ("point_disk", "Point / Check Disk"), ("cylinder_vial", "Cylindrical Vial"), ("marinelli", "Marinelli Beaker") })
            Add(containers, Preset("Shape", id, label, copy => copy.SourceGeometry = id, () => vm.SourceGeometry == id, geometry: true), id);
        containers.Items.Add(new Separator());
        var samples = ContainerPresetLibrary.Presets.Select(p => new CatalogEntry(p.Id, p.Name,
            Preset("Container", p.Id, p.Name, copy =>
            {
                copy.SourceGeometry = p.Geometry;
                int index = copy.ContainerPresets.ToList().FindIndex(c => c.Id == p.Id);
                if (index == copy.SelectedContainerPresetIndex) copy.ApplyContainerPreset(index);
                else copy.SelectedContainerPresetIndex = index;
            }, () => vm.ContainerPresets.ElementAtOrDefault(vm.SelectedContainerPresetIndex)?.Id == p.Id, geometry: true))).ToArray();
        Add(containers, new("BrowseContainers", "Browse presets…", () => BrowseAsync("Container presets", samples), () => Busy));
        Add(SourceMenu, new("Well", "Place in well", () => ApplyPresetAsync("Change in-well placement",
            copy => copy.SourceInWell = !copy.SourceInWell, allowGeometryWarnings: true),
            () => Busy ?? (vm.CanBeInWell ? null : "requires a well and a disk or vial"),
            Selected: () => vm.SourceInWell), "well");

        Add(DetectorMenu, SetupCommand(SetupSection.Detector, "Detector settings…"));
        DetectorMenu.Items.Add(new Separator());
        var families = Group(DetectorMenu, "Presets");
        _detectorGroup = families;
        var detectors = new List<CatalogEntry>();
        foreach (var family in vm.DetectorPresets.GroupBy(p => p.Family))
        {
            var group = Group(families, family.Key);
            foreach (var preset in family)
            {
                var command = Preset("Detector", preset.Id, preset.Name, copy => copy.SelectedDetectorPresetId = preset.Id,
                    () => vm.SelectedDetectorPresetId == preset.Id, geometry: true);
                Add(group, command, preset.Id);
                detectors.Add(new(preset.Id, $"{preset.Name}  ·  {preset.Family}", command));
            }
        }
        Add(DetectorMenu, new("BrowseDetectors", "Browse all detectors…", () => BrowseAsync("Detector presets", detectors), () => Busy));
        var files = Group(DetectorMenu, "Detector files");
        Add(files, new("LoadDetector", "Open legacy detector JSON…",
            () => OpenSetupAtAsync(SetupSection.Detector, SetupDestination.LoadDetector), () => Busy));
        Add(files, new("SaveDetector", "Save legacy detector JSON…",
            () => OpenSetupAtAsync(SetupSection.Detector, SetupDestination.SaveDetector), () => Busy));

        Present(EnvironmentSettingsMenuItem, SetupCommand(SetupSection.Environment, "Environment settings…"));
        foreach (var preset in vm.DisplayEnvironmentPresets)
            Add(EnvironmentPresetsMenuItem, new("Enclosure." + preset.Id, preset.Name,
                () => ApplyEnvironmentAsync(preset.Name, copy => copy.ApplyEnvironmentPresetSelection(
                    copy.EnvironmentPresets.ToList().FindIndex(p => p.Id == preset.Id))), () => Busy,
                Selected: () => vm.EnvironmentPresetId == preset.Id && !vm.IsCustomEnvironment), preset.Id);
        foreach (var accessory in vm.EnvironmentAccessories)
            Add(EnvironmentAccessoriesMenuItem, new("Accessory." + accessory.Id, accessory.Name,
                () => ApplyEnvironmentAsync(accessory.Name, copy => copy.ApplyEnvironmentAccessorySelection(
                    copy.EnvironmentAccessories.ToList().FindIndex(a => a.Id == accessory.Id)), isAccessory: true),
                () => Busy, Selected: () => vm.SelectedEnvironmentAccessory.Id == accessory.Id), accessory);
        Present(ApertureMenuItem, new("Aperture", "Narrow-beam aperture",
            () => ApplyEnvironmentAsync("Narrow-beam aperture", copy => copy.ApplyNarrowBeamAperture(!copy.NarrowBeamApertureEnabled), true),
            () => Busy ?? (vm.IsAttenuationPlateSelected ? null : "requires attenuation plate"),
            Selected: () => vm.NarrowBeamApertureEnabled));
        var air = Group(EnvironmentMenu, "Atmosphere");
        Add(air, Preset("Atmosphere", "air", "Air", copy => copy.IsVacuumAtmosphere = false, () => !vm.IsVacuumAtmosphere), "air");
        Add(air, Preset("Atmosphere", "vacuum", "Ideal Vacuum", copy => copy.IsVacuumAtmosphere = true, () => vm.IsVacuumAtmosphere), "vacuum");
        EnvironmentMenu.Items.Add(new Separator());
        Add(EnvironmentMenu, new("Objects", "Custom objects…", () => OpenSetupAtAsync(SetupSection.Environment, SetupDestination.Objects), () => Busy));
        Add(EnvironmentMenu, SetupCommand(SetupSection.Materials, "Materials & Media…"));
    }

    private MenuItem _detectorGroup = null!;

    private async Task BrowseAsync(string title, IReadOnlyList<CatalogEntry> entries)
    {
        var dialog = new Window
        {
            Title = title, Width = 680, Height = 470, MinWidth = 400, MinHeight = 300,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, RequestedThemeVariant = ActualThemeVariant
        };
        Services.WindowSettingsService.TrackWorkingArea(dialog);
        var search = new TextBox { Watermark = "Find by name or ID (Ctrl+F)" };
        AutomationProperties.SetName(search, "Search " + title);
        var list = new ListBox();
        AutomationProperties.SetName(list, title);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        var count = new TextBlock { FontSize = 12 };
        var use = new Button { Content = "Select", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, use } };
        var body = new Grid { RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 8, Margin = new Thickness(16),
            Children = { search, count, list, actions } };
        Grid.SetRow(count, 1);
        Grid.SetRow(list, 2);
        Grid.SetRow(actions, 3);
        var surface = new Border { Child = body };
        App.BindDynamicResource(surface, Border.BackgroundProperty, "AppDialogBackground");
        dialog.Content = surface;
        void Filter()
        {
            string query = search.Text?.Trim() ?? "";
            var matches = entries.Where(e => e.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
                || e.Id.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
            list.ItemsSource = matches;
            list.SelectedItem = matches.FirstOrDefault(e => e.Command.Selected?.Invoke() == true) ?? matches.FirstOrDefault();
            count.Text = matches.Length == 0 ? "No matches" : $"{matches.Length} available   ·   {title}";
            if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
        }
        search.TextChanged += (_, _) => Filter();
        list.SelectionChanged += (_, _) => use.IsEnabled = list.SelectedItem != null;
        use.IsEnabled = false;
        use.Click += (_, _) => dialog.Close(list.SelectedItem);
        cancel.Click += (_, _) => dialog.Close();
        dialog.Opened += (_, _) => { Filter(); search.Focus(); };
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key != Key.F || e.KeyModifiers != KeyModifiers.Control) return;
            search.Focus();
            search.SelectAll();
            e.Handled = true;
        };
        if (await dialog.ShowDialog<CatalogEntry?>(this) is { } choice && CanStartAction)
            Dispatch(choice.Command);
    }
}
