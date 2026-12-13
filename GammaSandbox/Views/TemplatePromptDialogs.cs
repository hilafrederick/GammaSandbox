using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

internal sealed record TemplateMetadataPromptResult(
    string Name, string Description, SetupTemplateScope Scope, string Author, IReadOnlyList<string> Tags);

/// <summary>
/// Shared modal prompts, file-picker definitions, and interactive conflict-resolution workflows for setup templates.
/// </summary>
internal static class TemplatePromptDialogs
{
    internal sealed record ScopeOption(SetupTemplateScope Scope, string Label)
    {
        public override string ToString() => Label;
    }

    internal static readonly ScopeOption[] AllScopeOptions =
    {
        new(SetupTemplateScope.FullSetup, "Full Setup (All Sections)"),
        new(SetupTemplateScope.Source, "Source"),
        new(SetupTemplateScope.Detector, "Detector"),
        new(SetupTemplateScope.Environment, "Environment"),
        new(SetupTemplateScope.Acquisition, "Acquisition"),
        new(SetupTemplateScope.Physics, "Physics"),
        new(SetupTemplateScope.Materials, "Custom Materials")
    };

    public static FilePickerFileType SetupTemplateFileType { get; } =
        new("GammaSandbox Setup Templates (*.gsx.json, *.json)")
        {
            Patterns = new[] { "*.gsx.json", "*.json" }
        };

    public static string FormatScopeLabel(SetupTemplateScope scope) => scope switch
    {
        SetupTemplateScope.FullSetup => "Full Setup",
        SetupTemplateScope.Source => "Source",
        SetupTemplateScope.Detector => "Detector",
        SetupTemplateScope.Environment => "Environment",
        SetupTemplateScope.Acquisition => "Acquisition",
        SetupTemplateScope.Physics => "Physics",
        SetupTemplateScope.Materials => "Materials",
        _ => scope.ToString()
    };

    public static FilePickerSaveOptions BuildSaveTemplatePickerOptions(string title, string suggestedBaseName) => new()
    {
        Title = title,
        DefaultExtension = "gsx.json",
        SuggestedFileName = EnsureTemplateFileName(suggestedBaseName),
        FileTypeChoices = new[]
        {
            SetupTemplateFileType,
            FilePickerFileTypes.All
        }
    };

    public static FilePickerOpenOptions BuildOpenTemplatePickerOptions(string title) => new()
    {
        Title = title,
        AllowMultiple = false,
        FileTypeFilter = new[]
        {
            SetupTemplateFileType,
            FilePickerFileTypes.All
        }
    };

    public static string EnsureTemplateFileName(string? name)
    {
        string raw = string.IsNullOrWhiteSpace(name) ? "setup_template" : name.Trim();
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(raw.Length);
        bool prevSeparator = false;
        foreach (char ch in raw)
        {
            if (invalid.Contains(ch) || char.IsWhiteSpace(ch))
            {
                if (!prevSeparator)
                {
                    sb.Append('_');
                    prevSeparator = true;
                }
            }
            else
            {
                sb.Append(ch);
                prevSeparator = false;
            }
        }

        string cleaned = sb.ToString().Trim('_', '.');
        if (string.IsNullOrWhiteSpace(cleaned))
            cleaned = "setup_template";

        if (cleaned.EndsWith(".gsx.json", StringComparison.OrdinalIgnoreCase) ||
            cleaned.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return cleaned;
        }

        return cleaned + ".gsx.json";
    }

    public static async Task WriteStorageFileUtf8Async(IStorageFile file, string content)
    {
        await using var stream = await file.OpenWriteAsync();
        stream.SetLength(0);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        await writer.WriteAsync(content);
    }

    public static async Task<string> ReadStorageFileUtf8Async(IStorageFile file)
    {
        await using var stream = await file.OpenReadAsync();
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync();
    }

    public static void RegisterTemplateDropTarget(
        Window owner,
        Func<bool> canEdit,
        Func<IStorageFile, Task> openFile)
    {
        DragDrop.SetAllowDrop(owner, true);
        owner.AddHandler(DragDrop.DragEnterEvent, UpdateEffects, RoutingStrategies.Bubble, handledEventsToo: true);
        owner.AddHandler(DragDrop.DragOverEvent, UpdateEffects, RoutingStrategies.Bubble, handledEventsToo: true);
        owner.AddHandler(DragDrop.DropEvent, OnDrop, RoutingStrategies.Bubble, handledEventsToo: true);

        void UpdateEffects(object? sender, DragEventArgs e)
        {
            var items = e.DataTransfer.TryGetFiles();
            if (items == null) return;
            e.Handled = true;
            e.DragEffects = canEdit() && items is [IStorageFile]
                ? e.DragEffects & DragDropEffects.Copy
                : DragDropEffects.None;
        }

        async void OnDrop(object? sender, DragEventArgs e)
        {
            var items = e.DataTransfer.TryGetFiles();
            if (items == null) return;
            e.Handled = true;
            if (!canEdit() || items is not [IStorageFile file])
            {
                e.DragEffects = DragDropEffects.None;
                return;
            }

            e.DragEffects &= DragDropEffects.Copy;
            if (e.DragEffects == DragDropEffects.Copy)
                await openFile(file);
        }
    }

    public static string GetTemplateFileLabel(IStorageFile file) => file.TryGetLocalPath() ?? file.Name;

    public static async Task OpenTemplateFileInteractivelyAsync(
        Window owner,
        SetupTemplateService service,
        string fileName,
        Func<Task<string>> readFile,
        Func<SetupTemplateDocument, Func<Task<bool>>, Task> applyTemplate,
        bool sharedOnly = false,
        SetupTemplateScope? expectedScope = null)
    {
        try
        {
            string json = await readFile();
            var document = sharedOnly
                ? service.DeserializeSharedFile(json, fileName)
                : service.Deserialize(json, allowLegacyDetectorJson: expectedScope is null or SetupTemplateScope.Detector);
            if (expectedScope is { } scope && document.Scope != scope)
            {
                throw new InvalidDataException(
                    $"Expected a {FormatScopeLabel(scope)} template. \"{document.Name}\" has scope {FormatScopeLabel(document.Scope)}. " +
                    "Choose its scope in Open file into draft, or use File > Open setup file… to open it.");
            }

            await applyTemplate(document, async () => string.Equals(json, await readFile(), StringComparison.Ordinal));
        }
        catch (Exception ex)
        {
            await ShowMessageDialogAsync(
                owner, "Open Setup Template Failed", $"Could not open \"{fileName}\"", ex.Message, isError: true);
        }
    }

    internal static async Task<SetupTemplateScope?> ChooseFileScopeAsync(Window owner, SetupTemplateScope current)
    {
        var dialog = new Window
        {
            Title = "Open file into draft", Width = 400, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false, ShowInTaskbar = false
        };
        var scope = new ComboBox
        {
            ItemsSource = AllScopeOptions, SelectedItem = AllScopeOptions.Single(o => o.Scope == current),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(scope, "Expected file scope");
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var open = new Button { Content = "Choose file…", IsDefault = true };
        cancel.Click += (_, _) => dialog.Close();
        open.Click += (_, _) => dialog.Close(((ScopeOption)scope.SelectedItem!).Scope);
        dialog.Content = DialogSurface(new StackPanel
        {
            Margin = new Thickness(16), Spacing = 12,
            Children =
            {
                new TextBlock { Text = "Expected file scope", FontWeight = FontWeight.SemiBold },
                scope,
                new TextBlock
                {
                    Text = "Choose Detector for legacy JSON. Review the file before using it in the draft.",
                    TextWrapping = TextWrapping.Wrap, FontSize = 13
                },
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8, Children = { cancel, open } }
            }
        });
        return await dialog.ShowDialog<SetupTemplateScope?>(owner);
    }

    public static Task<TemplateMetadataPromptResult?> ShowSaveTemplateMetadataDialogAsync(
        Window owner,
        SetupTemplateScope defaultScope,
        bool allowScopeSelection,
        string title = "Save Setup Template",
        string? initialName = null,
        string? initialDescription = null)
        => ShowMetadataEditorDialogAsync(
            owner,
            title: title,
            header: title,
            confirmButtonText: "Save",
            defaultScope: defaultScope,
            allowScopeSelection: allowScopeSelection,
            initialName: initialName ?? string.Empty,
            initialDescription: initialDescription ?? string.Empty,
            initialAuthor: string.Empty,
            initialTags: Array.Empty<string>());

    public static Task<TemplateMetadataPromptResult?> ShowRenameTemplateDialogAsync(
        Window owner,
        SetupTemplateSummary existing)
        => ShowMetadataEditorDialogAsync(
            owner,
            title: "Rename User Template",
            header: $"Rename \"{existing.Name}\" ({FormatScopeLabel(existing.Scope)})",
            confirmButtonText: "Rename",
            defaultScope: existing.Scope,
            allowScopeSelection: false,
            initialName: existing.Name,
            initialDescription: existing.Description,
            initialAuthor: existing.Author,
            initialTags: existing.Tags);

    private static Border DialogSurface(Control content)
    {
        var surface = new Border { Child = content };
        App.BindDynamicResource(surface, Border.BackgroundProperty, "AppDialogBackground");
        return surface;
    }

    private static async Task<TemplateMetadataPromptResult?> ShowMetadataEditorDialogAsync(
        Window owner,
        string title,
        string header,
        string confirmButtonText,
        SetupTemplateScope defaultScope,
        bool allowScopeSelection,
        string initialName,
        string initialDescription,
        string initialAuthor,
        IReadOnlyList<string> initialTags)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };

        var nameBox = new TextBox
        {
            Text = initialName,
            Watermark = "Enter template name (required)..."
        };

        var descriptionBox = new TextBox
        {
            Text = initialDescription,
            Watermark = "Optional description or experiment notes...",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 76
        };

        var authorBox = new TextBox { Text = initialAuthor };
        var tagsBox = new TextBox { Text = string.Join(", ", initialTags) };

        var scopeCombo = new ComboBox
        {
            ItemsSource = AllScopeOptions,
            SelectedItem = AllScopeOptions.FirstOrDefault(o => o.Scope == defaultScope) ?? AllScopeOptions[0],
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsEnabled = allowScopeSelection
        };

        var errorText = new TextBlock
        {
            FontSize = 12,
            Margin = new Thickness(18, 0, 18, 10),
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false
        };
        AutomationProperties.SetName(nameBox, "Template name (required)");
        AutomationProperties.SetName(descriptionBox, "Description");
        AutomationProperties.SetName(authorBox, "Author");
        AutomationProperties.SetName(tagsBox, "Tags, separated by commas");
        AutomationProperties.SetName(scopeCombo, "Template scope");
        App.BindDynamicResource(errorText, TextBlock.ForegroundProperty, "AppDangerTextBrush");
        nameBox.TextChanged += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(nameBox.Text)) errorText.IsVisible = false;
        };

        TemplateMetadataPromptResult? outcome = null;

        void TryConfirm()
        {
            string trimmedName = nameBox.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(trimmedName))
            {
                errorText.Text = "Please enter a non-empty template name.";
                errorText.IsVisible = true;
                nameBox.Focus();
                return;
            }

            var selectedScope = allowScopeSelection && scopeCombo.SelectedItem is ScopeOption opt
                ? opt.Scope
                : defaultScope;
            string trimmedDesc = descriptionBox.Text?.Trim() ?? string.Empty;
            string author = authorBox.Text?.Trim() ?? string.Empty;
            var tags = (tagsBox.Text ?? string.Empty)
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            outcome = new TemplateMetadataPromptResult(trimmedName, trimmedDesc, selectedScope, author, tags);
            dialog.Close();
        }

        var confirmBtn = new Button
        {
            Content = confirmButtonText,
            Padding = new Thickness(16, 6),
            IsDefault = true
        };
        confirmBtn.Classes.Add("accent");
        confirmBtn.Click += (_, _) => TryConfirm();

        var cancelBtn = new Button
        {
            Content = "Cancel",
            Padding = new Thickness(14, 6),
            IsCancel = true
        };
        cancelBtn.Click += (_, _) => dialog.Close();

        nameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                TryConfirm();
                e.Handled = true;
            }
        };

        var formStack = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = header,
                    TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis,
                    FontSize = 14.5,
                    FontWeight = FontWeight.Bold
                },
                new TextBlock { Text = "Template Name *", FontSize = 12, FontWeight = FontWeight.SemiBold },
                nameBox,
                new TextBlock { Text = "Description (optional)", FontSize = 12, FontWeight = FontWeight.SemiBold },
                descriptionBox,
                new TextBlock { Text = "Author (optional)", FontSize = 12, FontWeight = FontWeight.SemiBold },
                authorBox,
                new TextBlock { Text = "Tags (optional, comma-separated)", FontSize = 12, FontWeight = FontWeight.SemiBold },
                tagsBox
            }
        };

        if (allowScopeSelection)
        {
            formStack.Children.Add(new TextBlock { Text = "Template Scope", FontSize = 12, FontWeight = FontWeight.SemiBold });
            formStack.Children.Add(scopeCombo);
        }
        else
        {
            formStack.Children.Add(new TextBlock
            {
                Text = $"Scope: {FormatScopeLabel(defaultScope)}",
                FontSize = 11.5,
                Opacity = 0.75
            });
        }

        if (owner is not MainWindow)
            formStack.Children.Add(new TextBlock
            {
                Text = "This writes to disk. Cancelling Setup keeps your file changes.",
                FontSize = 12, TextWrapping = TextWrapping.Wrap
            });
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(18, 0, 18, 18),
            Children = { cancelBtn, confirmBtn }
        };

        // Keep the decision visible even when the metadata form needs to scroll.
        DockPanel.SetDock(actions, Dock.Bottom);
        DockPanel.SetDock(errorText, Dock.Bottom);
        dialog.Content = DialogSurface(new DockPanel
        {
            Children = { actions, errorText, new ScrollViewer { Content = formStack } }
        });
        WindowSettingsService.TrackWorkingArea(dialog);
        dialog.Opened += (_, _) =>
        {
            nameBox.Focus();
            nameBox.SelectAll();
        };

        await dialog.ShowDialog(owner);
        return outcome;
    }

    public static async Task<bool> ShowConfirmDeleteDialogAsync(Window owner, SetupTemplateSummary template)
    {
        var dialog = new Window
        {
            Title = "Delete User Template",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };

        bool confirmed = false;
        WindowSettingsService.TrackWorkingArea(dialog);

        var deleteBtn = new Button
        {
            Content = "Delete",
            Padding = new Thickness(14, 6)
        };
        deleteBtn.Click += (_, _) =>
        {
            confirmed = true;
            dialog.Close();
        };

        var cancelBtn = new Button
        {
            Content = "Cancel",
            Padding = new Thickness(14, 6),
            IsCancel = true,
            IsDefault = true
        };
        cancelBtn.Click += (_, _) => dialog.Close();

        var deletePrompt = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 12,
            Children =
            {
                new TextBlock
                {
                    Text = $"Delete \"{template.Name}\"?",
                    FontSize = 14.5,
                    FontWeight = FontWeight.Bold,
                    TextWrapping = TextWrapping.Wrap
                },
                new TextBlock
                {
                    Text = $"Scope: {FormatScopeLabel(template.Scope)}\nThis permanently deletes the following file, even if you cancel Setup.\n{template.FilePath}",
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 17
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { cancelBtn, deleteBtn }
                }
            }
        };
        dialog.Content = DialogSurface(new ScrollViewer { Content = deletePrompt });

        await dialog.ShowDialog(owner);
        return confirmed;
    }

    public static async Task<MaterialConflictResolution?> ShowMaterialConflictDialogAsync(
        Window owner,
        SetupTemplateDocument template,
        MaterialConflictAnalysis analysis)
    {
        var dialog = new Window
        {
            Title = "Resolve Custom Material Conflicts",
            RequestedThemeVariant = owner.ActualThemeVariant,
            Width = 600,
            Height = 440,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = true,
            MinWidth = 480,
            MinHeight = 320
        };

        WindowSettingsService.TrackWorkingArea(dialog);
        MaterialConflictResolution? choice = null;

        var detailsBuilder = new StringBuilder();
        foreach (var conflict in analysis.Conflicts)
        {
            detailsBuilder.AppendLine($"• Material ID \"{conflict.MaterialId}\":");
            detailsBuilder.AppendLine($"  Workspace: {conflict.ExistingMaterial.Name} ({conflict.ExistingMaterial.DensityGcm3:G4} g/cm³)");
            detailsBuilder.AppendLine($"  Template:  {conflict.IncomingMaterial.Name} ({conflict.IncomingMaterial.DensityGcm3:G4} g/cm³)");
            if (conflict.Differences.Count > 0)
                detailsBuilder.AppendLine($"  Changes:   {string.Join("; ", conflict.Differences)}");
            detailsBuilder.AppendLine();
        }

        if (analysis.NewMaterials.Count > 0)
            detailsBuilder.AppendLine($"Additional new custom materials from template: {analysis.NewMaterials.Count}");

        Button MakeChoiceButton(string label, MaterialConflictResolution? resolution, bool isAccent = false)
        {
            var btn = new Button
            {
                Content = label,
                Padding = new Thickness(12, 6),
                IsCancel = resolution == null
            };
            if (isAccent) btn.Classes.Add("accent");
            btn.Click += (_, _) =>
            {
                choice = resolution;
                dialog.Close();
            };
            return btn;
        }

        var grid = new Grid
        {
            Margin = new Thickness(18),
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto"),
            RowSpacing = 10
        };

        var headerBlock = new TextBlock
        {
            Text = $"{FormatScopeLabel(template.Scope)}  ·  {analysis.Conflicts.Count} material conflict(s) in “{template.Name}”",
            MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = 15,
            FontWeight = FontWeight.Bold,
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetRow(headerBlock, 0);

        var summaryBlock = new TextBlock
        {
            Text = "The template defines custom materials with the same ID as existing materials in your configuration, but with different properties.",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetRow(summaryBlock, 1);

        var detailsViewer = new ScrollViewer
        {
            Content = new TextBlock
            {
                Text = detailsBuilder.ToString().TrimEnd(),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 16.5
            }
        };
        var detailsBorder = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10),
            Child = detailsViewer
        };
        App.BindDynamicResource(detailsBorder, Border.BorderBrushProperty, "CardBorderBrush");
        Grid.SetRow(detailsBorder, 2);

        var legendBlock = new TextBlock
        {
            Text = "Keep Existing uses local definitions. Overwrite replaces them. Import Copy creates new IDs and updates the incoming references. Review the result before applying.",
            FontSize = 11,
            Opacity = 0.8,
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetRow(legendBlock, 3);

        var buttonBar = new WrapPanel
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            Orientation = Orientation.Horizontal,
            Children =
            {
                MakeChoiceButton("Keep Existing", MaterialConflictResolution.KeepExisting),
                MakeChoiceButton("Overwrite", MaterialConflictResolution.OverwriteExisting),
                MakeChoiceButton("Import Copy", MaterialConflictResolution.ImportAsCopy, isAccent: true),
                MakeChoiceButton("Cancel", null)
            }
        };
        foreach (Control child in buttonBar.Children)
            child.Margin = new Thickness(6, 4, 0, 0);
        Grid.SetRow(buttonBar, 4);

        grid.Children.Add(headerBlock);
        grid.Children.Add(summaryBlock);
        grid.Children.Add(detailsBorder);
        grid.Children.Add(legendBlock);
        grid.Children.Add(buttonBar);

        dialog.Content = DialogSurface(grid);
        await dialog.ShowDialog(owner);
        return choice;
    }

    public static async Task ShowMessageDialogAsync(
        Window owner,
        string title,
        string header,
        string message,
        bool isError = false)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 500,
            SizeToContent = SizeToContent.Height,
            MaxHeight = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };

        WindowSettingsService.TrackWorkingArea(dialog);
        var okBtn = new Button
        {
            Content = "OK",
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(18, 6),
            IsDefault = true,
            IsCancel = true
        };
        okBtn.Click += (_, _) => dialog.Close();

        var grid = new Grid
        {
            Margin = new Thickness(18),
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            RowSpacing = 12
        };

        var headerBlock = new TextBlock
        {
            Text = header,
            MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = 14.5,
            FontWeight = FontWeight.Bold,
            TextWrapping = TextWrapping.Wrap
        };
        if (isError)
            App.BindDynamicResource(headerBlock, TextBlock.ForegroundProperty, "AppDangerTextBrush");
        Grid.SetRow(headerBlock, 0);

        var sv = new ScrollViewer
        {
            MaxHeight = 300,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                LineHeight = 17.5
            }
        };
        Grid.SetRow(sv, 1);

        Grid.SetRow(okBtn, 2);

        grid.Children.Add(headerBlock);
        grid.Children.Add(sv);
        grid.Children.Add(okBtn);

        dialog.Content = DialogSurface(grid);
        await dialog.ShowDialog(owner);
    }

    public static string SummarizeApplyStatus(SetupTemplateDocument template, SetupTemplateApplyResult result, bool isWorkingCopy)
    {
        string prefix = isWorkingCopy
            ? $"Applied {FormatScopeLabel(template.Scope)} template \"{template.Name}\" (review and click Save to commit)"
            : $"Loaded setup template \"{template.Name}\" ({FormatScopeLabel(template.Scope)})";

        return AppendApplyDetails(prefix, result);
    }

    internal static async Task<string?> ReportEnvironmentSelectionAsync(
        Window owner, string name, SetupTemplateApplyResult result, bool isWorkingCopy, bool isAccessory = false)
    {
        string option = isAccessory ? "experiment accessory" : "enclosure preset";
        if (!result.Succeeded)
        {
            await ShowMessageDialogAsync(owner, "Environment Selection Failed", $"Could not apply \"{name}\"",
                result.ErrorMessage ?? $"The {option} could not be applied to the current experiment setup.", isError: true);
            return null;
        }

        MainViewModel? targetVm = owner switch
        {
            MainWindow mainWindow => mainWindow.DataContext as MainViewModel,
            ExperimentSetupDialog setupDialog => setupDialog.WorkingViewModel,
            _ => null
        };
        if (targetVm?.GetGeometryWarningSummary() is { HasGeometryWarning: true } warning)
            return $"⚠ Geometry clash: {warning.SummaryMessage}";

        string status = $"Applied {option} \"{name}\"";
        if (isWorkingCopy) status += " (review and click Save to commit)";
        return AppendApplyDetails(status, result);
    }

    private static string AppendApplyDetails(string prefix, SetupTemplateApplyResult result)
    {
        if (result.AdjustedSourceStandoffMm is { } standoff)
            prefix += $" · Source standoff increased to {standoff:0.###} mm for clearance";

        if (result.RemappedMaterialIds.Count > 0)
            prefix += $" · {result.RemappedMaterialIds.Count} material(s) imported as copy";

        return prefix;
    }
}
