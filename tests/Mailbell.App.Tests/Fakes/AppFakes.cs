// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using System.Text.Json;
using Core.Results;
using Mailbell.Core.Model;
using Mailbell.Core.State;
using Mailbell.Core.Sources;

namespace Mailbell.App.Tests.Fakes;

internal sealed class FakeMailboxFileSystem : IMailboxFileSystem
{
    internal Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

    internal Dictionary<string, List<string>> Directories { get; } = new(StringComparer.Ordinal);

    internal HashSet<string> Unreadable { get; } = new(StringComparer.Ordinal);

    internal void SetFile(string path, string content) =>
        Files[path] = Encoding.UTF8.GetBytes(content);

    internal void AddFile(string directory, string name, string content)
    {
        var path = Path.Combine(directory, name);
        Files[path] = Encoding.UTF8.GetBytes(content);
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

    public Result<bool> Exists(string path) => Result<bool>.Success(Files.ContainsKey(path));

    public Result<IReadOnlyList<string>> ListFiles(string directory) =>
        Result<IReadOnlyList<string>>.Success(
            Directories.TryGetValue(directory, out var names)
                ? [.. names.Select(name => Path.Combine(directory, name))]
                : []);
}

internal sealed class MemoryStateStore : IMailboxStateStore
{
    private byte[]? _content;

    public Result<MailState> Load()
    {
        if (_content is null)
        {
            return Result<MailState>.Success(new MailState());
        }

        var state = JsonSerializer.Deserialize(_content, MailStateJsonContext.Default.MailState);
        return state is null
            ? Result<MailState>.Failure(new CoreError(MailboxErrorCodes.StateUnreadable, "The state is empty."))
            : Result<MailState>.Success(state);
    }

    public Result<bool> Save(MailState state)
    {
        _content = JsonSerializer.SerializeToUtf8Bytes(state, MailStateJsonContext.Default.MailState);
        return Result<bool>.Success(true);
    }
}

internal sealed class FakeNotifier : Mailbell.Core.Notifications.INotifier
{
    internal List<(string Title, string Body)> Notifications { get; } = [];

    public Task NotifyAsync(string title, string body, CancellationToken cancellationToken = default)
    {
        Notifications.Add((title, body));
        return Task.CompletedTask;
    }
}

internal sealed class FakeMailboxView : Mailbell.Core.Presentation.IMailboxView
{
    internal Mailbell.Core.Presentation.MailboxViewSnapshot? LastSnapshot { get; private set; }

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

    public void ShowSnapshot(Mailbell.Core.Presentation.MailboxViewSnapshot snapshot) => LastSnapshot = snapshot;

    public void SetBusy(bool busy)
    {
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
