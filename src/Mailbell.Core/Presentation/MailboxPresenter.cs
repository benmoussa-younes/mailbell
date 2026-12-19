// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Core.Diagnostics;
using Core.Mvp.Presenters;
using Mailbell.Core.Model;
using Mailbell.Core.Notifications;
using Mailbell.Core.Services;
using Mailbell.Core.State;

namespace Mailbell.Core.Presentation;

public sealed class MailboxPresenter : PresenterBase<IMailboxView>
{
    private readonly MailboxService _service;
    private readonly string _homeDirectory;
    private readonly string _userName;
    private readonly IReadOnlyList<string> _extraSources;
    private readonly INotifier? _notifier;
    private readonly IApplicationLogger? _logger;
    private readonly MailPreferences _preferences;
    private readonly TimeSpan _searchDebounce;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly HashSet<string> _bodyMatches = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Action _detach;
    private bool _disposed;
    private MailboxScan? _scan;
    private string? _selectedSourcePath;
    private string? _selectedMessageId;
    private string _search = string.Empty;
    private bool _showDeleted;
    private MailMessageContent? _reader;
    private string? _error;
    private string _status = string.Empty;
    private string _bodySearch = string.Empty;
    private CancellationTokenSource? _searchCts;
    private int _searchGeneration;
    private UndoKind _undoKind;
    private string? _undoId;
    private string[] _undoIds = [];
    private string? _undoLabel;

    public MailboxPresenter(
        IMailboxView view,
        MailboxService service,
        string homeDirectory,
        string userName,
        IReadOnlyList<string>? extraSources = null,
        INotifier? notifier = null,
        IApplicationLogger? logger = null,
        MailPreferences? preferences = null,
        TimeSpan? searchDebounce = null)
        : base(view)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentException.ThrowIfNullOrWhiteSpace(homeDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);

        _service = service;
        _homeDirectory = homeDirectory;
        _userName = userName;
        _extraSources = extraSources ?? [];
        _notifier = notifier;
        _logger = logger;
        _preferences = preferences ?? new MailPreferences();
        _searchDebounce = searchDebounce ?? TimeSpan.FromMilliseconds(300);

        Action onRefresh = () => Observe(RefreshAsync());
        Action<string?> onSourceSelected = path => Observe(SelectSourceAsync(path));
        Action<string?> onMessageSelected = id => Observe(SelectMessageAsync(id));
        Action<string> onSearchChanged = SearchChanged;
        Action<IReadOnlyList<string>> onMarkRead = ids => Observe(MarkReadManyAsync(ids));
        Action<IReadOnlyList<string>> onMarkUnread = ids => Observe(MarkUnreadManyAsync(ids));
        Action<IReadOnlyList<string>> onDelete = ids => Observe(DeleteManyAsync(ids));
        Action<IReadOnlyList<string>> onRestore = ids => Observe(RestoreManyAsync(ids));
        Action onMarkAllRead = () => Observe(MarkAllReadAsync());
        Action onShowDeletedToggled = () => Observe(ToggleShowDeletedAsync());
        Action onUndo = () => Observe(UndoAsync());

        view.RefreshRequested += onRefresh;
        view.SourceSelected += onSourceSelected;
        view.MessageSelected += onMessageSelected;
        view.SearchChanged += onSearchChanged;
        view.MarkReadRequested += onMarkRead;
        view.MarkUnreadRequested += onMarkUnread;
        view.DeleteRequested += onDelete;
        view.RestoreRequested += onRestore;
        view.MarkAllReadRequested += onMarkAllRead;
        view.ShowDeletedToggled += onShowDeletedToggled;
        view.UndoRequested += onUndo;
        _detach = () =>
        {
            view.RefreshRequested -= onRefresh;
            view.SourceSelected -= onSourceSelected;
            view.MessageSelected -= onMessageSelected;
            view.SearchChanged -= onSearchChanged;
            view.MarkReadRequested -= onMarkRead;
            view.MarkUnreadRequested -= onMarkUnread;
            view.DeleteRequested -= onDelete;
            view.RestoreRequested -= onRestore;
            view.MarkAllReadRequested -= onMarkAllRead;
            view.ShowDeletedToggled -= onShowDeletedToggled;
            view.UndoRequested -= onUndo;
        };
    }

    public MailboxScan? LastScan => _scan;

    protected override async ValueTask OnInitializeAsync(CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await RefreshCoreAsync(notify: true, wait: true, linked.Token).ConfigureAwait(true);
    }

    public async Task RefreshAsync()
    {
        if (_disposed)
        {
            return;
        }

        await RefreshCoreAsync(notify: true, wait: true, _lifetime.Token).ConfigureAwait(true);
    }

    public async Task PollAsync()
    {
        if (_disposed)
        {
            return;
        }

        await RefreshCoreAsync(notify: true, wait: false, _lifetime.Token).ConfigureAwait(true);
    }

    public void Stop()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _detach();
        _lifetime.Cancel();
        _searchCts?.Cancel();
    }

    protected override async ValueTask OnDisposeAsync()
    {
        Stop();
        try
        {
            await _operationGate.WaitAsync().ConfigureAwait(true);
            _operationGate.Release();
        }
        catch (ObjectDisposedException)
        {
        }

        _searchCts?.Dispose();
        _searchCts = null;
        _operationGate.Dispose();
        _lifetime.Dispose();
    }

    private async Task RefreshCoreAsync(bool notify, bool wait, CancellationToken cancellationToken)
    {
        if (wait)
        {
            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(true);
        }
        else if (!_operationGate.Wait(0, cancellationToken))
        {
            return;
        }

        try
        {
            SetBusy(true);
            MailboxScan? scan;
            try
            {
                var result = await Task.Run(
                    () =>
                    {
                        var sources = _service.DiscoverSources(_homeDirectory, _userName, _extraSources);
                        return _service.Scan(sources, cancellationToken);
                    },
                    cancellationToken).ConfigureAwait(true);

                if (_disposed)
                {
                    return;
                }

                if (!result.TryGetValue(out scan))
                {
                    ShowError(result.Error.Message);
                    return;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || _disposed)
            {
                return;
            }

            var scanChanged = _scan is null ||
                              !ReferenceEquals(_scan.Messages, scan.Messages) ||
                              !ReferenceEquals(_scan.Sources, scan.Sources) ||
                              _scan.Errors.Count != scan.Errors.Count;

            if (scan.Errors.Count > 0 &&
                scan.Messages.Count == 0 &&
                scan.Sources.Count > 0 &&
                scan.Sources.All(static source => !source.IsReadable) &&
                _scan is { Messages.Count: > 0 })
            {
                _error = scan.Errors[0].Message;
                _logger?.Log(LogLevel.Warning, string.Concat("mailbox scan: ", _error));
                Publish();
                return;
            }

            _scan = scan;
            if (scanChanged && !string.IsNullOrWhiteSpace(_search))
            {
                StartBodySearch(debounce: false);
            }

            if (scanChanged)
            {
                ReconcileSelection(scan);
                _error = scan.Errors.Count > 0 ? scan.Errors[0].Message : null;
                if (_error is not null)
                {
                    _logger?.Log(LogLevel.Warning, string.Concat("mailbox scan: ", _error));
                }

                _status = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Last scan {scan.ScannedAt.ToLocalTime():HH:mm:ss}");
                Publish();
            }

            if (notify && !_disposed && scan.NewMessages.Count > 0)
            {
                await NotifyAsync(scan.NewMessages, cancellationToken).ConfigureAwait(true);
            }
        }
        finally
        {
            _operationGate.Release();
            SetBusy(false);
        }
    }

    private void ReconcileSelection(MailboxScan scan)
    {
        if (_selectedSourcePath is not null &&
            !scan.Sources.Any(source => string.Equals(source.Path, _selectedSourcePath, StringComparison.Ordinal)))
        {
            _selectedSourcePath = null;
        }

        if (_selectedMessageId is not null &&
            !scan.Messages.Any(message => string.Equals(message.Id, _selectedMessageId, StringComparison.Ordinal)))
        {
            _selectedMessageId = null;
            _reader = null;
        }
    }

    public async Task SelectSourceAsync(string? path)
    {
        if (_disposed)
        {
            return;
        }

        _selectedSourcePath = path;
        Publish();
        await Task.CompletedTask.ConfigureAwait(true);
    }

    public async Task SelectMessageAsync(string? messageId)
    {
        if (_disposed)
        {
            return;
        }

        if (messageId is null)
        {
            _selectedMessageId = null;
            _reader = null;
            Publish();
            return;
        }

        await _operationGate.WaitAsync(_lifetime.Token).ConfigureAwait(true);
        try
        {
            SetBusy(true);
            var summary = _scan?.Messages.FirstOrDefault(message => string.Equals(message.Id, messageId, StringComparison.Ordinal));
            if (summary is null)
            {
                return;
            }

            _selectedMessageId = messageId;
            _error = null;
            if (!summary.IsDeleted)
            {
                await UpdateReadStateAsync(summary, isRead: true).ConfigureAwait(true);
            }

            var result = await Task.Run(
                () => _service.ReadMessage(summary.SourcePath, messageId, _lifetime.Token)).ConfigureAwait(true);
            if (!string.Equals(_selectedMessageId, messageId, StringComparison.Ordinal))
            {
                return;
            }

            if (result.TryGetValue(out var content))
            {
                _reader = content;
            }
            else
            {
                ShowError(result.Error.Message);
            }

            Publish();
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        finally
        {
            _operationGate.Release();
            SetBusy(false);
        }
    }

    public Task MarkReadAsync(string messageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        return MarkReadManyAsync([messageId]);
    }

    public async Task MarkReadManyAsync(IReadOnlyList<string> messageIds)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        if (_disposed)
        {
            return;
        }

        await _operationGate.WaitAsync(_lifetime.Token).ConfigureAwait(true);
        try
        {
            SetBusy(true);
            if (_scan is null)
            {
                return;
            }

            var ids = messageIds
                .Where(static id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var applicable = ids
                .Where(id => _scan.Messages.Any(message =>
                    string.Equals(message.Id, id, StringComparison.Ordinal) && !message.IsDeleted))
                .ToArray();
            if (applicable.Length == 0)
            {
                return;
            }

            var result = await Task.Run(() => _service.MarkReadMany(applicable)).ConfigureAwait(true);
            if (result.TryGetError(out var error))
            {
                ShowError(error.Message);
                return;
            }

            UpdateReadStates(applicable, isRead: true);
            _error = null;
            Publish();
        }
        finally
        {
            _operationGate.Release();
            SetBusy(false);
        }
    }

    public async Task DeleteAsync(string messageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        await DeleteManyAsync([messageId]).ConfigureAwait(true);
    }

    public async Task DeleteManyAsync(IReadOnlyList<string> messageIds)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        if (_disposed)
        {
            return;
        }

        await _operationGate.WaitAsync(_lifetime.Token).ConfigureAwait(true);
        try
        {
            SetBusy(true);
            if (_scan is null)
            {
                return;
            }

            var ids = messageIds
                .Where(static id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var applicable = ids
                .Where(id => _scan.Messages.Any(message =>
                    string.Equals(message.Id, id, StringComparison.Ordinal) && !message.IsDeleted))
                .ToArray();
            if (applicable.Length == 0)
            {
                return;
            }

            var result = await Task.Run(() => _service.DeleteMany(applicable)).ConfigureAwait(true);
            if (result.TryGetError(out var error))
            {
                ShowError(error.Message);
                return;
            }

            UpdateDeletedStates(applicable, isDeleted: true);
            _undoIds = _undoKind == UndoKind.Delete ? [.. _undoIds, .. applicable] : applicable;
            _undoKind = UndoKind.Delete;
            _undoId = applicable[^1];
            _undoLabel = _undoIds.Length > 1 ? "Messages hidden" : "Message hidden";
            if (_selectedMessageId is { } selected && applicable.Contains(selected, StringComparer.Ordinal))
            {
                _selectedMessageId = null;
                _reader = null;
            }

            _error = null;
            Publish();
        }
        finally
        {
            _operationGate.Release();
            SetBusy(false);
        }
    }

    public async Task RestoreAsync(string messageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        await RestoreManyAsync([messageId]).ConfigureAwait(true);
    }

    public async Task RestoreManyAsync(IReadOnlyList<string> messageIds)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        if (_disposed)
        {
            return;
        }

        await _operationGate.WaitAsync(_lifetime.Token).ConfigureAwait(true);
        try
        {
            SetBusy(true);
            if (_scan is null)
            {
                return;
            }

            var ids = messageIds
                .Where(static id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var applicable = ids
                .Where(id => _scan.Messages.Any(message =>
                    string.Equals(message.Id, id, StringComparison.Ordinal) && message.IsDeleted))
                .ToArray();
            if (applicable.Length == 0)
            {
                return;
            }

            var result = await Task.Run(() => _service.RestoreMany(applicable)).ConfigureAwait(true);
            if (result.TryGetError(out var error))
            {
                ShowError(error.Message);
                return;
            }

            UpdateDeletedStates(applicable, isDeleted: false);
            _undoIds = _undoKind == UndoKind.Restore ? [.. _undoIds, .. applicable] : applicable;
            _undoKind = UndoKind.Restore;
            _undoId = applicable[^1];
            _undoLabel = _undoIds.Length > 1 ? "Messages restored" : "Message restored";
            _error = null;
            Publish();
        }
        finally
        {
            _operationGate.Release();
            SetBusy(false);
        }
    }

    public async Task ToggleShowDeletedAsync()
    {
        if (_disposed)
        {
            return;
        }

        await _operationGate.WaitAsync(_lifetime.Token).ConfigureAwait(true);
        try
        {
            _showDeleted = !_showDeleted;
            if (!_showDeleted)
            {
                ReconcileSelectionForVisibility();
            }

            Publish();
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private void ReconcileSelectionForVisibility()
    {
        if (_selectedMessageId is null || _scan is null)
        {
            return;
        }

        var visible = FilterMessages(_scan, _selectedSourcePath, _search, _showDeleted);
        if (!visible.Any(message => string.Equals(message.Id, _selectedMessageId, StringComparison.Ordinal)))
        {
            _selectedMessageId = null;
            _reader = null;
        }
    }

    private void UpdateDeletedStates(IReadOnlyCollection<string> ids, bool isDeleted)
    {
        if (_scan is null)
        {
            return;
        }

        var idSet = ids.ToHashSet(StringComparer.Ordinal);
        _scan = _scan with
        {
            Messages = _scan.Messages
                .Select(message => idSet.Contains(message.Id)
                    ? message with { IsDeleted = isDeleted }
                    : message)
                .ToArray(),
        };
    }

    private void UpdateReadStates(IReadOnlyCollection<string> ids, bool isRead)
    {
        if (_scan is null)
        {
            return;
        }

        var idSet = ids.ToHashSet(StringComparer.Ordinal);
        _scan = _scan with
        {
            Messages = _scan.Messages
                .Select(message => idSet.Contains(message.Id)
                    ? message with { IsRead = isRead }
                    : message)
                .ToArray(),
        };
    }

    public async Task MarkUnreadAsync(string messageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        await MarkUnreadManyAsync([messageId]).ConfigureAwait(true);
    }

    public async Task MarkUnreadManyAsync(IReadOnlyList<string> messageIds)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        if (_disposed)
        {
            return;
        }

        await _operationGate.WaitAsync(_lifetime.Token).ConfigureAwait(true);
        try
        {
            SetBusy(true);
            if (_scan is null)
            {
                return;
            }

            var ids = messageIds
                .Where(static id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var applicable = ids
                .Where(id => _scan.Messages.Any(message => string.Equals(message.Id, id, StringComparison.Ordinal)))
                .ToArray();
            if (applicable.Length == 0)
            {
                return;
            }

            var result = await Task.Run(() => _service.MarkUnreadMany(applicable)).ConfigureAwait(true);
            if (result.TryGetError(out var error))
            {
                ShowError(error.Message);
                return;
            }

            UpdateReadStates(applicable, isRead: false);
            _error = null;
            Publish();
        }
        finally
        {
            _operationGate.Release();
            SetBusy(false);
        }
    }

    public async Task MarkAllReadAsync()
    {
        if (_disposed)
        {
            return;
        }

        await _operationGate.WaitAsync(_lifetime.Token).ConfigureAwait(true);
        try
        {
            SetBusy(true);
            if (_scan is null)
            {
                return;
            }

            var ids = FilterMessages(_scan, _selectedSourcePath, _search, includeDeleted: false)
                .Where(static message => !message.IsRead)
                .Select(static message => message.Id)
                .ToArray();
            if (ids.Length == 0)
            {
                return;
            }

            var result = await Task.Run(() => _service.MarkReadMany(ids)).ConfigureAwait(true);
            if (result.TryGetError(out var error))
            {
                ShowError(error.Message);
                return;
            }

            UpdateReadStates(ids, isRead: true);
            _undoKind = UndoKind.MarkAllRead;
            _undoId = null;
            _undoIds = ids;
            _undoLabel = ids.Length == 1
                ? "Message marked read"
                : string.Create(CultureInfo.InvariantCulture, $"{ids.Length} messages marked read");
            _error = null;
            Publish();
        }
        finally
        {
            _operationGate.Release();
            SetBusy(false);
        }
    }

    private async Task UpdateReadStateAsync(MailMessageSummary summary, bool isRead)
    {
        if (summary.IsRead == isRead)
        {
            return;
        }

        var result = await Task.Run(() => _service.MarkReadMany([summary.Id])).ConfigureAwait(true);
        if (_disposed)
        {
            return;
        }

        if (result.TryGetError(out var error))
        {
            ShowError(error.Message);
            return;
        }

        if (_scan is null)
        {
            return;
        }

        UpdateReadStates([summary.Id], isRead);
    }

    public void SearchChanged(string search)
    {
        if (_disposed)
        {
            return;
        }

        _search = search ?? string.Empty;
        CancelBodySearch();
        _bodyMatches.Clear();
        _bodySearch = _search;
        ReconcileSelectionForVisibility();
        Publish();
        if (!string.IsNullOrWhiteSpace(_search))
        {
            StartBodySearch(debounce: true);
        }
    }

    private void CancelBodySearch()
    {
        _searchGeneration++;
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;
    }

    private void StartBodySearch(bool debounce)
    {
        CancelBodySearch();
        _bodyMatches.Clear();
        _bodySearch = _search;
        if (string.IsNullOrWhiteSpace(_search))
        {
            return;
        }

        _searchCts = new CancellationTokenSource();
        Observe(SearchBodyAsync(_search, _searchGeneration, debounce, _searchCts.Token));
    }

    private async Task SearchBodyAsync(string term, int generation, bool debounce, CancellationToken token)
    {
        if (_scan is null)
        {
            return;
        }

        if (debounce)
        {
            try
            {
                await Task.Delay(_searchDebounce, token).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        if (_disposed || token.IsCancellationRequested ||
            generation != _searchGeneration ||
            !string.Equals(_bodySearch, term, StringComparison.Ordinal))
        {
            return;
        }

        var candidates = _scan.Messages
            .Where(message => !MatchesMetadata(message, term))
            .Select(static message => new MailboxMessageCandidate(message.SourcePath, message.Id))
            .ToArray();
        IReadOnlyList<string> matches;
        try
        {
            var result = await Task.Run(() => _service.FindBodyMatches(term, candidates, token), token).ConfigureAwait(true);
            if (!result.TryGetValue(out var foundMatches))
            {
                return;
            }

            matches = foundMatches;
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (_disposed || token.IsCancellationRequested ||
            generation != _searchGeneration ||
            !string.Equals(_bodySearch, term, StringComparison.Ordinal))
        {
            return;
        }

        foreach (var id in matches)
        {
            _bodyMatches.Add(id);
        }

        ReconcileSelectionForVisibility();
        Publish();
    }

    public async Task UndoAsync()
    {
        if (_disposed || _undoLabel is null)
        {
            return;
        }

        await _operationGate.WaitAsync(_lifetime.Token).ConfigureAwait(true);
        try
        {
            SetBusy(true);
            switch (_undoKind)
            {
                case UndoKind.Delete:
                    {
                        var ids = _undoIds.Length > 0 ? _undoIds : (_undoId is { } one ? [one] : []);
                        var result = await Task.Run(() => _service.RestoreMany(ids)).ConfigureAwait(true);
                        if (result.TryGetError(out var error))
                        {
                            ShowError(error.Message);
                            return;
                        }

                        UpdateDeletedStates(ids, isDeleted: false);
                        break;
                    }
                case UndoKind.Restore:
                    {
                        var ids = _undoIds.Length > 0 ? _undoIds : (_undoId is { } one ? [one] : []);
                        var result = await Task.Run(() => _service.DeleteMany(ids)).ConfigureAwait(true);
                        if (result.TryGetError(out var error))
                        {
                            ShowError(error.Message);
                            return;
                        }

                        UpdateDeletedStates(ids, isDeleted: true);
                        if (_selectedMessageId is { } selectedId && ids.Contains(selectedId, StringComparer.Ordinal))
                        {
                            _selectedMessageId = null;
                            _reader = null;
                        }

                        break;
                    }
                case UndoKind.MarkAllRead:
                    {
                        var ids = _undoIds;
                        var result = await Task.Run(() => _service.MarkUnreadMany(ids)).ConfigureAwait(true);
                        if (result.TryGetError(out var error))
                        {
                            ShowError(error.Message);
                            return;
                        }

                        UpdateReadStates(ids, isRead: false);
                        break;
                    }
                default:
                    return;
            }

            _undoLabel = null;
            _undoKind = UndoKind.None;
            _undoId = null;
            _undoIds = [];
            _error = null;
            Publish();
        }
        finally
        {
            _operationGate.Release();
            SetBusy(false);
        }
    }

    private async Task NotifyAsync(IReadOnlyList<MailMessageSummary> newMessages, CancellationToken cancellationToken)
    {
        if (_disposed || _notifier is null || !_preferences.NotificationsEnabled || newMessages.Count == 0)
        {
            return;
        }

        foreach (var group in newMessages.GroupBy(static message => message.SourcePath, StringComparer.Ordinal))
        {
            if (_preferences.MutedSources.Contains(group.Key, StringComparer.Ordinal))
            {
                continue;
            }

            var items = group.ToArray();
            var newest = items[0];
            var plural = items.Length == 1 ? string.Empty : "s";
            var source = NotificationText(newest.SourceName, 120);
            var subject = NotificationText(newest.Subject, 120);
            var body = string.Create(
                CultureInfo.InvariantCulture,
                $"{items.Length} new local message{plural} in {source}: {subject}");
            try
            {
                await _notifier.NotifyAsync("Mail Bell", body, cancellationToken).ConfigureAwait(true);
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException)
            {
                _logger?.Log(LogLevel.Warning, "The desktop notification could not be sent.");
            }
        }
    }

    private static string NotificationText(string value, int maxLength)
    {
        var builder = new System.Text.StringBuilder(Math.Min(value.Length, maxLength));
        foreach (var character in value)
        {
            if (builder.Length >= maxLength)
            {
                break;
            }

            builder.Append(char.IsControl(character) ? ' ' : character);
        }

        return builder.ToString().Trim();
    }

    private void Publish()
    {
        if (_disposed)
        {
            return;
        }

        if (_scan is null)
        {
            View.ShowSnapshot(new MailboxViewSnapshot(
                [],
                [],
                _selectedSourcePath,
                _selectedMessageId,
                _search,
                0,
                0,
                _status,
                _error,
                null,
                _showDeleted,
                _undoLabel));
            return;
        }

        var all = _scan.Messages;
        var visible = all.Where(static message => !message.IsDeleted).ToArray();
        var filtered = FilterMessages(_scan, _selectedSourcePath, _search, _showDeleted);
        if (_selectedMessageId is not null &&
            !filtered.Any(message => string.Equals(message.Id, _selectedMessageId, StringComparison.Ordinal)))
        {
            _selectedMessageId = null;
            _reader = null;
        }

        if (_reader is not null &&
            !string.Equals(_reader.Id, _selectedMessageId, StringComparison.Ordinal))
        {
            _reader = null;
        }

        var sourceItems = BuildSourceItems(_scan, visible);
        var messageItems = filtered
            .Select(message => new MailMessageItem(
                message.Id,
                message.SourceName,
                message.From,
                message.Subject,
                message.Preview,
                FormatDate(message.Date),
                message.IsRead,
                message.IsDeleted))
            .ToArray();

        var reader = _reader is null ? null : new MailReaderModel(
            _reader.Id,
            _reader.Subject,
            _reader.From,
            _reader.To,
            _reader.DateText,
            _reader.Body,
            _reader.Attachments,
            _reader.IsHtmlConverted);

        var counted = filtered.Where(static message => !message.IsDeleted).ToArray();
        View.ShowSnapshot(new MailboxViewSnapshot(
            sourceItems,
            messageItems,
            _selectedSourcePath,
            _selectedMessageId,
            _search,
            counted.Count(static message => !message.IsRead),
            counted.Length,
            _status,
            _error,
            reader,
            _showDeleted,
            _undoLabel));
    }

    private static List<MailSourceItem> BuildSourceItems(
        MailboxScan scan,
        MailMessageSummary[] all)
    {
        var items = new List<MailSourceItem>
        {
            new(
                null,
                "All mail",
                string.Create(CultureInfo.InvariantCulture, $"{all.Length} messages"),
                all.Count(static message => !message.IsRead),
                all.Length,
                true,
                false,
                null),
        };

        foreach (var source in scan.Sources)
        {
            var sourceMessages = all
                .Where(message => string.Equals(message.SourcePath, source.Path, StringComparison.Ordinal))
                .ToArray();
            var unread = sourceMessages.Count(static message => !message.IsRead);
            var detail = string.Create(CultureInfo.InvariantCulture, $"{sourceMessages.Length} messages");
            items.Add(new MailSourceItem(
                source.Path,
                source.Name,
                detail,
                unread,
                sourceMessages.Length,
                false,
                !source.IsReadable || source.Error is not null,
                source.Error));
        }

        return items;
    }

    private IReadOnlyList<MailMessageSummary> FilterMessages(
        MailboxScan scan,
        string? sourcePath,
        string search,
        bool includeDeleted)
    {
        IEnumerable<MailMessageSummary> query = includeDeleted
            ? scan.Messages
            : scan.Messages.Where(static message => !message.IsDeleted);
        if (sourcePath is not null)
        {
            query = query.Where(message => string.Equals(message.SourcePath, sourcePath, StringComparison.Ordinal));
        }

        if (search.Length > 0)
        {
            query = query.Where(message =>
                MatchesMetadata(message, search) || _bodyMatches.Contains(message.Id));
        }

        return [.. query];
    }

    private static bool MatchesMetadata(MailMessageSummary message, string search) =>
        message.Subject.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        message.From.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        message.Preview.Contains(search, StringComparison.OrdinalIgnoreCase);

    private enum UndoKind
    {
        None,
        Delete,
        Restore,
        MarkAllRead,
    }

    private static string FormatDate(DateTimeOffset? date) =>
        date is { } value
            ? value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : "Unknown date";

    private void ShowError(string message)
    {
        if (_disposed)
        {
            return;
        }

        _error = message;
        _logger?.Log(LogLevel.Warning, string.Concat("mailbox: ", message));
        View.SetError(message);
    }

    private void Observe(Task operation)
    {
        _ = GuardAsync(operation);
    }

    private async Task GuardAsync(Task operation)
    {
        try
        {
            await operation.ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (_disposed)
            {
                return;
            }

            _logger?.Log(LogLevel.Error, string.Concat("mailbox: ", exception.GetType().Name));
            ShowError("The operation failed unexpectedly.");
            Publish();
        }
    }
}
