// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.Core.Model;

public static class MailboxErrorCodes
{
    public const string SourceUnreadable = "mailbox.source_unreadable";

    public const string SourceRefused = "mailbox.source_refused";

    public const string SourceTooLarge = "mailbox.source_too_large";

    public const string MessageTooLarge = "mailbox.message_too_large";

    public const string MessageMalformed = "mailbox.message_malformed";

    public const string MessageNotFound = "mailbox.message_not_found";

    public const string StateUnreadable = "mailbox.state_unreadable";

    public const string StateUnwritable = "mailbox.state_unwritable";
}
