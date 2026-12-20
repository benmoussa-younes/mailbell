// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.Core.Model;

namespace Mailbell.App.Cli;

internal sealed record CliSourceDto(
    string Name,
    string Path,
    string Kind,
    bool Readable,
    int MessageCount,
    int UnreadCount,
    string? Error);

internal sealed record CliMessageRow(int Number, MailMessageSummary Message);

internal sealed record CliMessageDto(
    int Number,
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
    bool IsHidden);

internal sealed record CliReadDto(
    string Id,
    string Subject,
    string From,
    string To,
    string Date,
    string Body,
    IReadOnlyList<string> Attachments,
    bool IsHtmlConverted);

internal sealed record CliMutationDto(string Command, int Changed);
