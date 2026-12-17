# Changelog

## [0.2.0] — 2026-12-17

- Core moved to v0.5.0: Mailbell uses the shared CoreApplication Verdant
  Signal theme, dark surfaces, accent and controls; the product theme
  override is removed and only the seven toolbar glyphs remain.
- Grouped glyph toolbar in the header: refresh, mark read, mark unread, hide,
  restore, mark all read and a show-hidden toggle, with tooltips, accessible
  names and selection-driven enabled states; the reader pane is display-only.
- Logical hide: the message id is stored in `state.json` (`DeletedIds`) and
  excluded from the list, counts, CLI output and notifications; show hidden
  lists rows dimmed and restore brings a message back; the mbox is untouched.
- Search field moved above the message list; the list width is resizable with
  a splitter between the list and the reader.
- Unit tests for preview, text decoding and message identity, plus headless
  UI tests for the toolbar, hide/show/restore and end-to-end flows.

## [0.1.0] — 2026-12-17

- Initial release of Mailbell, the per-user GNOME viewer for local system mbox
  mail on Debian, written as Mailbell.* on Core v0.4.2.
- Discovers `/var/mail/<user>`, `~/Mail/*`, `~/mail/*`, `~/mbox` and `~/Mailbox`
  and accepts `--source <path>`.
- Parses mboxo/mboxrd, folded and encoded headers, quoted-printable, base64,
  nested multipart, HTML-to-text and attachments as names only.
- Read-only mbox model: read state lives in owner-only `state.json` and message
  ids are canonical content hashes that ignore `Status`/`X-Status` headers.
- Three-region Avalonia window with source filter, search, reader pane,
  mark-unread and mark-all-read; collapses to a compact source selector below
  1000 px, with the Verdant Signal palette and icon.
- Session-bus notification once per new unread message after the first baseline
  scan, with a five-second poll skipped while busy.
- Headless CLI: `--list` (`id<TAB>source<TAB>date<TAB>subject`), `--show <id>`,
  `--self-test`, `--version` and `--help`.
- Debian package `mailbell` with Native AOT x86-64-v3 binary, desktop entry,
  icon, man page and REUSE-compliant licence texts.
