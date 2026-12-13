using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class ExperimentSetupDialog
{
    // A rejected number belongs to the editor. In particular an inactive evaluated
    // photon preset shares cooling with the decay editor and must still round-trip.
    public static IValueConverter NonnegativeNumber { get; } = new SetupNumber(false);
    public static IValueConverter PositiveNumber { get; } = new SetupNumber(true);

    private sealed class SetupNumber(bool positive) : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is double number ? number.ToString("R", CultureInfo.CurrentCulture) : null;

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            TryNumber(value as string, positive, out double number) ? number : BindingOperations.DoNothing;
    }

    private static bool TryNumber(string? text, bool positive, out double value) =>
        double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out value)
        && double.IsFinite(value) && (positive ? value > 0 : value >= 0);

    // The shared inspector rebinds when the selection changes. Preserve only text
    // rejected by conversion, scoped to the original draft instance and field. A
    // deleted/replaced row must never lend its input to a replacement with the same ID.
    private sealed record UnparsedEdit(ConfigurationIssue Issue, string Text, TextBox? Editor);
    private readonly Dictionary<(object Owner, string Tag), UnparsedEdit> _unparsed = new();

    private object? InputOwner(TextBox editor) => editor.Tag switch
    {
        "MassFractionPercent" or "ActivityKBq" => editor.DataContext is MaterialElementFraction or SourceNuclideItem
            ? editor.DataContext : null,
        "SelectedCustomMaterial.DensityGcm3" => _workingViewModel.SelectedCustomMaterial,
        string path when path.StartsWith("SelectedCustomObject.", StringComparison.Ordinal) &&
            path != "SelectedCustomObject.Name" => _workingViewModel.SelectedCustomObject,
        _ => null
    };

    private void RememberUnparsedText(TextBox editor)
    {
        if (editor.Tag is not string tag || InputOwner(editor) is not { } owner) return;
        string text = editor.Text ?? "";
        if (_unparsed.TryGetValue((owner, tag), out var saved) && saved.Editor == editor && saved.Text == text) return;
        if (double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out _))
        {
            if (_unparsed.TryGetValue((owner, tag), out var edit) && edit.Editor == editor)
                _unparsed.Remove((owner, tag));
            return;
        }
        var material = owner as CustomMaterialDefinition;
        if (owner is MaterialElementFraction row)
            material = _workingViewModel.CustomMaterials.FirstOrDefault(m => m.Elements.Contains(row));
        var obj = owner as EnvironmentCustomObject;
        var section = material != null ? SetupSection.Materials : obj != null ? SetupSection.Environment : SetupSection.Source;
        string message = owner switch
        {
            MaterialElementFraction fraction => $"Enter a valid mass amount for {fraction.ElementSymbol}.",
            SourceNuclideItem isotope => $"Enter a valid activity for {isotope.Nuclide.Name}.",
            CustomMaterialDefinition => "Enter a valid density.",
            _ => $"Enter a valid value for {tag.Split('.').Last()}."
        };
        _unparsed[(owner, tag)] = new(new(section, tag, message, material?.Id, obj?.Id), text, editor);
    }

    private TextBox? InputFor(IEnumerable<Control> controls, object owner, string tag) =>
        controls.OfType<TextBox>().FirstOrDefault(t => Equals(t.Tag, tag) && ReferenceEquals(InputOwner(t), owner) && IsApplicable(t));

    private void RestoreUnparsedInputs(Control[] controls)
    {
        if (_unparsed.Count == 0) return;
        var draft = _workingViewModel;
        foreach (var (key, edit) in _unparsed.ToArray())
        {
            // Equal numeric values on two successive selections can leave the
            // previous owner's rejected string in a shared two-way TextBox.
            if (edit.Editor is { } old && old.Text == edit.Text && InputOwner(old) is { } current &&
                !ReferenceEquals(current, key.Owner) && !_unparsed.ContainsKey((current, key.Tag)) &&
                current.GetType().GetProperty(key.Tag.Split('.').Last())?.GetValue(current) is double number)
                old.SetCurrentValue(TextBox.TextProperty, number.ToString("R", CultureInfo.CurrentCulture));
            bool retained = key.Owner switch
            {
                EnvironmentCustomObject obj => draft.EnvironmentCustomObjects.Contains(obj),
                CustomMaterialDefinition material => draft.CustomMaterials.Contains(material),
                MaterialElementFraction row => draft.CustomMaterials.Any(m => m.Elements.Contains(row)),
                SourceNuclideItem isotope => draft.ActiveNuclides.Contains(isotope),
                _ => false
            };
            if (!retained)
            {
                _unparsed.Remove(key);
                continue;
            }
            var editor = InputFor(controls, key.Owner, key.Tag);
            if (editor == null)
            {
                _unparsed[key] = edit with { Editor = null };
                // Inactive source modes and hidden shape-specific fields stay out of validation.
                if (key.Owner is SourceNuclideItem && !draft.IsRadioactiveDecayMode ||
                    key.Owner is EnvironmentCustomObject obj && obj == draft.SelectedCustomObject) continue;
                _invalidInput = true;
                _settingsIssues.Add((edit.Issue, null));
                continue;
            }
            if (editor != edit.Editor)
            {
                _unparsed[key] = edit with { Editor = editor };
                editor.SetCurrentValue(TextBox.TextProperty, edit.Text);
            }
            else if (editor.Text != edit.Text)
                RememberUnparsedText(editor);
        }
    }
}
