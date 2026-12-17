// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.Core.Model;

public sealed record MailMessageSummary(
    string Id,
    string SourcePath,
    string SourceName,
    int Index,
    string From,
    string To,
    string Subject,
    DateTimeOffset? Date,
    string Preview,
    int SizeBytes,
    bool IsRead,
    bool IsDeleted = false);
