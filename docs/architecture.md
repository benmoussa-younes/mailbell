---
status: accepted
updated: 2026-12-17
reviewed: 2026-12-17
owner: Younes BENMOUSSA
sources: [docs/specification.md, AGENTS.md]
superseded-by: null
---

# Mailbell architecture

## Shape

Two assemblies and one product folder, matching the house stack:

```
src/Mailbell.Core        headless domain, parser, state, presenter
src/Mailbell.App         Avalonia shell, CLI, adapters, composition root
tests/Mailbell.Core.Tests   xUnit v3
tests/Mailbell.App.Tests    xUnit v3 + Avalonia headless
```

The dependency arrow points at the core: `Mailbell.App` references
`Mailbell.Core` and Core projects; `Mailbell.Core` references only Core
(`Core`, `Core.Platform`, `Core.Mvp`) and the .NET base class library. The
architecture tests guard this boundary.

## Core

### Model

- `MailboxSource(Name, Path)` is a source candidate.
- `MailMessageSummary` is a list row: stable id, source name/path, sender,
  subject, date, preview, size, read state and index.
- `MailMessageContent` is the reader payload: headers, decoded plain text,
  attachments and a flag for HTML-to-text conversion.
- `MailboxSourceInfo` and `MailboxSourceError` report per-source results.
- `MailboxErrorCodes` holds `<area>.<state>` codes.

### Mbox

- `MboxReader.Split` scans bytes line by line and returns raw message slices.
  A `From ` line is a separator only at byte 0 or after an empty line. This
  preserves body lines beginning with `From ` in unescaped mail and handles
  mboxo/mboxrd escapes.
- `MboxMessageParser` parses one raw slice into headers, decoded body and
  attachments. It handles folded headers, RFC 2047 encoded words, quoted-printable,
  base64, multipart/alternative, multipart/mixed and plain text; HTML parts are
  converted by `HtmlTextConverter` into safe plain text.
- `MessageId` is `SHA-256(sourcePath + 0x00 + canonical)` truncated to 32 hex
  characters. The canonical text is `mid:<Message-ID>` when the message carries
  one, otherwise decoded `From`/`To`/`Subject`/`Date` and the normalised body; it
  ignores `Status`, `X-Status`, `X-Keywords` and trailing blank lines, so a
  `mailx` flag update or an append does not change an existing id.

### Services

`MailboxService` is the only stateful domain service:

- `Scan(sources)` reads each bounded source through `IMailboxFileSystem`,
  parses it, merges state, and returns a `MailboxScan` with messages, sources,
  errors and the new messages since the previous scan. The first scan records a
  baseline and reports no new messages; later scans, including the first scan
  of a new process, notify for unknown unread ids. `Scan` is serialised by
  a lock with the other service operations, persists the known ids before the
  presenter notifies, and keeps the newest 5 000 messages.
- `ReadMessage(sourcePath, id)` re-reads that source, finds the message by
  id and returns its full content.
- `MarkRead(id, read)` and `MarkAllRead(ids)` persist state through
  `IMailboxStateStore`.
- `Delete(id)` and `Restore(id)` add or remove a hidden id in `DeletedIds` and
  persist state; `Scan` flags hidden summaries with `IsDeleted`, excludes them
  from unread counts and new-mail notifications, and prunes `DeletedIds` with
  the other id sets when every source was readable.
- `MailboxSourceDiscovery.Discover(home, user, extra)` returns default and
  configured candidates.

All expected failure is a `Result<T>`/`CoreError`; an exception is a bug.

### State

`MailState` is a JSON document with `Initialized`, `KnownIds`, `ReadIds` and
`DeletedIds`. Hidden messages live only in this state; the mbox is never
modified.
`MailStateJsonContext` is the source-generated serializer context, AOT-safe.
The adapter writes owner-only atomically; a corrupt state file is replaced by
the baseline instead of failing the scan.

### Presentation

`MailboxPresenter : PresenterBase<IMailboxView>` owns the state machine: scan,
filter, selection, reader content, mark read/unread, hide/restore, the
show-hidden toggle and notification on new mail. Hidden messages are filtered
out unless the show-hidden toggle is on; counts and mark-all-read ignore them.
The view is passive: it publishes `MailboxViewSnapshot` and sends events
(`RefreshRequested`, `MarkReadRequested`, `MarkUnreadRequested`,
`DeleteRequested`, `RestoreRequested`, `MarkAllReadRequested`,
`ShowDeletedToggled`). `MailboxViewSnapshot` contains source items, message
items (with `IsDeleted`), reader content, counts, status text, search text,
busy flag, error text and `ShowDeleted`.

## App

- `Program` parses argv once. `--help` and `--version` work without a host;
  `--self-test`, `--list` and `--show` build a headless host; the GUI creates
  `CoreHost` with single-instance lock and starts Avalonia.
- `CompositionRoot` owns the object graph: Linux file system, atomic state
  store, desktop notifier, source discovery, service and presenter.
- `MailbellView` is the Avalonia `UserControl` that implements `IMailboxView`.
  It builds a three-region layout (source sidebar, message column with the
  search field above the list, reader pane), a `GridSplitter` that resizes the
  message column, and the header glyph toolbar whose enabled state follows the
  snapshot; `ReaderPane` is display-only.
- `ShellWindow` owns the `CoreWindow`, application menu, about box, placement,
  five-second refresh loop and shutdown coordination.
- `DesktopNotifier` implements the `INotifier` port over the session bus
  (`org.freedesktop.Notifications.Notify`).
- `LinuxMailboxFileSystem` opens source files `O_NOFOLLOW`, rejects symbolic
  links, FIFOs and files above the bound, and reads bounded bytes.
- `JsonMailStateStore` uses Core's atomic writer factory with owner-only file
  permissions.
- `CliRunner` implements `--list` and `--show` for headless use and tests.

## Security model

- The application runs as the user and never elevates.
- A source file is opened no-follow; a symlink or non-regular file is skipped
  and reported, protecting against a crafted home directory entry.
- Message content is untrusted input: no HTML renderer, no script execution,
  no remote fetch, attachments listed only. Body text is rendered as text.
- State is `0600` in a `0700` directory and written atomically; it contains
  only message hashes and read flags, never message bodies.
- No external process is invoked by the product; notifications go through the
  session bus.
- No secret is read, stored or logged. State is opened no-follow so a symbolic
  link is refused.

## Threading and lifecycle

- Scanning and reading run on a worker via `Task.Run`; the presenter resumes on
  the UI thread (`ConfigureAwait(true)`). One operation gate serialises
  refresh, select, mark-read, mark-unread, delete, restore, mark-all-read and
  the show-hidden toggle; a poll skips when the gate is held. A selection generation check discards a read result that arrives after
  the selection changed, and the snapshot never shows a reader whose id differs
  from the selected message.
- The shell polls the presenter every five seconds while the window is open;
  each poll scans and updates, and notifies only for new unread messages.
- Closing the window runs `ShutdownCoordinator`: presenter deactivate/dispose,
  host shutdown, desktop exit, with a four-second deadline on signals.

## Packaging

The Debian package `mailbell` installs the Native AOT binary under
`/usr/lib/mailbell/mailbell`, a `/usr/bin/mailbell` symlink, the desktop entry,
the SVG icon, the man page, the licence texts and the documentation. There is no
daemon, no polkit policy, no D-Bus service and no postinst script. Dependencies
are `libc6`, `libfontconfig1`, `libfreetype6`, `libx11-6`, `libice6`, `libsm6`,
`libxext6`, `libxrandr2`, `libxi6` and `libxcursor1`; `libnotify-bin` is not
needed because notifications use the session bus directly. The DEP-5 copyright
lives in `packaging/debian/copyright`.

## Decisions

- **Read-only mbox** keeps the product safe around an MTA: a bug cannot lose
  mail, and a user can still use `mailx` as before. Hiding a message is
  therefore logical: its id lives in `state.json` and is reversible.
- **Stable content hash ids** decouple read state from file offsets, so appends
  and rotations do not reset read state.
- **Plain-text reader** removes the HTML attack surface and the web engine
  dependency, keeping the binary small and AOT-friendly.
- **Polling every five seconds** avoids an inotify dependency and handles
  spool rotation, append and truncation uniformly; the cost is one bounded read
  per source per interval and the poll is skipped while a command is busy.
- **Single-instance activation** uses Core's Unix-domain socket in
  `$XDG_RUNTIME_DIR` owned by the running process; a second launch signals that
  socket and exits. No daemon, D-Bus service or desktop file activation is
  shipped.
- **Session-bus notifications** use `Tmds.DBus.Protocol` against
  `org.freedesktop.Notifications`; no external `notify-send` command is run and
  the subject never enters a process argument.
