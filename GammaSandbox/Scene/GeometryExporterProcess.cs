using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GammaSandbox.Services;

namespace GammaSandbox.Scene;

internal sealed record GeometryExporterLocation(string Executable, string RuntimeDirectory, string DataDirectory, string Stamp);

internal interface IGeometryExportTransport
{
    GeometryExporterLocation? Locate();
    Task<NativeGeometryScene> ExportAsync(GeometryExporterLocation location, PreparedGeometryExport request, CancellationToken cancellation);
}

internal sealed class GeometryExporterProcess : IGeometryExportTransport
{
    private const int LogTailLength = 8192;
    private readonly string _appDirectory;
    private readonly string? _explicitHelper;

    public GeometryExporterProcess(string? explicitHelper = null, string? appDirectory = null)
    {
        _explicitHelper = explicitHelper;
        _appDirectory = appDirectory ?? AppContext.BaseDirectory;
    }

    public GeometryExporterLocation? Locate()
    {
        string file = OperatingSystem.IsWindows() ? "g4_geometry_export.exe" : "g4_geometry_export";
        string? executable = _explicitHelper ?? FindHelper(file);
        if (executable is null || !File.Exists(executable)) return null;
        var directory = Path.GetDirectoryName(executable)!;
        var runtime = File.Exists(Path.Combine(directory, "G4global.dll")) ||
            directory == Path.Combine(_appDirectory, "engine") ? directory :
            Path.Combine(Geant4SimulationService.Geant4InstallPath, "bin");
        var data = Directory.Exists(Path.Combine(directory, "data"))
            ? Path.Combine(directory, "data") : Geant4SimulationService.Geant4DataPath;

        if (OperatingSystem.IsWindows() && !File.Exists(Path.Combine(runtime, "G4global.dll")))
            return null;
        string stamp = FileStamp(executable) + "|" + runtime;
        if (OperatingSystem.IsWindows())
            stamp += "|" + string.Join("|", Directory.EnumerateFiles(runtime, "G4*.dll").Order(StringComparer.OrdinalIgnoreCase)
                .Select(FileStamp));
        return new(executable, runtime, data, stamp);
    }

    private string? FindHelper(string file)
    {
        var packaged = Path.Combine(_appDirectory, "engine", file);
        if (File.Exists(packaged)) return packaged;
        var besideApp = Path.Combine(_appDirectory, file);
        if (File.Exists(besideApp)) return besideApp;
        // Anchor development discovery to the running assembly's checkout.
        for (var dir = new DirectoryInfo(_appDirectory); dir is not null; dir = dir.Parent)
        {
            var build = Path.Combine(dir.FullName, "native", "g4_worker_nai", "build");
            if (!Directory.Exists(build))
                build = Path.Combine(dir.FullName, "GammaSandbox", "native", "g4_worker_nai", "build");
            if (!Directory.Exists(build)) continue;
            foreach (var relative in new[] { "Release", "stage02A/Release", "stage02/Release", "RelWithDebInfo", "Debug" })
            {
                var candidate = Path.Combine(build, relative, file);
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
            break;
        }
        return null;
    }

    private static string FileStamp(string path)
    {
        var info = new FileInfo(path);
        return $"{path}:{info.Length}:{info.LastWriteTimeUtc.Ticks}";
    }

    public async Task<NativeGeometryScene> ExportAsync(
        GeometryExporterLocation location, PreparedGeometryExport request, CancellationToken cancellation)
    {
        var workspace = Directory.CreateTempSubdirectory("GammaSandbox-Geometry-");
        try
        {
            string input = Path.Combine(workspace.FullName, "request.json");
            string output = Path.Combine(workspace.FullName, "output");
            await File.WriteAllBytesAsync(input, request.Json, cancellation).ConfigureAwait(false);

            var start = new ProcessStartInfo
            {
                FileName = location.Executable,
                WorkingDirectory = workspace.FullName,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.ArgumentList.Add(input);
            start.ArgumentList.Add(output);
            Geant4SimulationService.ConfigureGeant4Environment(start.Environment, location.RuntimeDirectory, location.DataDirectory);
            start.Environment.Remove("GS_GEOMETRY_AUDIT");

            using var process = new Process { StartInfo = start };
            cancellation.ThrowIfCancellationRequested();
            if (!process.Start()) throw new IOException("Could not start the geometry exporter.");
            var stdout = DrainAsync(process.StandardOutput);
            var stderr = DrainAsync(process.StandardError);
            try
            {
                await process.WaitForExitAsync(cancellation).ConfigureAwait(false);
                await Task.WhenAll(stdout, stderr).WaitAsync(cancellation).ConfigureAwait(false);
            }
            finally
            {
                if (!process.HasExited)
                {
                    try { process.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) when (process.HasExited) { }
                    catch (Win32Exception) when (process.HasExited) { }
                    await process.WaitForExitAsync().ConfigureAwait(false);
                }
                process.StandardOutput.Dispose();
                process.StandardError.Dispose();
                // Observe the drain tasks even if termination closed a stream mid-read.
                try { await Task.WhenAll(stdout, stderr).ConfigureAwait(false); }
                catch (Exception ex) when (cancellation.IsCancellationRequested && ex is IOException or ObjectDisposedException) { }
            }
            cancellation.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                throw new IOException($"Geometry exporter exited with code {process.ExitCode}. " +
                    $"{Tail(stderr.Result, 1400)} {Tail(stdout.Result, 384)}");
            return GeometryPackageReader.Read(output, request, cancellation);
        }
        finally
        {
            try { workspace.Delete(recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning($"Could not remove geometry temp directory {workspace.FullName}. {ex.Message}");
            }
        }
    }

    private static string Tail(string text, int limit)
    {
        text = text.Trim();
        return text[Math.Max(0, text.Length - limit)..];
    }

    private static async Task<string> DrainAsync(StreamReader stream)
    {
        var buffer = new char[4096];
        var tail = new StringBuilder(LogTailLength);
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0)
        {
            int excess = tail.Length + read - LogTailLength;
            if (excess > 0) tail.Remove(0, excess);
            tail.Append(buffer, 0, read);
        }
        return tail.ToString();
    }
}
