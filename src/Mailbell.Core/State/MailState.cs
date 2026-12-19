// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.Core.State;

public sealed class MailState
{
    public const int MaxIdLength = 32;

    public const int MaxTotalEntries = 26_000;

    public bool Initialized { get; set; }

    public List<string> KnownIds { get; set; } = [];

    public List<string> ReadIds { get; set; } = [];

    public List<string> DeletedIds { get; set; } = [];

    public bool HasValidLists() =>
        KnownIds is not null &&
        ReadIds is not null &&
        DeletedIds is not null &&
        KnownIds.Count + ReadIds.Count + DeletedIds.Count <= MaxTotalEntries &&
        KnownIds.All(static id => !string.IsNullOrWhiteSpace(id) && id.Length <= MaxIdLength) &&
        ReadIds.All(static id => !string.IsNullOrWhiteSpace(id) && id.Length <= MaxIdLength) &&
        DeletedIds.All(static id => !string.IsNullOrWhiteSpace(id) && id.Length <= MaxIdLength);
}
