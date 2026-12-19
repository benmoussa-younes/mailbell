// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.Versioning;
using Core.Platform;
using Core.Results;
using Mailbell.Core.Model;
using Mailbell.Core.Sources;

namespace Mailbell.App.Adapters;

[SupportedOSPlatform("linux")]
internal sealed class LinuxMailboxFileSystem : IMailboxFileSystem
{
    private readonly IFileSystem _files;

    internal LinuxMailboxFileSystem(IFileSystem files)
    {
        ArgumentNullException.ThrowIfNull(files);
        _files = files;
    }

    public Result<byte[]> ReadAllBytes(string path, long maxBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        var name = Path.GetFileName(path);
        if (new FileInfo(path).LinkTarget is not null)
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceRefused,
                $"The source '{name}' is a symbolic link and was refused."));
        }

        if (!_files.TryStat(path, out var initial))
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceUnreadable,
                $"The source '{name}' does not exist or cannot be read."));
        }

        if (initial.Type == FileType.SymbolicLink)
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceRefused,
                $"The source '{name}' is a symbolic link and was refused."));
        }

        if (initial.Type != FileType.RegularFile)
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceRefused,
                $"The source '{name}' is not a regular file and was refused."));
        }

        if (initial.Size > maxBytes)
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceTooLarge,
                $"The source '{name}' is above the size limit and was skipped."));
        }

        if (!_files.TryOpenRead(path, noFollow: true, out var handle) || handle is null)
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceUnreadable,
                $"The source '{name}' could not be opened for reading."));
        }

        if (!_files.TryStatDescriptor(handle, out var status))
        {
            handle.Dispose();
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceUnreadable,
                $"The source '{name}' status could not be read."));
        }

        if (status.Type != FileType.RegularFile || status.Size > maxBytes)
        {
            handle.Dispose();
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceRefused,
                $"The source '{name}' changed type or size while opening and was refused."));
        }

        try
        {
            using var stream = new FileStream(handle, FileAccess.Read, 65_536, isAsync: false);
            var buffer = new byte[(int)status.Size];
            var total = 0;
            while (total < buffer.Length)
            {
                var read = stream.Read(buffer, total, buffer.Length - total);
                if (read == 0)
                {
                    break;
                }

                total += read;
            }

            if (total != buffer.Length)
            {
                Array.Resize(ref buffer, total);
            }

            return Result<byte[]>.Success(buffer);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceUnreadable,
                $"The source '{name}' could not be read."));
        }
    }

    public Result<byte[]> ReadSlice(string path, long offset, long length, long maxBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        var name = Path.GetFileName(path);
        if (length > maxBytes || offset > maxBytes - length)
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceTooLarge,
                $"The source '{name}' is above the size limit and was skipped."));
        }

        if (new FileInfo(path).LinkTarget is not null)
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceRefused,
                $"The source '{name}' is a symbolic link and was refused."));
        }

        if (!_files.TryStat(path, out var initial) || initial.Type != FileType.RegularFile)
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceUnreadable,
                $"The source '{name}' is not readable."));
        }

        if (initial.Size > maxBytes)
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceTooLarge,
                $"The source '{name}' is above the size limit and was skipped."));
        }

        if (!_files.TryOpenRead(path, noFollow: true, out var handle) || handle is null)
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceUnreadable,
                $"The source '{name}' could not be opened for reading."));
        }

        if (!_files.TryStatDescriptor(handle, out var status))
        {
            handle.Dispose();
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceUnreadable,
                $"The source '{name}' status could not be read."));
        }

        if (status.Type != FileType.RegularFile ||
            status.Size > maxBytes ||
            offset > status.Size ||
            length > status.Size - offset)
        {
            handle.Dispose();
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceUnreadable,
                $"The source '{name}' changed while reading."));
        }

        try
        {
            using var stream = new FileStream(handle, FileAccess.Read, 65_536, isAsync: false);
            if (offset > 0)
            {
                stream.Seek(offset, SeekOrigin.Begin);
            }

            var buffer = new byte[(int)length];
            var total = 0;
            while (total < buffer.Length)
            {
                var read = stream.Read(buffer, total, buffer.Length - total);
                if (read == 0)
                {
                    break;
                }

                total += read;
            }

            if (total != buffer.Length)
            {
                return Result<byte[]>.Failure(new CoreError(
                    MailboxErrorCodes.SourceUnreadable,
                    $"The source '{name}' changed while reading."));
            }

            return Result<byte[]>.Success(buffer);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceUnreadable,
                $"The source '{name}' could not be read."));
        }
    }

    public Result<bool> Exists(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (new FileInfo(path).LinkTarget is not null)
        {
            return Result<bool>.Success(true);
        }

        return Result<bool>.Success(_files.TryStat(path, out _));
    }

    public Result<MailboxFileStatus> GetStatus(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (new FileInfo(path).LinkTarget is not null)
        {
            return Result<MailboxFileStatus>.Success(
                new MailboxFileStatus(MailboxEntryKind.SymbolicLink, 0, 0, 0, 0));
        }

        if (!_files.TryStat(path, out var status))
        {
            return Result<MailboxFileStatus>.Success(
                new MailboxFileStatus(MailboxEntryKind.Missing, 0, 0, 0, 0));
        }

        var kind = status.Type switch
        {
            FileType.RegularFile => MailboxEntryKind.RegularFile,
            FileType.Directory => MailboxEntryKind.Directory,
            FileType.SymbolicLink => MailboxEntryKind.SymbolicLink,
            _ => MailboxEntryKind.Other,
        };
        return Result<MailboxFileStatus>.Success(new MailboxFileStatus(
            kind,
            status.Size,
            status.MtimeNanoseconds,
            unchecked((long)status.Inode),
            unchecked((long)status.Device)));
    }

    public Result<IReadOnlyList<string>> ListFiles(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        if (!_files.TryOpenDirectory(directory, out var handle) || handle is null)
        {
            return Result<IReadOnlyList<string>>.Success([]);
        }

        using (handle)
        {
            var files = new List<string>();
            using var reader = handle.Enumerate();
            while (reader.TryRead(out var entry))
            {
                var candidate = entry.Type is FileType.RegularFile or FileType.SymbolicLink;
                if (candidate && !string.IsNullOrEmpty(entry.Name))
                {
                    files.Add(Path.Combine(directory, entry.Name));
                }
            }

            return Result<IReadOnlyList<string>>.Success(files);
        }
    }

    public Result<IReadOnlyList<MailboxDirectoryEntry>> ListEntries(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        if (!_files.TryOpenDirectory(directory, out var handle) || handle is null)
        {
            return Result<IReadOnlyList<MailboxDirectoryEntry>>.Success([]);
        }

        using (handle)
        {
            var entries = new List<MailboxDirectoryEntry>();
            using var reader = handle.Enumerate();
            while (reader.TryRead(out var entry))
            {
                if (string.IsNullOrEmpty(entry.Name) ||
                    string.Equals(entry.Name, ".", StringComparison.Ordinal) ||
                    string.Equals(entry.Name, "..", StringComparison.Ordinal))
                {
                    continue;
                }

                var kind = entry.Type switch
                {
                    FileType.RegularFile => MailboxEntryKind.RegularFile,
                    FileType.Directory => MailboxEntryKind.Directory,
                    FileType.SymbolicLink => MailboxEntryKind.SymbolicLink,
                    _ => MailboxEntryKind.Other,
                };
                entries.Add(new MailboxDirectoryEntry(entry.Name, kind));
            }

            return Result<IReadOnlyList<MailboxDirectoryEntry>>.Success(entries);
        }
    }
}
