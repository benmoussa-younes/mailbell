# Mail Bell

Mail Bell reads local system and home mail (mbox and Maildir) on Debian as plain text.

![Mail Bell](assets/mailbell.png)

## Why

A Debian workstation receives mail from security, package and audit tools, but
the desktop has no simple reader and `bsd-mailx` needs a terminal. Mail Bell is
a lightweight two-pane desktop viewer for that local mail:

- Message list, plain-text reader, full-text search, source filter, multi-select actions.
- Logical hide/restore with undo, per-source notification mute and session-bus notifications.
- Read-only on mbox and Maildir: never sends mail, never uses the network and keeps read/hidden state in an owner-only file.

Details are in [CHANGELOG.md](CHANGELOG.md).

## Get started

Requirements: Debian 13 or 14, x86-64-v3, Wayland or X11. Building needs .NET
SDK 10.0.404, the Native AOT toolchain (`clang`, `zlib1g-dev`), `dpkg-deb`,
`git`, `shellcheck` and the Scripts interpreter; `reuse` is only for the
licence lint.

```sh
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
tools/scripts/binaries/core-dependency.scs
dotnet build Mailbell.slnx -c Release
dotnet test  Mailbell.slnx -c Release --no-build
packaging/build-deb.sh
sudo apt-get install ./artifacts/mailbell_0.3.0-1_amd64.deb
mailbell
```

By default Mail Bell reads:

- mbox: `/var/mail/<user>`, `~/Mail/*`, `~/mail/*`, `~/mbox`, `~/Mailbox`.
- Maildir: `~/Maildir` and `~/.maildir` (root and `.*` Maildir++ folders; `cur` and `new` only).
- State: `$XDG_STATE_HOME/benmoussa/mailbell/state.json`; without an owned XDG state home it resolves from the effective user, root using `/root`.

## Command line

`mailbell` with no arguments starts the desktop viewer. With a command it runs
headless without a display:

- `mailbell sources [--source PATH] [--json] [--no-state]`
- `mailbell list [--unread] [--hidden|--all] [--source PATH] [--json] [--no-state]`
- `mailbell read <id> [--source PATH] [--json] [--no-state]`
- `mailbell search <term> [--unread] [--hidden|--all] [--source PATH] [--json] [--no-state]`
- `mailbell mark-read <id>...`, `mark-unread`, `hide`, `restore` (`--json`)
- `mailbell --version`, `mailbell --help`

Exit status is 0 on success, 1 on an operational error such as an unreadable
or refused source, a state error or an unknown message, and 2 on a usage
error. Read commands never write state; mutating commands lock and merge the
owner-only state file. Mail Bell never sends mail, never uses the network and
never modifies mail files.

## Help

- Issues and requests: <https://github.com/benmoussa-younes/mailbell/issues>
- Security reports: [SECURITY.md](SECURITY.md)
- Changes: [CHANGELOG.md](CHANGELOG.md)
- Licence: GPL-3.0-or-later (product), CC-BY-SA-4.0 (documentation) — [LICENSE](LICENSE)
- External contributions are not accepted. Fork the project to change it; see
  [CONTRIBUTING.md](CONTRIBUTING.md).

## Maintainers

Maintained by Younes BENMOUSSA. Maintained as is by one author: no support
contract, service level or warranty beyond the licence. External contributions
are not accepted; forks are welcome. Status: version 0.3.0 on Core v0.5.0.
