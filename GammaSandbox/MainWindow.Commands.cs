using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.Input;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace GammaSandbox;

public partial class MainWindow
{
    // InputGesture is a hint. Only the window routes keys, even for commands with several presenters.
    private sealed record ShellCommand(string Id, string Label, Func<Task> Execute,
        Func<string?>? Unavailable = null, KeyGesture? Gesture = null, Func<bool>? Selected = null,
        Func<string>? CurrentLabel = null);

    private readonly Dictionary<string, ShellCommand> _commands = new();
    private readonly List<(MenuItem Item, ShellCommand Command)> _presenters = new();
    private readonly Dictionary<Key, ShellCommand> _setupKeys = new();
    private string? Busy => _viewModel.CanEditParameters ? null : "operation active";

    private static Func<Task> Do(Action action) => () => { action(); return Task.CompletedTask; };

    private void Present(MenuItem item, ShellCommand command)
    {
        if (!_commands.TryAdd(command.Id, command) && _commands[command.Id] != command)
            throw new InvalidOperationException($"Duplicate shell command {command.Id}");
        _presenters.Add((item, command));
        item.InputGesture = command.Gesture;
        if (command.Selected != null) item.ToggleType = MenuItemToggleType.CheckBox;
        item.Click += (_, _) => Dispatch(command);
    }

    // Fluent caps the popup width. Wrap long catalog labels inside the space left by the check mark.
    private static readonly IDataTemplate CatalogLabel = new FuncDataTemplate<string>((label, _) =>
        new TextBlock { Text = label, MaxWidth = 340, TextWrapping = TextWrapping.Wrap, FontSize = 13 });

    private MenuItem Add(MenuItem parent, ShellCommand command, object? tag = null)
    {
        var item = new MenuItem { Tag = tag };
        if (tag != null) item.HeaderTemplate = CatalogLabel;
        Present(item, command);
        parent.Items.Add(item);
        return item;
    }

    private static MenuItem Group(MenuItem parent, string label)
    {
        var group = new MenuItem { Header = label };
        parent.Items.Add(group);
        return group;
    }

    private void Dispatch(string id) => Dispatch(_commands[id]);

    private async void Dispatch(ShellCommand command)
    {
        if (_closed) return;
        var unavailable = command.Unavailable?.Invoke();
        if (unavailable != null || command.Id != "Stop" && (_reviewOpen || _setupDialog != null))
        {
            // Keyboard users get the same blocker as the disabled MCA actions.
            if (unavailable != null && CanStartAction && command.Id is "Run" or "Continuous")
                _viewModel.StatusText = unavailable;
            RefreshCommands();
            return;
        }
        try
        {
            var task = command.Execute();
            // Check marks always describe the committed selection, even during a modal review.
            if (!task.IsCompleted) RefreshCommands();
            await task;
        }
        catch (Exception error)
        {
            _viewModel.StatusText = $"{command.Label} failed. {error.Message}";
        }
        finally { if (!_closed) RefreshCommands(); }
    }

    private void RefreshCommands()
    {
        foreach (var (item, command) in _presenters)
        {
            string? reason = command.Unavailable?.Invoke();
            string label = command.CurrentLabel?.Invoke() ?? command.Label;
            item.Header = reason == null ? label : $"{label} · {reason}";
            item.IsEnabled = reason == null;
            if (command.Selected != null) item.IsChecked = command.Selected();
        }
        RefreshViewMenu();
    }

    private ShellCommand SetupCommand(SetupSection section, string label)
    {
        var key = ExperimentSetupDialog.SectionShortcuts.Single(pair => pair.Value == section).Key;
        var command = new ShellCommand("Setup." + section, label, () => OpenExperimentSetupDialogAsync(section),
            () => Busy, new(key, KeyModifiers.Control));
        _setupKeys.Add(key, command);
        return command;
    }

    private void InitializeShell()
    {
        var setup = new ShellCommand("Setup", "Experiment Setup…", () => OpenExperimentSetupDialogAsync(_lastSetupSection),
            () => Busy, new(Key.OemComma, KeyModifiers.Control));
        _setupKeys.Add(Key.OemComma, setup);
        Present(SetupMenuItem, setup);
        SetupButton.Click += (_, _) => Dispatch(setup);
        Present(LoadSetupTemplateMenuItem, new("OpenSetup", "Open setup file… (.gsx.json)", OpenSetupFileAsync, () => Busy));
        Present(SaveSetupTemplateMenuItem, new("SaveSetup", "Save setup file as… (.gsx.json)", SaveSetupFileAsync));
        ToolTip.SetTip(SaveSetupTemplateMenuItem, "Choose the full committed setup or one section. Results and continuation are excluded.");
        Present(TemplatesMenuItem, new("Templates", "User Templates…",
            () => OpenSetupAtAsync(_lastSetupSection, SetupDestination.Templates), () => Busy));
        PopulateCatalogMenus();
        PopulateAcquisition();
        Add(PhysicsMenu, SetupCommand(SetupSection.Physics, "Physics settings…"));
        Add(PhysicsMenu, new("Decay", "Advanced decay handling…",
            () => OpenSetupAtAsync(SetupSection.Physics, SetupDestination.Decay), () => Busy));
        PhysicsMenu.Items.Add(new Separator());
        Add(PhysicsMenu, new("AppliedPhysics", "Applied physics for this spectrum…", ShowAppliedPhysicsAsync,
            () => _viewModel.HasSpectrum ? null : "needs a spectrum"));
        PopulateView();
        PopulateHelp();
        PopulateResultExports();
        InitializeMcaWorkspace();

        MainTabControl.SelectionChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.Source, MainTabControl)) return;
            AdaptWorkspace();
            RefreshCommands();
            if (MainTabControl.SelectedIndex == 3) RefreshLogs();
        };
        foreach (var menu in MainMenuBar.Items.OfType<MenuItem>())
            menu.SubmenuOpened += (_, _) => RefreshCommands();
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (_closed) return;
            if (e.PropertyName == nameof(MainViewModel.EventDetailsOpen))
            {
                AdaptWorkspace();
                if (!_viewModel.EventDetailsOpen && EventDetails.IsKeyboardFocusWithin)
                    EventDetailsButton.Focus();
            }
            if (e.PropertyName is nameof(MainViewModel.IsSimulationBusy) or nameof(MainViewModel.IsStopping) or nameof(MainViewModel.IsEngineInitializing)
                or nameof(MainViewModel.IsEngineWarmingUp) or nameof(MainViewModel.CumulativeAcquisitionText))
                RefreshStatus();
            if (_viewModel.IsSimulationBusy && e.PropertyName != nameof(MainViewModel.IsSimulationBusy)) return;
            // No catalog traversal for every playback frame, log line or progress notification.
            if (e.PropertyName is nameof(MainViewModel.CanEditParameters) or nameof(MainViewModel.CanClear)
                or nameof(MainViewModel.HasSpectrum) or nameof(MainViewModel.HasRois) or nameof(MainViewModel.HasExpectedLines)
                or nameof(MainViewModel.CanBeInWell) or nameof(MainViewModel.IsSimulationBusy)
                or nameof(MainViewModel.SelectedDetectorPresetId) or nameof(MainViewModel.IsAttenuationPlateSelected)
                or nameof(MainViewModel.RunButtonText))
                RefreshCommands();
        };
        RefreshCommands();
        RefreshStatus();
        ShellScroll.SizeChanged += (_, _) => AdaptWorkspace();
    }

    private void PopulateAcquisition()
    {
        Add(AcquisitionMenu, SetupCommand(SetupSection.Acquisition, "Acquisition & MCA settings…"));
        AcquisitionMenu.Items.Add(new Separator());
        var run = Add(AcquisitionMenu, new("Run", "Run MCA", () => McaActionAsync(ResultAction.Run),
            () => Busy ?? _viewModel.AcquisitionState.BlockedReason, new(Key.F5),
            CurrentLabel: () => _viewModel.IsSimulationBusy ? "Run MCA" : _viewModel.AcquisitionState.NextAction switch
            {
                AcquisitionAction.Resume => "Resume MCA",
                AcquisitionAction.Add => "Add to MCA",
                _ => "Run MCA"
            }));
        var continuous = Add(AcquisitionMenu, new("Continuous", "Continuous MCA", () => McaActionAsync(ResultAction.Continuous),
            () => Busy ?? _viewModel.ContinuousStartError, new(Key.F6), () => _viewModel.IsContinuousAcquiring));
        run.HeaderTemplate = continuous.HeaderTemplate = CatalogLabel;
        Add(AcquisitionMenu, new("Stop", "Stop", Do(_viewModel.StopSimulation),
            () => _viewModel.IsSimulationBusy ? null : "idle", new(Key.Escape)));
        _commands.Add("Trace", new("Trace", "Trace new", () => TraceAsync(append: false),
            () => Busy, new(Key.F5)));
        _commands.Add("Append", new("Append", "Append", () => TraceAsync(append: true), () => Busy));
        AcquisitionMenu.Items.Add(new Separator());
        Add(AcquisitionMenu, new("ClearSpectrum", "Clear spectrum…", () => McaActionAsync(ResultAction.ClearSpectrum),
            () => Busy ?? (_viewModel.CanClear ? null : "nothing to clear")));
        var peaks = Group(AcquisitionMenu, "Peak tools");
        var flyout = (MenuFlyout)PeakToolsButton.Flyout!;
        // The analysis pane can be hosted separately. Read availability from its current binding context.
        MainViewModel AnalysisModel() => PeakToolsButton.DataContext as MainViewModel ?? _viewModel;
        flyout.Opening += (_, _) => RefreshCommands();
        void Peak(ShellCommand command, string? explanation = null)
        {
            var entry = Add(peaks, command);
            var item = new MenuItem();
            Present(item, command);
            if (explanation != null)
            {
                item.HeaderTemplate = entry.HeaderTemplate = new FuncDataTemplate<string>((label, _) =>
                    new StackPanel
                    {
                        MaxWidth = 320, Spacing = 4,
                        Children =
                        {
                            new TextBlock { Text = label, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                            new TextBlock { Text = explanation, TextWrapping = TextWrapping.Wrap, FontSize = 12 }
                        }
                    });
            }
            flyout.Items.Add(item);
        }
        Peak(new("Analyze", "Analyze expected lines", Do(() => ShowAnalysis(() => AnalysisModel().SeedRoisFromExpectedLines())),
            () => Busy ?? (AnalysisModel().HasExpectedLines ? null : "no expected lines")),
            "Rebuild automatic windows from source energies. Keeps all manual bounds and replaces other windows.");
        Peak(new("FindPeaks", "Find peaks in spectrum", Do(() => ShowAnalysis(() => AnalysisModel().AutoFindPeaks())),
            () => Busy ?? (AnalysisModel().HasSpectrum ? null : "needs a spectrum")),
            "Search broadened counts for additional peaks. Keeps existing windows and manual bounds.");
        peaks.Items.Add(new Separator());
        flyout.Items.Add(new Separator());
        Peak(new("ClearRois", "Clear ROIs…", () => McaActionAsync(ResultAction.ClearRois),
            () => Busy ?? (AnalysisModel().HasRois ? null : "no ROIs")));
    }

    private Task TraceAsync(bool append)
    {
        if (!CanStartAction) return Task.CompletedTask;
        if (!MainViewModel.TryParseHistoryCount(HistoriesToTraceInputBox.Text, out _))
        {
            _viewModel.StatusText = "Enter a history count from 1 to 100,000 to trace events.";
            HistoriesToTraceInputBox.Focus();
            return Task.CompletedTask;
        }
        return append ? _viewModel.RunTrajectorySimulationAsync(append: true)
            : ExecuteResultActionAsync(ResultAction.Trace);
    }

    private Task McaActionAsync(ResultAction action)
    {
        MainTabControl.SelectedIndex = 0;
        return ExecuteResultActionAsync(action);
    }

    private void ShowAnalysis(Action analyze)
    {
        MainTabControl.SelectedIndex = 0;
        RestoreBottomPane();
        McaBottomTabControl.SelectedIndex = 0;
        var selection = _viewModel.SelectedRoi;
        analyze();
        if (selection != null && _viewModel.Rois.Contains(selection))
            _viewModel.SelectedRoi = selection;
    }

    private void RefreshStatus()
    {
        EngineState.Text = _viewModel.IsStopping ? "Stopping" : _viewModel.IsEngineInitializing ? "Initializing" : _viewModel.IsEngineWarmingUp ? "Warming up" :
            _viewModel.IsTracingTrajectories ? "Tracing" : _viewModel.IsContinuousAcquiring ? "Streaming" :
            _viewModel.IsRunning ? "Acquiring" : "Idle";
        var spectrum = _viewModel.CurrentSpectrum;
        string total = _viewModel.IsContinuousAcquiring ? "histories shown" : "committed histories";
        CommittedTotals.Text = $"{spectrum?.TotalSimulatedHistories ?? 0:N0} {total}   ·   {spectrum?.LiveTimeSeconds ?? 0:G6} s live";
    }
}
