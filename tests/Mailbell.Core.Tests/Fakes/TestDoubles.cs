// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using Core.Results;
using Mailbell.Core.Model;
using Mailbell.Core.Notifications;
using Mailbell.Core.Presentation;
using Mailbell.Core.State;
using Mailbell.Core.Sources;

namespace Mailbell.Core.Tests.Fakes;

internal sealed class FakeMailboxFileSystem : IMailboxFileSystem
{
    private readonly Dictionary<string, long> _versions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _inodes = new(StringComparer.Ordinal);
    private long _nextVersion = 1;
    private long _nextInode = 1;

    internal Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

    internal Dictionary<string, List<string>> Directories { get; } = new(StringComparer.Ordinal);

    internal HashSet<string> DirectorySet { get; } = new(StringComparer.Ordinal);

    internal HashSet<string> SymbolicLinks { get; } = new(StringComparer.Ordinal);

    internal HashSet<string> Unreadable { get; } = new(StringComparer.Ordinal);

    internal int ReadCalls { get; private set; }

    internal int SliceCalls { get; private set; }

    internal long BytesRead { get; private set; }

    internal List<string> ReadPaths { get; } = [];

    internal void ResetCounts()
    {
        ReadCalls = 0;
        SliceCalls = 0;
        BytesRead = 0;
        ReadPaths.Clear();
    }

    internal void SetFile(string path, string content)
    {
        var data = System.Text.Encoding.UTF8.GetBytes(content);
        Files[path] = data;
        _inodes.TryAdd(path, _nextInode++);
        _versions[path] = NextVersion();
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Bump(directory);
        }
    }

    internal void AddDirectory(string directory)
    {
        if (DirectorySet.Add(directory))
        {
            _versions[directory] = NextVersion();
        }

        var parent = Path.GetDirectoryName(directory);
        if (!string.IsNullOrEmpty(parent))
        {
            DirectorySet.Add(parent);
            if (!Directories.TryGetValue(parent, out var entries))
            {
                entries = [];
                Directories[parent] = entries;
            }

            var name = Path.GetFileName(directory);
            if (!entries.Contains(name))
            {
                entries.Add(name);
            }

            Bump(parent);
        }
    }

    internal void AddFile(string directory, string name, string content)
    {
        AddDirectory(directory);
        var path = Path.Combine(directory, name);
        Files[path] = System.Text.Encoding.UTF8.GetBytes(content);
        _inodes.TryAdd(path, _nextInode++);
        _versions[path] = NextVersion();
        if (!Directories.TryGetValue(directory, out var entries))
        {
            entries = [];
            Directories[directory] = entries;
        }

        if (!entries.Contains(name))
        {
            entries.Add(name);
        }

        Bump(directory);
    }

    internal void AddSymbolicLink(string directory, string name)
    {
        AddDirectory(directory);
        var path = Path.Combine(directory, name);
        SymbolicLinks.Add(path);
        if (!Directories.TryGetValue(directory, out var entries))
        {
            entries = [];
            Directories[directory] = entries;
        }

        if (!entries.Contains(name))
        {
            entries.Add(name);
        }

        Bump(directory);
    }

    internal void RemoveFile(string path)
    {
        Files.Remove(path);
        _versions.Remove(path);
        _inodes.Remove(path);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            var name = Path.GetFileName(path);
            if (Directories.TryGetValue(directory, out var entries))
            {
                entries.Remove(name);
            }

            Bump(directory);
        }
    }

    internal void MoveFile(string source, string destination)
    {
        if (Files.TryGetValue(source, out var data))
        {
            var sourceDirectory = Path.GetDirectoryName(source);
            var destinationDirectory = Path.GetDirectoryName(destination);
            var version = _versions.GetValueOrDefault(source, NextVersion());
            var inode = _inodes.GetValueOrDefault(source, _nextInode++);
            Files.Remove(source);
            _versions.Remove(source);
            _inodes.Remove(source);
            Files[destination] = data;
            _versions[destination] = version;
            _inodes[destination] = inode;
            if (!string.IsNullOrEmpty(sourceDirectory))
            {
                if (Directories.TryGetValue(sourceDirectory, out var entries))
                {
                    entries.Remove(Path.GetFileName(source));
                }

                Bump(sourceDirectory);
            }

            if (!string.IsNullOrEmpty(destinationDirectory))
            {
                AddDirectory(destinationDirectory);
                if (!Directories.TryGetValue(destinationDirectory, out var entries))
                {
                    entries = [];
                    Directories[destinationDirectory] = entries;
                }

                var name = Path.GetFileName(destination);
                if (!entries.Contains(name))
                {
                    entries.Add(name);
                }

                Bump(destinationDirectory);
            }
        }
    }

    public Result<byte[]> ReadAllBytes(string path, long maxBytes)
    {
        ReadCalls++;
        ReadPaths.Add(path);
        if (Unreadable.Contains(path) || !Files.TryGetValue(path, out var data))
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceUnreadable,
                "The source is not readable."));
        }

        if (data.Length > maxBytes)
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceTooLarge,
                "The source is too large."));
        }

        BytesRead += data.Length;
        return Result<byte[]>.Success(data.ToArray());
    }

    public Result<byte[]> ReadSlice(string path, long offset, long length, long maxBytes)
    {
        ReadCalls++;
        SliceCalls++;
        ReadPaths.Add(path);
        if (Unreadable.Contains(path) || !Files.TryGetValue(path, out var data))
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceUnreadable,
                "The source is not readable."));
        }

        if (data.Length > maxBytes || length > maxBytes || offset < 0 || offset > data.Length || length > data.Length - offset)
        {
            return Result<byte[]>.Failure(new CoreError(
                MailboxErrorCodes.SourceUnreadable,
                "The source changed while reading."));
        }

        BytesRead += length;
        return Result<byte[]>.Success(data.AsSpan((int)offset, (int)length).ToArray());
    }

    public Result<bool> Exists(string path) =>
        Result<bool>.Success(Files.ContainsKey(path) || DirectorySet.Contains(path) || Directories.ContainsKey(path) || SymbolicLinks.Contains(path));

    public Result<MailboxFileStatus> GetStatus(string path)
    {
        if (Unreadable.Contains(path))
        {
            return Result<MailboxFileStatus>.Success(new MailboxFileStatus(
                MailboxEntryKind.Other,
                0,
                NextVersion(),
                0,
                0));
        }

        if (SymbolicLinks.Contains(path))
        {
            return Result<MailboxFileStatus>.Success(new MailboxFileStatus(MailboxEntryKind.SymbolicLink, 0, 0, 0, 0));
        }

        if (Files.TryGetValue(path, out var data))
        {
            return Result<MailboxFileStatus>.Success(new MailboxFileStatus(
                MailboxEntryKind.RegularFile,
                data.Length,
                _versions.GetValueOrDefault(path, 1),
                _inodes.GetValueOrDefault(path, 1),
                1));
        }

        if (DirectorySet.Contains(path) || Directories.ContainsKey(path))
        {
            return Result<MailboxFileStatus>.Success(new MailboxFileStatus(
                MailboxEntryKind.Directory,
                0,
                _versions.GetValueOrDefault(path, 1),
                StableHash(path),
                1));
        }

        return Result<MailboxFileStatus>.Success(new MailboxFileStatus(MailboxEntryKind.Missing, 0, 0, 0, 0));
    }

    public Result<IReadOnlyList<string>> ListFiles(string directory) =>
        Result<IReadOnlyList<string>>.Success(
            Directories.TryGetValue(directory, out var names)
                ? [.. names.Select(name => Path.Combine(directory, name))]
                : []);

    public Result<IReadOnlyList<MailboxDirectoryEntry>> ListEntries(string directory)
    {
        if (!Directories.TryGetValue(directory, out var names))
        {
            return Result<IReadOnlyList<MailboxDirectoryEntry>>.Success([]);
        }

        var entries = new List<MailboxDirectoryEntry>(names.Count);
        foreach (var name in names)
        {
            var path = Path.Combine(directory, name);
            var kind = SymbolicLinks.Contains(path)
                ? MailboxEntryKind.SymbolicLink
                : Files.ContainsKey(path)
                    ? MailboxEntryKind.RegularFile
                    : DirectorySet.Contains(path) || Directories.ContainsKey(path)
                        ? MailboxEntryKind.Directory
                        : MailboxEntryKind.Other;
            entries.Add(new MailboxDirectoryEntry(name, kind));
        }

        return Result<IReadOnlyList<MailboxDirectoryEntry>>.Success(entries);
    }

    private long NextVersion() => _nextVersion++;

    private void Bump(string path)
    {
        _versions[path] = NextVersion();
        var current = Path.GetDirectoryName(path);
        while (!string.IsNullOrEmpty(current))
        {
            _versions[current] = NextVersion();
            current = Path.GetDirectoryName(current);
        }
    }

    private static long StableHash(string value)
    {
        var hash = 17L;
        foreach (var character in value)
        {
            hash = (hash * 31) + character;
        }

        return Math.Abs(hash);
    }
}

internal sealed class MemoryStateStore : IMailboxStateStore
{
    private byte[]? _content;

    internal int Saves { get; private set; }

    internal bool FailSave { get; set; }

    internal bool FailLoad { get; set; }

    internal string? CorruptContent { get; set; }

    internal void SetState(MailState state) =>
        _content = JsonSerializer.SerializeToUtf8Bytes(state, MailStateJsonContext.Default.MailState);

    public Result<MailState> Load()
    {
        if (FailLoad)
        {
            return Result<MailState>.Failure(new CoreError(
                MailboxErrorCodes.StateUnreadable,
                "The state is corrupt."));
        }

        if (CorruptContent is not null)
        {
            var state = JsonSerializer.Deserialize(CorruptContent, MailStateJsonContext.Default.MailState);
            return state is null
                ? Result<MailState>.Failure(new CoreError(MailboxErrorCodes.StateUnreadable, "The state is empty."))
                : Result<MailState>.Success(state);
        }

        if (_content is null)
        {
            return Result<MailState>.Success(new MailState());
        }

        var loaded = JsonSerializer.Deserialize(_content, MailStateJsonContext.Default.MailState);
        return loaded is null
            ? Result<MailState>.Failure(new CoreError(MailboxErrorCodes.StateUnreadable, "The state is empty."))
            : Result<MailState>.Success(loaded);
    }

    public Result<bool> Save(MailState state)
    {
        if (FailSave)
        {
            return Result<bool>.Failure(new CoreError(
                MailboxErrorCodes.StateUnwritable,
                "The state is not writable."));
        }

        _content = JsonSerializer.SerializeToUtf8Bytes(state, MailStateJsonContext.Default.MailState);
        Saves++;
        return Result<bool>.Success(true);
    }
}

internal sealed class FakeNotifier : INotifier
{
    internal List<(string Title, string Body)> Notifications { get; } = [];

    public Task NotifyAsync(string title, string body, CancellationToken cancellationToken = default)
    {
        Notifications.Add((title, body));
        return Task.CompletedTask;
    }
}

internal sealed class FakeMailboxView : IMailboxView
{
    internal MailboxViewSnapshot? LastSnapshot { get; private set; }

    internal List<MailboxViewSnapshot> Snapshots { get; } = [];

    internal bool Busy { get; private set; }

    internal bool ThrowOnBusy { get; set; }

    internal string? Error { get; private set; }

    public event Action? RefreshRequested;

    public event Action<string?>? SourceSelected;

    public event Action<string?>? MessageSelected;

    public event Action<string>? SearchChanged;

    public event Action<IReadOnlyList<string>>? MarkReadRequested;

    public event Action<IReadOnlyList<string>>? MarkUnreadRequested;

    public event Action<IReadOnlyList<string>>? DeleteRequested;

    public event Action<IReadOnlyList<string>>? RestoreRequested;

    public event Action? MarkAllReadRequested;

    public event Action? ShowDeletedToggled;

    public event Action? UndoRequested;

    public void ShowSnapshot(MailboxViewSnapshot snapshot)
    {
        LastSnapshot = snapshot;
        Snapshots.Add(snapshot);
    }

    public void SetBusy(bool busy)
    {
        if (ThrowOnBusy)
        {
            throw new InvalidOperationException("busy failure");
        }

        Busy = busy;
    }

    public void ShowError(CoreError error) => Error = error.Message;

    public void SetError(string? message) => Error = message;

    internal void RaiseRefresh() => RefreshRequested?.Invoke();

    internal void RaiseSourceSelected(string? path) => SourceSelected?.Invoke(path);

    internal void RaiseMessageSelected(string? id) => MessageSelected?.Invoke(id);

    internal void RaiseSearchChanged(string text) => SearchChanged?.Invoke(text);

    internal void RaiseMarkRead(string id) => MarkReadRequested?.Invoke([id]);

    internal void RaiseMarkUnread(string id) => MarkUnreadRequested?.Invoke([id]);

    internal void RaiseDelete(string id) => DeleteRequested?.Invoke([id]);

    internal void RaiseRestore(string id) => RestoreRequested?.Invoke([id]);

    internal void RaiseMarkAllRead() => MarkAllReadRequested?.Invoke();

    internal void RaiseShowDeletedToggled() => ShowDeletedToggled?.Invoke();

    internal void RaiseUndo() => UndoRequested?.Invoke();
}

internal sealed class FixedTimeProvider : TimeProvider
{
    internal FixedTimeProvider(DateTimeOffset now) => Now = now;

    internal DateTimeOffset Now { get; set; }

    public override DateTimeOffset GetUtcNow() => Now;
}

internal static class Samples
{
    internal static string Message(
        string sender,
        string subject,
        string body,
        string date = "Mon, 01 Jan 2026 10:00:00 +0000",
        string envelope = "From sender@example.test Mon Jan  1 10:00:00 2026") =>
        string.Concat(
            envelope, "\n",
            "From: ", sender, "\n",
            "To: younes@example.test\n",
            "Subject: ", subject, "\n",
            "Date: ", date, "\n",
            "\n",
            body, "\n");

    internal static string ParseOne(string raw) =>
        raw;
}
