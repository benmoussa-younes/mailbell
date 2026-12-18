// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.Core.Presentation;

public sealed record MailSourceItem(
    string? Path,
    string Name,
    string Detail,
    int UnreadCount,
    int TotalCount,
    bool IsAll,
    bool HasError,
    string? Error);

public sealed record MailMessageItem(
    string Id,
    string SourceName,
    string From,
    string Subject,
    string Preview,
    string DateText,
    bool IsRead,
    bool IsDeleted = false);

public sealed record MailReaderModel(
    string Id,
    string Subject,
    string From,
    string To,
    string DateText,
    string Body,
    IReadOnlyList<string> Attachments,
    bool IsHtmlConverted);

public sealed record MailboxViewSnapshot(
    IReadOnlyList<MailSourceItem> Sources,
    IReadOnlyList<MailMessageItem> Messages,
    string? SelectedSourcePath,
    string? SelectedMessageId,
    string SearchText,
    int UnreadCount,
    int TotalCount,
    string StatusText,
    string? Error,
    MailReaderModel? Reader,
    bool ShowDeleted = false,
    string? UndoLabel = null);
