using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace GammaSandbox.Services;

public sealed class WorkerProcessException : InvalidOperationException
{
    public int? ExitCode { get; }
    public string Phase { get; }
    public string? ReportPath { get; }
    public string? ReportStorageError { get; }

    internal WorkerProcessException(string message, Exception inner, int? exitCode, string phase, string? reportPath,
        string? reportStorageError = null)
        : base(message, inner) => (ExitCode, Phase, ReportPath, ReportStorageError) =
            (exitCode, phase, reportPath, reportStorageError);
}

// One instance per process. Output callbacks capture their own instance so late
// messages from an old worker cannot contaminate the next worker's report.
internal sealed class WorkerDiagnostics
{
    internal static IEnumerable<string> ReportDirectories =>
        new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Path.GetTempPath() }
            .Where(p => !string.IsNullOrWhiteSpace(p)).Distinct()
            .Select(root => Path.Combine(root, "GammaSandbox", "CrashReports"));

    private readonly object _sync = new();
    private readonly Queue<string> _output = new();
    private readonly Queue<string> _stderr = new();
    private readonly string _executable;
    private readonly string _workingDirectory;
    private readonly DateTimeOffset _startedUtc = DateTimeOffset.UtcNow;
    private string _phase = "initialization";
    private string? _configurationJson;
    private string? _workerConfigurationJson;
    private long? _seed;
    private int _threads;

    internal WorkerDiagnostics(string executable, string workingDirectory)
        => (_executable, _workingDirectory) = (executable, workingDirectory);

    // Source clocks legitimately contain infinite half-lives. In the diagnostic
    // snapshot these are named JSON strings, without changing the native protocol.
    internal static string Snapshot<T>(T configuration) => JsonSerializer.Serialize(configuration,
        new JsonSerializerOptions { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals });

    internal void BeginOperation(int threads, string? configurationJson, long? seed)
    {
        lock (_sync)
        {
            _phase = "initialization";
            _threads = threads;
            if (configurationJson != null)
            {
                _configurationJson = configurationJson;
                _workerConfigurationJson = null;
            }
            if (seed != null) _seed = seed;
        }
    }

    internal void SetPhase(string phase) { lock (_sync) _phase = phase; }
    internal void SetWorkerConfiguration(string json) { lock (_sync) _workerConfigurationJson = json; }

    internal void Record(string stream, string line)
    {
        // Spectrum, trajectory and checkpoint frames can be very large. Retain a
        // bounded diagnostic tail, with a separate stderr tail that progress cannot evict.
        if (line.Length > 2048) line = line[..2048] + " [truncated]";
        string entry = $"{DateTimeOffset.UtcNow:O} [{stream}] {line}";
        lock (_sync)
        {
            if (_output.Count == 256) _output.Dequeue();
            _output.Enqueue(entry);
            if (stream == "stderr")
            {
                if (_stderr.Count == 64) _stderr.Dequeue();
                _stderr.Enqueue(entry);
            }
        }
    }

    internal async Task<WorkerProcessException> FailureAsync(Process process, Exception cause)
    {
        int? exitCode = null;
        int? processId = null;
        try
        {
            processId = process.Id;
            // stdout EOF can arrive just before Exited, and stderr callbacks can
            // arrive after it. Let both readers finish before saving their tails.
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException) { }
        try { if (process.HasExited) exitCode = process.ExitCode; }
        catch (InvalidOperationException) { }

        string phase;
        object report;
        lock (_sync)
        {
            phase = _phase;
            report = new
            {
                SchemaVersion = 1,
                TimestampUtc = DateTimeOffset.UtcNow,
                StartedUtc = _startedUtc,
                Phase = phase,
                WorkerExecutable = _executable,
                WorkingDirectory = _workingDirectory,
                ProcessId = processId,
                ExitCode = exitCode,
                ExitCodeHex = exitCode.HasValue ? Hex(exitCode.Value) : null,
                Seed = _seed,
                Threads = _threads,
                Configuration = Parse(_configurationJson),
                WorkerConfiguration = Parse(_workerConfigurationJson),
                Exception = cause.ToString(),
                RecentOutput = _output.ToArray(),
                RecentStandardError = _stderr.ToArray()
            };
        }

        string? path = null;
        string? storageError = null;
        string json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
        string fileName = $"worker-crash-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.json";
        foreach (string directory in ReportDirectories)
        {
            try
            {
                Directory.CreateDirectory(directory);
                string candidate = Path.Combine(directory, fileName);
                await File.WriteAllTextAsync(candidate, json).ConfigureAwait(false);
                path = candidate;
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                storageError = ex.Message;
            }
        }

        string reason = exitCode is not null and not 0
            ? $"Geant4 worker crashed during {phase} (exit code {Hex(exitCode.Value)} / {exitCode.Value})."
            : $"Geant4 worker communication failed during {phase}" +
              (exitCode == 0 ? " (worker exited with code 0 before completing the response)." : $": {cause.Message}");
        string location = path != null ? $" Crash report: {path}" : $" Could not save crash report: {storageError}";
        return new WorkerProcessException(reason + location, cause, exitCode, phase, path, path == null ? storageError : null);
    }

    private static JsonElement? Parse(string? json)
    {
        if (json == null) return null;
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static string Hex(int exitCode) => "0x" + unchecked((uint)exitCode).ToString("X8", CultureInfo.InvariantCulture);
}
