using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using GammaSandbox.Models;

namespace GammaSandbox.ViewModels
{
    public sealed class NuclideCategoryOption
    {
        public string Category { get; }
        public int Count { get; }
        public string DisplayLabel => $"{Category} ({Count})";

        public NuclideCategoryOption(string category, int count)
        {
            Category = category;
            Count = count;
        }

        public override string ToString() => DisplayLabel;
    }

    public sealed class NuclidePickerEntry
    {
        public bool IsHeader { get; init; }
        public string HeaderTitle { get; init; } = string.Empty;
        public string HeaderCountText { get; init; } = string.Empty;
        public NuclideDefinition? Nuclide { get; init; }
        public int LibraryIndex { get; init; } = -1;
        public string Name { get; init; } = string.Empty;
        public string DisplayText { get; init; } = string.Empty;
        public string EmissionSummary { get; init; } = string.Empty;
        public string HalfLifeDisplay { get; init; } = string.Empty;
        public string CategoryBadgeText { get; init; } = string.Empty;
        public IBrush CategoryBadgeBackground { get; init; } = Brushes.Transparent;
        public IBrush CategoryBadgeForeground { get; init; } = Brushes.Black;
        public IBrush CategoryBadgeBorder { get; init; } = Brushes.Transparent;
        public string ToolTipText { get; init; } = string.Empty;

        public override string ToString() => IsHeader ? HeaderTitle : DisplayText;

        private static readonly IBrush CalibBg = new ImmutableSolidColorBrush(Color.Parse("#E0F2FE"));
        private static readonly IBrush CalibFg = new ImmutableSolidColorBrush(Color.Parse("#0369A1"));
        private static readonly IBrush CalibBorder = new ImmutableSolidColorBrush(Color.Parse("#7DD3FC"));

        private static readonly IBrush NaturalBg = new ImmutableSolidColorBrush(Color.Parse("#DCFCE7"));
        private static readonly IBrush NaturalFg = new ImmutableSolidColorBrush(Color.Parse("#15803D"));
        private static readonly IBrush NaturalBorder = new ImmutableSolidColorBrush(Color.Parse("#86EFAC"));

        private static readonly IBrush FissionBg = new ImmutableSolidColorBrush(Color.Parse("#FEF3C7"));
        private static readonly IBrush FissionFg = new ImmutableSolidColorBrush(Color.Parse("#B45309"));
        private static readonly IBrush FissionBorder = new ImmutableSolidColorBrush(Color.Parse("#FCD34D"));

        private static readonly IBrush ActivBg = new ImmutableSolidColorBrush(Color.Parse("#E0E7FF"));
        private static readonly IBrush ActivFg = new ImmutableSolidColorBrush(Color.Parse("#4338CA"));
        private static readonly IBrush ActivBorder = new ImmutableSolidColorBrush(Color.Parse("#A5B4FC"));

        private static readonly IBrush MedicalBg = new ImmutableSolidColorBrush(Color.Parse("#F3E8FF"));
        private static readonly IBrush MedicalFg = new ImmutableSolidColorBrush(Color.Parse("#7E22CE"));
        private static readonly IBrush MedicalBorder = new ImmutableSolidColorBrush(Color.Parse("#D8B4FE"));

        private static readonly IBrush ActinideBg = new ImmutableSolidColorBrush(Color.Parse("#FEE2E2"));
        private static readonly IBrush ActinideFg = new ImmutableSolidColorBrush(Color.Parse("#B91C1C"));
        private static readonly IBrush ActinideBorder = new ImmutableSolidColorBrush(Color.Parse("#FCA5A5"));

        private static readonly IBrush DefaultBg = new ImmutableSolidColorBrush(Color.Parse("#F1F5F9"));
        private static readonly IBrush DefaultFg = new ImmutableSolidColorBrush(Color.Parse("#475569"));
        private static readonly IBrush DefaultBorder = new ImmutableSolidColorBrush(Color.Parse("#CBD5E1"));

        public static NuclidePickerEntry CreateHeader(string category, int count) => new()
        {
            IsHeader = true,
            HeaderTitle = category.ToUpperInvariant(),
            HeaderCountText = $"{count}"
        };

        public static NuclidePickerEntry CreateNuclide(NuclideDefinition nuclide, int libraryIndex)
        {
            (IBrush bg, IBrush fg, IBrush border) = nuclide.Category switch
            {
                NuclideCategories.Calibration => (CalibBg, CalibFg, CalibBorder),
                NuclideCategories.NaturalSeries => (NaturalBg, NaturalFg, NaturalBorder),
                NuclideCategories.FissionProducts => (FissionBg, FissionFg, FissionBorder),
                NuclideCategories.ActivationFoils => (ActivBg, ActivFg, ActivBorder),
                NuclideCategories.MedicalTracers => (MedicalBg, MedicalFg, MedicalBorder),
                NuclideCategories.Actinides => (ActinideBg, ActinideFg, ActinideBorder),
                _ => (DefaultBg, DefaultFg, DefaultBorder)
            };

            string tagLine = nuclide.Tags is { Count: > 0 }
                ? $"\nTags: {string.Join(", ", nuclide.Tags)}"
                : string.Empty;
            string tooltip = $"{nuclide.DisplayName}\nCategory: {nuclide.Category}{tagLine}";

            return new NuclidePickerEntry
            {
                IsHeader = false,
                Nuclide = nuclide,
                LibraryIndex = libraryIndex,
                Name = nuclide.Name,
                DisplayText = nuclide.DisplayName,
                EmissionSummary = nuclide.EmissionSummary,
                HalfLifeDisplay = nuclide.HalfLifeDisplay,
                CategoryBadgeText = NuclideCategories.ShortBadgeLabel(nuclide.Category),
                CategoryBadgeBackground = bg,
                CategoryBadgeForeground = fg,
                CategoryBadgeBorder = border,
                ToolTipText = tooltip
            };
        }
    }

    public partial class MainViewModel
    {
        private bool _nuclidePickerInitialized;
        private bool _updatingNuclidePicker;
        private IReadOnlyList<NuclideCategoryOption> _nuclideCategoryOptions = Array.Empty<NuclideCategoryOption>();
        private NuclideCategoryOption? _selectedNuclideCategoryFilter;
        private string _nuclideSearchText = string.Empty;
        private IReadOnlyList<NuclidePickerEntry> _filteredNuclidePickerEntries = Array.Empty<NuclidePickerEntry>();
        private NuclidePickerEntry? _selectedNuclidePickerEntry;
        private int _totalPickerIonCount;
        private int _nuclideMatchCount;
        private Dictionary<string, string>? _nuclideSearchCorpus;

        public IReadOnlyList<NuclideCategoryOption> NuclideCategoryOptions
        {
            get
            {
                EnsureNuclidePickerInitialized();
                return _nuclideCategoryOptions;
            }
        }

        public NuclideCategoryOption? SelectedNuclideCategoryFilter
        {
            get
            {
                EnsureNuclidePickerInitialized();
                return _selectedNuclideCategoryFilter;
            }
            set
            {
                EnsureNuclidePickerInitialized();
                if (value == null || Equals(_selectedNuclideCategoryFilter, value)) return;
                _selectedNuclideCategoryFilter = value;
                OnPropertyChanged();
                RebuildNuclidePickerEntries(preferCurrentIndex: true);
            }
        }

        public string NuclideSearchText
        {
            get => _nuclideSearchText;
            set
            {
                EnsureNuclidePickerInitialized();
                string normalized = value ?? string.Empty;
                if (string.Equals(_nuclideSearchText, normalized, StringComparison.Ordinal)) return;
                _nuclideSearchText = normalized;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasNuclideSearchText));
                RebuildNuclidePickerEntries(preferCurrentIndex: true);
            }
        }

        public bool HasNuclideSearchText => !string.IsNullOrWhiteSpace(_nuclideSearchText);

        public IReadOnlyList<NuclidePickerEntry> FilteredNuclidePickerEntries
        {
            get
            {
                EnsureNuclidePickerInitialized();
                return _filteredNuclidePickerEntries;
            }
        }

        public NuclidePickerEntry? SelectedNuclidePickerEntry
        {
            get
            {
                EnsureNuclidePickerInitialized();
                return _selectedNuclidePickerEntry;
            }
            set
            {
                EnsureNuclidePickerInitialized();
                if (value == null || value.IsHeader)
                {
                    if (_selectedNuclidePickerEntry != null && value == null && _nuclideMatchCount == 0)
                    {
                        _selectedNuclidePickerEntry = null;
                        OnPropertyChanged();
                        NotifySelectedNuclideActionProperties();
                    }
                    return;
                }

                if (ReferenceEquals(_selectedNuclidePickerEntry, value)) return;

                _selectedNuclidePickerEntry = value;
                OnPropertyChanged();

                if (!_updatingNuclidePicker && value.LibraryIndex >= 0 && value.LibraryIndex < Nuclides.Count)
                {
                    _updatingNuclidePicker = true;
                    try
                    {
                        if (_selectedAddNuclideIndex != value.LibraryIndex)
                        {
                            _selectedAddNuclideIndex = value.LibraryIndex;
                            OnPropertyChanged(nameof(SelectedAddNuclideIndex));
                            OnPropertyChanged(nameof(SelectedAddNuclide));
                        }
                    }
                    finally
                    {
                        _updatingNuclidePicker = false;
                    }
                }

                NotifySelectedNuclideActionProperties();
            }
        }

        public int NuclideMatchCount
        {
            get
            {
                EnsureNuclidePickerInitialized();
                return _nuclideMatchCount;
            }
        }

        public bool HasNoNuclideMatches => NuclideMatchCount == 0;

        public bool CanAddSelectedPickerNuclide => SelectedNuclidePickerEntry is { IsHeader: false };

        public string AddSelectedNuclideButtonText =>
            SelectedNuclidePickerEntry is { IsHeader: false } entry
                ? $"Add {entry.Name} to mixture"
                : "Add to mixture";

        public string SelectedNuclideActionHint =>
            SelectedNuclidePickerEntry is { IsHeader: false } entry
                ? $"Selected: {entry.Name} ({entry.EmissionSummary}; {entry.HalfLifeDisplay})"
                : "Select a nuclide above or switch category";

        private void NotifySelectedNuclideActionProperties()
        {
            OnPropertyChanged(nameof(CanAddSelectedPickerNuclide));
            OnPropertyChanged(nameof(AddSelectedNuclideButtonText));
            OnPropertyChanged(nameof(SelectedNuclideActionHint));
        }

        public string NuclidePickerMatchCountText
        {
            get
            {
                EnsureNuclidePickerInitialized();
                if (_nuclideMatchCount == 0)
                    return "No matching nuclides — clear search or switch category";

                string activeCat = _selectedNuclideCategoryFilter?.Category ?? NuclideCategories.All;
                bool isFiltered = !string.Equals(activeCat, NuclideCategories.All, StringComparison.Ordinal)
                                  || HasNuclideSearchText;
                return isFiltered
                    ? $"Showing {_nuclideMatchCount} of {_totalPickerIonCount} nuclides"
                    : $"{_nuclideMatchCount} nuclides available";
            }
        }

        public void ClearNuclideSearch()
        {
            NuclideSearchText = string.Empty;
        }

        public void NotifyNuclideBrowser()
        {
            _nuclidePickerInitialized = false;
            _nuclideSearchCorpus = null;
            EnsureNuclidePickerInitialized();
            OnPropertyChanged(nameof(SelectedAddNuclideIndex));
            OnPropertyChanged(nameof(SelectedAddNuclide));
            OnPropertyChanged(nameof(NuclideCategoryOptions));
            OnPropertyChanged(nameof(SelectedNuclideCategoryFilter));
            OnPropertyChanged(nameof(NuclideSearchText));
            OnPropertyChanged(nameof(HasNuclideSearchText));
            OnPropertyChanged(nameof(FilteredNuclidePickerEntries));
            OnPropertyChanged(nameof(SelectedNuclidePickerEntry));
            OnPropertyChanged(nameof(NuclideMatchCount));
            OnPropertyChanged(nameof(HasNoNuclideMatches));
            OnPropertyChanged(nameof(NuclidePickerMatchCountText));
            NotifySelectedNuclideActionProperties();
        }

        internal void SyncNuclidePickerFromAddNuclideIndex()
        {
            if (_updatingNuclidePicker) return;
            EnsureNuclidePickerInitialized();

            if (_selectedAddNuclideIndex < 0 || _selectedAddNuclideIndex >= Nuclides.Count ||
                Nuclides[_selectedAddNuclideIndex].SourceType != NuclideSourceType.RadioactiveIon)
            {
                _selectedNuclidePickerEntry = null;
                OnPropertyChanged(nameof(SelectedNuclidePickerEntry));
                NotifySelectedNuclideActionProperties();
                return;
            }

            var match = _filteredNuclidePickerEntries.FirstOrDefault(e => !e.IsHeader && e.LibraryIndex == _selectedAddNuclideIndex);
            if (match == null)
            {
                // Programmatic selection targets a valid RadioactiveIon currently filtered out; reveal it cleanly.
                _nuclideSearchText = string.Empty;
                _selectedNuclideCategoryFilter = _nuclideCategoryOptions.FirstOrDefault();
                OnPropertyChanged(nameof(NuclideSearchText));
                OnPropertyChanged(nameof(HasNuclideSearchText));
                OnPropertyChanged(nameof(SelectedNuclideCategoryFilter));
                RebuildNuclidePickerEntries(preferCurrentIndex: true);
                return;
            }

            _updatingNuclidePicker = true;
            try
            {
                _selectedNuclidePickerEntry = match;
                OnPropertyChanged(nameof(SelectedNuclidePickerEntry));
                NotifySelectedNuclideActionProperties();
            }
            finally
            {
                _updatingNuclidePicker = false;
            }
        }

        private void EnsureNuclidePickerInitialized()
        {
            if (_nuclidePickerInitialized) return;
            _nuclidePickerInitialized = true;

            var ionIndices = new List<(int Index, NuclideDefinition Nuclide)>();
            for (int i = 0; i < Nuclides.Count; i++)
            {
                var n = Nuclides[i];
                if (n.SourceType == NuclideSourceType.RadioactiveIon)
                {
                    ionIndices.Add((i, n));
                }
            }

            _totalPickerIonCount = ionIndices.Count;
            BuildSearchCorpus(ionIndices);

            var options = new List<NuclideCategoryOption>
            {
                new(NuclideCategories.All, _totalPickerIonCount)
            };

            foreach (string group in NuclideCategories.OrderedGroups)
            {
                int count = ionIndices.Count(x => string.Equals(x.Nuclide.Category, group, StringComparison.Ordinal));
                if (count > 0)
                {
                    options.Add(new NuclideCategoryOption(group, count));
                }
            }

            foreach (var extraGroup in ionIndices
                         .Select(x => string.IsNullOrWhiteSpace(x.Nuclide.Category) ? NuclideCategories.Calibration : x.Nuclide.Category)
                         .Where(c => !NuclideCategories.OrderedGroups.Contains(c, StringComparer.Ordinal))
                         .Distinct(StringComparer.Ordinal))
            {
                int count = ionIndices.Count(x => string.Equals(x.Nuclide.Category, extraGroup, StringComparison.Ordinal));
                if (count > 0)
                {
                    options.Add(new NuclideCategoryOption(extraGroup, count));
                }
            }

            _nuclideCategoryOptions = options;
            if (_selectedNuclideCategoryFilter == null ||
                !options.Any(o => string.Equals(o.Category, _selectedNuclideCategoryFilter.Category, StringComparison.Ordinal)))
            {
                _selectedNuclideCategoryFilter = options[0];
            }
            else
            {
                _selectedNuclideCategoryFilter = options.First(o => string.Equals(o.Category, _selectedNuclideCategoryFilter.Category, StringComparison.Ordinal));
            }

            RebuildNuclidePickerEntries(preferCurrentIndex: true, suppressNotifications: true);
        }

        private void BuildSearchCorpus(List<(int Index, NuclideDefinition Nuclide)> ions)
        {
            var dict = new Dictionary<string, string>(ions.Count, StringComparer.Ordinal);
            foreach (var (_, n) in ions)
            {
                var parts = new List<string>(16)
                {
                    n.Id,
                    n.Name,
                    n.Name.Replace("-", string.Empty, StringComparison.Ordinal),
                    n.Category,
                    n.EmissionSummary,
                    n.HalfLifeDisplay
                };

                int dashIdx = n.Name.IndexOf('-');
                if (dashIdx > 0 && dashIdx < n.Name.Length - 1)
                {
                    string elem = n.Name[..dashIdx];
                    string mass = n.Name[(dashIdx + 1)..];
                    parts.Add(mass + elem);       // e.g. 137Cs, 60Co
                    parts.Add($"{mass}-{elem}");  // e.g. 137-Cs
                }

                if (n.Tags is { Count: > 0 })
                {
                    parts.AddRange(n.Tags);
                }

                string joinedPreview = string.Join(' ', parts).ToLowerInvariant();
                if (joinedPreview.Contains('α')) parts.Add("alpha");
                if (joinedPreview.Contains("β+", StringComparison.Ordinal)) parts.Add("beta+ b+ positron");
                if (joinedPreview.Contains("β-", StringComparison.Ordinal)) parts.Add("beta- b-");
                if (joinedPreview.Contains('γ')) parts.Add("gamma");
                if (joinedPreview.Contains("x-ray", StringComparison.Ordinal)) parts.Add("xray");

                foreach (var tl in n.TargetLines)
                {
                    if (tl.IsSumPeak || tl.EnergyKeV <= 0) continue;
                    parts.Add(string.Create(CultureInfo.InvariantCulture, $"{tl.EnergyKeV:F1}"));
                    parts.Add(string.Create(CultureInfo.InvariantCulture, $"{Math.Round(tl.EnergyKeV):F0}"));
                }

                dict[n.Id] = string.Join(' ', parts).ToLowerInvariant();
            }

            _nuclideSearchCorpus = dict;
        }

        private bool MatchesNuclideSearch(NuclideDefinition n, string[] tokens)
        {
            if (tokens.Length == 0) return true;
            if (_nuclideSearchCorpus == null || !_nuclideSearchCorpus.TryGetValue(n.Id, out string? corpus))
                return false;

            foreach (string token in tokens)
            {
                if (!corpus.Contains(token, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private void RebuildNuclidePickerEntries(bool preferCurrentIndex, bool suppressNotifications = false)
        {
            string activeCat = _selectedNuclideCategoryFilter?.Category ?? NuclideCategories.All;
            bool filterByCat = !string.Equals(activeCat, NuclideCategories.All, StringComparison.Ordinal);

            string[] tokens = string.IsNullOrWhiteSpace(_nuclideSearchText)
                ? Array.Empty<string>()
                : _nuclideSearchText
                    .ToLowerInvariant()
                    .Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            var grouped = new Dictionary<string, List<(int Index, NuclideDefinition Nuclide)>>(StringComparer.Ordinal);
            var groupOrder = new List<string>();

            foreach (string g in NuclideCategories.OrderedGroups)
            {
                grouped[g] = new List<(int, NuclideDefinition)>();
                groupOrder.Add(g);
            }

            for (int i = 0; i < Nuclides.Count; i++)
            {
                var n = Nuclides[i];
                if (n.SourceType != NuclideSourceType.RadioactiveIon) continue;

                string cat = string.IsNullOrWhiteSpace(n.Category) ? NuclideCategories.Calibration : n.Category;
                if (filterByCat && !string.Equals(cat, activeCat, StringComparison.Ordinal)) continue;
                if (!MatchesNuclideSearch(n, tokens)) continue;

                if (!grouped.TryGetValue(cat, out var bucket))
                {
                    bucket = new List<(int, NuclideDefinition)>();
                    grouped[cat] = bucket;
                    groupOrder.Add(cat);
                }

                bucket.Add((i, n));
            }

            var entries = new List<NuclidePickerEntry>();
            int totalMatches = 0;

            foreach (string group in groupOrder)
            {
                var items = grouped[group];
                if (items.Count == 0) continue;

                totalMatches += items.Count;
                entries.Add(NuclidePickerEntry.CreateHeader(group, items.Count));
                foreach (var (idx, nuclide) in items)
                {
                    entries.Add(NuclidePickerEntry.CreateNuclide(nuclide, idx));
                }
            }

            _filteredNuclidePickerEntries = entries;
            _nuclideMatchCount = totalMatches;

            NuclidePickerEntry? nextSelected = null;
            if (preferCurrentIndex)
            {
                nextSelected = entries.FirstOrDefault(e => !e.IsHeader && e.LibraryIndex == _selectedAddNuclideIndex);
            }

            nextSelected ??= entries.FirstOrDefault(e => !e.IsHeader);

            _updatingNuclidePicker = true;
            try
            {
                _selectedNuclidePickerEntry = nextSelected;
                if (nextSelected != null && nextSelected.LibraryIndex != _selectedAddNuclideIndex)
                {
                    _selectedAddNuclideIndex = nextSelected.LibraryIndex;
                    if (!suppressNotifications)
                    {
                        OnPropertyChanged(nameof(SelectedAddNuclideIndex));
                        OnPropertyChanged(nameof(SelectedAddNuclide));
                    }
                }
            }
            finally
            {
                _updatingNuclidePicker = false;
            }

            if (!suppressNotifications)
            {
                OnPropertyChanged(nameof(FilteredNuclidePickerEntries));
                OnPropertyChanged(nameof(SelectedNuclidePickerEntry));
                OnPropertyChanged(nameof(NuclideMatchCount));
                OnPropertyChanged(nameof(HasNoNuclideMatches));
                OnPropertyChanged(nameof(NuclidePickerMatchCountText));
                NotifySelectedNuclideActionProperties();
            }
        }
    }
}
