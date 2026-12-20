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
    public const long MaxSourceBytes = 64L * 1024 * 1024;

    private const long StreamingScanThreshold = 4L * 1024 * 1024;

    private const int StreamingChunkBytes = 256 * 1024;

    public const int MaxMessageBytes = 2 * 1024 * 1024;

    public const int MaxMessages = 5_000;

    public const int MaxMessagesPerSource = 10_000;

    public const int MaxMaildirFolders = 256;

    private readonly IMailboxFileSystem _fileSystem;
    private readonly IMailboxStateStore _stateStore;
    private readonly TimeProvider _timeProvider;
    private readonly object _gate = new();
    private readonly Dictionary<string, SourceCache> _caches = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MailboxMessageLocation> _index = new(StringComparer.Ordinal);
    private MailState? _state;
    private HashSet<string>? _known;
    private HashSet<string>? _read;
    private HashSet<string>? _deleted;
    private string? _stateWarning;
    private bool _stateLoadFailed;
    private string? _stateLoadFailure;
    private MailboxScan? _lastScan;
    private string[] _lastSourceKeys = [];
    private MailboxFileStatus[] _lastStatuses = [];
    private int _lastScanStateVersion;
    private int _stateVersion;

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

    public Result<MailboxScan> Scan(
        IReadOnlyList<MailboxSource> sources,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);

        lock (_gate)
        {
            return ScanLocked(sources, cancellationToken);
        }
    }

    private Result<MailboxScan> ScanLocked(
        IReadOnlyList<MailboxSource> sources,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureState();

        var sourceKeys = new string[sources.Count];
        var statuses = new List<MailboxFileStatus>(sources.Count * 2);
        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];
            sourceKeys[index] = CacheKey(source);
            if (source.Kind == MailboxSourceKind.Mbox)
            {
                statuses.Add(StatusOrDefault(source.Path));
                statuses.Add(new MailboxFileStatus(MailboxEntryKind.Missing, 0, 0, 0, 0));
            }
            else
            {
                statuses.Add(StatusOrDefault(Path.Combine(source.Path, "cur")));
                statuses.Add(StatusOrDefault(Path.Combine(source.Path, "new")));
            }
        }

        var currentStatuses = statuses.ToArray();
        if (_lastScan is not null &&
            _lastScan.Errors.Count == 0 &&
            sources.All(static source => source.Kind == MailboxSourceKind.Mbox) &&
            _lastScanStateVersion == _stateVersion &&
            _lastSourceKeys.AsSpan().SequenceEqual(sourceKeys) &&
            _lastStatuses.AsSpan().SequenceEqual(currentStatuses))
        {
            var unchanged = new MailboxScan(
                _lastScan.Sources,
                _lastScan.Messages,
                [],
                _lastScan.Errors,
                _timeProvider.GetUtcNow());
            _lastScan = unchanged;
            return Result<MailboxScan>.Success(unchanged);
        }

        var sourceKeySet = new HashSet<string>(sourceKeys, StringComparer.Ordinal);
        foreach (var key in _caches.Keys.Where(key => !sourceKeySet.Contains(key)).ToArray())
        {
            _caches.Remove(key);
        }

        var errors = new List<MailboxSourceError>();
        var failedMessages = new string?[sources.Count];
        var caches = new List<SourceCache?>(sources.Count);
        for (var index = 0; index < sources.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = sources[index];
            var key = sourceKeys[index];
            SourceCache? cache;
            if (source.Kind == MailboxSourceKind.Mbox)
            {
                var status = statuses[index * 2];
                cache = TryScanMbox(source, key, status, out var sourceError, cancellationToken);
                if (cache is null)
                {
                    failedMessages[index] = sourceError!.Message;
                    errors.Add(sourceError);
                }
            }
            else
            {
                var curStatus = statuses[index * 2];
                var newStatus = statuses[(index * 2) + 1];
                cache = TryScanMaildir(source, key, curStatus, newStatus, out var sourceError, cancellationToken);
                if (cache is null)
                {
                    failedMessages[index] = sourceError!.Message;
                    errors.Add(sourceError);
                }
            }

            caches.Add(cache);
        }

        var previousKnown = new HashSet<string>(_known!, StringComparer.Ordinal);
        var previousRead = new HashSet<string>(_read!, StringComparer.Ordinal);
        var previousDeleted = new HashSet<string>(_deleted!, StringComparer.Ordinal);
        var previousInitialized = _state!.Initialized;
        var stateMutated = false;

        foreach (var cache in caches)
        {
            if (cache is null)
            {
                continue;
            }

            foreach (var message in cache.Messages)
            {
                if (message.SeedRead &&
                    !_known!.Contains(message.Id) &&
                    !_deleted!.Contains(message.Id) &&
                    _read!.Add(message.Id))
                {
                    stateMutated = true;
                }
            }
        }

        var messages = new SortedSet<MailMessageSummary>(Comparer<MailMessageSummary>.Create(CompareMessages));
        var totalMessages = 0;
        var newMessages = new List<MailMessageSummary>();
        var sourceInfos = new List<MailboxSourceInfo>(sources.Count);
        var newIndex = new Dictionary<string, MailboxMessageLocation>(StringComparer.Ordinal);
        for (var index = 0; index < sources.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = sources[index];
            var cache = caches[index];
            if (cache is null)
            {
                sourceInfos.Add(new MailboxSourceInfo(
                    source.Name,
                    source.Path,
                    false,
                    0,
                    0,
                    failedMessages[index],
                    source.Kind));
                continue;
            }

            var unread = 0;
            foreach (var message in cache.Messages)
            {
                var isRead = _read!.Contains(message.Id);
                var isDeleted = _deleted!.Contains(message.Id);
                if (!isRead && !isDeleted)
                {
                    unread++;
                }

                var summary = new MailMessageSummary(
                    message.Id,
                    message.SourcePath,
                    message.SourceName,
                    message.Index,
                    message.From,
                    message.To,
                    message.Subject,
                    message.Date,
                    message.Preview,
                    message.SizeBytes,
                    isRead,
                    isDeleted);
                messages.Add(summary);
                totalMessages++;
                if (messages.Count > MaxMessages)
                {
                    messages.Remove(messages.Max!);
                }

                newIndex[message.Id] = new MailboxMessageLocation(
                    message.SourcePath,
                    cache.Kind,
                    message.Offset,
                    message.Length,
                    message.Index,
                    message.EnvelopeLine,
                    message.Occurrence,
                    message.EntryPath,
                    message.UniqueName);
            }

            var sourceError = cache.Error;
            if (sourceError is not null)
            {
                AddOnce(errors, source.Path, sourceError);
            }

            sourceInfos.Add(new MailboxSourceInfo(
                source.Name,
                source.Path,
                true,
                cache.Messages.Count,
                unread,
                sourceError,
                source.Kind));
        }

        var ordered = messages.ToArray();
        if (totalMessages > MaxMessages)
        {
            errors.Add(new MailboxSourceError("scan", "The message list was truncated to the newest messages."));
        }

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
            stateMutated = true;
        }

        foreach (var message in ordered)
        {
            if (_known!.Add(message.Id))
            {
                stateMutated = true;
            }
        }

        var hasSourceErrors = errors.Exists(
            static error =>
                !string.Equals(error.Path, "state", StringComparison.Ordinal) &&
                !string.Equals(error.Path, "scan", StringComparison.Ordinal));
        if (!hasSourceErrors)
        {
            var present = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cache in caches)
            {
                if (cache is null)
                {
                    continue;
                }

                foreach (var message in cache.Messages)
                {
                    if (_known!.Contains(message.Id) || _read!.Contains(message.Id) || _deleted!.Contains(message.Id))
                    {
                        present.Add(message.Id);
                    }
                }
            }

            var knownCount = _known!.Count;
            _known.RemoveWhere(id => !present.Contains(id));
            if (_known.Count != knownCount)
            {
                stateMutated = true;
            }

            var readCount = _read!.Count;
            _read.RemoveWhere(id => !present.Contains(id));
            if (_read.Count != readCount)
            {
                stateMutated = true;
            }

            var deletedCount = _deleted!.Count;
            _deleted.RemoveWhere(id => !present.Contains(id));
            if (_deleted.Count != deletedCount)
            {
                stateMutated = true;
            }
        }

        if (_stateWarning is not null)
        {
            errors.Add(new MailboxSourceError("state", _stateWarning));
            _stateWarning = null;
        }

        var totalStateIds = _known!.Count + _read!.Count + _deleted!.Count;
        if (totalStateIds > MailState.MaxTotalEntries)
        {
            var excess = totalStateIds - MailState.MaxTotalEntries;
            var orderedIds = ordered.Select(static message => message.Id).ToHashSet(StringComparer.Ordinal);
            var removed = TrimState(_known, orderedIds, excess);
            if (!hasSourceErrors)
            {
                removed += TrimState(_read!, orderedIds, excess - removed);
                removed += TrimState(_deleted!, orderedIds, excess - removed);
            }

            if (removed > 0)
            {
                stateMutated = true;
            }
        }

        if (stateMutated && !_stateLoadFailed)
        {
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
        }

        _index.Clear();
        foreach (var pair in newIndex)
        {
            _index[pair.Key] = pair.Value;
        }

        var scan = new MailboxScan(
            sourceInfos,
            ordered,
            newMessages,
            errors,
            _timeProvider.GetUtcNow());
        _lastScan = scan;
        _lastSourceKeys = sourceKeys;
        _lastStatuses = currentStatuses;
        _lastScanStateVersion = _stateVersion;
        return Result<MailboxScan>.Success(scan);
    }

    private SourceCache? TryScanMbox(
        MailboxSource source,
        string key,
        MailboxFileStatus status,
        out MailboxSourceError? error,
        CancellationToken cancellationToken)
    {
        error = null;
        if (_caches.TryGetValue(key, out var cached) &&
            cached.Kind == MailboxSourceKind.Mbox &&
            cached.PrimaryStatus == status &&
            status.Kind == MailboxEntryKind.RegularFile)
        {
            return cached;
        }

        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        var list = new List<CachedMessage>();
        string? firstError = null;
        if (status.Kind != MailboxEntryKind.RegularFile ||
            status.Size > MaxSourceBytes ||
            status.Size <= StreamingScanThreshold)
        {
            var read = _fileSystem.ReadAllBytes(source.Path, MaxSourceBytes);
            if (!read.TryGetValue(out var data))
            {
                error = new MailboxSourceError(source.Path, read.Error.Message);
                _caches.Remove(key);
                return null;
            }

            var rawMessages = MboxReader.Tail(data, MaxMessagesPerSource, out var totalRawMessages);
            if (totalRawMessages > MaxMessagesPerSource)
            {
                firstError ??= "The source has too many messages and was truncated.";
            }

            foreach (var raw in rawMessages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AddParsedMboxMessage(source, raw, data.AsSpan(raw.Offset, raw.Length), occurrences, list, ref firstError);
            }
        }
        else
        {
            var streamed = MboxReader.TailStream(
                status.Size,
                MaxSourceBytes,
                MaxMessagesPerSource,
                StreamingChunkBytes,
                (offset, length) => _fileSystem.ReadSlice(source.Path, offset, length, MaxSourceBytes),
                out var totalRawMessages);
            if (streamed.IsFailure)
            {
                error = new MailboxSourceError(source.Path, streamed.Error.Message);
                _caches.Remove(key);
                return null;
            }

            if (totalRawMessages > MaxMessagesPerSource)
            {
                firstError ??= "The source has too many messages and was truncated.";
            }

            foreach (var raw in streamed.Value)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (raw.Length > MaxMessageBytes)
                {
                    firstError ??= "A message is above the size limit and was skipped.";
                    continue;
                }

                var slice = _fileSystem.ReadSlice(source.Path, raw.Offset, raw.Length, MaxSourceBytes);
                if (!slice.TryGetValue(out var content))
                {
                    error = new MailboxSourceError(source.Path, slice.Error.Message);
                    _caches.Remove(key);
                    return null;
                }

                AddParsedMboxMessage(source, raw, content, occurrences, list, ref firstError);
            }
        }

        var cache = new SourceCache
        {
            Kind = MailboxSourceKind.Mbox,
            Messages = list,
            PrimaryStatus = status,
            SecondaryStatus = new MailboxFileStatus(MailboxEntryKind.Missing, 0, 0, 0, 0),
            Error = firstError,
        };
        _caches[key] = cache;
        return cache;
    }

    private static void AddParsedMboxMessage(
        MailboxSource source,
        RawMessage raw,
        ReadOnlySpan<byte> content,
        Dictionary<string, int> occurrences,
        List<CachedMessage> list,
        ref string? firstError)
    {
        if (raw.Length > MaxMessageBytes)
        {
            firstError ??= "A message is above the size limit and was skipped.";
            return;
        }

        var parsed = MboxMessageParser.TryParse(source.Path, raw, content);
        if (!parsed.TryGetValue(out var message))
        {
            firstError ??= parsed.Error.Message;
            return;
        }

        var occurrence = occurrences.GetValueOrDefault(message.MessageId);
        occurrences[message.MessageId] = occurrence + 1;
        var id = occurrence == 0
            ? message.MessageId
            : MessageIdentity.ComputeParsed(
                source.Path,
                message.MessageIdHeader,
                message.From,
                message.To,
                message.Subject,
                message.DateText,
                message.Body,
                occurrence);
        list.Add(new CachedMessage(
            id,
            message.MessageId,
            occurrence,
            source.Path,
            source.Name,
            raw.Index,
            message.From,
            message.To,
            message.Subject,
            message.Date,
            MailPreview.Summarize(message.Body),
            message.SizeBytes,
            raw.Offset,
            raw.Length,
            raw.EnvelopeLine,
            null,
            null,
            false));
    }

    private SourceCache? TryScanMaildir(
        MailboxSource source,
        string key,
        MailboxFileStatus curStatus,
        MailboxFileStatus newStatus,
        out MailboxSourceError? error,
        CancellationToken cancellationToken)
    {
        error = null;
        if (curStatus.Kind != MailboxEntryKind.Directory || newStatus.Kind != MailboxEntryKind.Directory)
        {
            error = new MailboxSourceError(
                source.Path,
                "The source does not exist or cannot be read.");
            _caches.Remove(key);
            return null;
        }

        var curPath = Path.Combine(source.Path, "cur");
        var newPath = Path.Combine(source.Path, "new");
        var curEntries = _fileSystem.ListEntries(curPath);
        if (!curEntries.TryGetValue(out var curList))
        {
            error = new MailboxSourceError(source.Path, curEntries.Error.Message);
            _caches.Remove(key);
            return null;
        }

        var newEntries = _fileSystem.ListEntries(newPath);
        if (!newEntries.TryGetValue(out var newList))
        {
            error = new MailboxSourceError(source.Path, newEntries.Error.Message);
            _caches.Remove(key);
            return null;
        }

        var candidates = new List<(string Path, string Name, bool InCur)>();
        AddMaildirEntries(candidates, curPath, curList, inCur: true);
        AddMaildirEntries(candidates, newPath, newList, inCur: false);

        var previous = new Dictionary<string, MaildirFileEntry>(StringComparer.Ordinal);
        if (_caches.TryGetValue(key, out var old) && old.Kind == MailboxSourceKind.Maildir)
        {
            foreach (var entry in old.MaildirFiles.Values)
            {
                previous[entry.Message.UniqueName!] = entry;
            }
        }

        string? firstError = null;
        var evaluated = new List<(string Path, string Name, bool InCur, MailboxFileStatus Status)>();
        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Path.GetFileName(candidate.Name).StartsWith('.'))
            {
                continue;
            }

            var status = StatusOrDefault(candidate.Path);
            if (status.Kind == MailboxEntryKind.SymbolicLink)
            {
                firstError ??= "A symbolic link was refused.";
                continue;
            }

            if (status.Kind != MailboxEntryKind.RegularFile)
            {
                continue;
            }

            evaluated.Add((candidate.Path, candidate.Name, candidate.InCur, status));
        }

        evaluated.Sort(static (left, right) =>
        {
            var modified = left.Status.ModifiedTicks.CompareTo(right.Status.ModifiedTicks);
            if (modified != 0)
            {
                return modified;
            }

            var name = StringComparer.Ordinal.Compare(MaildirUniqueName(left.Name), MaildirUniqueName(right.Name));
            return name != 0 ? name : StringComparer.Ordinal.Compare(left.Path, right.Path);
        });
        if (evaluated.Count > MaxMessagesPerSource)
        {
            firstError ??= "The folder has too many messages and was truncated.";
            evaluated = evaluated.GetRange(evaluated.Count - MaxMessagesPerSource, MaxMessagesPerSource);
        }

        var messages = new List<CachedMessage>();
        var files = new Dictionary<string, MaildirFileEntry>(StringComparer.Ordinal);
        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        var index = 0;
        foreach (var candidate in evaluated)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var uniqueName = MaildirUniqueName(candidate.Name);
            var seedRead = candidate.InCur && MaildirIsSeen(candidate.Name);
            var occurrence = occurrences.GetValueOrDefault(uniqueName);
            occurrences[uniqueName] = occurrence + 1;
            CachedMessage? message = null;
            if (occurrence == 0 &&
                previous.TryGetValue(uniqueName, out var reused) &&
                reused.Status == candidate.Status &&
                reused.Message.UniqueName == uniqueName)
            {
                message = reused.Message with
                {
                    SourceName = source.Name,
                    Index = index,
                    EntryPath = candidate.Path,
                    SeedRead = seedRead,
                };
            }
            else
            {
                var read = _fileSystem.ReadAllBytes(candidate.Path, MaxMessageBytes);
                if (!read.TryGetValue(out var data))
                {
                    firstError ??= read.Error.Message;
                    continue;
                }

                if (data.Length > MaxMessageBytes)
                {
                    firstError ??= "A message is above the size limit and was skipped.";
                    continue;
                }

                var raw = new RawMessage(index, 0, data.Length, string.Empty);
                var parsed = MboxMessageParser.TryParse(source.Path, raw, data);
                if (!parsed.TryGetValue(out var parsedMessage))
                {
                    firstError ??= parsed.Error.Message;
                    continue;
                }

                var baseId = MessageIdentity.ComputeMaildir(
                    source.Path,
                    uniqueName,
                    parsedMessage.MessageIdHeader,
                    parsedMessage.From,
                    parsedMessage.To,
                    parsedMessage.Subject,
                    parsedMessage.DateText,
                    parsedMessage.Body,
                    0);
                var id = occurrence == 0
                    ? baseId
                    : MessageIdentity.ComputeMaildir(
                        source.Path,
                        uniqueName,
                        parsedMessage.MessageIdHeader,
                        parsedMessage.From,
                        parsedMessage.To,
                        parsedMessage.Subject,
                        parsedMessage.DateText,
                        parsedMessage.Body,
                        occurrence);
                message = new CachedMessage(
                    id,
                    baseId,
                    occurrence,
                    source.Path,
                    source.Name,
                    index,
                    parsedMessage.From,
                    parsedMessage.To,
                    parsedMessage.Subject,
                    parsedMessage.Date,
                    MailPreview.Summarize(parsedMessage.Body),
                    parsedMessage.SizeBytes,
                    0,
                    data.Length,
                    string.Empty,
                    candidate.Path,
                    uniqueName,
                    seedRead);
            }

            if (message is null)
            {
                continue;
            }

            messages.Add(message);
            files[uniqueName] = new MaildirFileEntry(candidate.Status, candidate.Path, message);
            index++;
        }

        var cache = new SourceCache
        {
            Kind = MailboxSourceKind.Maildir,
            Messages = messages,
            PrimaryStatus = curStatus,
            SecondaryStatus = newStatus,
            Error = firstError,
            MaildirFiles = files,
        };
        _caches[key] = cache;
        return cache;
    }

    private static void AddMaildirEntries(
        List<(string Path, string Name, bool InCur)> candidates,
        string directory,
        IReadOnlyList<MailboxDirectoryEntry> entries,
        bool inCur)
    {
        foreach (var entry in entries)
        {
            if (entry.Kind is MailboxEntryKind.RegularFile or MailboxEntryKind.SymbolicLink &&
                !string.IsNullOrEmpty(entry.Name))
            {
                candidates.Add((Path.Combine(directory, entry.Name), entry.Name, inCur));
            }
        }
    }

    private static string MaildirUniqueName(string name)
    {
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0 &&
            colon + 2 < name.Length &&
            name[colon + 1] is '1' or '2' &&
            name[colon + 2] == ',')
        {
            return name[..colon];
        }

        return name;
    }

    private static bool MaildirIsSeen(string name)
    {
        var marker = name.IndexOf(":2,", StringComparison.Ordinal);
        return marker >= 0 && name.AsSpan(marker + 3).Contains('S');
    }

    public Result<MailMessageContent> ReadMessage(
        string sourcePath,
        string messageId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);

        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_index.TryGetValue(messageId, out var location) &&
                string.Equals(location.SourcePath, sourcePath, StringComparison.Ordinal))
            {
                var indexed = ReadIndexedMessage(location, messageId, cancellationToken);
                if (indexed is not null)
                {
                    return indexed.Value;
                }
            }

            return ReadMessageFallback(sourcePath, messageId, cancellationToken);
        }
    }

    private Result<MailMessageContent>? ReadIndexedMessage(
        MailboxMessageLocation location,
        string messageId,
        CancellationToken cancellationToken)
    {
        byte[] data;
        RawMessage raw;
        if (location.Kind == MailboxSourceKind.Mbox)
        {
            var read = _fileSystem.ReadSlice(location.SourcePath, location.Offset, location.Length, MaxSourceBytes);
            if (!read.TryGetValue(out var slice))
            {
                return null;
            }

            data = slice;
            raw = new RawMessage(location.Index, 0, slice.Length, location.EnvelopeLine);
        }
        else
        {
            if (location.EntryPath is null)
            {
                return null;
            }

            var read = _fileSystem.ReadAllBytes(location.EntryPath, MaxMessageBytes);
            if (!read.TryGetValue(out var bytes))
            {
                return null;
            }

            data = bytes;
            raw = new RawMessage(location.Index, 0, bytes.Length, string.Empty);
        }

        var parsedResult = MboxMessageParser.TryParse(location.SourcePath, raw, data);
        if (!parsedResult.TryGetValue(out var parsed))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var candidateId = location.Kind == MailboxSourceKind.Mbox
            ? MessageIdentity.ComputeParsed(
                location.SourcePath,
                parsed.MessageIdHeader,
                parsed.From,
                parsed.To,
                parsed.Subject,
                parsed.DateText,
                parsed.Body,
                location.Occurrence)
            : MessageIdentity.ComputeMaildir(
                location.SourcePath,
                location.UniqueName!,
                parsed.MessageIdHeader,
                parsed.From,
                parsed.To,
                parsed.Subject,
                parsed.DateText,
                parsed.Body,
                location.Occurrence);
        if (!string.Equals(candidateId, messageId, StringComparison.Ordinal))
        {
            return null;
        }

        return Result<MailMessageContent>.Success(BuildContent(messageId, parsed));
    }

    private Result<MailMessageContent> ReadMessageFallback(
        string sourcePath,
        string messageId,
        CancellationToken cancellationToken)
    {
        if (StatusOrDefault(Path.Combine(sourcePath, "cur")).Kind == MailboxEntryKind.Directory &&
            StatusOrDefault(Path.Combine(sourcePath, "new")).Kind == MailboxEntryKind.Directory)
        {
            var maildir = ReadMaildirFallback(sourcePath, messageId, cancellationToken);
            if (maildir is not null)
            {
                return maildir.Value;
            }
        }

        var read = _fileSystem.ReadAllBytes(sourcePath, MaxSourceBytes);
        if (!read.TryGetValue(out var data))
        {
            return Result<MailMessageContent>.Failure(read.Error);
        }

        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var raw in MboxReader.Tail(data, MaxMessagesPerSource, out _))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (raw.Length > MaxMessageBytes)
            {
                continue;
            }

            var parsed = MboxMessageParser.TryParse(sourcePath, raw, data.AsSpan(raw.Offset, raw.Length));
            if (!parsed.TryGetValue(out var message))
            {
                continue;
            }

            var occurrence = occurrences.GetValueOrDefault(message.MessageId);
            occurrences[message.MessageId] = occurrence + 1;
            var candidateId = occurrence == 0
                ? message.MessageId
                : MessageIdentity.ComputeParsed(
                    sourcePath,
                    message.MessageIdHeader,
                    message.From,
                    message.To,
                    message.Subject,
                    message.DateText,
                    message.Body,
                    occurrence);
            if (string.Equals(candidateId, messageId, StringComparison.Ordinal))
            {
                return Result<MailMessageContent>.Success(BuildContent(candidateId, message));
            }
        }

        return Result<MailMessageContent>.Failure(new CoreError(
            MailboxErrorCodes.MessageNotFound,
            "The message is no longer present in its source file."));
    }

    private Result<MailMessageContent>? ReadMaildirFallback(
        string sourcePath,
        string messageId,
        CancellationToken cancellationToken)
    {
        foreach (var statusPath in new[] { Path.Combine(sourcePath, "cur"), Path.Combine(sourcePath, "new") })
        {
            var entries = _fileSystem.ListEntries(statusPath);
            if (!entries.TryGetValue(out var list))
            {
                continue;
            }

            foreach (var entry in list)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entry.Kind != MailboxEntryKind.RegularFile || string.IsNullOrEmpty(entry.Name))
                {
                    continue;
                }

                var path = Path.Combine(statusPath, entry.Name);
                var read = _fileSystem.ReadAllBytes(path, MaxMessageBytes);
                if (!read.TryGetValue(out var data) || data.Length > MaxMessageBytes)
                {
                    continue;
                }

                var raw = new RawMessage(0, 0, data.Length, string.Empty);
                var parsed = MboxMessageParser.TryParse(sourcePath, raw, data);
                if (!parsed.TryGetValue(out var message))
                {
                    continue;
                }

                var uniqueName = MaildirUniqueName(entry.Name);
                var id = MessageIdentity.ComputeMaildir(
                    sourcePath,
                    uniqueName,
                    message.MessageIdHeader,
                    message.From,
                    message.To,
                    message.Subject,
                    message.DateText,
                    message.Body,
                    0);
                if (string.Equals(id, messageId, StringComparison.Ordinal))
                {
                    return Result<MailMessageContent>.Success(BuildContent(id, message));
                }
            }
        }

        return null;
    }

    private static MailMessageContent BuildContent(string messageId, ParsedMessage parsed)
    {
        var dateText = parsed.Date is { } date
            ? date.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : "Unknown date";

        return new MailMessageContent(
            messageId,
            parsed.Subject,
            parsed.From,
            parsed.To,
            dateText,
            parsed.Body,
            parsed.Attachments,
            parsed.IsHtmlConverted);
    }

    public bool MatchesBody(string sourcePath, string messageId, string term)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        ArgumentNullException.ThrowIfNull(term);

        lock (_gate)
        {
            if (_index.TryGetValue(messageId, out var location) &&
                string.Equals(location.SourcePath, sourcePath, StringComparison.Ordinal))
            {
                var indexed = MatchIndexedMessage(sourcePath, messageId, term, CancellationToken.None);
                if (indexed.HasValue)
                {
                    return indexed.Value;
                }
            }

            return SearchMboxStreamForMessage(sourcePath, messageId, term, CancellationToken.None);
        }
    }

    public Result<IReadOnlyList<string>> FindBodyMatches(
        string term,
        IReadOnlyList<MailboxMessageCandidate> candidates,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(term);
        ArgumentNullException.ThrowIfNull(candidates);

        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var matches = new List<string>();
            if (candidates.Count == 0)
            {
                return Result<IReadOnlyList<string>>.Success(matches);
            }

            foreach (var group in candidates.GroupBy(static candidate => candidate.SourcePath, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sourcePath = group.Key;
                var kind = ResolveKind(sourcePath);
                if (kind == MailboxSourceKind.Maildir)
                {
                    foreach (var candidate in group)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!_index.TryGetValue(candidate.Id, out var location) ||
                            location.Kind != MailboxSourceKind.Maildir ||
                            location.EntryPath is null ||
                            !string.Equals(location.SourcePath, sourcePath, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        var read = _fileSystem.ReadAllBytes(location.EntryPath, MaxMessageBytes);
                        if (!read.TryGetValue(out var bytes))
                        {
                            var fallbackContent = ReadMaildirFallback(sourcePath, candidate.Id, cancellationToken);
                            if (fallbackContent is not null &&
                                fallbackContent.Value.TryGetValue(out var fallback) &&
                                fallback.Body.Contains(term, StringComparison.OrdinalIgnoreCase))
                            {
                                matches.Add(candidate.Id);
                            }

                            continue;
                        }

                        var raw = new RawMessage(location.Index, 0, bytes.Length, string.Empty);
                        var parsed = MboxMessageParser.TryParse(sourcePath, raw, bytes);
                        if (!parsed.TryGetValue(out var message))
                        {
                            continue;
                        }

                        if (string.Equals(
                                MessageIdentity.ComputeMaildir(
                                    sourcePath,
                                    location.UniqueName!,
                                    message.MessageIdHeader,
                                    message.From,
                                    message.To,
                                    message.Subject,
                                    message.DateText,
                                    message.Body,
                                    location.Occurrence),
                                candidate.Id,
                                StringComparison.Ordinal) &&
                            message.Body.Contains(term, StringComparison.OrdinalIgnoreCase))
                        {
                            matches.Add(candidate.Id);
                        }
                    }

                    continue;
                }

                foreach (var candidate in group)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var indexed = MatchIndexedMessage(sourcePath, candidate.Id, term, cancellationToken);
                    if (indexed.HasValue)
                    {
                        if (indexed.Value)
                        {
                            matches.Add(candidate.Id);
                        }

                        continue;
                    }

                    if (SearchMboxStreamForMessage(sourcePath, candidate.Id, term, cancellationToken))
                    {
                        matches.Add(candidate.Id);
                    }
                }
            }

            return Result<IReadOnlyList<string>>.Success(matches);
        }
    }

    private bool? MatchIndexedMessage(
        string sourcePath,
        string messageId,
        string term,
        CancellationToken cancellationToken)
    {
        if (!_index.TryGetValue(messageId, out var location) ||
            !string.Equals(location.SourcePath, sourcePath, StringComparison.Ordinal))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (location.Kind == MailboxSourceKind.Maildir)
        {
            if (location.EntryPath is null)
            {
                return null;
            }

            var readEntry = _fileSystem.ReadAllBytes(location.EntryPath, MaxMessageBytes);
            if (!readEntry.TryGetValue(out var bytes))
            {
                return null;
            }

            var raw = new RawMessage(location.Index, 0, bytes.Length, string.Empty);
            var parsed = MboxMessageParser.TryParse(sourcePath, raw, bytes);
            if (!parsed.TryGetValue(out var message))
            {
                return null;
            }

            var candidateId = MessageIdentity.ComputeMaildir(
                sourcePath,
                location.UniqueName!,
                message.MessageIdHeader,
                message.From,
                message.To,
                message.Subject,
                message.DateText,
                message.Body,
                location.Occurrence);
            return string.Equals(candidateId, messageId, StringComparison.Ordinal)
                ? message.Body.Contains(term, StringComparison.OrdinalIgnoreCase)
                : null;
        }

        var slice = _fileSystem.ReadSlice(location.SourcePath, location.Offset, location.Length, MaxSourceBytes);
        if (!slice.TryGetValue(out var content))
        {
            return null;
        }

        var mboxRaw = new RawMessage(location.Index, 0, content.Length, location.EnvelopeLine);
        var parsedMbox = MboxMessageParser.TryParse(sourcePath, mboxRaw, content);
        if (!parsedMbox.TryGetValue(out var mboxMessage))
        {
            return null;
        }

        var mboxId = MessageIdentity.ComputeParsed(
            location.SourcePath,
            mboxMessage.MessageIdHeader,
            mboxMessage.From,
            mboxMessage.To,
            mboxMessage.Subject,
            mboxMessage.DateText,
            mboxMessage.Body,
            location.Occurrence);
        return string.Equals(mboxId, messageId, StringComparison.Ordinal)
            ? mboxMessage.Body.Contains(term, StringComparison.OrdinalIgnoreCase)
            : null;
    }

    private bool SearchMboxStreamForMessage(
        string sourcePath,
        string messageId,
        string term,
        CancellationToken cancellationToken)
    {
        var status = StatusOrDefault(sourcePath);
        if (status.Kind != MailboxEntryKind.RegularFile ||
            status.Size == 0 ||
            status.Size > MaxSourceBytes)
        {
            return false;
        }

        var streamed = MboxReader.TailStream(
            status.Size,
            MaxSourceBytes,
            MaxMessagesPerSource,
            StreamingChunkBytes,
            (offset, length) => _fileSystem.ReadSlice(sourcePath, offset, length, MaxSourceBytes),
            out _);
        if (streamed.IsFailure)
        {
            return false;
        }

        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var raw in streamed.Value)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (raw.Length > MaxMessageBytes)
            {
                continue;
            }

            var slice = _fileSystem.ReadSlice(sourcePath, raw.Offset, raw.Length, MaxSourceBytes);
            if (!slice.TryGetValue(out var content))
            {
                return false;
            }

            var parsed = MboxMessageParser.TryParse(sourcePath, raw, content);
            if (!parsed.TryGetValue(out var message))
            {
                continue;
            }

            var occurrence = occurrences.GetValueOrDefault(message.MessageId);
            occurrences[message.MessageId] = occurrence + 1;
            var candidateId = occurrence == 0
                ? message.MessageId
                : MessageIdentity.ComputeParsed(
                    sourcePath,
                    message.MessageIdHeader,
                    message.From,
                    message.To,
                    message.Subject,
                    message.DateText,
                    message.Body,
                    occurrence);
            if (string.Equals(candidateId, messageId, StringComparison.Ordinal))
            {
                return message.Body.Contains(term, StringComparison.OrdinalIgnoreCase);
            }
        }

        return false;
    }

    private MailboxSourceKind ResolveKind(string sourcePath)
    {
        foreach (var cache in _caches.Values)
        {
            if (cache.Messages.Count > 0 &&
                string.Equals(cache.Messages[0].SourcePath, sourcePath, StringComparison.Ordinal))
            {
                return cache.Kind;
            }
        }

        return MailboxSourceKind.Mbox;
    }

    public Result<bool> MarkRead(string messageId, bool isRead)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);

        var result = isRead ? MarkReadMany([messageId]) : MarkUnreadMany([messageId]);
        return result.IsFailure
            ? Result<bool>.Failure(result.Error)
            : Result<bool>.Success(result.Value > 0);
    }

    public Result<int> MarkReadMany(IEnumerable<string> messageIds)
    {
        ArgumentNullException.ThrowIfNull(messageIds);

        lock (_gate)
        {
            EnsureState();
            if (_stateLoadFailed)
            {
                return Result<int>.Failure(new CoreError(
                    MailboxErrorCodes.StateUnreadable,
                    _stateLoadFailure!));
            }

            var admitted = new List<string>();
            var addedRead = new List<string>();
            foreach (var messageId in messageIds)
            {
                if (string.IsNullOrWhiteSpace(messageId))
                {
                    continue;
                }

                if (_known!.Add(messageId))
                {
                    admitted.Add(messageId);
                }

                if (_read!.Add(messageId))
                {
                    addedRead.Add(messageId);
                }
            }

            if (addedRead.Count == 0)
            {
                foreach (var messageId in admitted)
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

                foreach (var messageId in admitted)
                {
                    _known!.Remove(messageId);
                }

                return Result<int>.Failure(error);
            }

            return Result<int>.Success(addedRead.Count);
        }
    }

    public Result<int> MarkUnreadMany(IEnumerable<string> messageIds)
    {
        ArgumentNullException.ThrowIfNull(messageIds);

        lock (_gate)
        {
            EnsureState();
            if (_stateLoadFailed)
            {
                return Result<int>.Failure(new CoreError(
                    MailboxErrorCodes.StateUnreadable,
                    _stateLoadFailure!));
            }

            var admitted = new List<string>();
            var removed = new List<string>();
            foreach (var messageId in messageIds)
            {
                if (string.IsNullOrWhiteSpace(messageId))
                {
                    continue;
                }

                if (_known!.Add(messageId))
                {
                    admitted.Add(messageId);
                }

                if (_read!.Remove(messageId))
                {
                    removed.Add(messageId);
                }
            }

            if (removed.Count == 0)
            {
                foreach (var messageId in admitted)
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

                foreach (var messageId in admitted)
                {
                    _known!.Remove(messageId);
                }

                return Result<int>.Failure(error);
            }

            return Result<int>.Success(removed.Count);
        }
    }

    public Result<int> MarkAllRead(IEnumerable<string> messageIds) => MarkReadMany(messageIds);

    public Result<int> MarkAllUnread(IEnumerable<string> messageIds) => MarkUnreadMany(messageIds);

    public Result<bool> Delete(string messageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        var result = DeleteMany([messageId]);
        return result.IsFailure
            ? Result<bool>.Failure(result.Error)
            : Result<bool>.Success(result.Value > 0);
    }

    public Result<bool> Restore(string messageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        var result = RestoreMany([messageId]);
        return result.IsFailure
            ? Result<bool>.Failure(result.Error)
            : Result<bool>.Success(result.Value > 0);
    }

    public Result<int> DeleteMany(IEnumerable<string> messageIds)
    {
        ArgumentNullException.ThrowIfNull(messageIds);

        lock (_gate)
        {
            EnsureState();
            if (_stateLoadFailed)
            {
                return Result<int>.Failure(new CoreError(
                    MailboxErrorCodes.StateUnreadable,
                    _stateLoadFailure!));
            }

            var admitted = new List<string>();
            var deleted = new List<string>();
            foreach (var messageId in messageIds)
            {
                if (string.IsNullOrWhiteSpace(messageId))
                {
                    continue;
                }

                var knownAdded = _known!.Add(messageId);
                if (_deleted!.Add(messageId))
                {
                    if (knownAdded)
                    {
                        admitted.Add(messageId);
                    }

                    deleted.Add(messageId);
                }
                else if (knownAdded)
                {
                    _known.Remove(messageId);
                }
            }

            if (deleted.Count == 0)
            {
                return Result<int>.Success(0);
            }

            var saved = SaveState();
            if (saved.TryGetError(out var error))
            {
                foreach (var messageId in deleted)
                {
                    _deleted!.Remove(messageId);
                }

                foreach (var messageId in admitted)
                {
                    _known!.Remove(messageId);
                }

                return Result<int>.Failure(error);
            }

            return Result<int>.Success(deleted.Count);
        }
    }

    public Result<int> RestoreMany(IEnumerable<string> messageIds)
    {
        ArgumentNullException.ThrowIfNull(messageIds);

        lock (_gate)
        {
            EnsureState();
            if (_stateLoadFailed)
            {
                return Result<int>.Failure(new CoreError(
                    MailboxErrorCodes.StateUnreadable,
                    _stateLoadFailure!));
            }

            var restored = new List<string>();
            foreach (var messageId in messageIds)
            {
                if (string.IsNullOrWhiteSpace(messageId))
                {
                    continue;
                }

                if (_deleted!.Remove(messageId))
                {
                    restored.Add(messageId);
                }
            }

            if (restored.Count == 0)
            {
                return Result<int>.Success(0);
            }

            var saved = SaveState();
            if (saved.TryGetError(out var error))
            {
                foreach (var messageId in restored)
                {
                    _deleted!.Add(messageId);
                }

                return Result<int>.Failure(error);
            }

            return Result<int>.Success(restored.Count);
        }
    }

    private static int TrimState(HashSet<string> set, HashSet<string> keep, int excess)
    {
        if (set.Count == 0 || excess <= 0)
        {
            return 0;
        }

        var removed = 0;
        foreach (var id in set.Where(id => !keep.Contains(id)).ToArray())
        {
            if (removed >= excess)
            {
                break;
            }

            if (set.Remove(id))
            {
                removed++;
            }
        }

        return removed;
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
            _stateLoadFailed = true;
            _stateLoadFailure = string.Concat(
                "The previous state could not be read: ",
                loaded.TryGetError(out var loadError) ? loadError.Message : "The state file could not be parsed.");
            _stateWarning = _stateLoadFailure;
            _state = new MailState();
        }

        _known = new HashSet<string>(_state.KnownIds, StringComparer.Ordinal);
        _read = new HashSet<string>(_state.ReadIds, StringComparer.Ordinal);
        _deleted = new HashSet<string>(_state.DeletedIds, StringComparer.Ordinal);
    }

    private Result<bool> SaveState()
    {
        var total = _known!.Count + _read!.Count + _deleted!.Count;
        if (total > MailState.MaxTotalEntries ||
            _known.Any(static id => !IsValidStateId(id)) ||
            _read!.Any(static id => !IsValidStateId(id)) ||
            _deleted!.Any(static id => !IsValidStateId(id)))
        {
            return Result<bool>.Failure(new CoreError(
                MailboxErrorCodes.StateUnwritable,
                "The state file is above the size limit."));
        }

        _state!.KnownIds = [.. _known];
        _state.ReadIds = [.. _read!];
        _state.DeletedIds = [.. _deleted!];
        var saved = _stateStore.Save(_state);
        if (saved.IsSuccess)
        {
            _stateVersion++;
        }

        return saved;
    }

    private static bool IsValidStateId(string id) =>
        !string.IsNullOrWhiteSpace(id) && id.Length <= MailState.MaxIdLength;

    private MailboxFileStatus StatusOrDefault(string path)
    {
        var status = _fileSystem.GetStatus(path);
        return status.TryGetValue(out var value)
            ? value
            : new MailboxFileStatus(MailboxEntryKind.Missing, 0, 0, 0, 0);
    }

    private static string CacheKey(MailboxSource source) =>
        string.Concat(source.Kind.ToString(), "\0", source.Name, "\0", source.Path);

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

        return right.Index.CompareTo(left.Index);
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

    private sealed class SourceCache
    {
        public required MailboxSourceKind Kind { get; init; }

        public required List<CachedMessage> Messages { get; init; }

        public required MailboxFileStatus PrimaryStatus { get; init; }

        public required MailboxFileStatus SecondaryStatus { get; init; }

        public string? Error { get; init; }

        public Dictionary<string, MaildirFileEntry> MaildirFiles { get; init; } = new(StringComparer.Ordinal);
    }

    private sealed record MaildirFileEntry(
        MailboxFileStatus Status,
        string EntryPath,
        CachedMessage Message);

    private sealed record CachedMessage(
        string Id,
        string BaseId,
        int Occurrence,
        string SourcePath,
        string SourceName,
        int Index,
        string From,
        string To,
        string Subject,
        DateTimeOffset? Date,
        string Preview,
        int SizeBytes,
        long Offset,
        int Length,
        string EnvelopeLine,
        string? EntryPath,
        string? UniqueName,
        bool SeedRead);

    private sealed record MailboxMessageLocation(
        string SourcePath,
        MailboxSourceKind Kind,
        long Offset,
        int Length,
        int Index,
        string EnvelopeLine,
        int Occurrence,
        string? EntryPath,
        string? UniqueName);
}
