# Changelog

## [0.2.0] — 2026-12-19

- Add read-only Maildir support: `~/Maildir` and `~/.maildir` roots plus
  Maildir++ `.*` folders, `cur`/`new` only (`tmp` never read), stable message
  ids across `new` to `cur` moves, and `S` flag seeding on first discovery.
- Add the source selector/filter with source-scoped search, counts and
  Mark all read, and per-source notification mute in Preferences.
- Performance: single-pass indexed body search, per-source read index,
  debounced and cancellable search, stat-based scan cache, dirty-only state
  saves, 30 s polling fallback, one read/parse per source, and a bounded
  low-allocation parser.
- UI: virtualized message list with an `ItemsSource` template, fixed-height
  rows, lightweight `SelectableTextBlock` reader, and batched multi-select
  actions/undo with one state save and one publish.
- Security and correctness: owner-only bounded preferences/state loaders,
  notification source/title sanitizing, D-Bus timeouts and disposal, parser
  header/attachment/multipart/message budgets, newest-first truncation tie-break,
  and state retention for messages beyond the 5000-summary window.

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
