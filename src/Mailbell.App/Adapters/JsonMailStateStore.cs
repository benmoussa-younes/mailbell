// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.Versioning;
using System.Text.Json;
using Core.Platform;
using Core.Results;
using Mailbell.Core.Model;
using Mailbell.Core.State;

namespace Mailbell.App.Adapters;

[SupportedOSPlatform("linux")]
internal sealed class JsonMailStateStore : IMailboxStateStore
{
    internal const long MaxStateBytes = 1_048_576;

    private const uint OwnerOnlyMode = 0x180;

    private readonly string _path;
    private readonly IAtomicFileWriterFactory _writer;
    private readonly IFileSystem _files;

    internal JsonMailStateStore(string path, IAtomicFileWriterFactory writer, IFileSystem files)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(files);

        _path = path;
        _writer = writer;
        _files = files;
    }

    public Result<MailState> Load()
    {
        if (!_files.TryStat(_path, out var status))
        {
            return Result<MailState>.Success(new MailState());
        }

        if (status.Type != FileType.RegularFile)
        {
            return Result<MailState>.Failure(new CoreError(
                MailboxErrorCodes.StateUnreadable,
                "The state file is not a regular file."));
        }

        if (status.Size > MaxStateBytes)
        {
            return Result<MailState>.Failure(new CoreError(
                MailboxErrorCodes.StateUnreadable,
                "The state file is above the size limit."));
        }

        if (status.OwnerUserId != StateDirectoryGuard.CurrentUserId ||
            (status.Mode & 0x1FF) != OwnerOnlyMode)
        {
            return Result<MailState>.Failure(new CoreError(
                MailboxErrorCodes.StateUnreadable,
                "The state file is not owner-only."));
        }

        if (!_files.TryOpenRead(_path, noFollow: true, out var handle) || handle is null)
        {
            return Result<MailState>.Failure(new CoreError(
                MailboxErrorCodes.StateUnreadable,
                "The state file could not be opened."));
        }

        if (!_files.TryStatDescriptor(handle, out var opened))
        {
            handle.Dispose();
            return Result<MailState>.Failure(new CoreError(
                MailboxErrorCodes.StateUnreadable,
                "The state file status could not be read."));
        }

        if (opened.Type != FileType.RegularFile ||
            opened.Size > MaxStateBytes ||
            opened.OwnerUserId != StateDirectoryGuard.CurrentUserId ||
            (opened.Mode & 0x1FF) != OwnerOnlyMode)
        {
            handle.Dispose();
            return Result<MailState>.Failure(new CoreError(
                MailboxErrorCodes.StateUnreadable,
                "The state file changed while opening and was refused."));
        }

        try
        {
            using var stream = new FileStream(handle, FileAccess.Read, 4_096, isAsync: false);
            var buffer = new byte[(int)opened.Size];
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

            var state = JsonSerializer.Deserialize(
                buffer.AsSpan(0, total),
                MailStateJsonContext.Default.MailState);
            if (state is null)
            {
                return Result<MailState>.Failure(new CoreError(
                    MailboxErrorCodes.StateUnreadable,
                    "The state file is empty."));
            }

            return state.HasValidLists()
                ? Result<MailState>.Success(state)
                : Result<MailState>.Failure(new CoreError(
                    MailboxErrorCodes.StateUnreadable,
                    "The state file could not be parsed."));
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return Result<MailState>.Failure(new CoreError(
                MailboxErrorCodes.StateUnreadable,
                "The state file could not be parsed."));
        }
    }

    public Result<bool> Save(MailState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        try
        {
            using var buffer = new MemoryStream();
            JsonSerializer.Serialize(buffer, state, MailStateJsonContext.Default.MailState);
            if (buffer.Length > MaxStateBytes)
            {
                return Result<bool>.Failure(new CoreError(
                    MailboxErrorCodes.StateUnwritable,
                    "The state file is above the size limit."));
            }

            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                _writer.EnsureDirectory(directory, ownerOnly: true);
            }

            var created = _writer.Create(_path, new AtomicFileOptions { OwnerOnly = true });
            if (!created.TryGetValue(out var writer))
            {
                return Result<bool>.Failure(created.Error);
            }

            using (writer)
            {
                buffer.Position = 0;
                buffer.CopyTo(writer.Stream);
                return writer.Commit();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Failure(new CoreError(
                MailboxErrorCodes.StateUnwritable,
                "The state file could not be written."));
        }
    }
}
