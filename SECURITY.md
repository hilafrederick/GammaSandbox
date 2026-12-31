# Security Policy

GammaSandbox is an **offline research and educational application in public beta**. It has no certification for regulatory compliance, radiation protection licensing, clinical dosimetry or safety-critical operational decisions.

Preferences are stored in `%APPDATA%\GammaSandbox\` or in a `config\` folder beside the portable executable when that folder exists. The application parses user-supplied JSON templates and communicates with the native worker and geometry exporter over local pipes.

## Supported versions

| Version | Support |
| --- | --- |
| `1.0.0-beta.1` | Security fixes on a best-effort basis |
| `1.0.0-alpha.9` | Superseded by beta.1 |
| Earlier internal builds | Not supported |

## Report a vulnerability privately

Do **not** open a public issue for unsafe file parsing, command injection, installer/archive tampering or other vulnerabilities.

Use [GitHub Private Vulnerability Reporting](https://github.com/hilafrederick/GammaSandbox/security/advisories/new) if enabled, or email `fchila@pnri.dost.gov.ph` with subject `[GammaSandbox Security] <short summary>`.

Include the version, package type, steps to reproduce or a minimal proof-of-concept file, and expected versus observed behavior. Remove sensitive information. Allow reasonable time for triage and coordinated disclosure.

## Verify downloads

Download packages from the [official beta.1 release](https://github.com/hilafrederick/GammaSandbox/releases/tag/v1.0.0-beta.1) and compare their SHA-256 hashes against [SHA256SUMS.txt](https://github.com/hilafrederick/GammaSandbox/releases/download/v1.0.0-beta.1/SHA256SUMS.txt) before running. See the [verification instructions](RELEASE_NOTES.md#verify-downloads).

The Windows beta binaries are unsigned. Windows SmartScreen may display an “unknown publisher” warning.
