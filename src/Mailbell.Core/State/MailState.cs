// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.Core.State;

public sealed class MailState
{
    public bool Initialized { get; set; }

    public List<string> KnownIds { get; set; } = [];

    public List<string> ReadIds { get; set; } = [];

    public List<string> DeletedIds { get; set; } = [];
}
