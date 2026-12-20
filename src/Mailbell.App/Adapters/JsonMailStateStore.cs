// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using Core.Platform;
using Core.Results;
using Mailbell.Core.Model;
using Mailbell.Core.State;
using Microsoft.Win32.SafeHandles;

namespace Mailbell.App.Adapters;

[SupportedOSPlatform("linux")]
internal sealed class JsonMailStateStore : IMailboxStateStore
{
    internal const long MaxStateBytes = 1_048_576;

    private const uint OwnerOnlyMode = 0x180;

    private const int LockExclusive = 2;

    private const int Interrupted = 4;

    private const int OpenReadWrite = 2;

    private const int OpenCreate = 64;

    private const int OpenNoFollow = 131_072;

    private const int OpenCloseOnExec = 524_288;

    private readonly string _path;
    private readonly IAtomicFileWriterFactory _writer;
    private readonly IFileSystem _files;
    private MailState _snapshot = new();

    internal JsonMailStateStore(string path, IAtomicFileWriterFactory writer, IFileSystem files)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(files);

        _path = path;
        _writer = writer;
        _files = files;
    }

    [DllImport("libc", EntryPoint = "flock", SetLastError = true)]
    private static extern int Flock(int fileDescriptor, int operation);

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mode);

    public Result<MailState> Load()
    {
        var loaded = ReadState();
        _snapshot = loaded.IsSuccess ? Capture(loaded.Value) : new MailState();
        return loaded;
    }

    public Result<bool> Save(MailState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        try
        {
            if (!state.HasValidLists())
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

            using var lockStream = AcquireLock();
            var current = ReadState();
            if (!current.IsSuccess)
            {
                return Result<bool>.Failure(current.Error);
            }

            var merged = MailStateMerge.Merge(_snapshot, state, current.Value);
            if (!merged.HasValidLists())
            {
                return Result<bool>.Failure(new CoreError(
                    MailboxErrorCodes.StateUnwritable,
                    "The state file is above the size limit."));
            }

            using var buffer = new MemoryStream();
            JsonSerializer.Serialize(buffer, merged, MailStateJsonContext.Default.MailState);
            if (buffer.Length > MaxStateBytes)
            {
                return Result<bool>.Failure(new CoreError(
                    MailboxErrorCodes.StateUnwritable,
                    "The state file is above the size limit."));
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
                var committed = writer.Commit();
                if (committed.IsSuccess)
                {
                    _snapshot = Capture(state);
                }

                return committed;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Failure(new CoreError(
                MailboxErrorCodes.StateUnwritable,
                "The state file could not be written."));
        }
    }

    private Result<MailState> ReadState()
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

    private SafeFileHandle AcquireLock()
    {
        var lockPath = string.Concat(_path, ".lock");
        var descriptor = Open(lockPath, OpenReadWrite | OpenCreate | OpenNoFollow | OpenCloseOnExec, OwnerOnlyMode);
        if (descriptor < 0)
        {
            throw new IOException("The state lock file could not be opened.");
        }

        var handle = new SafeFileHandle(new IntPtr(descriptor), ownsHandle: true);
        try
        {
            if (!_files.TryStatDescriptor(handle, out var status) ||
                status.Type != FileType.RegularFile ||
                status.OwnerUserId != StateDirectoryGuard.CurrentUserId ||
                (status.Mode & 0x1FF) != OwnerOnlyMode)
            {
                throw new IOException("The state lock is not owner-only.");
            }

            while (Flock(descriptor, LockExclusive) != 0)
            {
                if (Marshal.GetLastWin32Error() != Interrupted)
                {
                    throw new IOException("The state lock could not be acquired.");
                }
            }

            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static MailState Capture(MailState state) => new()
    {
        Initialized = state.Initialized,
        KnownIds = [.. state.KnownIds],
        ReadIds = [.. state.ReadIds],
        DeletedIds = [.. state.DeletedIds],
    };
}
