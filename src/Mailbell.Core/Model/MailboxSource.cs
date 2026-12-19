// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.Core.Model;

public enum MailboxSourceKind
{
    Mbox,
    Maildir,
}

public sealed record MailboxSource(
    string Name,
    string Path,
    MailboxSourceKind Kind = MailboxSourceKind.Mbox);
