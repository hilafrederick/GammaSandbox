using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class EventInspector : UserControl
{
    public static readonly FuncValueConverter<string?, string> RecordedText =
        new(value => string.IsNullOrWhiteSpace(value) ? "—" : value);

    public EventInspector() => InitializeComponent();

    private void OnFirstEvent(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && vm.ShowAllTrajectories)
        {
            vm.SelectNextTrajectory();
            Tracks.Focus();
        }
    }

    private void OnAllEvents(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.ShowAllTrajectories = true;
    }

    private void OnClose(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.EventDetailsOpen = false;
    }
}
