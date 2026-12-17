// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.Core.Model;

public sealed record MailboxScan(
    IReadOnlyList<MailboxSourceInfo> Sources,
    IReadOnlyList<MailMessageSummary> Messages,
    IReadOnlyList<MailMessageSummary> NewMessages,
    IReadOnlyList<MailboxSourceError> Errors,
    DateTimeOffset ScannedAt);
