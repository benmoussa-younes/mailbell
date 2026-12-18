// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Core.Results;
using Mailbell.Core.Mbox;
using Mailbell.Core.Model;
using Mailbell.Core.Sources;
using Mailbell.Core.State;

namespace Mailbell.Core.Services;

public sealed class MailboxService
{
    public const long MaxSourceBytes = 32L * 1024 * 1024;

    public const int MaxMessageBytes = 2 * 1024 * 1024;

    public const int MaxMessages = 5_000;

    private readonly IMailboxFileSystem _fileSystem;
    private readonly IMailboxStateStore _stateStore;
    private readonly TimeProvider _timeProvider;
    private readonly object _gate = new();
    private MailState? _state;
    private HashSet<string>? _known;
    private HashSet<string>? _read;
    private HashSet<string>? _deleted;
    private string? _stateWarning;

    public MailboxService(
        IMailboxFileSystem fileSystem,
        IMailboxStateStore stateStore,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(stateStore);

        _fileSystem = fileSystem;
        _stateStore = stateStore;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public IReadOnlyList<MailboxSource> DiscoverSources(
        string homeDirectory,
        string userName,
        IReadOnlyList<string>? extraSources = null) =>
        MailboxSourceDiscovery.Discover(_fileSystem, homeDirectory, userName, extraSources);

    public Result<MailboxScan> Scan(IReadOnlyList<MailboxSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);

        lock (_gate)
        {
            return ScanLocked(sources);
        }
    }

    private Result<MailboxScan> ScanLocked(IReadOnlyList<MailboxSource> sources)
    {
        EnsureState();
        var errors = new List<MailboxSourceError>();
        var messages = new SortedSet<MailMessageSummary>(Comparer<MailMessageSummary>.Create(CompareMessages));
        var totalMessages = 0;
        var sourceInfos = new List<MailboxSourceInfo>();

        foreach (var source in sources)
        {
            var read = _fileSystem.ReadAllBytes(source.Path, MaxSourceBytes);
            if (!read.TryGetValue(out var data))
            {
                errors.Add(new MailboxSourceError(source.Path, read.Error.Message));
                sourceInfos.Add(new MailboxSourceInfo(source.Name, source.Path, false, 0, 0, read.Error.Message));
                continue;
            }

            var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
            var messageCount = 0;
            var unread = 0;
            string? firstError = null;

            foreach (var raw in MboxReader.Enumerate(data))
            {
                if (raw.Length > MaxMessageBytes)
                {
                    firstError ??= "A message is above the size limit and was skipped.";
                    AddOnce(errors, source.Path, firstError);
                    continue;
                }

                var span = data.AsSpan(raw.Offset, raw.Length);
                var parsed = MboxMessageParser.Parse(source.Path, raw, span);
                var messageId = NextIdentity(source.Path, parsed, occurrences);
                var isRead = _read!.Contains(messageId);
                var isDeleted = _deleted!.Contains(messageId);
                messageCount++;
                if (!isRead && !isDeleted)
                {
                    unread++;
                }

                messages.Add(new MailMessageSummary(
                    messageId,
                    source.Path,
                    source.Name,
                    raw.Index,
                    parsed.From,
                    parsed.To,
                    parsed.Subject,
                    parsed.Date,
                    MailPreview.Summarize(parsed.Body),
                    parsed.SizeBytes,
                    isRead,
                    isDeleted));
                totalMessages++;
                if (messages.Count > MaxMessages)
                {
                    messages.Remove(messages.Max!);
                }
            }

            sourceInfos.Add(new MailboxSourceInfo(source.Name, source.Path, true, messageCount, unread, firstError));
        }

        var ordered = messages.ToArray();
        if (totalMessages > MaxMessages)
        {
            errors.Add(new MailboxSourceError("scan", "The message list was truncated to the newest messages."));
        }

        var previousKnown = new HashSet<string>(_known!, StringComparer.Ordinal);
        var previousRead = new HashSet<string>(_read!, StringComparer.Ordinal);
        var previousDeleted = new HashSet<string>(_deleted!, StringComparer.Ordinal);
        var previousInitialized = _state!.Initialized;
        var newMessages = new List<MailMessageSummary>();
        if (_state!.Initialized)
        {
            foreach (var message in ordered)
            {
                if (!_known!.Contains(message.Id) && !message.IsRead && !message.IsDeleted)
                {
                    newMessages.Add(message);
                }
            }
        }
        else
        {
            _state.Initialized = true;
        }

        foreach (var message in ordered)
        {
            _known!.Add(message.Id);
        }

        var hasSourceErrors = errors.Exists(
            static error =>
                !string.Equals(error.Path, "state", StringComparison.Ordinal) &&
                !string.Equals(error.Path, "scan", StringComparison.Ordinal));
        if (!hasSourceErrors)
        {
            var present = ordered.Select(static message => message.Id).ToHashSet(StringComparer.Ordinal);
            _known!.RemoveWhere(id => !present.Contains(id));
            _read!.RemoveWhere(id => !present.Contains(id));
            _deleted!.RemoveWhere(id => !present.Contains(id));
        }

        if (_stateWarning is not null)
        {
            errors.Add(new MailboxSourceError("state", _stateWarning));
            _stateWarning = null;
        }

        var saved = SaveState();
        if (saved.TryGetError(out var saveError))
        {
            _known = previousKnown;
            _read = previousRead;
            _deleted = previousDeleted;
            _state!.Initialized = previousInitialized;
            _state.KnownIds = [.. _known];
            _state.ReadIds = [.. _read];
            _state.DeletedIds = [.. _deleted];
            newMessages.Clear();
            errors.Add(new MailboxSourceError("state", saveError.Message));
        }

        return Result<MailboxScan>.Success(new MailboxScan(
            sourceInfos,
            ordered,
            newMessages,
            errors,
            _timeProvider.GetUtcNow()));
    }

    public Result<MailMessageContent> ReadMessage(string sourcePath, string messageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);

        lock (_gate)
        {
            var read = _fileSystem.ReadAllBytes(sourcePath, MaxSourceBytes);
            if (!read.TryGetValue(out var data))
            {
                return Result<MailMessageContent>.Failure(read.Error);
            }

            var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var raw in MboxReader.Enumerate(data))
            {
                if (raw.Length > MaxMessageBytes)
                {
                    continue;
                }

                var parsed = MboxMessageParser.Parse(sourcePath, raw, data.AsSpan(raw.Offset, raw.Length));
                var candidateId = NextIdentity(sourcePath, parsed, occurrences);
                if (!string.Equals(candidateId, messageId, StringComparison.Ordinal))
                {
                    continue;
                }

                var dateText = parsed.Date is { } date
                    ? date.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                    : "Unknown date";

                return Result<MailMessageContent>.Success(new MailMessageContent(
                    candidateId,
                    parsed.Subject,
                    parsed.From,
                    parsed.To,
                    dateText,
                    parsed.Body,
                    parsed.Attachments,
                    parsed.IsHtmlConverted));
            }

            return Result<MailMessageContent>.Failure(new CoreError(
                MailboxErrorCodes.MessageNotFound,
                "The message is no longer present in its source file."));
        }
    }

    public bool MatchesBody(string sourcePath, string messageId, string term)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        ArgumentNullException.ThrowIfNull(term);

        lock (_gate)
        {
            var read = _fileSystem.ReadAllBytes(sourcePath, MaxSourceBytes);
            if (!read.TryGetValue(out var data))
            {
                return false;
            }

            var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var raw in MboxReader.Enumerate(data))
            {
                if (raw.Length > MaxMessageBytes)
                {
                    continue;
                }

                var parsed = MboxMessageParser.Parse(sourcePath, raw, data.AsSpan(raw.Offset, raw.Length));
                var candidateId = NextIdentity(sourcePath, parsed, occurrences);
                if (string.Equals(candidateId, messageId, StringComparison.Ordinal))
                {
                    return parsed.Body.Contains(term, StringComparison.OrdinalIgnoreCase);
                }
            }

            return false;
        }
    }

    public Result<bool> MarkRead(string messageId, bool isRead)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);

        lock (_gate)
        {
            EnsureState();
            var changed = isRead ? !_read!.Contains(messageId) : _read!.Contains(messageId);
            if (!changed)
            {
                return Result<bool>.Success(false);
            }

            var knownAdded = _known!.Add(messageId);
            if (isRead)
            {
                _read!.Add(messageId);
            }
            else
            {
                _read!.Remove(messageId);
            }

            var saved = SaveState();
            if (saved.TryGetError(out var error))
            {
                if (isRead)
                {
                    _read!.Remove(messageId);
                }
                else
                {
                    _read!.Add(messageId);
                }

                if (knownAdded)
                {
                    _known.Remove(messageId);
                }

                return Result<bool>.Failure(error);
            }

            return Result<bool>.Success(true);
        }
    }

    public Result<int> MarkAllRead(IEnumerable<string> messageIds)
    {
        ArgumentNullException.ThrowIfNull(messageIds);

        lock (_gate)
        {
            EnsureState();
            var count = 0;
            var addedRead = new List<string>();
            var addedKnown = new List<string>();
            foreach (var messageId in messageIds)
            {
                if (string.IsNullOrWhiteSpace(messageId))
                {
                    continue;
                }

                if (_known!.Add(messageId))
                {
                    addedKnown.Add(messageId);
                }

                if (_read!.Add(messageId))
                {
                    addedRead.Add(messageId);
                    count++;
                }
            }

            if (count == 0)
            {
                foreach (var messageId in addedKnown)
                {
                    _known!.Remove(messageId);
                }

                return Result<int>.Success(0);
            }

            var saved = SaveState();
            if (saved.TryGetError(out var error))
            {
                foreach (var messageId in addedRead)
                {
                    _read!.Remove(messageId);
                }

                foreach (var messageId in addedKnown)
                {
                    _known!.Remove(messageId);
                }

                return Result<int>.Failure(error);
            }

            return Result<int>.Success(count);
        }
    }

    public Result<int> MarkAllUnread(IEnumerable<string> messageIds)
    {
        ArgumentNullException.ThrowIfNull(messageIds);

        lock (_gate)
        {
            EnsureState();
            var removed = new List<string>();
            var addedKnown = new List<string>();
            foreach (var messageId in messageIds)
            {
                if (string.IsNullOrWhiteSpace(messageId))
                {
                    continue;
                }

                if (_known!.Add(messageId))
                {
                    addedKnown.Add(messageId);
                }

                if (_read!.Remove(messageId))
                {
                    removed.Add(messageId);
                }
            }

            if (removed.Count == 0)
            {
                foreach (var messageId in addedKnown)
                {
                    _known!.Remove(messageId);
                }

                return Result<int>.Success(0);
            }

            var saved = SaveState();
            if (saved.TryGetError(out var error))
            {
                foreach (var messageId in removed)
                {
                    _read!.Add(messageId);
                }

                foreach (var messageId in addedKnown)
                {
                    _known!.Remove(messageId);
                }

                return Result<int>.Failure(error);
            }

            return Result<int>.Success(removed.Count);
        }
    }

    public Result<bool> Delete(string messageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);

        lock (_gate)
        {
            EnsureState();
            var knownAdded = _known!.Add(messageId);
            if (!_deleted!.Add(messageId))
            {
                if (knownAdded)
                {
                    _known.Remove(messageId);
                }

                return Result<bool>.Success(false);
            }

            var saved = SaveState();
            if (saved.TryGetError(out var error))
            {
                _deleted.Remove(messageId);
                if (knownAdded)
                {
                    _known.Remove(messageId);
                }

                return Result<bool>.Failure(error);
            }

            return Result<bool>.Success(true);
        }
    }

    public Result<bool> Restore(string messageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);

        lock (_gate)
        {
            EnsureState();
            if (!_deleted!.Remove(messageId))
            {
                return Result<bool>.Success(false);
            }

            var saved = SaveState();
            if (saved.TryGetError(out var error))
            {
                _deleted.Add(messageId);
                return Result<bool>.Failure(error);
            }

            return Result<bool>.Success(true);
        }
    }

    private void EnsureState()
    {
        if (_state is not null)
        {
            return;
        }

        var loaded = _stateStore.Load();
        if (loaded.TryGetValue(out var state) && state.HasValidLists())
        {
            _state = state;
        }
        else
        {
            _stateWarning = string.Concat(
                "The previous state could not be read: ",
                loaded.TryGetError(out var loadError) ? loadError.Message : "The state file could not be parsed.");
            _state = new MailState();
        }
        _known = new HashSet<string>(_state.KnownIds, StringComparer.Ordinal);
        _read = new HashSet<string>(_state.ReadIds, StringComparer.Ordinal);
        _deleted = new HashSet<string>(_state.DeletedIds, StringComparer.Ordinal);
    }

    private Result<bool> SaveState()
    {
        _state!.KnownIds = [.. _known!];
        _state.ReadIds = [.. _read!];
        _state.DeletedIds = [.. _deleted!];
        return _stateStore.Save(_state);
    }

    private static int CompareMessages(MailMessageSummary left, MailMessageSummary right)
    {
        var date = Nullable.Compare(right.Date, left.Date);
        if (date != 0)
        {
            return date;
        }

        var source = StringComparer.Ordinal.Compare(left.SourceName, right.SourceName);
        if (source != 0)
        {
            return source;
        }

        var path = StringComparer.Ordinal.Compare(left.SourcePath, right.SourcePath);
        if (path != 0)
        {
            return path;
        }

        return left.Index.CompareTo(right.Index);
    }

    private static string NextIdentity(
        string sourcePath,
        ParsedMessage parsed,
        Dictionary<string, int> occurrences)
    {
        var occurrence = occurrences.GetValueOrDefault(parsed.MessageId);
        occurrences[parsed.MessageId] = occurrence + 1;
        return occurrence == 0
            ? parsed.MessageId
            : MessageIdentity.Compute(sourcePath, parsed.CanonicalKey, occurrence);
    }

    private static void AddOnce(List<MailboxSourceError> errors, string path, string message)
    {
        foreach (var existing in errors)
        {
            if (string.Equals(existing.Path, path, StringComparison.Ordinal) &&
                string.Equals(existing.Message, message, StringComparison.Ordinal))
            {
                return;
            }
        }

        errors.Add(new MailboxSourceError(path, message));
    }
}
