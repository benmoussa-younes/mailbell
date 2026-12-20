// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.App.Cli;

internal sealed record CliCommand(
    CliVerb Verb,
    bool Json,
    bool NoState,
    bool Unread,
    bool IncludeHidden,
    string? SourcePath,
    int Limit,
    IReadOnlyList<string> Arguments);
