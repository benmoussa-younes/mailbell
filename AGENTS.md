# AGENTS.md — Mailbell

A per-user GNOME viewer for local system mbox mail on Debian: it discovers the
spool and home mboxes, lists and reads messages as plain text, remembers read
state and notifies on new mail. It never sends mail, never talks to the network
and never modifies an mbox file. This repository ships one product, not a
library and not a tool.

Gate profile: csharp-app

The gate is `tools/scripts/binaries/gate.scs` and the only entry point. It runs
the mandatory checks `tree`, `secrets`, `build`, `format`, `analyzers`, `tests`,
`aot`, `packaging`, `core`, `reuse`, `shellcheck` and `self`, writes
`$TMPDIR/opencode/mailbell/logs/gate.log` and prints one `VERDICT` line.

## Build and test

```sh
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1   # Debian ships no ICU

dotnet build Mailbell.slnx -c Release
dotnet test  Mailbell.slnx -c Release --no-build
scripts check --deny-warnings tools/scripts/binaries/gate.scs
scripts run tools/scripts/binaries/gate.scs        # one VERDICT line, exit 0/1
```

The gate checks the tracked tree, the secrets, the version, the build, the
format, the analyzers, the tests, the AOT publish and self-test, the static
Debian packaging metadata, the Core pin, the static licence and SPDX checks,
shellcheck and the product invariants. It needs Git, `shellcheck`, the Native
AOT toolchain (`clang`, `zlib1g-dev`) and the Scripts interpreter on `PATH`; it
writes nothing tracked and keeps its publish and log trees under
`$TMPDIR/opencode/mailbell`.

The full licence lint runs in CI because Scripts 0.7.1 refuses a Python shebang
target: the gate's `reuse` check is static (LICENSE, REUSE.toml and the SPDX
headers), CI pins Scripts v0.7.1 for the gate and runs `pipx run reuse==5.0.2
lint` in a separate `licence` job, and the local host runs the gate with
Scripts 0.7.1 and `python3 -m reuse lint`.

## Core

Core is source-only and pinned by [`CORE_VERSION`](CORE_VERSION) (`v0.4.2`) and
[`CORE_COMMIT`](CORE_COMMIT)
(`5457859597abe7c4ab15a6699bf833968236a7ff`). It is never a NuGet package, never
vendored and never the developer's sibling checkout. A gitignored clone at
`build-dependencies/core` is the only source:

```sh
tools/scripts/binaries/core-dependency.scs           # clone at the pin and verify
tools/scripts/binaries/core-dependency.scs --refresh # re-clone
```

The projects reference `../../build-dependencies/core/src/...`; the pin and the
references change in the same commit as the API adaptation. The clone comes from
`https://github.com/benmoussa-younes/core.git` only. Working on a local core
checkout cannot change what this repository builds.

## Conventions

- No comment: a code file carries only its two SPDX header lines; a `.scs` file
  keeps its shebang. A reason lives in the commit body, the test name or `docs/`.
- Two assemblies: `Mailbell.Core` is headless; `Mailbell.App` is the Avalonia
  shell and CLI.
- MVP: a passive view publishes a `MailboxViewSnapshot`; commands travel back as
  events. No business rule in code-behind, no DI container, no service locator.
- `Result<T>`/`CoreError` for an expected failure; an exception is a bug.
- Native AOT only: `PublishAot` on the executable, `IsAotCompatible` and the trim
  analyzer on the library. No reflection, no dynamic code, no runtime codegen.
  The app targets `x86-64-v3` (AVX2, BMI2, FMA; Haswell 2013+).
- Every package version is central in `Directory.Packages.props`. Only nuget.org.
- The product names Core, Avalonia and the reference implementation in `NOTICE`
  and `THIRD-PARTY`.

## Security

- The application runs as the user, never elevates and starts no external
  process.
- An mbox source is opened no-follow; a symbolic link, a non-regular file, an
  unreadable file or a file above 32 MiB is refused and reported. A message
  above 2 MiB is skipped. The scan keeps the newest 5 000 messages.
- Message content is untrusted: no HTML renderer, no remote fetch, no script and
  attachment names only. Bodies are rendered as plain text.
- The state file is owner-only (`0600` in a `0700` directory), read no-follow,
  bounded and written atomically. It holds message hashes and read flags only.
- Desktop notifications go through the session bus (`org.freedesktop.Notifications`),
  never through an external command.
- A vulnerability report is private: follow `SECURITY.md`.

## Repository facts

- Product version `0.2.0`; licence `GPL-3.0-or-later`; documentation
  `CC-BY-SA-4.0`.
- Core pin `v0.4.2`; desktop id `mailbell`; XDG namespace `benmoussa/mailbell`.
- There is no tray icon, no daemon, no D-Bus service and no polkit action.
  Closing the window quits. A second launch activates the running window through
  Core's single-instance socket.
- The mbox is read-only: read state lives in `state.json`, never in the mbox.
  Mark all read applies to the current source and search filter.
- `--source <path>` is per invocation; default discovery covers `/var/mail/<user>`,
  `~/Mail/*`, `~/mail/*`, `~/mbox` and `~/Mailbox`.
