# Mailbell

Mailbell is a per-user GNOME application that reads local system mbox mail on
Debian — the spool and home mboxes written by `apt-listchanges`,
`unattended-upgrades`, `lynis`, `auditd` and `cron` — so the operator can see,
search and read those messages without opening a terminal. It is read-only on
the mbox, never sends mail, never uses the network, and notifies once for new
local mail through the desktop session bus.

## Why it is useful

A Debian GNOME workstation receives local mail from its own security, package and
audit tools, but GNOME ships no reader and `bsd-mailx` only works in a terminal.
Mailbell fills that gap without running a daemon or an MTA and without risking
the mail spool: it never locks or rewrites an mbox, keeps read state in its own
owner-only state file (with hidden message ids) and renders message bodies as
plain text.

- **GUI**: three regions — sources, messages, reader — with source filter,
  search, unread counts and a grouped glyph toolbar for refresh, mark
  read/unread, hide, restore, mark all read and show hidden messages.
- **Safe parser**: mboxo/mboxrd, folded and encoded headers, quoted-printable,
  base64, nested multipart, HTML-to-text, Latin-1 and UTF-8.
- **Headless CLI**: `mailbell --list`, `mailbell --show <id>`,
  `mailbell --self-test`.
- **Small footprint**: .NET 10 Native AOT binary, no runtime, no web engine.

Documentation: [specification](docs/specification.md),
[architecture](docs/architecture.md), [user experience](docs/ux.md) and
[design](docs/design.md).

## Get started

Requirements: Debian 13 (trixie) or 14 (forky), x86-64-v3 processor (Haswell,
2013 or newer), GNOME on Wayland or X11. For building: .NET SDK 10.0.404, the
Native AOT toolchain (`clang`, `zlib1g-dev`), `dpkg-deb`, `git`, `shellcheck`
and the Scripts interpreter (`scripts`); `reuse` is only needed for the licence lint
(`python3 -m reuse lint` locally, `pipx run reuse==5.0.2 lint` in CI).

Build and test from the checkout:

```sh
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
tools/scripts/binaries/core-dependency.scs
dotnet build Mailbell.slnx -c Release
dotnet test  Mailbell.slnx -c Release --no-build
packaging/build-deb.sh
sudo apt-get install ./artifacts/mailbell_0.2.0-1_amd64.deb
```

First check:

```sh
mailbell --self-test                 # SELF-TEST PASS, exit 0
mailbell --source ~/some.mbox --list # id<TAB>source<TAB>date<TAB>subject
mailbell                             # start the GUI
```

By default Mailbell reads `/var/mail/<user>`, `~/Mail/*`, `~/mail/*`, `~/mbox`
and `~/Mailbox`; `--source <path>` adds an mbox for that invocation. Read state
lives in `$XDG_STATE_HOME/benmoussa/mailbell/state.json`.

## Where to get help

- Issues and requests: <https://github.com/benmoussa-younes/mailbell/issues>
- Security reports: follow [SECURITY.md](SECURITY.md)
- Contributing: [CONTRIBUTING.md](CONTRIBUTING.md)
- Licence: GPL-3.0-or-later (product), CC-BY-SA-4.0 (documentation)

## Who maintains it

Younes BENMOUSSA <younes.benmoussa@bit-crafts.com> maintains Mailbell. The
product is at version 0.2.0 on Core v0.4.2.
