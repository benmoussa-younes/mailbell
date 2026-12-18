# Changelog

## [0.1.0] — 2026-12-17

- Initial release of Mail Bell, a lightweight desktop viewer for local system
  and home mbox mail on Debian, built on Core v0.5.0 with the shared Verdant
  Signal theme.
- Discovers `/var/mail/<user>`, `~/Mail/*`, `~/mail/*`, `~/mbox` and
  `~/Mailbox`; lists and searches messages with multi-select, select-all,
  deselect-all, logical hide/restore and undo.
- Plain-text reader for mboxo/mboxrd, folded and encoded headers,
  quoted-printable, base64, nested multipart, HTML-to-text and attachment
  names only.
- Read-only mbox model: read and hidden state live in owner-only `state.json`;
  canonical content-hash message ids ignore `Status`/`X-Status`.
- inotify-based source watching with rotation handling and polling fallback,
  full-body search, keyboard navigation, notification summaries, Preferences and About dialogs.
- Session-bus notifications never spawn external commands; the mbox is never
  modified and the app never uses the network.
- Debian package `mailbell` with Native AOT x86-64-v3 binary, desktop entry,
  Mail Bell icon, man page and REUSE-compliant licence texts.
