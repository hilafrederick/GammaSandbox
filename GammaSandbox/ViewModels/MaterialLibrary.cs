using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using GammaSandbox.Models;

namespace GammaSandbox.ViewModels;

public sealed class MaterialLibraryEntry : INotifyPropertyChanged, IDisposable
{
    public CustomMaterialDefinition? Custom { get; }
    public BuiltinMaterialReference? Builtin { get; }
    public bool IsHeader { get; }
    private readonly string _heading = "";
    public string Name => IsHeader ? _heading : Custom?.Name ?? Builtin?.Name ?? "";
    public string Id => Custom?.Id ?? Builtin?.Id ?? "";
    public string Kind => Custom != null ? "Custom" : "Built-in";
    public string Subtitle => Custom is { } c ? $"{c.Category} · {c.DensityGcm3:G6} g/cm³ · {c.Elements.Count} elements" : Builtin is { } b ? $"{b.Formula} · {b.DensityGcm3:G6} g/cm³ · read-only" : "";
    public event PropertyChangedEventHandler? PropertyChanged;
    public MaterialLibraryEntry(CustomMaterialDefinition custom) { Custom = custom; custom.PropertyChanged += Changed; }
    public MaterialLibraryEntry(BuiltinMaterialReference builtin) { Builtin = builtin; }
    public MaterialLibraryEntry(string heading) { IsHeader = true; _heading = heading; }
    public bool Matches(string query) => string.IsNullOrWhiteSpace(query) ||
        new[] { Name, Id, Custom?.Category, Custom == null ? Builtin?.Formula : string.Join(" ", Custom.Elements.Select(e => e.ElementSymbol + " " + PeriodicTable.Find(e.ElementSymbol)?.Name)) }
            .Any(s => s?.Contains(query, StringComparison.OrdinalIgnoreCase) == true);
    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CustomMaterialDefinition.Name) or nameof(CustomMaterialDefinition.Id) or nameof(CustomMaterialDefinition.Category) or nameof(CustomMaterialDefinition.SummaryText))
            foreach (string property in new[] { nameof(Name), nameof(Id), nameof(Subtitle) }) PropertyChanged?.Invoke(this, new(property));
    }
    public void Dispose() { if (Custom != null) Custom.PropertyChanged -= Changed; }
}

public partial class MainViewModel
{
    private readonly Dictionary<CustomMaterialDefinition, MaterialLibraryEntry> _customLibraryEntries = new();
    private IReadOnlyList<MaterialLibraryEntry>? _builtinLibraryEntries;
    private readonly MaterialLibraryEntry _customLibraryHeading = new("Custom materials");
    private readonly MaterialLibraryEntry _builtinLibraryHeading = new("Built-in materials · read-only");
    private BuiltinMaterialReference? _selectedBuiltinMaterial;
    private string _materialSearchText = "";
    public string MaterialSearchText
    {
        get => _materialSearchText;
        set { if (SetField(ref _materialSearchText, value ?? "")) RefreshMaterialLibrary(); }
    }
    public IReadOnlyList<MaterialLibraryEntry> FilteredMaterialLibrary
    {
        get
        {
            foreach (var removed in _customLibraryEntries.Keys.Where(m => !CustomMaterials.Contains(m)).ToArray())
            { _customLibraryEntries[removed].Dispose(); _customLibraryEntries.Remove(removed); }
            foreach (var custom in CustomMaterials)
                if (!_customLibraryEntries.ContainsKey(custom)) _customLibraryEntries.Add(custom, new(custom));
            _builtinLibraryEntries ??= BuiltinMaterials.Select(b => new MaterialLibraryEntry(b)).ToArray();
            string query = MaterialSearchText.Trim();
            var customMatches = CustomMaterials.Select(m => _customLibraryEntries[m]).Where(e => e.Matches(query)).OrderBy(e => e.Name).ToArray();
            var builtinMatches = _builtinLibraryEntries.Where(e => e.Matches(query)).OrderBy(e => e.Name).ToArray();
            var result = new List<MaterialLibraryEntry>();
            if (customMatches.Length > 0) { result.Add(_customLibraryHeading); result.AddRange(customMatches); }
            if (builtinMatches.Length > 0) { result.Add(_builtinLibraryHeading); result.AddRange(builtinMatches); }
            return result;
        }
    }
    public bool HasNoMaterialMatches => !FilteredMaterialLibrary.Any(e => !e.IsHeader);
    public MaterialLibraryEntry? SelectedMaterialLibraryEntry
    {
        get
        {
            _ = FilteredMaterialLibrary;
            return _selectedBuiltinMaterial != null ? _builtinLibraryEntries?.FirstOrDefault(e => e.Builtin == _selectedBuiltinMaterial)
                : SelectedCustomMaterial != null ? _customLibraryEntries.GetValueOrDefault(SelectedCustomMaterial) : null;
        }
        set
        {
            if (value == null || value.IsHeader) return;
            _selectedBuiltinMaterial = value.Builtin;
            SelectedCustomMaterial = value.Custom;
            NotifyMaterialLibrarySelection();
        }
    }
    public BuiltinMaterialReference? SelectedBuiltinMaterial => _selectedBuiltinMaterial;
    public bool IsBuiltinMaterialSelected => _selectedBuiltinMaterial != null;
    public bool IsCustomMaterialSelected => SelectedCustomMaterial != null;
    public string MaterialLibrarySummary => $"{CustomMaterials.Count} custom · {BuiltinMaterials.Count} built-in · search by name, ID or formula";
    public bool IsMaterialSelectionHidden => SelectedMaterialLibraryEntry is { } entry && !entry.Matches(MaterialSearchText.Trim());
    public string MaterialCompositionStatus => SelectedCustomMaterial is not { } material ? "" : !material.CanNormalize
        ? "Enter finite, nonnegative amounts with a positive total."
        : $"Total entered  {material.TotalFractionPercent:G8}  ·  " +
            (material.IsNormalized ? "Already normalized" : "On Save, scaled proportionally to 100%");

    private void RefreshMaterialLibrary()
    {
        OnPropertyChanged(nameof(FilteredMaterialLibrary));
        OnPropertyChanged(nameof(HasNoMaterialMatches));
        OnPropertyChanged(nameof(IsMaterialSelectionHidden));
        OnPropertyChanged(nameof(MaterialLibrarySummary));
    }
    private void NotifyMaterialLibrarySelection()
    {
        foreach (string name in new[] { nameof(SelectedMaterialLibraryEntry), nameof(SelectedBuiltinMaterial), nameof(IsBuiltinMaterialSelected), nameof(IsCustomMaterialSelected), nameof(IsMaterialSelectionHidden), nameof(MaterialLibrarySummary), nameof(MaterialCompositionStatus) }) OnPropertyChanged(name);
    }
}
