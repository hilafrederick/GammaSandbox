using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class ExperimentSetupDialog
{
    // Per experiment window, never copied into a configuration or template.
    private sealed class PanePreferences
    {
        public double Width = 448;
        public bool Hidden, Pinned, ThreeDimensional;
    }

    private static readonly ConditionalWeakTable<MainViewModel, PanePreferences> PaneSettings = new();
    // Leave space for both the source label and the metric scale in the default schematic.
    private const int ContextMinimum = 440;
    private PanePreferences _panes = null!;
    private bool _compact, _previewOnly, _arrangingPanes, _framed3D;
    private IInputElement? _editorFocus;

    private void InitializePanes()
    {
        _panes = PaneSettings.GetOrCreateValue(_liveViewModel ?? _workingViewModel);
        InitializeSchematicNavigation();
        PinGeometry.IsChecked = _panes.Pinned;
        PinGeometry.IsCheckedChanged += (_, _) =>
        {
            _panes.Pinned = PinGeometry.IsChecked == true;
            UpdateContext();
        };
        SelectGeometry(_panes.ThreeDimensional);
        SetupTabControl.SelectionChanged += (_, e) =>
        {
            if (e.Source != SetupTabControl) return;
            _editorFocus = null;
            _previewOnly = false;
            ContextScroll.Offset = default;
            UpdateEnvironmentPresentation();
            UpdateMaterialPresentation();
            UpdateAcquisitionPresentation();
            UpdatePhysicsPresentation();
            ArrangePanes();
        };
        SetupPanes.SizeChanged += (_, _) => ArrangePanes();
        SetupPanes.ColumnDefinitions[2].PropertyChanged += (_, e) =>
        {
            if (!_arrangingPanes && PreviewSplitter.IsVisible && e.Property == ColumnDefinition.WidthProperty
                && SetupPanes.ColumnDefinitions[2].Width is { IsAbsolute: true, Value: >= ContextMinimum } value)
                _panes.Width = value.Value;
        };
        WindowSettingsService.TrackWorkingArea(this);
        Opened += (_, _) => ArrangePanes();
        ArrangePanes();
    }

    private void ArrangePanes()
    {
        const int editorMinimum = 720, divider = 8;
        double width = SetupPanes.Bounds.Width > 0 ? SetupPanes.Bounds.Width : Width - 32;
        _compact = width < editorMinimum + ContextMinimum + divider;
        if (!_compact) _previewOnly = false;
        bool split = !_compact && !_panes.Hidden;
        bool preview = split || _previewOnly;
        _arrangingPanes = true;
        try
        {
            var columns = SetupPanes.ColumnDefinitions;
            columns[0].MinWidth = split ? editorMinimum : 0;
            columns[0].Width = _previewOnly ? new GridLength(0) : GridLength.Star;
            columns[1].Width = new GridLength(split ? divider : 0);
            columns[2].MinWidth = split ? ContextMinimum : 0;
            columns[2].Width = _previewOnly ? GridLength.Star :
                new GridLength(split ? Math.Clamp(_panes.Width, ContextMinimum, width - editorMinimum - divider) : 0);
            EditorPane.IsVisible = !_previewOnly;
            EditorPane.HorizontalScrollBarVisibility = width < editorMinimum ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            EditorContent.Width = width < editorMinimum ? editorMinimum : double.NaN;
            PreviewSplitter.IsVisible = split;
            ContextPane.IsVisible = preview;
            SwitchPaneButton.Content = _previewOnly ? "Back to editor" : split ? "Hide preview" : "Preview";
        }
        finally { _arrangingPanes = false; }
        UpdateContext();
    }

    private void OnSwitchPaneClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_compact) _previewOnly = !_previewOnly;
        else _panes.Hidden = !_panes.Hidden;
        ArrangePanes();
    }

    private void SwitchPaneFocus()
    {
        if (ContextPane.IsKeyboardFocusWithin || _previewOnly)
        {
            ShowEditor();
            if (_editorFocus?.Focus(NavigationMethod.Tab) != true)
                (SetupTabControl.SelectedItem as TabItem)?.Focus(NavigationMethod.Tab);
            return;
        }
        _editorFocus = FocusManager?.GetFocusedElement();
        if (!ContextPane.IsVisible) OnSwitchPaneClicked(this, new());
        PinGeometry.Focus(NavigationMethod.Tab);
    }

    private void ShowEditor()
    {
        if (!_previewOnly) return;
        _previewOnly = false;
        ArrangePanes();
    }

    private void SelectGeometry(bool threeDimensional)
    {
        _panes.ThreeDimensional = threeDimensional;
        Preview2DButton.IsChecked = DialogSchematicPreview.IsVisible = DraftSchematicMeshOverlay2D.IsVisible =
            PreviewNavigation.IsVisible = DraftVectorSchematicToggle.IsVisible =
            DraftCompareMesh2DToggle.IsVisible = DraftCompareMesh2DPlaneButton.IsVisible = !threeDimensional;
        Preview3DButton.IsChecked = Dialog3DPreview.IsVisible = threeDimensional;
        UpdatePreviewHint();
        if (threeDimensional && !_framed3D)
        {
            Dialog3DPreview.ResetView();
            _framed3D = true;
        }
    }

    private sealed record ContextRow(string Label, string Value, MaterialAssignment? Assignment = null,
        string? Applied = null);
    private sealed record SectionPreview(string Title, params ContextRow[] Rows);
    private SectionPreview? _shownContext;

    // Return null for geometry. The host owns pinning, scrolling and the lifetime of both cameras.
    private SectionPreview? SectionDetails(SetupSection section)
    {
        var draft = _workingViewModel;
        return section switch
        {
            SetupSection.Materials => MaterialReferences(draft),
            SetupSection.Acquisition => AcquisitionDetails(),
            SetupSection.Physics => PhysicsDetails(),
            _ => null
        };
    }

    private void UpdateContext()
    {
        if (!ContextPane.IsVisible) return;
        var details = _panes.Pinned ? null : SectionDetails(SelectedSection);
        GeometryPreviewPane.IsVisible = details == null;
        SectionContext.IsVisible = details != null;
        ContextTitle.Text = details?.Title ?? "Geometry preview";
        if (details == null || _shownContext?.Title == details.Title && details.Rows.SequenceEqual(_shownContext.Rows)) return;
        _shownContext = details;
        ContextDetails.Children.Clear();
        foreach (var row in details.Rows)
        {
            if (row.Applied != null)
            {
                ContextDetails.Children.Add(ComparisonRow(row));
                continue;
            }
            if (row.Assignment is { } use)
            {
                var link = new Button
                {
                    Content = new TextBlock { Text = row.Value, TextWrapping = TextWrapping.Wrap },
                    Tag = use, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
                };
                Avalonia.Automation.AutomationProperties.SetName(link, "Go to " + use.Caption);
                link.Click += OnGoToMaterialUse;
                ContextDetails.Children.Add(link);
                continue;
            }
            var label = new TextBlock { Text = row.Label, FontSize = 12, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
            App.BindDynamicResource(label, TextBlock.ForegroundProperty, "AppAccentTextBrush");
            var value = new TextBlock { Text = row.Value, FontSize = 13, TextWrapping = TextWrapping.Wrap };
            ContextDetails.Children.Add(new StackPanel { Spacing = 4, Children = { label, value } });
        }
    }
}
