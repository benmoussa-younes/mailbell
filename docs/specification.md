---
status: accepted
updated: 2026-12-17
reviewed: 2026-12-17
owner: Younes BENMOUSSA
sources: [README.md, AGENTS.md]
superseded-by: null
---

# Mailbell specification

## Problem

Debian system tools write local mail into mbox files: `unattended-upgrades`,
`apt-listchanges`, `lynis`, `auditd` and `cron` all deliver to the user's
`/var/mail/<account>` spool or a local mbox under the home directory. On a GNOME
desktop the only reader installed by default is `bsd-mailx` in a terminal. The
owner has no graphical way to notice, list, search or read those messages.

## Product

Mailbell is a per-user GNOME application that reads local mbox files, lists the
messages, renders their text, remembers what was read and notifies the operator
when new local mail arrives. It never sends mail, never talks to the network and
never modifies an mbox file.

## Users

- The owner of a Debian GNOME workstation that runs the house hardening,
  audit, package and backup roles.
- Any local account that receives mail from `cron`, `apt`, `auditd`, `lynis` or
  `smartd` and wants to read it without a terminal.

## Scope (v1)

### Functional requirements

| Id | Requirement |
|---|---|
| FR-1 | Discover `/var/mail/<user>`, `~/Mail/*`, `~/mail/*`, `~/mbox` and `~/Mailbox` that exist and are readable; accept additional paths with `--source <path>`. |
| FR-2 | Parse mboxo and mboxrd files: split on `From ` separator lines at the start of a file or after a blank line; unescape one leading `>` from every `>+From ` body line. |
| FR-3 | Decode RFC 5322 headers (folding, RFC 2047 encoded words, UTF-8, ISO-8859-1 and US-ASCII), quoted-printable and base64 bodies, nested multipart/alternative and multipart/mixed messages, and RFC 2822 dates with a fallback that ignores a wrong weekday. |
| FR-4 | Render text/plain bodies; convert text/html bodies to safe plain text; list attachments by file name and never open them automatically. |
| FR-5 | List messages newest first with source, sender, subject, date, preview and unread state; filter by source and case-insensitive search over sender, subject and preview. |
| FR-6 | Show one message in a reading pane with sender, recipient, date, subject, body and attachments; selecting a message marks it read; the header toolbar offers mark read, mark unread, hide and restore actions on the selected message. |
| FR-7 | Persist read, known and hidden message identifiers in `$XDG_STATE_HOME/benmoussa/mailbell/state.json` (`~/.local/state` when unset), owner-only and written atomically; prune ids when every source was readable; report a corrupt state in the error banner. |
| FR-8 | After the first-ever baseline scan, send one session-bus notification per scan for the unknown unread messages, with the count and the newest subject; persist known ids before notifying; a message is notified once. |
| FR-9 | Provide `--list` (one line per message: `id<TAB>source<TAB>date<TAB>subject`), `--show <id>` (headers plus body), `--self-test`, `--version` and `--help` without a display. `--source <path>` is per invocation and must be repeated on every command that needs it. |
| FR-10 | Refresh on demand, every five seconds while the window is open, and after a new scan reports new messages. |
| FR-11 | Hide a message logically by recording its id in `state.json`; hidden messages are excluded from the list, counts, CLI output and notifications; a "Show hidden messages" toggle lists them dimmed and allows restoring them; the mbox is never written. |

### Non-functional requirements

| Id | Requirement |
|---|---|
| NFR-1 | Unprivileged per-user process; no root helper, no pkexec, no daemon. |
| NFR-2 | Read-only on mbox files: never acquire a mail lock, never rewrite, truncate or append to an mbox; never delete mail from a source. Hiding a message is logical and lives only in Mailbell's state. |
| NFR-3 | Open source files no-follow; refuse a symbolic link, non-regular file, unreadable file or file above the size bound. |
| NFR-4 | Bound each message to 2 MiB (skip with a source error), each source file to 32 MiB (skip the source with an error) and the message list to the newest 5 000 entries per scan (report the truncation). |
| NFR-5 | No network access; HTML is never rendered and remote resources are never fetched. |
| NFR-6 | Native AOT Linux x86-64-v3 build, .NET 10, Avalonia 12 and house Core source pin, warnings as errors. |
| NFR-7 | Owner-only state (`0600` file, `0700` directory); no path or message content in the operation log beyond a message id. |
| NFR-8 | One window, responsive on a 1024x680 GNOME desktop and usable on a 900x600 minimum. |
| NFR-9 | Unit tests cover parser, decoder, state, presenter, discovery, preview and identity; headless Avalonia tests cover the view, the glyph toolbar, hide/restore and end-to-end flows; a self-test proves the shipped binary. |

## Non-goals (v1)

- Sending, replying to, forwarding or composing mail.
- IMAP, POP3, SMTP, OAuth, Exchange or any remote mailbox.
- Editing, deleting, moving or archiving messages inside an mbox file (hiding
  is a Mailbell-local view state, see FR-11).
- A background daemon, tray icon or GNOME Shell search provider.
- Full HTML rendering, remote image loading or attachment preview.
- Mailbox locking or concurrent write coordination with an MTA.

## Acceptance

- `mailbell --self-test` prints `SELF-TEST PASS` and exits 0.
- `mailbell --list` prints one line per message of a sample mbox without a
  display.
- A sample mbox with UTF-8, quoted-printable, base64, multipart and HTML
  messages renders expected subjects and bodies in the tests.
- Headless view tests prove the list, source filter, search, reader, glyph
  toolbar, mark read/unread, hide/show/restore and error banner.
- The gate passes: build, format, analyzers, tests, AOT publish, packaging,
  SBOM, Core pin, REUSE and shellcheck.

## Limits and risks

- Mbox parsing of malformed files is best-effort: a malformed message is skipped
  with a source error instead of failing the whole scan.
- Spool rotation between scans changes offsets; Mailbell keys messages by a
  canonical content hash (source path plus `Message-ID`, or decoded headers and
  normalised body) that ignores `Status`, `X-Status` and trailing blank lines, so
  `mailx` read flags do not reset Mailbell state. A line `From ` placed
  immediately after the header/body blank line is a separator, matching mbox.
- Charsets outside UTF-8, ISO-8859-1 and US-ASCII are decoded as UTF-8 with
  replacement characters.
- Local mailbox rotation between scans can change offsets; Mailbell rescans
  the file and keys messages by content hash, so a rotated but identical message
  keeps its state and a replaced message becomes new.
- Tools that only write to the journal and never invoke `sendmail` produce no
  mbox; Mailbell cannot show what was never written.
