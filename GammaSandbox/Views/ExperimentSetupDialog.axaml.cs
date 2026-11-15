using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using Avalonia.Platform.Storage;
using System;
using System.IO;

namespace GammaSandbox.Views
{
    public partial class ExperimentSetupDialog : Window
    {
        private readonly MainViewModel? _liveViewModel;
        private readonly MainViewModel _workingViewModel;
        private bool _isCommitted;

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
        }

        public ExperimentSetupDialog(MainViewModel viewModel, SetupSection section) : this(viewModel)
        {
            SelectedSection = section;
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

        private void OnSaveClicked(object? sender, RoutedEventArgs e)
        {
            if (!CanEditTemplates) return;
            RefreshValidation();
            if (_settingsIssues.Count != 0) { ShowSettingsIssue(_settingsIssues[0]); return; }
            if (_liveViewModel != null && _workingViewModel != null)
            {
                _liveViewModel.CommitConfigurationFromWorkingCopy(_workingViewModel);
                _isCommitted = true;
            }
            Close();
        }

        private void OnCancelClicked(object? sender, RoutedEventArgs e)
        {
            _isCommitted = false;
            Close();
        }

        private void OnPreview2DModeClicked(object? sender, RoutedEventArgs e)
        {
            if (DialogSchematicPreview != null) DialogSchematicPreview.IsVisible = true;
            if (Dialog3DPreview != null) Dialog3DPreview.IsVisible = false;
        }

        private void OnPreview3DModeClicked(object? sender, RoutedEventArgs e)
        {
            if (DialogSchematicPreview != null) DialogSchematicPreview.IsVisible = false;
            if (Dialog3DPreview != null)
            {
                Dialog3DPreview.IsVisible = true;
                Dialog3DPreview.ResetView();
            }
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
            if (e.Key == Key.Escape)
            {
                OnCancelClicked(this, new RoutedEventArgs());
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        private async void OnSaveDetectorClicked(object? sender, RoutedEventArgs e)
        {
            if(ViewModel == null) return;
            RefreshValidation();
            var problem = _settingsIssues.Find(i => i.Issue.Section is SetupSection.Detector or SetupSection.Materials);
            if (problem.Issue != null) { ShowSettingsIssue(problem); return; }
            try
            {
                string json=ViewModel.SaveDetectorConfiguration();
                var file=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title="Save detector configuration",SuggestedFileName="detector.json",DefaultExtension="json" });
                if(file == null) return;
                await using var stream=await file.OpenWriteAsync(); stream.SetLength(0);
                await using var writer=new StreamWriter(stream); await writer.WriteAsync(json);
            }
            catch(Exception ex) { ViewModel.StatusText="Detector configuration: " + ex.Message; }
        }
        private async void OnLoadDetectorClicked(object? sender, RoutedEventArgs e)
        {
            if(ViewModel == null) return;
            try
            {
                var files=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title="Load detector configuration",AllowMultiple=false });
                if(files.Count==0) return;
                await using var stream=await files[0].OpenReadAsync(); using var reader=new StreamReader(stream);
                ViewModel.LoadDetectorConfiguration(await reader.ReadToEndAsync());
            }
            catch(Exception ex) { ViewModel.StatusText="Detector configuration: " + ex.Message; }
        }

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

        private void OnPresetMenuItemClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is MenuItem mi && mi.Tag is string s && int.TryParse(s, out int idx))
            {
                if (ViewModel != null && idx >= 0 && idx < ViewModel.CocktailPresets.Count)
                {
                    ViewModel.ApplyCocktailPreset(ViewModel.CocktailPresets[idx]);
                    RefreshValidation();
                }
            }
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

        private void OnApplyDiscreteLinesFromTextClicked(object? sender, RoutedEventArgs e)
        {
            ViewModel?.ApplyDiscreteLinesFromText();
        }

        private void OnApplySpectrumBinsFromTextClicked(object? sender, RoutedEventArgs e)
        {
            ViewModel?.ApplySpectrumBinsFromText();
        }

        private void OnGain1000Click(object? sender, RoutedEventArgs e)
        {
            if (ViewModel != null) ViewModel.MaxEnergyKeV = 1000.0;
        }

        private void OnGain2000Click(object? sender, RoutedEventArgs e)
        {
            if (ViewModel != null) ViewModel.MaxEnergyKeV = 2000.0;
        }

        private void OnGain3000Click(object? sender, RoutedEventArgs e)
        {
            if (ViewModel != null) ViewModel.MaxEnergyKeV = 3000.0;
        }

        private void OnResetDetectorPresetClicked(object? sender, RoutedEventArgs e) => ViewModel?.ResetActiveDetectorPresetToDefaults();

        private void OnResetEnvironmentPresetClicked(object? sender, RoutedEventArgs e) => ViewModel?.ResetActiveEnvironmentPresetToDefaults();

        private void OnResetPhysicsClicked(object? sender, RoutedEventArgs e) => ViewModel?.ResetPhysicsDefaults();

        private void OnNavigateToMaterialsClicked(object? sender, RoutedEventArgs e)
        {
            if (SetupTabControl != null)
            {
                SelectedSection = SetupSection.Materials;
            }
        }

        private void OnAddCustomMaterialClicked(object? sender, RoutedEventArgs e) => ViewModel?.AddCustomMaterial();

        private void OnDuplicateCustomMaterialClicked(object? sender, RoutedEventArgs e) => ViewModel?.DuplicateCustomMaterial();

        private void OnDeleteCustomMaterialClicked(object? sender, RoutedEventArgs e) => ViewModel?.DeleteCustomMaterial();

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
            RefreshValidation();
            DialogSchematicPreview?.InvalidateVisual();
            Dialog3DPreview?.InvalidateVisual();
        }

        private void OnAddCustomCylinderClicked(object? sender, RoutedEventArgs e)
        {
            ViewModel?.AddCustomObject(EnvironmentObjectShapes.Cylinder);
            RefreshAfterCustomObjectAction();
        }

        private void OnAddCustomTubeClicked(object? sender, RoutedEventArgs e)
        {
            ViewModel?.AddCustomObject(EnvironmentObjectShapes.Tube);
            RefreshAfterCustomObjectAction();
        }

        private void OnAddCustomConeClicked(object? sender, RoutedEventArgs e)
        {
            ViewModel?.AddCustomObject(EnvironmentObjectShapes.Cone);
            RefreshAfterCustomObjectAction();
        }

        private void OnAddCustomSphereClicked(object? sender, RoutedEventArgs e)
        {
            ViewModel?.AddCustomObject(EnvironmentObjectShapes.Sphere);
            RefreshAfterCustomObjectAction();
        }

        private void OnAddCustomBoxClicked(object? sender, RoutedEventArgs e)
        {
            ViewModel?.AddCustomObject(EnvironmentObjectShapes.Box);
            RefreshAfterCustomObjectAction();
        }

        private void OnAddCustomHollowBoxClicked(object? sender, RoutedEventArgs e)
        {
            ViewModel?.AddCustomObject(EnvironmentObjectShapes.HollowBox);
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
