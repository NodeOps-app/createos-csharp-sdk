# Changelog

## Unreleased

- Default source-created handles to `/workspace/repo` for buffered commands,
  streams, and managed processes; add SDK-side per-command directory overrides.
- Add create-time Git sources with credential-safe cloning and cleanup on initialization
  failure. Prepare the `0.2.0` minor release.
- Added optional sandbox expiry through `CreateSandboxRequest.TimeoutMinutes`,
  with `ExpiresAt` response fields and an optional final-minute SIGTERM warning.
- Added checkpoint create, list, restore, and delete operations scoped
  to a running sandbox through `SandboxInstance.Checkpoints`.
- Added reusable disk and full snapshot create, get, list, and delete operations,
  plus sandbox restoration through `CreateSandboxRequest.SnapshotId`.
- Added sandbox labels to create and response models, AND-matched label
  filtering in `ListSandboxesAsync()`, and label merging through
  `SandboxInstance.SetLabelsAsync()`.
- Set the next NuGet version and default user agent to `0.2.0`.

## [0.1.3](https://github.com/NodeOps-app/createos-csharp-sdk/releases/tag/v0.1.3) — 2026-09-21

- Redact plaintext sandbox access tokens from response string output to prevent accidental disclosure in logs.
- Set the next NuGet version and default user agent to `0.1.3`.
- Added delegated sandbox access token lifecycle methods and a separate token scoped sandbox handle.

- Enforce the execution example's 1 MiB request-body limit for chunked requests.
- Allow longer sandbox creation from custom templates in the example.
- Prepare public nuget.org distribution with token-free installation and OIDC-based release publishing.

## [0.1.1](https://github.com/NodeOps-app/createos-csharp-sdk/releases/tag/v0.1.1) — 2026-09-16

- Changed the environment fallback for API-key authentication to `CREATEOS_API_KEY` only. Explicit `SandboxClientOptions.ApiKey` still takes precedence.
- Updated the package README to show installation from the published GitHub Packages feed and refreshed the example instructions.

## [0.1.0](https://github.com/NodeOps-app/createos-csharp-sdk/releases/tag/v0.1.0) — 2026-09-16

- Initial .NET 8 SDK release with asynchronous sandbox lifecycle, command execution and streaming, file transfer, networking, templates, disks, managed processes, and desktop automation.
- Added runnable examples, automated tests, CI validation, and GitHub Packages publishing on release.

## Archive sources and Git revisions (unreleased 0.2.0)

Git sources accept an optional revision selecting a branch, tag, or full commit.
Explicit revisions check out detached HEAD using the selected shallow depth.
Archive sources accept HTTPS ZIP, TAR, tar.gz/tgz URLs, including signed queries;
URLs are sent only through stdin and redacted from diagnostic source output.
StripComponents defaults to zero and accepts 0–32. Archives are limited to
100 MiB downloaded, 512 MiB expanded, and 10,000 entries. Traversal paths, links,
and special entries are rejected. Failed initialization triggers sandbox cleanup.
Archive images require Python3 and CA certificates; Git sources require Git and
CA certificates. Both initialize `/workspace/repo` before returning the handle.
