# Security Policy

## Scope

GammaSandbox is an **alpha research and educational desktop application** for offline gamma-ray spectrometry simulation. It is **not** certified for regulatory compliance, radiation protection licensing, clinical dosimetry, or safety-critical operational decisions.

GammaSandbox runs offline and stores preferences locally (`%APPDATA%\GammaSandbox\` or portable `config\`). It parses user-supplied JSON configuration/template files (`.gsx.json`, preset catalogs, legacy detector JSON) and communicates over local stdin/stdout pipes with its bundled native worker (`engine\g4_worker_nai.exe`) and geometry exporter (`engine\g4_geometry_export.exe`).

## Supported Versions

| Version | Supported |
| --- | --- |
| `1.0.0-alpha.9` (pre-release) | Security fixes on a best-effort basis |
| Earlier internal alpha builds | Not supported |

## Reporting a Vulnerability

Please **do not** open a public GitHub issue for security vulnerabilities (for example, unsafe file parsing, command injection, archive/installer tampering, or local privilege issues).

Instead, report vulnerabilities privately via:
- **GitHub Private Vulnerability Reporting** (if enabled on the repository), or
- **Email:** `fchila@pnri.dost.gov.ph` with subject `[GammaSandbox Security] <short summary>`

Please include:
- GammaSandbox version and package type (installer, portable zip, or source build)
- Steps to reproduce or minimal proof-of-concept file (without sensitive personal data)
- Expected vs. observed behavior

Please allow reasonable time for triage and coordination before public disclosure.

## Verifying Downloads

Always verify downloaded release packages against `SHA256SUMS.txt` published with the GitHub release before running them. Note that alpha Windows binaries are not yet Authenticode code-signed; Windows SmartScreen may display an "unknown publisher" warning.
