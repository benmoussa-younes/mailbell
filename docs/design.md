---
status: accepted
updated: 2026-12-17
reviewed: 2026-12-17
owner: Younes BENMOUSSA
sources: [docs/ux.md, docs/architecture.md]
superseded-by: null
---

# Mailbell design

## Visual system

Mailbell uses the shared Core.UI controls with the Verdant Signal
palette overridden in `src/Mailbell.App/Themes/VerdantSignal.axaml`. The
external source named by the brand stylesheet, `~/Documents/Branding/palette/palette.json`,
is not present on this host; the light values come from the installed brand
reference `/etc/opencode/report-template/report.css` and the brand skill, and
the dark values are the matching dark tokens.

| Token | Light | Dark |
|---|---|---|
| Background | `#F7F8F6` paper | `#0F1F1B` |
| Foreground | `#14201C` ink | `#D9EDE5` |
| Primary / accent | `#047857` | `#10B981` |
| Accent text | `#065F46` | `#6EE7B7` |
| Muted | `#4A5A54` | `#9DB8AD` |
| Border | `#D5DDD9` | `#2D4A3F` |
| Hover | `#E7EEEA` | `#173027` |
| Selected | `#D1FAE5` | `#1F4539` |

Type is Cantarell/Adwaita Sans, 13 px body, `ControlCornerRadius` 6 and
`SurfaceCornerRadius` 10. No product-specific chrome is introduced. The brand
mark is the deep accent square (`#047857`) with a paper envelope (`#F7F8F6`),
ink fold (`#14201C`) and a mint notification dot (`#6EE7B7`).

## Window

```
+--------------------------------------------------------------+
|  Mailbell        [search...........]  [Refresh] [Mark all]   |  header bar
|  3 unread · last scan 12:04                                  |
+-----------+--------------------------------+-----------------+
| Sources   | Messages                       | Reading pane    |
|           |                                |                 |
| All mail  | ● unattended-upgra…  12:03     | Subject         |
| 4 unread  |   root · Security updates      | From / To / Date|
|           |   Preview line ...             |                 |
| System    |                                | Body text ...   |
| 3 unread  |   cron               11:40      |                 |
| 5 total   |   root · logrotate             | Attachments:    |
|           |   Preview ...                  |  report.txt     |
|           |                                |                 |
+-----------+--------------------------------+-----------------+
```

- Header bar: product title and summary on the left, search field and action
  buttons on the right; uses Core.UI `CoreWindow` chrome.
- Sidebar (220 px): "Sources" heading, list rows with name, detail
  (`N messages`), unread badge and a warning glyph with tooltip when a source is
  unreadable. Below 1000 px of content width the sidebar is replaced by a
  compact source combo box above the list and the first column collapses to 0 px.
- Message list (360 px flexible): each row is two or three lines: line 1 has
  unread dot (8 px accent), sender (semibold when unread), right-aligned date;
  line 2 subject; line 3 muted preview truncated with ellipsis. Selected row
  uses `SelectedBrush`; hover uses `HoverBrush`.
- Reading pane (flexible): header block with subject (18 px semibold), sender,
  recipient, date; divider; scrollable body in a selectable read-only `TextBox`
  with wrapping enabled; attachment names listed as muted text only. The window
  minimum is 900x600.
- Empty state: friendly heading "No local mail", detail listing source paths,
  no action button.
- Error banner: inline muted-red strip above the list with the first failure,
  dismissible by the next successful scan.
- Busy state: thin `ProgressBar` in the header during a scan; the previous
  snapshot remains visible.

## Components

| Component | Responsibility |
|---|---|
| `MailbellView` | Passive Avalonia view, builds layout, renders snapshots, raises events |
| `SidebarRow` | Source row: name, counts, warning glyph |
| `MessageRow` | Message row: unread dot, sender, date, subject, preview |
| `ReaderPane` | Header, body text box, attachment list, mark-unread button |
| `EmptyState` | Reuse Core.UI `EmptyState` for no mail and no selection |
| `Banner` | Error strip with accessible name |

## Interaction details

- Selection model: one selected message; selecting a new source keeps the
  selected message if it is in the filtered list, otherwise clears the reader.
- Search is applied immediately on each text change; the view raises
  `SearchChanged` with the text; the presenter filters its cached snapshot.
- Mark all read applies to the current source and search filter; confirmation
  is not needed because it is reversible by marking unread and mbox is untouched.
- The reader body is read-only text, so copying is native selection; no HTML
  links are clickable. Search updates immediately on each text change.
- Notifications use the system notification service with title "Mailbell" and
  body `"{count} new local message(s): {subject}"`.

## Icons and assets

- `packaging/icons/mailbell.svg`: 512x512 emerald rounded square, cream
  envelope, small dot for notification; no font, no raster.
- No product icon font; Core.UI supplies symbolic icons.
- No screenshots are required for v1; the design is verified by headless view
  tests.
