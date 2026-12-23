using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace SceneContractRegression;

internal static class SceneProviderHostRegression
{
    internal static void Run(string output)
    {
        Directory.CreateDirectory(output);
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "config"));
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
        var main = new MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        vm.SourceGeometry = "cylinder_vial";
        vm.ContainerWallMm = 1;
        vm.VialOuterRadiusMm = 11;
        vm.VialHeightMm = 50;
        vm.VialFillVolumeMl = .22;
        vm.DetectorYMm = 50;
        try
        {
            Show(main, 1280, 760);
            var tabs = Find<TabControl>(main, "MainTabControl");
            Until(() => !vm.IsEngineInitializing, "initial worker warmup");
            Pump(250);
            Require(GeometrySceneService.Shared.Metrics.Exports == 0, "Hidden main tabs exported geometry");
            tabs.SelectedIndex = 1;
            var threeD = Find<EventDisplay3DControl>(main, "EventDisplay3D");
            Until(() => Ready(main, "Scene3D"), "main 3D");
            threeD.ToggleProjection();
            threeD.SetTopView();
            var steady = GeometrySceneService.Shared.Metrics;
            vm.ColorSettings.BackgroundColor = Color.Parse("#FF273544");
            vm.AppearanceMode = AppAppearanceMode.Dark;
            Pump(250);
            Require(threeD.IsOrthographic && GeometrySceneService.Shared.Metrics == steady, "Camera or palette requested geometry");
            Capture(main, output, "main-3d");
            tabs.SelectedIndex = 2;
            Until(() => Ready(main, "Scene2D"), "main 2D");
            var twoD = Find<DetectorSchematicControl>(main, "DetectorSchematic");
            twoD.SelectPart("matrix");
            var selected = twoD.SelectedPart?.Id;
            Require(selected == "matrix", "Could not select the vial matrix");
            Capture(main, output, "main-2d");
            tabs.SelectedIndex = 0;
            Pump(100);
            var hidden = GeometrySceneService.Shared.Metrics;
            vm.DetectorYMm = 51;
            Pump(250);
            Require(GeometrySceneService.Shared.Metrics == hidden, "Hidden workspace refreshed on edit");
            tabs.SelectedIndex = 2;
            Until(() => Ready(main, "Scene2D"), "updated main 2D");
            tabs.SelectedIndex = 1;
            Until(() => Ready(main, "Scene3D"), "updated main 3D");
            Require(threeD.IsOrthographic && twoD.SelectedPart?.Id == selected, "A compatible scene swap reset camera or selection");

            var setup = new ExperimentSetupDialog(vm, SetupSection.Source);
            Show(setup, 1280, 760);
            try
            {
                Pump(350);
                Console.WriteLine($"Setup badge: {Text(setup, "DraftScene2D")}, tip {ToolTip.GetTip(Find<Border>(setup, "DraftScene2DBadge"))}, viewport effective visibility {Find<DetectorSchematicControl>(setup, "DialogSchematicPreview").IsEffectivelyVisible}.");
                Until(() => Ready(setup, "DraftScene2D"), "Setup 2D");
                string tip = ToolTip.GetTip(Find<Border>(setup, "DraftScene2DBadge"))?.ToString() ?? "";
                Require(tip.Contains(PartDimensionsMetadata.FormatMm(.70)), $"Draft measurement missing: {tip}");
                Capture(setup, output, "draft-2d");

                var fill = setup.GetLogicalDescendants().OfType<TextBox>()
                    .First(box => Equals(box.Tag, "VialFillVolumeMl"));
                string valid = fill.Text!;
                fill.Text = "--";
                setup.RefreshValidation();
                Until(() => Text(setup, "DraftScene2D").StartsWith("Invalid"), "invalid draft");
                Capture(setup, output, "draft-invalid");
                fill.Text = valid;
                setup.RefreshValidation();
                Click(Find<RadioButton>(setup, "Preview3DButton"));
                Until(() => Ready(setup, "DraftScene3D"), "Setup 3D");
                Require(!Find<Border>(setup, "DraftScene2DBadge").IsVisible, "Hidden draft remains subscribed");
                Capture(setup, output, "draft-3d");

                setup.WorkingViewModel.DetectorYMm = 53;
                Click(Find<Button>(setup, "CancelButton"));
                Pump(250);
                Require(!setup.IsCommitted && vm.DetectorYMm == 51 && Ready(main, "Scene3D"), "Draft Cancel changed committed viewport");
            }
            finally { if (setup.IsVisible) setup.Close(); }

            Environment.SetEnvironmentVariable("GS_SCENE_PROVIDER_2D", "0");
            var fallback = new ExperimentSetupDialog(vm, SetupSection.Source);
            try
            {
                Show(fallback, 1280, 760);
                Click(Find<RadioButton>(fallback, "Preview2DButton"));
                Require(!Find<Border>(fallback, "DraftScene2DBadge").IsVisible &&
                    Find<DetectorSchematicControl>(fallback, "DialogSchematicPreview").IsVisible, "2D fallback failed");
                Click(Find<RadioButton>(fallback, "Preview3DButton"));
                Until(() => Ready(fallback, "DraftScene3D"), "independent 3D provider");
            }
            finally
            {
                fallback.Close();
                Environment.SetEnvironmentVariable("GS_SCENE_PROVIDER_2D", null);
            }
            Console.WriteLine($"Four attached Avalonia hosts, hidden tabs idle, camera and palette zero requests, camera and selection retained, invalid input and Cancel isolated, independent 2D fallback. {GeometrySceneService.Shared.Metrics}");
        }
        finally
        {
            main.Close();
            Pump(500);
        }
    }

    private static void Show(Window window, int width, int height)
    {
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = new PixelPoint(-32000, -32000);
        window.Width = width;
        window.Height = height;
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static void Capture(Window window, string folder, string name)
    {
        window.UpdateLayout();
        var content = (Control)window.Content!;
        using var image = new RenderTargetBitmap(new PixelSize((int)content.Bounds.Width, (int)content.Bounds.Height), new Vector(96, 96));
        image.Render(content);
        image.Save(Path.Combine(folder, name + ".png"));
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static T Find<T>(Window window, string name) where T : Control => window.FindControl<T>(name)!;
    private static string Text(Window window, string name) => Find<TextBlock>(window, name + "Text").Text ?? "";
    private static bool Ready(Window window, string name) => Text(window, name).StartsWith("Native geometry ready");
    private static void Require(bool condition, string message) => SceneProviderRegression.Require(condition, message);

    private static void Until(Func<bool> ready, string label)
    {
        var time = Stopwatch.StartNew();
        while (!ready())
        {
            Require(time.Elapsed.TotalSeconds < 10, $"{label} timed out. {GeometrySceneService.Shared.Metrics}");
            Pump(16);
        }
    }

    private static void Pump(int milliseconds)
    {
        var time = Stopwatch.StartNew();
        do
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(4);
        } while (time.ElapsedMilliseconds < milliseconds);
    }
}
