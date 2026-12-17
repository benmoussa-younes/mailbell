# Security policy

## Reporting a vulnerability

Report a vulnerability privately to Younes BENMOUSSA at
<younes.benmoussa@bit-crafts.com>. Do not open a public issue for a security
problem. Include the affected version, the command or file that triggers it and
the expected impact. You will receive an acknowledgement within seven days.

## Scope

Mailbell runs unprivileged as the local user. It parses untrusted local mbox
content and reads local files on the user's behalf. In scope: parser memory or
CPU exhaustion, path escape through a symbolic link or crafted source, HTML or
attachment execution, state file permission or link attacks, and notification
content injection. Out of scope: an attacker who already controls the user's
account or can write the user's mbox files.
