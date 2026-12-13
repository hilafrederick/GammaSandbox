using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace GammaSandbox.Views;

public partial class ResultReviewDialog : Window
{
    private bool _exporting;

    public ResultReviewDialog() => InitializeComponent();

    internal static Task<bool> ReviewAsync(Window owner, ResultReview review)
    {
        var dialog = new ResultReviewDialog { RequestedThemeVariant = owner.ActualThemeVariant };
        Services.WindowSettingsService.TrackWorkingArea(dialog);
        dialog.Heading.Text = review.Heading;
        dialog.Consequence.Text = review.Consequence;
        dialog.Details.Text = review.Details;
        dialog.Details.IsVisible = review.Details.Length != 0;
        dialog.ConfirmButton.Content = review.Confirm;
        dialog.ConfirmButton.IsVisible = review.Confirm.Length != 0;
        dialog.BackButton.Content = review.Editing ? "Keep editing" : "Cancel";
        dialog.Opened += (_, _) => dialog.BackButton.Focus();
        if (!review.Destructive)
            dialog.ConfirmButton.Background = Brush.Parse("#2563EB");
        var main = owner as MainWindow ?? owner.Owner as MainWindow;
        if (review.OfferExport && main != null)
            main.PopulateReviewExports(dialog, (MenuFlyout)dialog.ExportButton.Flyout!);
        else
            dialog.ExportHint.IsVisible = dialog.ExportButton.IsVisible = false;
        return dialog.ShowDialog<bool>(owner);
    }

    internal async Task ExportAsync(Func<Task<string>> export)
    {
        if (_exporting) return;
        _exporting = true;
        ConfirmButton.IsEnabled = ExportButton.IsEnabled = false;
        ReviewStatus.IsVisible = true;
        ReviewStatus.Text = "Exporting…";
        try
        {
            ReviewStatus.Text = await export();
        }
        finally
        {
            _exporting = false;
            ConfirmButton.IsEnabled = ExportButton.IsEnabled = true;
            BackButton.Focus();
        }
    }

    private void OnBack(object? sender, RoutedEventArgs e) => Close(false);

    private void OnConfirm(object? sender, RoutedEventArgs e)
    {
        if (!_exporting) Close(true);
    }
}
