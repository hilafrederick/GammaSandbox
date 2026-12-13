using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

internal static class NuclidePickerChecks
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Invoke(ExperimentSetupDialog d, string name) =>
        typeof(ExperimentSetupDialog).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(d, new object?[] { null, null });

    public static void Run(bool render = false)
    {
        // 1. Audit all 127 catalog nuclides and 25 fallback nuclides for standardized metadata, units, and ordering.
        var all = RadionuclideLibraryService.Instance.Nuclides;
        Require(all.Count == 127, $"Expected 127 nuclides in library, found {all.Count}.");
        Require(all[0].Id == "Cs137" && all[0].Name == "Cs-137", $"Index 0 must remain Cs137, got {all[0].Id}.");
        Require(all[1].Id == "Co60" && all[1].Name == "Co-60", $"Index 1 must remain Co60, got {all[1].Id}.");
        Require(all.Count(n => n.SourceType == NuclideSourceType.RadioactiveIon) == 125, "Expected 125 RadioactiveIon entries.");
        Require(all[125].SourceType == NuclideSourceType.DiscreteLines && all[126].SourceType == NuclideSourceType.DiscreteLines,
            "Expected DiscreteLines aliases at indices 125-126.");

        string[] forbiddenDisplayTerms =
        {
            "Individual Nuclear Decay",
            "Photopeak",
            "Ion Decay",
            "Neutron-Activated Foil",
            "Medical/Fission",
            "Industrial/Brachytherapy",
            "Environmental",
            "Calibration Standard"
        };
        string[] forbiddenTimeWords = { "hour", "day", "year", "billion" };

        void ValidateMetadata(NuclideDefinition n, string sourceLabel)
        {
            Require(!string.IsNullOrWhiteSpace(n.Name), $"{sourceLabel}:{n.Id} blank Name.");
            Require(!n.Name.Contains('(') && !n.Name.Contains(')'), $"{sourceLabel}:{n.Id} parens in Name: {n.Name}");
            Require(!string.IsNullOrWhiteSpace(n.Category), $"{sourceLabel}:{n.Id} missing Category.");
            Require(NuclideCategories.OrderedGroups.Contains(n.Category), $"{sourceLabel}:{n.Id} unexpected Category '{n.Category}'.");
            Require(!string.IsNullOrWhiteSpace(n.EmissionSummary), $"{sourceLabel}:{n.Id} missing EmissionSummary.");
            Require(!string.IsNullOrWhiteSpace(n.HalfLifeDisplay), $"{sourceLabel}:{n.Id} missing HalfLifeDisplay.");
            Require(n.DisplayName == $"{n.Name} ({n.EmissionSummary}; {n.HalfLifeDisplay})",
                $"{sourceLabel}:{n.Id} non-standard DisplayName: '{n.DisplayName}'");

            foreach (string term in forbiddenDisplayTerms)
            {
                Require(!n.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase),
                    $"{sourceLabel}:{n.Id} still contains ad-hoc role label '{term}': {n.DisplayName}");
            }

            foreach (string word in forbiddenTimeWords)
            {
                Require(!n.HalfLifeDisplay.Contains(word, StringComparison.OrdinalIgnoreCase),
                    $"{sourceLabel}:{n.Id} HalfLifeDisplay uses unstandardized unit word '{word}': {n.HalfLifeDisplay}");
            }
        }

        foreach (var n in all)
        {
            ValidateMetadata(n, "JSON");
            if (n.Id != "Th232_series" && n.Id != "U238_series")
            {
                Require(Regex.IsMatch(n.Name, @"^[A-Z][a-z]?-\d+m?$"),
                    $"Nuclide {n.Id} has unstandardized Name format '{n.Name}'.");
            }
        }

        string[] chainIds18 =
        {
            "Th232", "Ra228", "Th228", "Ra224", "Rn220", "Po216", "Bi212",
            "U238", "Th234", "Pa234m", "Pa234", "U234", "Th230", "Rn222", "Po218", "Pb210", "Bi210", "Po210"
        };
        foreach (string id in chainIds18)
        {
            var chainNuclide = RadionuclideLibraryService.Instance.FindById(id);
            Require(chainNuclide != null && chainNuclide.Name.Contains('-'),
                $"Extended decay chain entry '{id}' was not properly standardized.");
        }

        Require(RadionuclideLibrary.FallbackNuclides.Count == 25, "Expected 25 fallback nuclides.");
        foreach (var fb in RadionuclideLibrary.FallbackNuclides)
        {
            ValidateMetadata(fb, "Fallback");
        }

        // 2. Verify ViewModel grouped picker, DiscreteLines filtering, category filter, search, and sync contracts.
        var vm = new MainViewModel();
        Require(vm.SelectedNuclideIndex == 1 && vm.Nuclides[vm.SelectedNuclideIndex].Id == "Co60",
            "Main SelectedNuclideIndex==1 must remain Co60.");
        Require(vm.SelectedAddNuclideIndex == 0 && vm.SelectedAddNuclide.Id == "Cs137",
            "Default SelectedAddNuclideIndex must start cleanly on Cs137.");

        var entries = vm.FilteredNuclidePickerEntries;
        Require(entries.All(e => e.IsHeader || e.Nuclide!.SourceType == NuclideSourceType.RadioactiveIon),
            "DiscreteLines alias leaked into FilteredNuclidePickerEntries.");
        Require(!entries.Any(e => !e.IsHeader && (e.Nuclide!.Id == "Th232_series" || e.Nuclide!.Id == "U238_series")),
            "Series alias present in RadioactiveIon picker.");
        Require(entries.Count(e => e.IsHeader) == 6 && entries.Count(e => !e.IsHeader) == 125,
            $"Expected 6 group headers and 125 nuclides, got {entries.Count(e => e.IsHeader)} headers and {entries.Count(e => !e.IsHeader)} nuclides.");

        var expectedCounts = new Dictionary<string, int>
        {
            [NuclideCategories.Calibration] = 19,
            [NuclideCategories.NaturalSeries] = 35,
            [NuclideCategories.FissionProducts] = 19,
            [NuclideCategories.ActivationFoils] = 22,
            [NuclideCategories.MedicalTracers] = 21,
            [NuclideCategories.Actinides] = 9,
        };
        foreach (var (cat, count) in expectedCounts)
        {
            var opt = vm.NuclideCategoryOptions.FirstOrDefault(o => o.Category == cat);
            Require(opt != null && opt.Count == count, $"Category '{cat}' expected {count}, got {opt?.Count}.");
            vm.SelectedNuclideCategoryFilter = opt;
            Require(vm.NuclideMatchCount == count && vm.FilteredNuclidePickerEntries.Count(e => !e.IsHeader) == count,
                $"Category filter '{cat}' returned wrong match count: {vm.NuclideMatchCount}.");
        }

        vm.SelectedNuclideCategoryFilter = vm.NuclideCategoryOptions.First(o => o.Category == NuclideCategories.All);
        Require(vm.NuclideMatchCount == 125, "Returning to All Categories did not restore all 125 ions.");

        // Search checks: hyphen-insensitive symbol, reversed symbol, target-line energy, tag, empty state
        vm.NuclideSearchText = "137cs";
        Require(vm.FilteredNuclidePickerEntries.Any(e => !e.IsHeader && e.Nuclide!.Id == "Cs137"), "Reversed symbol search '137cs' failed.");
        vm.NuclideSearchText = "356";
        Require(vm.FilteredNuclidePickerEntries.Any(e => !e.IsHeader && e.Nuclide!.Id == "Ba133"), "Target line energy search '356' did not match Ba-133.");
        vm.NuclideSearchText = "gold foil";
        Require(vm.FilteredNuclidePickerEntries.Any(e => !e.IsHeader && e.Nuclide!.Id == "Au198"), "Tag search 'gold foil' did not match Au-198.");
        vm.NuclideSearchText = "nonexistent999";
        Require(vm.HasNoNuclideMatches && !vm.CanAddSelectedPickerNuclide && vm.SelectedNuclidePickerEntry == null,
            "Empty search state did not disable add button cleanly.");
        vm.ClearNuclideSearch();
        Require(!vm.HasNuclideSearchText && vm.NuclideMatchCount == 125 && vm.CanAddSelectedPickerNuclide,
            "ClearNuclideSearch did not restore catalog selection.");

        // Programmatic SelectedAddNuclideIndex reveal when hidden by active category
        vm.SelectedNuclideCategoryFilter = vm.NuclideCategoryOptions.First(o => o.Category == NuclideCategories.MedicalTracers);
        int csIdx = vm.Nuclides.ToList().FindIndex(n => n.Id == "Cs137");
        vm.SelectedAddNuclideIndex = csIdx;
        Require(vm.SelectedNuclidePickerEntry?.Nuclide?.Id == "Cs137" &&
                vm.SelectedNuclideCategoryFilter?.Category == NuclideCategories.All,
            "Programmatic SelectedAddNuclideIndex did not reveal filtered-out nuclide.");

        // Direct DiscreteLines guard on AddSelectedNuclideToCocktail must still reject non-RadioactiveIon
        int countBeforeAlias = vm.ActiveNuclides.Count;
        int aliasIdx = vm.Nuclides.ToList().FindIndex(n => n.SourceType == NuclideSourceType.DiscreteLines);
        vm.SelectedAddNuclideIndex = aliasIdx;
        vm.AddSelectedNuclideToCocktail();
        Require(vm.ActiveNuclides.Count == countBeforeAlias && vm.StatusText.Contains("equilibrium", StringComparison.OrdinalIgnoreCase),
            "AddSelectedNuclideToCocktail failed to guard against DiscreteLines index.");
        vm.SelectedAddNuclideIndex = csIdx;

        // 3. Verify live ExperimentSetupDialog Source tab controls, bindings, filtering, and screenshot rendering.
        var live = new MainViewModel();
        var dialog = new ExperimentSetupDialog(live, SetupSection.Source)
        {
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = new PixelPoint(-20_000, -20_000)
        };
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        var catBox = dialog.FindControl<ComboBox>("NuclideCategoryFilterComboBox") ?? throw new Exception("Missing NuclideCategoryFilterComboBox");
        var searchBox = dialog.FindControl<TextBox>("NuclideSearchBox") ?? throw new Exception("Missing NuclideSearchBox");
        var clearBtn = dialog.FindControl<Button>("ClearNuclideSearchButton") ?? throw new Exception("Missing ClearNuclideSearchButton");
        var pickerList = dialog.FindControl<ListBox>("NuclidePickerList") ?? throw new Exception("Missing NuclidePickerList");
        var addBtn = dialog.FindControl<Button>("AddNuclideToCocktailButton") ?? throw new Exception("Missing AddNuclideToCocktailButton");
        var saveBtn = dialog.FindControl<Button>("SaveButton") ?? throw new Exception("Missing SaveButton");

        var sourceDisclosure = dialog.GetLogicalDescendants().OfType<Expander>()
            .FirstOrDefault(e => e.Name == "SourceEmissionSectionDisclosure");
        if (sourceDisclosure != null)
        {
            sourceDisclosure.ContentTransition = null;
            sourceDisclosure.IsExpanded = true;
        }
        var root = (Control)dialog.Content!;
        root.Measure(new Size(1280, 840));
        root.Arrange(new Rect(0, 0, 1280, 840));
        Dispatcher.UIThread.RunJobs();
        root.UpdateLayout();

        Require(Math.Abs(catBox.Bounds.Y - searchBox.Bounds.Y) < 0.5 &&
                Math.Abs(catBox.Bounds.Height - searchBox.Bounds.Height) < 0.5,
            $"Category filter ({catBox.Bounds}) and search box ({searchBox.Bounds}) are misaligned.");
        Require(!ScrollViewer.GetAllowAutoHide(pickerList),
            "NuclidePickerList must disable ScrollViewer.AllowAutoHide so dragging the scrollbar never truncates badges.");

        Require(!clearBtn.IsVisible, "Clear search button should be hidden when search text is empty.");
        Require(pickerList.SelectedItem is NuclidePickerEntry { IsHeader: false } initEntry && initEntry.Nuclide!.Id == "Cs137",
            $"Expected initial NuclidePickerList item Cs137, got {pickerList.SelectedItem}.");
        Require(addBtn.Content?.ToString() == "Add Cs-137 to mixture",
            $"Expected a mixture action for Cs-137, got '{addBtn.Content}'.");

        searchBox.Text = "Au-198";
        Dispatcher.UIThread.RunJobs();
        dialog.RefreshValidation();
        Require(clearBtn.IsVisible &&
                pickerList.SelectedItem is NuclidePickerEntry { Nuclide.Id: "Au198" } &&
                addBtn.Content?.ToString() == "Add Au-198 to mixture" &&
                saveBtn.IsEnabled,
            "Typing in NuclideSearchBox did not narrow NuclidePickerList cleanly or caused validation error.");

        Invoke(dialog, "OnAddNuclideToCocktailClicked");
        Dispatcher.UIThread.RunJobs();
        dialog.RefreshValidation();
        Require(dialog.WorkingViewModel.ActiveNuclides.Any(s => s.Nuclide.Id == "Au198") && saveBtn.IsEnabled,
            "Clicking + Add Au-198 after search did not add Au-198 to decay cocktail.");

        // Selecting another nuclide + adding via primary button/double-click updates ActiveNuclides cleanly
        var csEntry = dialog.WorkingViewModel.FilteredNuclidePickerEntries.FirstOrDefault(e => !e.IsHeader && e.Nuclide!.Id == "Cs137");
        if (csEntry == null)
        {
            Invoke(dialog, "OnClearNuclideSearchClicked");
            Dispatcher.UIThread.RunJobs();
        }
        var na24Entry = dialog.WorkingViewModel.FilteredNuclidePickerEntries.First(e => !e.IsHeader && e.Nuclide!.Id == "Na24");
        dialog.WorkingViewModel.SelectedNuclidePickerEntry = na24Entry;
        Dispatcher.UIThread.RunJobs();
        Require(addBtn.Content?.ToString() == "Add Na-24 to mixture",
            $"Expected a mixture action for Na-24, got '{addBtn.Content}'.");
        Invoke(dialog, "OnAddNuclideToCocktailClicked");
        Dispatcher.UIThread.RunJobs();
        Require(dialog.WorkingViewModel.ActiveNuclides.Any(s => s.Nuclide.Id == "Na24"),
            "Clicking + Add Na-24 did not add Na-24 to Active Nuclides.");

        if (render)
        {
            string directory = Path.Combine(AppContext.BaseDirectory, "settings-ui");
            Directory.CreateDirectory(directory);

            // Render unfiltered view with multiple active nuclides + full catalog
            dialog.WorkingViewModel.SelectedNuclideCategoryFilter = dialog.WorkingViewModel.NuclideCategoryOptions
                .First(o => o.Category == NuclideCategories.NaturalSeries);
            Dispatcher.UIThread.RunJobs();
            root.Measure(new Size(1280, 840));
            root.Arrange(new Rect(0, 0, 1280, 840));
            Dispatcher.UIThread.RunJobs();
            root.UpdateLayout();
            using (var naturalBitmap = new RenderTargetBitmap(new PixelSize(1280, 840), new Vector(96, 96)))
            {
                naturalBitmap.Render(root);
                naturalBitmap.Save(Path.Combine(directory, "Source-nuclide-picker-natural.png"));
            }

            // Pick All Categories + active search filter to verify clear button alignment and CTA button
            dialog.WorkingViewModel.SelectedNuclideCategoryFilter = dialog.WorkingViewModel.NuclideCategoryOptions
                .First(o => o.Category == NuclideCategories.All);
            Dispatcher.UIThread.RunJobs();
            root.Measure(new Size(1280, 840));
            root.Arrange(new Rect(0, 0, 1280, 840));
            Dispatcher.UIThread.RunJobs();
            root.UpdateLayout();
            using (var allBitmap = new RenderTargetBitmap(new PixelSize(1280, 840), new Vector(96, 96)))
            {
                allBitmap.Render(root);
                allBitmap.Save(Path.Combine(directory, "Source-nuclide-picker-all.png"));
            }

            dialog.WorkingViewModel.SelectedAddNuclideIndex = 1;
            searchBox.Text = "Co-60";
            Dispatcher.UIThread.RunJobs();
            root.Measure(new Size(1280, 840));
            root.Arrange(new Rect(0, 0, 1280, 840));
            Dispatcher.UIThread.RunJobs();
            root.UpdateLayout();
            using var bitmap = new RenderTargetBitmap(new PixelSize(1280, 840), new Vector(96, 96));
            bitmap.Render(root);
            bitmap.Save(Path.Combine(directory, "Source-nuclide-picker.png"));
        }

        // Verify removing ALL active nuclides is allowed in the Source list, shows empty-state notice, and blocks Save until one is added
        var emptyNotice = dialog.FindControl<Border>("EmptyActiveNuclidesNotice") ?? throw new Exception("Missing EmptyActiveNuclidesNotice");
        Require(!emptyNotice.IsVisible, "EmptyActiveNuclidesNotice should be hidden while nuclides are present.");
        foreach (var activeItem in dialog.WorkingViewModel.ActiveNuclides.ToArray())
        {
            dialog.WorkingViewModel.RemoveNuclideFromCocktail(activeItem);
        }
        Dispatcher.UIThread.RunJobs();
        dialog.RefreshValidation();
        Require(dialog.WorkingViewModel.ActiveNuclides.Count == 0 && dialog.WorkingViewModel.HasNoActiveNuclides,
            "Removing all nuclides from Active Nuclides must leave ActiveNuclides empty.");
        Require(emptyNotice.IsVisible, "EmptyActiveNuclidesNotice must become visible when ActiveNuclides is empty.");
        Require(!saveBtn.IsEnabled, "SaveButton must be disabled when ActiveNuclides is empty in Radioactive Decay mode.");
        Require(dialog.WorkingViewModel.SourceSummaryBadge == "No nuclides",
            $"Expected SourceSummaryBadge 'No nuclides' when empty, got '{dialog.WorkingViewModel.SourceSummaryBadge}'.");
        var validationText = dialog.FindControl<TextBlock>("ValidationStatus")!;
        Require(validationText.Text?.Contains("Add at least one radioactive nuclide") == true,
            $"Expected empty-source validation message, got '{validationText.Text}'.");
        Invoke(dialog, "OnSaveClicked");
        Dispatcher.UIThread.RunJobs();
        Require(!dialog.IsCommitted && live.ActiveNuclides.Count == 1,
            "Clicking Save with zero active nuclides must not commit or modify the live configuration.");
        bool commitThrew = false;
        try { live.CommitConfigurationFromWorkingCopy(dialog.WorkingViewModel); }
        catch (ArgumentException) { commitThrew = true; }
        Require(commitThrew, "CommitConfigurationFromWorkingCopy must reject an empty RadioactiveDecay nuclide source.");

        if (render)
        {
            string directory = Path.Combine(AppContext.BaseDirectory, "settings-ui");
            Directory.CreateDirectory(directory);
            root.Measure(new Size(1280, 840));
            root.Arrange(new Rect(0, 0, 1280, 840));
            Dispatcher.UIThread.RunJobs();
            root.UpdateLayout();
            using var emptyBitmap = new RenderTargetBitmap(new PixelSize(1280, 840), new Vector(96, 96));
            emptyBitmap.Render(root);
            emptyBitmap.Save(Path.Combine(directory, "Source-nuclide-picker-empty.png"));
        }

        // Re-adding a single nuclide (e.g. Am-241) re-enables Save cleanly
        var amEntry = dialog.WorkingViewModel.FilteredNuclidePickerEntries.FirstOrDefault(e => !e.IsHeader && e.Nuclide!.Id == "Am241");
        if (amEntry == null)
        {
            Invoke(dialog, "OnClearNuclideSearchClicked");
            Dispatcher.UIThread.RunJobs();
            amEntry = dialog.WorkingViewModel.FilteredNuclidePickerEntries.First(e => !e.IsHeader && e.Nuclide!.Id == "Am241");
        }
        dialog.WorkingViewModel.SelectedNuclidePickerEntry = amEntry;
        Invoke(dialog, "OnAddNuclideToCocktailClicked");
        Dispatcher.UIThread.RunJobs();
        dialog.RefreshValidation();
        Require(dialog.WorkingViewModel.ActiveNuclides.Count == 1 &&
                dialog.WorkingViewModel.ActiveNuclides[0].Nuclide.Id == "Am241" &&
                !emptyNotice.IsVisible &&
                saveBtn.IsEnabled &&
                dialog.WorkingViewModel.SelectedNuclide.Id == "Am241",
            "Re-adding Am-241 after emptying Active Nuclides must sync SelectedNuclide, hide empty notice, and re-enable Save.");

        Invoke(dialog, "OnCancelClicked");
        Console.WriteLine("PASS standardized radionuclide library metadata, category/search picker, and Source UI integration.");
    }
}
