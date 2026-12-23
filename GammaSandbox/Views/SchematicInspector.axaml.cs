using System;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Interactivity;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class SchematicInspector : UserControl
{
    private DetectorSchematicControl _view = null!;
    private MainViewModel _model = null!;
    private Action<ConfigurationIssue> _edit = null!;
    private Action<string>? _revealObject;
    private Action? _dismiss;
    private bool _updating;

    public SchematicInspector() => InitializeComponent();

    internal void Connect(DetectorSchematicControl view, MainViewModel model, Action<ConfigurationIssue> edit,
        Action<string>? revealObject = null, Action? dismiss = null)
    {
        _view = view;
        _model = model;
        _edit = edit;
        _revealObject = revealObject;
        _dismiss = dismiss;
        if (dismiss != null)
        {
            EditPart.Content = "Go to editor";
            Legend.IsVisible = false;
        }
        view.Interactive = true;
        Loaded += (_, _) =>
        {
            view.InspectionChanged += Refresh;
            model.PropertyChanged += OnStateChanged;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            view.InspectionChanged -= Refresh;
            model.PropertyChanged -= OnStateChanged;
        };
    }

    internal bool HasOpenFlyout => Legend.Flyout?.IsOpen == true || Issues.IsDropDownOpen;

    private void OnLegendOpening(object? sender, EventArgs args)
    {
        LegendRows.Children.Clear();
        LegendRows.Children.Add(new TextBlock { Text = _model.DetectorSummaryBadge, FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap });
        LegendRows.Children.Add(new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Text = $"Crystal density {_model.DetectorDensityGcm3:G6} g/cm³\n" +
                $"Estimated active volume {DetectorSchematicControl.SchematicVolume(_model):F1} cm³\n" +
                _model.SelectedEnvironmentPreset.Name });
        foreach (var (label, fill, edge) in _view.LegendBadges(_model))
        {
            var row = new DockPanel();
            row.Children.Add(new Border { Background = fill, BorderBrush = edge, BorderThickness = new Thickness(1),
                Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            row.Children.Add(new TextBlock { Text = label, FontSize = 13, TextWrapping = TextWrapping.Wrap });
            LegendRows.Children.Add(row);
        }
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.CanEditParameters)) Refresh();
    }

    internal void FocusParts()
    {
        PartList.Focus(NavigationMethod.Tab);
        if ((PartList.SelectedItem ?? PartList.Items.FirstOrDefault()) is { } item)
        {
            PartList.ScrollIntoView(item);
            PartList.UpdateLayout();
            PartList.ContainerFromItem(item)?.Focus(NavigationMethod.Tab);
        }
    }

    internal void Refresh()
    {
        if (_updating || _view.Parts is not { } parts) return;
        _updating = true;
        try
        {
            var part = _view.SelectedPart;
            PartsHeading.Text = _view.IsVectorWorldSection ? "Parts · World section" : "Parts · X–Z";
            if (PartList.ItemsSource != parts.Items) PartList.ItemsSource = parts.Items;
            PartList.SelectedItem = part;
            Deselect.IsEnabled = part != null;
            if (part != null) PartList.ScrollIntoView(part);
            PartName.Text = part?.Name ?? _model.DetectorSummaryBadge;
            PartSize.Text = part?.Dimensions ?? parts.Find("crystal")?.Dimensions;
            PartMaterial.Text = part == null ? _model.ShieldingSummaryBadge + " · " + _model.AtmosphereDisplayName :
                part.Material.Length > 0 ? "Material · " + MaterialName(part.Material) : "";
            PartMaterial.IsVisible = !string.IsNullOrEmpty(PartMaterial.Text);
            Frame.Text = part?.Coordinates ?? "Select a part to inspect its dimensions and position.";
            string? reason = _view.FitUnavailable;
            Hint.Text = !_model.CanEditParameters ? "Editing is unavailable during an operation." :
                part == null ? "Drag to pan. Scroll to zoom. Double-click to reset." :
                reason != null ? "Fit unavailable · " + reason : "";
            Hint.IsVisible = Hint.Text.Length > 0;
            FitPart.IsEnabled = reason == null;
            EditPart.IsEnabled = part != null && _model.CanEditParameters;
            Details.Offset = default;

            var warning = _model.GetGeometryWarningSummary();
            Problems.IsVisible = warning.HasGeometryWarning;
            if (warning.HasGeometryWarning)
            {
                ProblemCount.Text = $"Geometry blocked · {warning.Issues.Count}";
                var previous = Issues.SelectedItem;
                if (Issues.ItemsSource != warning.Issues)
                {
                    Issues.ItemsSource = warning.Issues;
                    Issues.SelectedItem = warning.Issues.FirstOrDefault(i => i.Equals(previous)) ?? warning.PrimaryIssue;
                }
                EditIssue.IsEnabled = _model.CanEditParameters;
                UpdateLocate();
            }
        }
        finally { _updating = false; }
    }

    private string MaterialName(string id)
    {
        var name = _model.CustomMaterials.FirstOrDefault(m => m.Id == id)?.Name ??
            _model.BuiltinMaterials.FirstOrDefault(m => m.Id == id)?.Name;
        return string.IsNullOrWhiteSpace(name) || name == id ? id : $"{name} ({id})";
    }

    private void OnPartChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_updating && PartList.SelectedItem is SchematicPart part) _view.SelectPart(part.Id);
    }

    private void OnDeselect(object? sender, RoutedEventArgs e) => _view.SelectPart(null);

    private void OnFit(object? sender, RoutedEventArgs e)
    {
        _dismiss?.Invoke();
        _view.Fit(SchematicFit.Selected);
    }

    private void OnEdit(object? sender, RoutedEventArgs e)
    {
        if (_model.CanEditParameters && _view.SelectedPart is { } p)
            _edit(new(p.Section, p.Field, "", CustomObjectId: p.ObjectId));
    }

    private void OnIssueChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_updating) UpdateLocate();
    }

    private ConfigurationIssue? CurrentIssue => Issues.SelectedItem is ConfigurationIssue issue &&
        _model.GetGeometryWarningSummary().Issues.Contains(issue) ? issue : null;

    private void UpdateLocate()
    {
        bool canFrame = CurrentIssue is { } issue && _view.Parts?.Locate(issue) is { Enabled: true };
        LocateIssue.Content = canFrame ? "Locate" : "Go to section";
        LocateIssue.IsEnabled = canFrame || _model.CanEditParameters;
    }

    private void OnLocate(object? sender, RoutedEventArgs e)
    {
        if (CurrentIssue is not { } issue) return;
        if (_view.Parts?.Locate(issue) is not { Enabled: true } part)
        {
            if (_model.CanEditParameters) _edit(issue);
            return;
        }
        if (part.Section == SetupSection.Environment && !_view.Shows(SchematicLayer.Environment))
            _view.ToggleLayer(SchematicLayer.Environment);
        if (part.ObjectId != null) _revealObject?.Invoke(part.ObjectId);
        _view.SelectPart(part.Id);
        _dismiss?.Invoke();
        _view.Fit(SchematicFit.Selected);
    }

    private void OnEditIssue(object? sender, RoutedEventArgs e)
    {
        if (_model.CanEditParameters && CurrentIssue is { } issue) _edit(issue);
    }
}
