using Avalonia.Controls;
using Avalonia.Interactivity;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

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
