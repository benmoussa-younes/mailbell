// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.Core.Mbox;

public sealed record ParsedMessage(
    string MessageId,
    string From,
    string To,
    string Subject,
    DateTimeOffset? Date,
    string Body,
    IReadOnlyList<string> Attachments,
    bool IsHtmlConverted,
    int SizeBytes,
    string DateText = "",
    string MessageIdHeader = "");
