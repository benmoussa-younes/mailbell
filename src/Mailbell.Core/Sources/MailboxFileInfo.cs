// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.Core.Sources;

public enum MailboxEntryKind
{
    Missing,
    RegularFile,
    Directory,
    SymbolicLink,
    Other,
}

public sealed record MailboxFileStatus(
    MailboxEntryKind Kind,
    long Size,
    long ModifiedTicks,
    long Inode,
    long Device);

public sealed record MailboxDirectoryEntry(string Name, MailboxEntryKind Kind);
