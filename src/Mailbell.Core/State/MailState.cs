// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.Core.State;

public sealed class MailState
{
    public bool Initialized { get; set; }

    public List<string> KnownIds { get; set; } = [];

    public List<string> ReadIds { get; set; } = [];

    public List<string> DeletedIds { get; set; } = [];

    public bool HasValidLists() =>
        KnownIds is not null &&
        ReadIds is not null &&
        DeletedIds is not null &&
        KnownIds.All(static id => !string.IsNullOrWhiteSpace(id)) &&
        ReadIds.All(static id => !string.IsNullOrWhiteSpace(id)) &&
        DeletedIds.All(static id => !string.IsNullOrWhiteSpace(id));
}
