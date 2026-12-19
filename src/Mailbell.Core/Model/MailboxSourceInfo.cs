// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.Core.Model;

public sealed record MailboxSourceInfo(
    string Name,
    string Path,
    bool IsReadable,
    int MessageCount,
    int UnreadCount,
    string? Error,
    MailboxSourceKind Kind = MailboxSourceKind.Mbox);
