# Mail Bell

Mail Bell reads local system and home mail (mbox and Maildir) on Debian as
plain text, in a lightweight desktop app and from the command line.

![Mail Bell](assets/mailbell.png)

## Why

A Debian workstation receives mail from security, package and audit tools, but
the desktop has no simple reader and `bsd-mailx` needs a terminal. Mail Bell is
a lightweight two-pane desktop app with a matching headless CLI for that local
mail:

- Desktop viewer: message list, scrollable plain-text reader with virtualized
  long-message chunks, full-text search, source filter and multi-select actions.
- Headless CLI on the same binary: aligned numbered newest-first list, search,
  read and state commands.
- Logical hide/restore with undo, per-source notification mute and session-bus
  notifications.
- Read-only on mbox and Maildir: never sends mail, never uses the network and
  keeps read/hidden state in an owner-only file.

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
mailbell --graphics
mailbell --help
```

By default Mail Bell reads:

- mbox: `/var/mail/<user>`, `~/Mail/*`, `~/mail/*`, `~/mbox`, `~/Mailbox`.
- Maildir: `~/Maildir` and `~/.maildir` (root and `.*` Maildir++ folders; `cur` and `new` only).
- State: `$XDG_STATE_HOME/benmoussa/mailbell/state.json`; without an XDG state home owned by the effective user it resolves from the effective user's home, with root using `/root`.

## Command line

`mailbell --graphics` opens the desktop viewer (the desktop entry uses it).
CLI commands run headless without a display; with no arguments `mailbell`
prints usage.

- `mailbell sources [--source PATH] [--json] [--no-state]`
- `mailbell list [--limit N|all] [--unread] [--hidden|--all] [--source PATH] [--json] [--no-state]`
- `mailbell read <number|id> [--unread] [--hidden|--all] [--source PATH] [--json] [--no-state]`
- `mailbell search <term> [--limit N|all] [--unread] [--hidden|--all] [--source PATH] [--json] [--no-state]`
- `mailbell mark-unread <number|id>... [--unread] [--hidden|--all] [--source PATH] [--json]`
- `mailbell hide <number|id>... [--unread] [--hidden|--all] [--source PATH] [--json]`
- `mailbell restore <number|id>... [--unread] [--hidden|--all] [--source PATH] [--json]`
- `mailbell --version`, `mailbell --help`, `mailbell --graphics`

`list` and `search` print an aligned table
`# State Date Time From Subject` with computed column widths, newest first,
showing 10 rows by default (`--limit N` or `--limit all` shows more; a stderr
note reports omitted rows).
`State` is `Hidden`, `Read` or `Unread`; `From` is the sender display name
without the address. `search` keeps the list numbers. `<number|id>` accepts a
number from the list, a unique id prefix or the full id, and `--json` includes
both `number` and the full `id`. `read` prints the full message and marks it
read by default; `--no-state` runs without loading or saving state. `sources`,
`list` and `search` never write state; mutating commands lock and merge the
owner-only state file.

Exit status is 0 on success, 1 on an operational error such as an unreadable
or refused source, a state error or an unknown message, and 2 on a usage
error. Mail Bell never sends mail, never uses the network and never modifies
mail files.

## Help

- Issues and requests: <https://github.com/benmoussa-younes/mailbell/issues>
- Security reports: [SECURITY.md](SECURITY.md)
- Changes: [CHANGELOG.md](CHANGELOG.md)
- Licence: GPL-3.0-or-later (product), CC-BY-SA-4.0 (documentation) — [LICENSE](LICENSE)
- External contributions are not accepted. Fork the project to change it; see
  [CONTRIBUTING.md](CONTRIBUTING.md).

## Maintainers

Maintained by Younes BENMOUSSA as a single-author project: no support contract,
service level or warranty beyond the licence. Forks are welcome. Status:
version 0.3.0 on Core v0.5.0.
