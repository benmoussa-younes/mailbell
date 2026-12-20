# Security policy

## Reporting a vulnerability

Report a vulnerability privately to Younes BENMOUSSA at
<younes.benmoussa@bit-crafts.com>. Do not open a public issue for a security
problem. Include the affected version, the command or file that triggers it and
the expected impact. You will receive an acknowledgement within seven days.

## Scope

Mail Bell runs unprivileged as the local user. It parses untrusted local mbox
and Maildir content and reads local files on the user's behalf.

In scope:

- Parser memory or CPU exhaustion, path escape through a symbolic link or crafted source, HTML or attachment execution, state/preferences permission or link attacks, notification content injection.
- Read-only guarantees for mbox files and Maildir files/directories.

Out of scope: an attacker who already controls the user's account or can write
the user's mbox or Maildir files.

## Bounds

- mbox: at most 64 MiB per source, 2 MiB per message, 10,000 messages parsed per source, and 5,000 newest summaries retained; large sources are scanned through bounded slices instead of one in-memory read.
- Parser: at most 512 header lines, 64 KiB per header line, 128 multipart parts, and 64 attachments; over-budget or malformed messages are skipped with an error.
- Maildir: `~/Maildir` and `~/.maildir` roots, up to 256 Maildir sources, `cur` and `new` regular files only, 2 MiB per file, 10,000 files parsed per folder; `tmp` is never read and symbolic links are refused.
- Maildir files are never moved, renamed, flagged, deleted or modified; read and hidden state live in `state.json`.
- State and preferences are owner-only (`0600` in a `0700` directory), read no-follow, bounded to 1 MiB and written atomically; state writes serialize on an owner-only lock file and merge concurrent changes; the state path resolves from the effective uid, never `SUDO_USER`, and ignores `XDG_STATE_HOME` not owned by the effective uid.
- Notification text is single-line and capped; the application starts no external process and uses no network beyond the local session bus.
