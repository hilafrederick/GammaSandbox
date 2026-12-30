# Security Policy

GammaSandbox is an **offline alpha research and educational application**, not certified for regulatory compliance, radiation protection licensing, clinical dosimetry or safety-critical operational decisions.

It stores preferences locally (`%APPDATA%\GammaSandbox\` or portable `config\`), parses user-supplied JSON templates and communicates with the native worker and geometry exporter over local pipes.

## Supported versions

| Version | Support |
| --- | --- |
| `1.0.0-alpha.9` | Security fixes on a best-effort basis |
| Earlier internal builds | Not supported |

## Report a vulnerability privately

Do **not** open a public issue for unsafe file parsing, command injection, installer/archive tampering or other vulnerabilities.

Use [GitHub Private Vulnerability Reporting](https://github.com/hilafrederick/GammaSandbox/security/advisories/new) if enabled, or email `fchila@pnri.dost.gov.ph` with subject `[GammaSandbox Security] <short summary>`.

Include the version, package type, steps to reproduce or a minimal proof-of-concept file, and expected versus observed behavior. Remove sensitive information. Allow reasonable time for triage and coordinated disclosure.

## Verify downloads

Download packages from the [official release](https://github.com/hilafrederick/GammaSandbox/releases/tag/v1.0.0-alpha.9) and compare their SHA-256 hashes against [SHA256SUMS.txt](https://github.com/hilafrederick/GammaSandbox/releases/download/v1.0.0-alpha.9/SHA256SUMS.txt) before running. See [verification instructions](RELEASE_NOTES.md#verify-downloads).

Alpha Windows binaries are unsigned (not Authenticode code-signed); Windows SmartScreen may display an “unknown publisher” warning.
