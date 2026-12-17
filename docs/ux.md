---
status: accepted
updated: 2026-12-17
reviewed: 2026-12-17
owner: Younes BENMOUSSA
sources: [docs/specification.md, docs/design.md]
superseded-by: null
---

# Mailbell user experience

## Entry points

- **Desktop**: the GNOME application grid entry "Mailbell" with the envelope
  icon launches the window.
- **Terminal**: `mailbell` launches the GUI; `mailbell --list` and
  `mailbell --show <id>` serve headless inspection; `mailbell --help` lists the
  options.
- **Second launch**: Core's single-instance socket signals a running instance,
  which shows its window; the second process exits 0.

## First run

1. The window opens with a three-column layout: sources on the left, messages
   in the middle, reading pane on the right.
2. The source list shows "All mail" and each discovered source that exists:
   for example "younes-benmoussa" for `/var/mail/younes-benmoussa`.
3. Existing messages are listed and the first scan is recorded as baseline.
   No toast is shown for mail that existed before the first launch.
4. If no source has messages, the message list shows an empty state that names
   the paths Mailbell looked at and the `--source` option.

## Reading mail

1. Click a message: it is shown in the reading pane with subject, sender,
   recipient, date and text body.
2. Selecting a message marks it read immediately; its unread dot disappears
   and the unread count drops.
3. The header toolbar groups glyph buttons: refresh; mark read and mark unread
   for the selected message; hide and restore; mark all read and the "Show
   hidden messages" toggle. Each button carries a tooltip and an accessible
   name, and is enabled only when it applies to the selection.
4. "Mark unread" restores unread state without touching the mbox; "Mark read"
   sets it back.
5. "Hide message" removes the selected message from Mailbell without touching
   the mbox: its id is stored in `state.json`, the list, counts, CLI output and
   notifications ignore it, and the reader clears.
6. "Show hidden messages" lists hidden messages dimmed with a "hidden"
   accessible label; selecting one enables "Restore message".
7. "Mark all read" clears every unread message of the current filter,
   excluding hidden messages.
8. The preview has a maximum width for comfortable reading; long lines wrap.

## Filtering and search

- Clicking a source in the sidebar filters the list to that source; clicking
  "All mail" clears the source filter. Each row shows unread/total counts.
- The search box sits above the message list; typing in it filters by sender,
  subject and preview, case-insensitively, within the selected source.
  Clearing the search restores the full list.
- Dragging the separator between the message list and the reading pane resizes
  the list (minimum 220 px; the reading pane keeps at least 280 px).
- The header shows the unread count (`N unread · N total`), the last scan time
  and the current error, if any.

## New mail

- While the window is open, Mailbell rescans every five seconds and on the
  refresh button.
- When the scan finds unread messages not seen in an earlier scan, the count in
  the header updates and one session-bus notification names the number and the
  newest subject, for example `1 new local message: Security update`.
- Each message is notified once: the known id set is persisted before the
  notification, so a restart or a second scan does not repeat it. Hidden
  messages never produce a notification.
- The first ever launch only records the baseline and sends no toast. Messages
  that arrive while the application is closed are notified on the next launch.
- A poll does not start while another operation is in flight, so a manual
  refresh and the five-second timer never double-notify.

## Errors and degraded states

- An unreadable, symlinked or non-regular source appears in the source row
  with a warning marker and a tooltip; other sources still list and read
  normally.
- If every source fails, the message list keeps the last good snapshot and the
  error banner names the first failure. A corrupt state file adds a state error
  to the banner and starts a new baseline.
- If reading a selected message fails, the reading pane is cleared and a short
  error is shown; selecting another message retries. A read result that arrives
  after the selection changed is discarded, so the reader never shows a message
  other than the selected one.
- State persistence failures are shown in the error banner and logged; the
  window continues working without read persistence.

## Keyboard and accessibility

- Tab order: sidebar, search, message list, header toolbar, reader body.
- The application menu offers Refresh (`F5` hint), Mark all read and Search
  (`Ctrl+F` hint); the standard window close quits.
- Controls have accessible names; each toolbar glyph exposes its action as
  accessible name and tooltip; the message row exposes subject, sender, date
  and read, unread or hidden state to assistive technology.
- The window minimum size is 900x600; below 1000 px of content width the sidebar
  collapses to a compact source selector above the list, keeping the list and
  reader usable.
- Light and dark system themes are followed through Core.UI tokens.
- The reader body is a read-only text box with wrapping enabled and native text
  selection.

## Non-goals in the UI

- No compose, reply, forward, physical delete from the mbox, move or
  mark-as-spam action; hiding is logical and reversible.
- No attachment opening, saving or preview.
- No link click-through from mail bodies and no image loading.
- No account setup or network configuration.
