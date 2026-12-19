// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.Core.State;

public sealed class MailPreferences
{
    public bool NotificationsEnabled { get; set; } = true;

    public List<string> MutedSources { get; set; } = [];
}
