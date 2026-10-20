using Avalonia.Controls;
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
        public ExperimentSetupDialog()
        {
            InitializeComponent();
        }

        public ExperimentSetupDialog(MainViewModel viewModel, int initialTabIndex = 0) : this()
        {
            DataContext = viewModel;
            if (SetupTabControl != null)
            {
                SetupTabControl.SelectedIndex = initialTabIndex;
            }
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

        private async void OnSaveDetectorClicked(object? sender, RoutedEventArgs e)
        {
            if(ViewModel == null) return;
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
        }

        private void OnRemoveNuclideFromCocktailClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is SourceNuclideItem item)
            {
                ViewModel?.RemoveNuclideFromCocktail(item);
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

        private void OnResetPhysicsClicked(object? sender, RoutedEventArgs e) => ViewModel?.ResetPhysicsDefaults();

        private void OnCloseClicked(object? sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
