// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Core.Results;

namespace Mailbell.Core.Sources;

public interface IMailboxFileSystem
{
    Result<byte[]> ReadAllBytes(string path, long maxBytes);

    Result<byte[]> ReadSlice(string path, long offset, long length, long maxBytes);

    Result<bool> Exists(string path);

    Result<MailboxFileStatus> GetStatus(string path);

    Result<IReadOnlyList<string>> ListFiles(string directory);

    Result<IReadOnlyList<MailboxDirectoryEntry>> ListEntries(string directory);
}
