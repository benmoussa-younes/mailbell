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
    internal Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

    internal Dictionary<string, List<string>> Directories { get; } = new(StringComparer.Ordinal);

    internal HashSet<string> Unreadable { get; } = new(StringComparer.Ordinal);

    internal void SetFile(string path, string content) =>
        Files[path] = System.Text.Encoding.UTF8.GetBytes(content);

    internal void AddFile(string directory, string name, string content)
    {
        var path = Path.Combine(directory, name);
        Files[path] = System.Text.Encoding.UTF8.GetBytes(content);
        if (!Directories.TryGetValue(directory, out var entries))
        {
            entries = [];
            Directories[directory] = entries;
        }

        entries.Add(name);
    }

    public Result<byte[]> ReadAllBytes(string path, long maxBytes)
    {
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

        return Result<byte[]>.Success(data.ToArray());
    }

    public Result<bool> Exists(string path) =>
        Result<bool>.Success(Files.ContainsKey(path));

    public Result<IReadOnlyList<string>> ListFiles(string directory) =>
        Result<IReadOnlyList<string>>.Success(
            Directories.TryGetValue(directory, out var names)
                ? [.. names.Select(name => Path.Combine(directory, name))]
                : []);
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

    public event Action<string>? MarkReadRequested;

    public event Action<string>? MarkUnreadRequested;

    public event Action<string>? DeleteRequested;

    public event Action<string>? RestoreRequested;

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

    internal void RaiseMarkRead(string id) => MarkReadRequested?.Invoke(id);

    internal void RaiseMarkUnread(string id) => MarkUnreadRequested?.Invoke(id);

    internal void RaiseDelete(string id) => DeleteRequested?.Invoke(id);

    internal void RaiseRestore(string id) => RestoreRequested?.Invoke(id);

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
