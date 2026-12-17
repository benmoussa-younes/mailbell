// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.Core.Model;

public sealed record MailMessageContent(
    string Id,
    string Subject,
    string From,
    string To,
    string DateText,
    string Body,
    IReadOnlyList<string> Attachments,
    bool IsHtmlConverted);
