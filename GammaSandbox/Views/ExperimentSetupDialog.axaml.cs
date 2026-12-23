using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;
using Avalonia.Platform.Storage;
using System;
using System.Threading.Tasks;

namespace GammaSandbox.Views
{
    public partial class ExperimentSetupDialog : Window
    {
        private readonly MainViewModel? _liveViewModel;
        private readonly MainViewModel _workingViewModel;
        private bool _isCommitted;
        private ViewportSceneSubscription? _draftScene2D;
        private ViewportSceneSubscription? _draftScene3D;
        internal SchematicMeshOverlayController DraftMeshOverlay2D { get; } = new();

        public bool IsCommitted => _isCommitted;
        public MainViewModel WorkingViewModel => _workingViewModel;

        public ExperimentSetupDialog()
        {
            InitializeComponent();
            _workingViewModel = new MainViewModel(isWorkingCopy: true);
            InitializeDetectorBrowserSynchronization();
            DataContext = _workingViewModel;
            InitializeSettingsPresentation();
            InitializeTemplateSupport();
            InitializeCustomObjectSupport();
            InitializeScenePreview();
        }

        public ExperimentSetupDialog(MainViewModel viewModel, int initialTabIndex = 0)
        {
            InitializeComponent();
            _liveViewModel = viewModel;
            _workingViewModel = viewModel.CreateConfigurationWorkingCopy();
            InitializeDetectorBrowserSynchronization();
            DataContext = _workingViewModel;
            if (SetupTabControl != null)
            {
                SetupTabControl.SelectedIndex = initialTabIndex;
            }
            InitializeSettingsPresentation();
            InitializeTemplateSupport();
            InitializeCustomObjectSupport();
            InitializeScenePreview();
        }

        public ExperimentSetupDialog(MainViewModel viewModel, SetupSection section) : this(viewModel)
        {
            SelectedSection = section;
        }

        private void InitializeScenePreview()
        {
            DraftSchematicMeshOverlay2D.Connect(DialogSchematicPreview, DraftMeshOverlay2D);
            DialogSchematicPreview.ConnectVectorControls(DraftVectorSchematicToggle, DraftMeshOverlay2D);
            DraftCompareMesh2DToggle.IsCheckedChanged += (_, _) =>
                DraftMeshOverlay2D.SetEnabled(DraftCompareMesh2DToggle.IsChecked == true);
            if (DraftCompareMesh2DPlaneButton.Flyout is Flyout planeFlyout)
            {
                planeFlyout.Opening += (_, _) =>
                    planeFlyout.Content = SchematicMeshOverlayController.BuildPlaneEditorPanel(DraftMeshOverlay2D, planeFlyout.Hide);
            }
            DraftMeshOverlay2D.StateChanged += state =>
            {
                DraftCompareMesh2DToggle.IsChecked = state.IsEnabled;
                string tip = !state.IsEnabled
                    ? "Overlay off · cached native Geant4 mesh only (never launches the worker)"
                    : state.ErrorMessage is not null
                        ? $"Plane error: {state.ErrorMessage}"
                        : state.SceneStatusDetail ?? state.SceneStatusLabel;
                ToolTip.SetTip(DraftCompareMesh2DToggle, tip);
            };
            Closed += (_, _) =>
            {
                DraftSchematicMeshOverlay2D.Detach();
                DraftMeshOverlay2D.Dispose();
            };

            _draftScene2D = ViewportSceneSubscription.Connect(this, DialogSchematicPreview, DraftScene2DBadge,
                DraftScene2DText, _workingViewModel, SceneScopeId.ForDraft(), threeDimensional: false,
                onUpdate: update =>
                {
                    DialogSchematicPreview.SetSchematicScene(update);
                    DraftMeshOverlay2D.SetSceneUpdate(update);
                });
            _draftScene3D = ViewportSceneSubscription.Connect(this, Dialog3DPreview, DraftScene3DBadge,
                DraftScene3DText, _workingViewModel, SceneScopeId.ForDraft(), threeDimensional: true);
        }

        public SetupSection SelectedSection
        {
            get => SetupTabControl.SelectedItem is TabItem tab && Enum.TryParse<SetupSection>(tab.Name?.Replace("Tab", ""), out var section) ? section : SetupSection.Source;
            set => SetupTabControl.SelectedItem = this.FindControl<TabItem>(value + "Tab");
        }

        public int SelectedTabIndex
        {
            get => SetupTabControl?.SelectedIndex ?? 0;
            set
            {
                if (SetupTabControl != null)
                {
                    SetupTabControl.SelectedIndex = value;
                }
            }
        }

        private MainViewModel? ViewModel => DataContext as MainViewModel;

        private async void OnSaveClicked(object? sender, RoutedEventArgs e) => await SaveAsync(review: false);

        private async void OnReviewChangesClicked(object? sender, RoutedEventArgs e) => await SaveAsync(review: true);

        private async Task SaveAsync(bool review)
        {
            if (_reviewing || _presentationClosed || !CanEditTemplates) return;
            _reviewNotice = null;
            // Synchronously re-read all editors and prepare exactly what will be published.
            InvalidatePreview();
            RefreshValidation();
            if (_settingsIssues.Count != 0) { ShowSettingsIssue(_settingsIssues[0]); return; }
            if (_liveViewModel != null)
            {
                if (_preparedConfiguration is not { Impact: { } impact } prepared || !CanEditTemplates) return;
                if (review || impact.LosesResults)
                {
                    var liveUnchanged = _liveViewModel.CaptureReviewGuard();
                    var draftUnchanged = _workingViewModel.CaptureReviewGuard();
                    bool approved;
                    _reviewing = true;
                    try
                    {
                        var prompt = ResultReview.Configuration(_liveViewModel, prepared, "Review setup changes", editing: true);
                        approved = await ResultReviewDialog.ReviewAsync(this, prompt);
                    }
                    finally { _reviewing = false; }
                    if (_presentationClosed) return;
                    if (approved) InvalidatePreview();
                    RefreshValidation();
                    if (!approved) return;
                    if (_settingsIssues.Count != 0) { ShowSettingsIssue(_settingsIssues[0]); return; }
                    if (!liveUnchanged() || !draftUnchanged() || _preparedConfiguration?.Candidate is not { } current ||
                        prepared.Candidate!.HasAnyChanges(current))
                    {
                        _reviewNotice = "The experiment or draft changed. Review the updated settings before saving.";
                        if (CanEditTemplates) ValidationStatus.Text = _reviewNotice;
                        return;
                    }
                }
                prepared.Commit();
                _isCommitted = true;
            }
            _explicitClose = true;
            Close();
        }

        private void OnCancelClicked(object? sender, RoutedEventArgs e)
        {
            _isCommitted = false;
            _explicitClose = true;
            Close();
        }

        private void OnPreview2DModeClicked(object? sender, RoutedEventArgs e)
        {
            SelectGeometry(false);
        }

        private void OnPreview3DModeClicked(object? sender, RoutedEventArgs e)
        {
            SelectGeometry(true);
        }

        private void OnResetPreviewViewClicked(object? sender, RoutedEventArgs e)
        {
            if (DialogSchematicPreview?.IsVisible == true)
            {
                DialogSchematicPreview.ResetView();
            }
            else if (Dialog3DPreview?.IsVisible == true)
            {
                Dialog3DPreview.ResetView();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control &&
                (SelectedSection == SetupSection.Materials || SelectedSection == SetupSection.Source && _workingViewModel.IsRadioactiveDecayMode))
            {
                RevealField(SelectedSection == SetupSection.Materials ? MaterialSearchBox : NuclideSearchBox);
                e.Handled = true;
                return;
            }
            if (!e.Handled && e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        private async void OnSaveDetectorClicked(object? sender, RoutedEventArgs e)
        {
            if (ViewModel == null || !CanEditTemplates) return;
            RefreshValidation();
            var problem = _settingsIssues.Find(i => i.Issue.Section is SetupSection.Detector or SetupSection.Materials);
            if (problem.Issue != null) { ShowSettingsIssue(problem); return; }
            try
            {
                string json = ViewModel.SaveDetectorConfiguration();
                var file = await PickTemplateOutputAsync(this, new FilePickerSaveOptions
                {
                    Title = "Save legacy detector JSON", SuggestedFileName = "detector.json", DefaultExtension = "json"
                });
                if (file == null || !CanEditTemplates) return;
                await TemplatePromptDialogs.WriteStorageFileUtf8Async(file, json);
                ReportTemplateAction($"Saved legacy detector JSON to {file.Name}. Cancel keeps this file.");
            }
            catch (Exception ex)
            {
                await TemplatePromptDialogs.ShowMessageDialogAsync(this, "Detector configuration",
                    "Could not save legacy detector JSON", ex.Message, isError: true);
            }
        }

        private async void OnLoadDetectorClicked(object? sender, RoutedEventArgs e) =>
            await OpenDraftFileAsync(legacyDetector: true);

        private void OnAddNuclideToCocktailClicked(object? sender, RoutedEventArgs e)
        {
            ViewModel?.AddSelectedNuclideToCocktail();
            RefreshValidation();
        }

        private void OnNuclidePickerDoubleTapped(object? sender, TappedEventArgs e)
        {
            if (ViewModel == null) return;
            if (ViewModel.SelectedNuclidePickerEntry is { IsHeader: false, Nuclide: not null } entry)
            {
                ViewModel.AddNuclideToCocktail(entry.Nuclide);
                RefreshValidation();
            }
        }

        private void OnClearNuclideSearchClicked(object? sender, RoutedEventArgs e)
        {
            ViewModel?.ClearNuclideSearch();
            NuclideSearchBox?.Focus();
        }

        private void OnRemoveNuclideFromCocktailClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is SourceNuclideItem item)
            {
                ViewModel?.RemoveNuclideFromCocktail(item);
                RefreshValidation();
            }
        }

        private void OnAddDiscreteLineClicked(object? sender, RoutedEventArgs e)
        {
            ViewModel?.AddDiscreteLine();
        }

        private void OnRemoveDiscreteLineClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is DiscreteLineItem line)
            {
                ViewModel?.RemoveDiscreteLine(line);
            }
        }

        // Replace rejected text even when the chosen maximum equals the last valid one.
        private void OnGain1000Click(object? sender, RoutedEventArgs e) => AxisMaximum.SetCurrentValue(TextBox.TextProperty, "1000");
        private void OnGain2000Click(object? sender, RoutedEventArgs e) => AxisMaximum.SetCurrentValue(TextBox.TextProperty, "2000");
        private void OnGain3000Click(object? sender, RoutedEventArgs e) => AxisMaximum.SetCurrentValue(TextBox.TextProperty, "3000");

        private void OnResetPhysicsClicked(object? sender, RoutedEventArgs e) => ViewModel?.ResetPhysicsDefaults();

        private void OnAddCustomMaterialClicked(object? sender, RoutedEventArgs e) => ViewModel?.AddCustomMaterial();

        private void OnDuplicateCustomMaterialClicked(object? sender, RoutedEventArgs e) => ViewModel?.DuplicateCustomMaterial();

        private void OnAddElementClicked(object? sender, RoutedEventArgs e) => ViewModel?.AddElementToCustomMaterial();

        private void OnRemoveElementClicked(object? sender, RoutedEventArgs e)
        {
            if ((sender as Button)?.Tag is MaterialElementFraction el)
            {
                ViewModel?.RemoveElementFromCustomMaterial(el);
            }
        }

        private void InitializeCustomObjectSupport()
        {
            _workingViewModel.GeometryChanged += OnWorkingGeometryChanged;
            _workingViewModel.PropertyChanged += OnWorkingCustomObjectViewModelChanged;
            Closed += (_, _) =>
            {
                _workingViewModel.GeometryChanged -= OnWorkingGeometryChanged;
                _workingViewModel.PropertyChanged -= OnWorkingCustomObjectViewModelChanged;
            };
        }

        private void OnWorkingGeometryChanged()
        {
            if (_workingViewModel.IsApplyingBulkUpdate) return;
            _templateActionStatus = null;
            DialogSchematicPreview?.InvalidateVisual();
            Dialog3DPreview?.InvalidateVisual();
            if (!_presentationClosed)
            {
                RefreshValidation();
            }
        }

        private void OnWorkingCustomObjectViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (_presentationClosed) return;
            if (e.PropertyName is nameof(MainViewModel.SelectedCustomObject) or
                nameof(MainViewModel.SelectedCustomObjectShapeOption) or
                nameof(MainViewModel.SelectedCustomObjectMaterialItem) or
                nameof(MainViewModel.HasUnresolvedCustomObjectMaterial) or
                nameof(MainViewModel.AvailableCustomObjectMaterialOptions))
            {
                RefreshValidation();
                DialogSchematicPreview?.InvalidateVisual();
                Dialog3DPreview?.InvalidateVisual();
            }
        }

        private void RefreshAfterCustomObjectAction()
        {
            if (_workingViewModel.SelectedCustomObject is { } obj) CustomObjectsList.ScrollIntoView(obj);
            RefreshValidation();
            DialogSchematicPreview?.InvalidateVisual();
            Dialog3DPreview?.InvalidateVisual();
        }

        private void OnAddCustomObjectClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem { Tag: string shape } || !CanEditTemplates) return;
            ViewModel?.AddCustomObject(shape);
            RefreshAfterCustomObjectAction();
        }

        private void OnDuplicateCustomObjectClicked(object? sender, RoutedEventArgs e)
        {
            ViewModel?.DuplicateSelectedCustomObject();
            RefreshAfterCustomObjectAction();
        }

        private void OnDeleteCustomObjectClicked(object? sender, RoutedEventArgs e)
        {
            ViewModel?.DeleteSelectedCustomObject();
            RefreshAfterCustomObjectAction();
        }

        private async void OnPickCustomObjectColorClicked(object? sender, RoutedEventArgs e)
        {
            var vm = ViewModel;
            var target = vm?.SelectedCustomObject;
            if (vm == null || target == null || !vm.CanEditParameters) return;

            string originalHex = target.SafeColorHex;
            string displayName = string.IsNullOrWhiteSpace(target.Name) ? "Custom Object" : target.Name;
            var dialog = new ColorPickerDialog(displayName, originalHex, hex =>
            {
                vm.SetSelectedCustomObjectColor(hex);
                DialogSchematicPreview?.InvalidateVisual();
                Dialog3DPreview?.InvalidateVisual();
            });

            await dialog.ShowDialog(this);
            if (dialog.IsApplied && !string.IsNullOrWhiteSpace(dialog.ResultHex))
            {
                vm.SetSelectedCustomObjectColor(dialog.ResultHex);
            }
            else
            {
                vm.SetSelectedCustomObjectColor(originalHex);
            }
            RefreshAfterCustomObjectAction();
        }

    }
}
