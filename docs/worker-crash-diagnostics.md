# Worker crash diagnostics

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
