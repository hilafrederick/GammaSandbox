using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GammaSandbox.Services;
using GammaSandbox.Views;

namespace GammaSandbox;

public partial class MainWindow
{
    private readonly AvaloniaList<WorkerLogRecord> _logRows = new();
    private WorkerLogRecord[]? _pausedLogs;
    private long _shownOperation, _unread, _clearWatermark;
    private long? _logBatchStarted;
    private int _newRows;
    private bool _wrapLogs = true, _changingRows, _followQueued, _savingLogs;
    private WorkerLogBuffer Logs => _viewModel.WorkerLog;

    private void InitializeLogs()
    {
        LogRows.ItemsSource = _logRows;
        LogSource.ItemsSource = new object[] { "All sources" }.Concat(Enum.GetValues<WorkerLogSource>().Cast<object>()).ToArray();
        LogSeverity.ItemsSource = new object[] { "All severities" }.Concat(Enum.GetValues<WorkerLogSeverity>().Cast<object>()).ToArray();
        LogSource.SelectedIndex = LogSeverity.SelectedIndex = 0;
        foreach (var filter in new[] { LogScope, LogSource, LogSeverity })
            filter.SelectionChanged += (_, _) => RefreshLogs();
        LogSearch.TextChanging += (_, _) => RefreshLogs();
        LogPrevious.Click += (_, _) => FindLog(-1);
        LogNext.Click += (_, _) => FindLog(1);
        LogWrap.Click += (_, _) => Dispatch("Wrap");
        LogFollow.Click += (_, _) => Dispatch("Follow");
        LogUnread.Click += (_, _) => Dispatch("Follow");
        LogRows.SelectionChanged += (_, _) =>
        {
            if (_changingRows) return;
            if (LogRows.SelectedItem != null) SetLogFollow(false);
            ShowLogSelection();
        };
        LogRows.SizeChanged += (_, _) => FollowOutput();
        LogRows.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (e.Delta.Y > 0 && LogRows.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault()?.Offset.Y > 0)
                SetLogFollow(false);
        }, RoutingStrategies.Tunnel);
        LogRows.AddHandler(ScrollViewer.ScrollChangedEvent, (_, e) =>
        {
            if (e.OffsetDelta.X != 0 && e.Source is ScrollViewer viewer)
                LogHeader.RenderTransform = new TranslateTransform(-viewer.Offset.X, 0);
            // Thumb dragging, touch scrolling and keyboard paging. Ignore layout corrections.
            if (e.OffsetDelta.Y < -1 && e.ExtentDelta.Y == 0 && e.ViewportDelta.Y == 0)
                SetLogFollow(false);
        });
        LogRows.KeyDown += (_, e) =>
        {
            if (e.Key == Key.C && e.KeyModifiers == KeyModifiers.Control && LogRows.SelectedItem != null)
            {
                e.Handled = true;
                _ = CopyLogAsync();
            }
        };
        LogTextBox.PropertyChanged += (_, e) =>
        {
            if (!_changingRows && (e.Property == TextBox.SelectionStartProperty || e.Property == TextBox.SelectionEndProperty)
                && LogTextBox.SelectionStart != LogTextBox.SelectionEnd)
                SetLogFollow(false);
        };
        LogCopy.Click += async (_, _) => await CopyLogAsync();
        LogSave.Click += async (_, _) => await SaveLogsAsync();
        CancelLogClear.Click += (_, _) => { LogClearPanel.IsVisible = false; ClearLogButton.Focus(); };
        ConfirmLogClear.Click += (_, _) =>
        {
            if (!LogClearPanel.IsVisible) return;
            LogClearPanel.IsVisible = false;
            _pausedLogs = null;
            _unread = 0;
            Logs.ClearThrough(_clearWatermark);
            LogSearch.Focus();
        };
        Logs.Changed += OnLogsChanged;
        Closed += (_, _) => Logs.Changed -= OnLogsChanged;
        RefreshLogs();
    }

    private void SetLogWrap(bool wrap)
    {
        _wrapLogs = wrap;
        LogWrap.IsChecked = wrap;
        LogRows.Classes.Set("wrap", wrap);
        LogTextBox.TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        foreach (var control in new Control[] { LogRows, LogTextBox })
            ScrollViewer.SetHorizontalScrollBarVisibility(control, wrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);
        FollowOutput();
    }

    private void SetLogFollow(bool follow)
    {
        if (follow == (_pausedLogs == null)) return;
        _unread = 0;
        if (follow)
        {
            _pausedLogs = null;
            RefreshLogs();
        }
        else
        {
            // At most one bounded, immutable view. Even eviction cannot change the line being copied.
            _pausedLogs = Logs.Records.ToArray();
            UpdateLogStatus();
        }
    }

    private bool MatchesLog(WorkerLogRecord row) =>
        (LogScope.SelectedIndex == 0 || row.OperationId == _shownOperation) &&
        (LogSource.SelectedItem is not WorkerLogSource source || row.Source == source) &&
        (LogSeverity.SelectedItem is not WorkerLogSeverity severity || row.Severity == severity) &&
        (string.IsNullOrEmpty(LogSearch.Text) || row.Text.Contains(LogSearch.Text, StringComparison.OrdinalIgnoreCase));

    private void RefreshLogs()
    {
        _logBatchStarted = null;
        _newRows = 0;
        if (_pausedLogs == null) _shownOperation = Logs.CurrentOperation;
        var selected = LogRows.SelectedItem as WorkerLogRecord;
        _changingRows = true;
        try
        {
            _logRows.Clear();
            _logRows.AddRange((_pausedLogs ?? Logs.Records).Where(MatchesLog));
            if (selected != null && _logRows.Contains(selected)) LogRows.SelectedItem = selected;
            ShowLogSelection();
        }
        finally { _changingRows = false; }
        FollowOutput();
    }

    private void OnLogsChanged(int added)
    {
        if (_pausedLogs != null) _unread += added;
        if (_closed || MainTabControl.SelectedIndex != 3) return;
        // Several 200-line drains can arrive within a single frame. Avoid remeasuring
        // and scrolling the virtualized list for every intermediate position.
        _newRows = Math.Min(Logs.RollingCount, _newRows + added);
        _logBatchStarted ??= Environment.TickCount64;
        if (added > 0 && Logs.PendingCount > 0 && Environment.TickCount64 - _logBatchStarted.Value < 32) return;
        _logBatchStarted = null;
        if (_pausedLogs == null)
        {
            if (_shownOperation != Logs.CurrentOperation || added == 0)
            {
                RefreshLogs();
                return;
            }
            // Remove only the expired range after any pinned startup diagnostics.
            int start = 0, expired = 0;
            while (start < _logRows.Count && _logRows[start].Sequence <= Logs.LastStartupSequence) start++;
            while (start + expired < _logRows.Count && _logRows[start + expired].Sequence < Logs.FirstRollingSequence)
                expired++;
            if (expired != 0) _logRows.RemoveRange(start, expired);
            var records = Logs.Records;
            _logRows.AddRange(records.Skip(records.Count - _newRows).Where(MatchesLog));
            FollowOutput();
        }
        _newRows = 0;
        UpdateLogStatus();
    }

    private void UpdateLogStatus()
    {
        bool follow = _pausedLogs == null;
        LogFollow.IsChecked = follow;
        LogUnread.IsVisible = !follow;
        LogUnread.Content = _unread == 0 ? "Resume" : $"{_unread:N0} new {(_unread == 1 ? "line" : "lines")}";
        LogEmpty.IsVisible = _logRows.Count == 0;
        LogEmpty.Text = (_pausedLogs ?? Logs.Records).Count == 0
            ? "No worker messages yet." : "No matches. Check the filters or search text.";
        LogSave.IsEnabled = !_savingLogs && _logRows.Count > 0;
        LogNext.IsEnabled = LogPrevious.IsEnabled = _logRows.Count > 0 && !string.IsNullOrEmpty(LogSearch.Text);
        ClearLogButton.IsEnabled = Logs.Records.Count > 0 || Logs.Omitted > 0 || Logs.PendingCount > 0;
        string position = LogRows.SelectedIndex < 0 ? "" : $"{LogRows.SelectedIndex + 1:N0} of ";
        long dropped = Logs.Omitted;
        string omitted = dropped > 0 ? $"  ·  {dropped:N0} omitted in session" : "";
        LogCount.Text = $"{(follow ? "Live" : "View paused")}  ·  {position}{_logRows.Count:N0} shown{omitted}";
    }

    private void FollowOutput()
    {
        if (_pausedLogs != null || _followQueued || MainTabControl.SelectedIndex != 3) return;
        _followQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _followQueued = false;
            if (_closed || _pausedLogs != null || MainTabControl.SelectedIndex != 3 || _logRows.Count == 0) return;
            LogRows.ScrollIntoView(_logRows.Count - 1);
        }, DispatcherPriority.Background);
    }

    private void ShowLogSelection()
    {
        var selected = LogRows.SelectedItem as WorkerLogRecord;
        LogDetail.IsVisible = LogCopy.IsEnabled = selected != null;
        LogSequence.Text = selected == null ? "" : $"Line {selected.Sequence:N0}";
        LogTextBox.Text = selected?.Text;
        UpdateLogStatus();
    }

    private void OnLogSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_viewModel.IsSimulationBusy && !string.IsNullOrEmpty(LogSearch.Text))
        {
            LogSearch.Clear();
            e.Handled = true;
        }
        if (e.Key != Key.Enter || string.IsNullOrEmpty(LogSearch.Text)) return;
        e.Handled = true;
        FindLog(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
    }

    private void FindLog(int direction)
    {
        if (_logRows.Count == 0 || string.IsNullOrEmpty(LogSearch.Text)) return;
        SetLogFollow(false);
        int index = LogRows.SelectedIndex;
        if (index == -1 && direction < 0) index = 0;
        LogRows.SelectedIndex = (index + direction + _logRows.Count) % _logRows.Count;
        LogRows.ScrollIntoView(LogRows.SelectedIndex);
        int offset = _logRows[LogRows.SelectedIndex].Text.IndexOf(LogSearch.Text, StringComparison.OrdinalIgnoreCase);
        if (offset < 0) return;
        LogTextBox.SelectionStart = offset;
        LogTextBox.SelectionEnd = offset + LogSearch.Text.Length;
    }

    private async Task CopyLogAsync()
    {
        if (LogRows.SelectedItem is not WorkerLogRecord row) return;
        string text = string.IsNullOrEmpty(LogTextBox.SelectedText) ? row.Text : LogTextBox.SelectedText;
        try
        {
            await CopySummaryAsync(text);
            _viewModel.StatusText = "Worker log selection copied.";
        }
        catch (Exception ex) { _viewModel.StatusText = $"Could not copy the log selection. {ex.Message}"; }
    }

    private async Task SaveLogsAsync()
    {
        if (_savingLogs || _logRows.Count == 0) return;
        _savingLogs = true;
        LogSave.IsEnabled = false;
        try
        {
            var rows = _logRows.ToArray();
            long omitted = Logs.Omitted;
            using var file = await PickResultFileAsync(this, new FilePickerSaveOptions
            {
                Title = "Save filtered worker log (may include paths and configuration)",
                DefaultExtension = "txt",
                SuggestedFileName = $"worker_log_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
            });
            if (file == null) return;
            string text = await Task.Run(() => $"# {omitted} records omitted in session\n" +
                "Sequence\tReceived (UTC)\tOperation\tSource\tSeverity\tMessage\n" +
                string.Join('\n', rows.Select(row => row.ExportLine)) + "\n");
            await TemplatePromptDialogs.WriteStorageFileUtf8Async(file, text);
            _viewModel.StatusText = $"Saved {rows.Length:N0} log lines to {file.Name}.";
        }
        catch (Exception ex) { _viewModel.StatusText = $"Could not save the worker log. {ex.Message}"; }
        finally
        {
            _savingLogs = false;
            UpdateLogStatus();
        }
    }

    private void OnClearLogClicked(object? sender, RoutedEventArgs e)
    {
        if (LogClearPanel.IsVisible) return;
        _clearWatermark = Logs.LastSequence;
        if (_clearWatermark == 0) return;
        LogClearPrompt.Text = $"Clear all session lines through #{_clearWatermark:N0}, including hidden lines? " +
            "Newer lines, saved reports and results stay intact.";
        LogClearPanel.IsVisible = true;
        CancelLogClear.Focus();
    }
}
