# Shared CI checks

Pull-request CI still runs the full verification harness. The
platform-independent checks now run once, on Linux x64, and each native job
runs the checks that need that platform.

## Why

Analyser tests, language-server tests, the reference surface, must-fail
diagnostics, command-line errors and cycle warnings do not depend on the
native object format. Running them on all four runners repeated the same
work and lengthened the slowest job.

## Behaviour

`tools/verify.ps1` accepts `-Scope`:

- `Full`, the default, runs every check. Local verification is unchanged.
- `Shared` runs the platform-independent checks.
- `Native` runs the SDK checks, native samples, leak detector, runtime
  aborts, release builds and, on the existing hosts, the installer check.

GitHub Actions starts a `Shared checks` job beside the four native jobs.
A pull request still fails if any sample, diagnostic or native check fails.

## Verification

The shared job and each native job print their own pass count. Together they
cover the same checks as one local `Full` run.
