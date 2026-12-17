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

    public Result<bool> Exists(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (new FileInfo(path).LinkTarget is not null)
        {
            return Result<bool>.Success(true);
        }

        return Result<bool>.Success(_files.TryStat(path, out _));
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
}
