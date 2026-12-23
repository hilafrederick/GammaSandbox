using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using GammaSandbox.Services;
using GammaSandbox.Views;

namespace GammaSandbox;

public partial class MainWindow
{
    private void PopulateHelp()
    {
        Add(HelpMenu, new("Start", "Getting started", () => CreateDocumentationDialog().ShowDialog(this)));
        Add(HelpMenu, new("Controls", "Keyboard and mouse controls", () =>
            CreateInfoDialog("Controls", "Keyboard and mouse controls",
                "Experiment Setup\nCtrl+, reopens the last section. Ctrl+1 Source, Ctrl+2 Detector, Ctrl+3 Environment, " +
                "Ctrl+4 Acquisition & MCA, Ctrl+5 Materials & Media, Ctrl+6 Physics. Ctrl+F finds text in a searchable library or Worker Logs. " +
                "In Setup, use Ctrl+Tab or Ctrl+Shift+Tab to change sections and F6 to switch between the editor and preview. " +
                "Esc or closing the window checks for unsaved edits. Cancel discards the draft immediately.\n\n" +
                "Acquisition\nF5 runs, adds or resumes on MCA Spectrum. In 3D Events & Geometry it replaces tracks. " +
                "F6 toggles Continuous on MCA only. Esc dismisses a popup first, then stops an active job on any workspace.\n\n" +
                "MCA plot\nClick to position the cursor. With plot focus, A fits, L toggles log Y and +/− zoom horizontally. " +
                "Up makes peaks taller and Down makes them shorter. " +
                "Left/Right move one channel, or ten with Shift. Ctrl+S exports CSV, Ctrl+Shift+S JSON, Ctrl+P PNG. " +
                "Leave the editor or list before using these shortcuts.\n\n" +
                "Analysis\nWhen both series are visible, cursor counts use Broadened. Select peak lets you click a window or press Enter at the cursor. " +
                "Choose among overlapping candidates. Use the row menu to zoom and Enter on a row to inspect normalization and counting uncertainty. " +
                "Enter or Tab saves one boundary. Esc cancels that edit. View → MCA → Columns switches between Compact and Analysis.\n\n" +
                "3D inspection\nClick Trace new (F5) to record and display particle tracks. Append keeps existing events. Traces are independent of MCA histories. Choose an event, open Event details " +
                "and use the arrow keys in Tracks to highlight a path and inspect its steps. The Particles menu mirrors the clickable legend. " +
                "Reset filters restores all event types, particles and markers. View → 3D → Geometry style and Theme & colors switch between Lit, Scientific, Wireframe and Solid shaded. In Theme & colors, Lit and Scientific default to 30% surface fill opacity and Solid shaded defaults to 100%. Each style keeps its own setting. Reset restores the current style's default. Particle tracks start at 75% opacity unless you saved another value.\n\n" +
                "Geometry\nScroll to zoom in 2D Geometry Schematic and 3D Events & Geometry. Use the dock or View to reset the camera. " +
                "In 2D, drag to pan. Choose View → 2D → Parts and use the arrow keys to inspect a component. " +
                "Vector schematic and Compare with Geant4 mesh switch independently per host; Plane… selects Detector schematic or World section cuts. " +
                "Fit selected shows a central section of thin layers at true scale. Edit in Setup opens the relevant editor. " +
                "Layers changes the drawing only. Locate frames the affected part when known.\n\n" +
                "Renderer preferences\nOpen View → Appearance → Renderer preferences… to configure local app-wide 3D mode (Compatibility, Auto, GPU, Software 3D), " +
                "preferred graphics adapter and 2D default. Fresh profiles use Auto 3D and Vector 2D. Changes are never stored in experiment files. Restart applies 3D compositor changes. " +
                "For a session override, set GS_3D_BACKEND=classic|auto|angle|software, GS_3D_ADAPTER=<name>, GS_2D_BACKEND=classic|vector, " +
                "or disable a scene provider with GS_SCENE_PROVIDER_2D=0 / GS_SCENE_PROVIDER_3D=0.\n\n" +
                "Troubleshooting & recovery\nIf a prior GPU startup did not finish cleanly, GammaSandbox starts in Software 3D recovery mode while preserving your saved preference. " +
                "To restore Classic, use Load Compatibility defaults in Renderer preferences, save and restart. " +
                "If g4_geometry_export.exe is missing, Vector 2D falls back to a labeled local analytical preview without interrupting acquisition or saved experiments.\n\n" +
                "Worker Logs\nCtrl+F filters messages. Enter and Shift+Enter move between matching lines. " +
                "Select a line or scroll back to pause the view while the worker continues. Ctrl+C copies a line or selected text. " +
                "Follow latest returns to live output. Clear view leaves saved reports intact.")
                .ShowDialog(this)));
        Add(HelpMenu, new("Formats", "Template and file formats", () =>
            CreateInfoDialog("File formats", "Setups, templates and results",
                "Setup files (.gsx.json)\nFile saves the committed setup. Choose Full Setup or one section in the save dialog. " +
                "Opening or dropping a file on the main window reviews changes to the current experiment.\n\n" +
                "User Templates\nIn Experiment Setup, applying or dropping a file edits the draft. Save commits it. " +
                "Library writes and file exports take effect immediately and survive Cancel. " +
                "Detector files use the legacy detector JSON format through the Detector editor.\n\n" +
                "Results\nExport a spectrum as CSV or JSON, a plot as PNG, or ROI and expected-line reports as CSV. " +
                "Continuation stays in memory. Exports cannot restore checkpoints or recorded events.").ShowDialog(this)));
        HelpMenu.Items.Add(new Separator());
        var diagnostics = Group(HelpMenu, "Diagnostics");
        Add(diagnostics, _commands["Workspace.3"]);
        Add(diagnostics, new("RendererDiagnostics", "Renderer diagnostics…", OpenRendererPreferencesAsync));
        Add(diagnostics, new("Reports", "Open crash reports folder", OpenReportsAsync));
        Add(diagnostics, new("Build", "Copy build information", async () =>
        {
            await CopySummaryAsync(BuildInformation());
            _viewModel.StatusText = "Build information copied.";
        }));
        Add(HelpMenu, new("About", "About GammaSandbox", () =>
            CreateInfoDialog("About GammaSandbox", "GammaSandbox · Gamma-ray spectroscopy",
                BuildInformation() + "\n\nAvalonia desktop interface and ScottPlot scientific plotting.\n\n" +
                "This product includes software developed by Members of the Geant4 Collaboration (http://cern.ch/geant4).")
            .ShowDialog(this)));
    }

    private string BuildInformation()
    {
        var physics = _viewModel.CurrentSpectrum?.Metadata.Physics;
        string version = physics?.Effective.Geant4Version ?? "";
        string worker = _viewModel.AvailableWorkerName ?? "Unknown";
        string catalogs = PresetCatalogs.Diagnostics.Count == 0 ? "Loaded" :
            string.Join(", ", PresetCatalogs.Diagnostics.Select(d => Path.GetFileName(d.FilePath) + " (built-in fallback)"));
        return $"GammaSandbox {AppVersion.Informational}\n.NET {Environment.Version}\nWorker   {worker}\n" +
               $"Geant4 (displayed spectrum)   {(string.IsNullOrWhiteSpace(version) ? "Unknown" : version)}\n" +
               $"3D renderer   {EventDisplay3D?.Active3DBackendLabel ?? GpuViewportPreference.Active3DBackend.ToString()}\n" +
               $"2D renderer   {(DetectorSchematic?.UseVectorRenderer == true ? "Vector schematic" : "Classic schematic")}\n" +
               $"Catalogs   {catalogs}";
    }

    private Task ShowAppliedPhysicsAsync()
    {
        // Capture the recorded metadata once. A new playback frame cannot replace the text under the reader.
        var applied = _viewModel.CurrentSpectrum?.Metadata.Physics?.Effective;
        string summary = applied == null || string.IsNullOrWhiteSpace(applied.ConstructorName) ||
                         string.IsNullOrWhiteSpace(applied.Geant4Version)
            ? "Unknown. The displayed spectrum has no complete record of applied physics."
            : $"Geant4   {applied.Geant4Version}\nConstructor   {applied.ConstructorName}\n\n" +
              $"Range cuts (mm)\nGamma   {applied.GammaCutMm:G6}     Electron   {applied.ElectronCutMm:G6}     Positron   {applied.PositronCutMm:G6}\n\n" +
              $"Fluorescence   {applied.Fluorescence}\nAuger   {applied.Auger}\nRayleigh   {applied.Rayleigh}\n" +
              $"Bremsstrahlung   electron {applied.ElectronBremsstrahlung}, positron {applied.PositronBremsstrahlung}\n" +
              $"Correlated gamma   {applied.CorrelatedGamma?.ToString() ?? "Unknown"}";
        return CreateInfoDialog("Applied physics", "Recorded physics for the displayed spectrum", summary).ShowDialog(this);
    }

    protected virtual Task<bool> LaunchReportsDirectoryAsync(string path) =>
        Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path));

    private async Task OpenReportsAsync()
    {
        var last = Path.GetDirectoryName(_viewModel.LatestWorkerFailure?.ReportPath);
        var directory = Directory.Exists(last) ? last : WorkerDiagnostics.ReportDirectories.FirstOrDefault(Directory.Exists);
        if (directory == null || !await LaunchReportsDirectoryAsync(directory))
            _viewModel.StatusText = "No accessible crash reports folder. Reports are created after a worker failure.";
    }
}
