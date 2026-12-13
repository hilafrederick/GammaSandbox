using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

// This exercises DIP layout and rasterization. It does not change the host's display settings.
internal static class ReleaseLayoutRegression
{
    internal static void Run(string output)
    {
        if (Directory.Exists(output)) throw new IOException("Choose a fresh directory for display captures.");
        Directory.CreateDirectory(output);
        foreach (var theme in new[] { AppAppearanceMode.Light, AppAppearanceMode.Dark })
        {
            var main = new MainWindow();
            var vm = (MainViewModel)main.DataContext!;
            vm.StopEngineWarmupAsync().GetAwaiter().GetResult();
            vm.AppearanceMode = theme;
            try
            {
                GuiBaselineCapture.ShowOffscreen(main, new(1400, 880));
                foreach (var screen in main.Screens.All)
                    Console.WriteLine($"Host screen {screen.Bounds}, working area {screen.WorkingArea}, scale {screen.Scaling}");
                var paused = new PausedAcquisition(vm);
                var tabs = main.FindControl<TabControl>("MainTabControl")!;
                var setup = new ExperimentSetupDialog(vm, SetupSection.Acquisition);
                GuiBaselineCapture.ShowOffscreen(setup, new(1280, 840));
                try
                {
                    foreach (var (width, height) in new[] { (1920, 1080), (1366, 768) })
                    foreach (double scale in new[] { 1.0, 1.25, 1.5 })
                    {
                        var area = new PixelRect(-32000, -32000, width, height - (int)(48 * scale));
                        string id = $"{theme}-{width}x{height}-{scale * 100}";
                        Fit(main, new(1200, 700));
                        Fit(setup, new(1040, 620));
                        Console.WriteLine($"{id} · main {main.ClientSize}, Setup {setup.ClientSize}");
                        for (int i = 0; i < 4; i++)
                        {
                            tabs.SelectedIndex = i;
                            vm.IsContinuousAcquiring = i == 3;
                            Pump(main);
                            Visible(main, i == 3 ? "GlobalStopButton" : "SetupButton");
                            if (i == 0) Visible(main, "RunButton");
                            if (i == 1) Visible(main, "TraceButton");
                            Capture(main, "workspace-" + i);
                        }
                        vm.IsContinuousAcquiring = false;
                        foreach (var section in Enum.GetValues<SetupSection>())
                        {
                            setup.SelectedSection = section;
                            setup.RefreshValidation();
                            Pump(setup);
                            Visible(setup, "SaveButton");
                            Visible(setup, "CancelButton");
                            Visible(setup, "SwitchPaneButton");
                            Capture(setup, section.ToString());
                        }
                        if (width == 1366 && scale == 1.5)
                        {
                            var manager = new TemplateManagerDialog(setup);
                            GuiBaselineCapture.ShowOffscreen(manager, new(880, 550));
                            Fit(manager, new(760, 440));
                            Visible(manager, "ReviewButton");
                            Visible(manager, "CloseButton");
                            Capture(manager, "manager");
                            manager.Close();
                            var edit = TemplatePromptDialogs.ShowSaveTemplateMetadataDialogAsync(setup,
                                SetupTemplateScope.Physics, allowScopeSelection: true);
                            var metadata = setup.OwnedWindows.Single();
                            Pump(metadata);
                            Fit(metadata, default);
                            var buttons = metadata.GetLogicalDescendants().OfType<Button>().Where(b => b.IsDefault || b.IsCancel).ToList();
                            buttons.Single(b => b.IsDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            Pump(metadata);
                            Check(!edit.IsCompleted && metadata.ClientSize.Height <= Math.Floor(area.Height / scale) - 40,
                                "Invalid template name escaped review or dialog too tall");
                            foreach (var button in buttons) InBounds(metadata, button);
                            InBounds(metadata, metadata.GetLogicalDescendants().OfType<TextBlock>()
                                .Single(t => t.Text == "Please enter a non-empty template name."));
                            Capture(metadata, "invalid-name");
                            buttons.Single(b => b.IsCancel).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            Pump(setup);
                            Check(edit.IsCompletedSuccessfully && edit.Result == null, "Metadata cancellation");
                        }

                        void Fit(Window window, Size minimum)
                        {
                            WindowSettingsService.FitWindow(window, area, scale, minimum, double.PositiveInfinity);
                            Pump(window);
                            Check((window.ClientSize.Height + 40) * scale <= area.Height + 1 &&
                                (window.ClientSize.Width + 16) * scale <= area.Width + 1, $"Oversize {id} {window.Title}");
                        }

                        void Capture(Window window, string name)
                        {
                            var content = (Control)window.Content!;
                            foreach (var editor in content.GetVisualDescendants().OfType<NumericUpDown>().Where(c => c.IsEffectivelyVisible))
                            {
                                var label = AutomationProperties.GetName(editor);
                                var children = editor.GetVisualDescendants().OfType<Control>().ToList();
                                foreach (var (part, prefix) in new[] { ("TextBox", ""), ("IncreaseButton", "Increase "), ("DecreaseButton", "Decrease ") })
                                {
                                    var control = children.Single(c => c.Name == "PART_" + part);
                                    Check(!string.IsNullOrWhiteSpace(label) && AutomationProperties.GetName(control) == prefix + label,
                                        $"{id} {name} {label} {part} accessibility name '{AutomationProperties.GetName(control)}'");
                                }
                            }
                            using var image = new RenderTargetBitmap(PixelSize.FromSize(content.Bounds.Size, scale), new Vector(96 * scale, 96 * scale));
                            image.Render(content);
                            image.Save(Path.Combine(output, $"{id}-{name}.png"));
                        }
                    }
                    // Moving back to a large display restores the normal minimums.
                    var large = new PixelRect(-32000, -32000, 1920, 1032);
                    WindowSettingsService.FitWindow(main, large, 1, new(1200, 700), double.PositiveInfinity);
                    WindowSettingsService.FitWindow(setup, large, 1, new(1040, 620), double.PositiveInfinity);
                    Pump(main);
                    Pump(setup);
                    Check(main.ClientSize.Width >= 1200 && setup.ClientSize.Width >= 1040, "Compact minimum persisted");
                }
                finally { setup.FindControl<Button>("CancelButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
                paused.ExpectRetained("display transitions");
            }
            finally { main.Close(); }
        }
        Console.WriteLine("PASS scaled work areas, primary actions, editor names and retention.");
    }

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Visible(Window window, string name) => InBounds(window, window.FindControl<Button>(name)!);

    private static void InBounds(Window window, Control control)
    {
        var at = control.TranslatePoint(default, window)!.Value;
        Check(control.IsEffectivelyVisible && control.Bounds.Width > 0 && at.X >= -1 && at.Y >= -1 &&
              at.X + control.Bounds.Width <= window.ClientSize.Width + 1 &&
              at.Y + control.Bounds.Height <= window.ClientSize.Height + 1,
              $"{window.Title} {window.ClientSize} clipped {control.Name} at {at} size {control.Bounds.Size}");
    }

    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
