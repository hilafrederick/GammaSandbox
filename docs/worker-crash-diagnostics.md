# Worker crash diagnostics

## Using Worker Logs

**Session** shows the retained history, including startup diagnostics. **Current
operation** shows the most recent Run, Add, Resume, Continuous, Trace or Append
request, including all its chunks. A new request gets a new number. Clearing
the MCA spectrum leaves this history intact. The last failure stays above the
list across later requests and log clears. Use **Open report** if the file is
available or **Copy summary** to include the phase, available exit code,
retained histories and local path or storage problem.

Use the source and severity filters together. A diagnostic on stderr may be
routine. **Unknown** means the producer supplied no severity. The time column
uses the local clock. Ctrl+F filters the message text without regard to case.
Enter and Shift+Enter move between matching records. Selecting a row reveals
the original text below the list, including long lines represented by their
length in the list. **Copy selected** copies the highlighted text or the whole
selected message. **View → Logs** also offers Wrap, Follow latest and a fixed
dark console. The default follows the application appearance.

Scrolling back, selecting a record or turning off **Follow latest** holds a
snapshot for inspection. The worker continues. The new-lines button counts
incoming records delivered to the session while paused, across filters. Click
it to resume. **Save filtered…** writes the displayed records at the time you
click Save filtered, with sequence numbers, UTC timestamps and labels, as
UTF-8 text. Logs and reports may include local paths and configuration.
Review them before sharing.

The incoming queue and retained session each hold up to 5,000 records and
4 MiB of UTF-16 message text. Up to 64 initial startup diagnostics within
128 KiB of this budget can stay at the front. The oldest remaining records
expire first. A message that cannot fit on its own is omitted whole. The
footer reports omissions across the session. A paused view can hold one
additional bounded snapshot. **Clear view…** asks before removing all session
records through the displayed sequence number, including hidden and queued
records. Later messages survive. Clearing resumes the view and leaves
experiment results and saved reports intact.

## Local crash reports

Unexpected resident-worker EOF, broken-pipe writes, native ERROR responses and
incomplete/invalid result frames now produce a `WorkerProcessException`. Its
message includes the failing phase, the exit code (when available) in unsigned
hexadecimal and signed decimal, and the saved report path. For example:

> Geant4 worker crashed during simulation (exit code 0xC0000005 / -1073741819).

Reports are saved to `%LOCALAPPDATA%\GammaSandbox\CrashReports`. If that location
cannot be written, the application tries `%TEMP%\GammaSandbox\CrashReports`.
If both fail, the original worker failure is still reported with the storage
error. No reports are uploaded.

Each JSON report contains:

- UTC timestamps, worker executable, working directory, PID, and available exit code.
- The failing phase: initialization, checkpoint save/restore, geometry configuration,
  simulation, result reception/verification, or spectrum processing.
- A snapshot of the requested configuration, actual seed and thread count.
- The exact native CONFIG payload once prepared, including source, detector,
  environment, physics and trajectory-recording settings.
- The last 256 output lines and a separate last-64-lines stderr tail. Lines are
  capped at 2048 characters so large trajectory/checkpoint frames and verbose
  progress cannot exhaust diagnostic storage or evict all error messages.
- The originating exception and stack trace.

The ordinary one-shot worker also records its configuration and output tails
when it exits unsuccessfully. Its pre-progress phase is initialization; the
resident protocol provides finer geometry/simulation phase boundaries.

On resident-worker failure, the process/channel are discarded. The next attempt
launches a fresh process; acquisitions are never silently rerun. The last
committed random-engine checkpoint is retained. A successful cooperative Stop
can still reuse its worker. Cancellation during startup/configuration/checkpoint
negotiation discards the worker to avoid consuming an unfinished response later.
Intentional cancellation does not produce a crash report.

These diagnostics expose the native failure; they do not repair or establish
the root cause of an access violation in the Geant4 process library. A report's
configuration and output should be used to reproduce that problem separately.

Run `dotnet run --project tests/WorkerDiagnosticsRegression` for controlled child
process tests of startup, CONFIG, RUN and truncated-frame failures, exit-code
formatting, stderr retention under heavy output, restart, and cancellation. The
tests use a fake worker and require no Geant4 installation. Test-generated reports
are removed after verification.

Add `-- --native-smoke` to also run fresh, one-thread, 10-history bare and
concrete-room simulations with the installed Geant4 worker. These small smoke
tests do not reproduce every source, physics, threading or acquisition-reuse
configuration and do not establish that a previous native crash is fixed.

For the log buffer alone run `dotnet run --project tests/WorkerDiagnosticsRegression -- --buffer`.
For an offscreen Avalonia check, use
`dotnet run --project tests/WorkerDiagnosticsRegression -- --gui-stage6 bin/log-check`
with a fresh output folder. The controlled worker exercises mixed output,
queue overload, long lines, selection, export, clear, Stop, failure and
manual recovery at both main-window sizes and in both themes. The test
substitutes a clipboard and file picker and removes only its own reports.
