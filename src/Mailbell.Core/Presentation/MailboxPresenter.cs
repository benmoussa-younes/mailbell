// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Core.Diagnostics;
using Core.Mvp.Presenters;
using Mailbell.Core.Model;
using Mailbell.Core.Notifications;
using Mailbell.Core.Services;

namespace Mailbell.Core.Presentation;

public sealed class MailboxPresenter : PresenterBase<IMailboxView>
{
    private readonly MailboxService _service;
    private readonly string _homeDirectory;
    private readonly string _userName;
    private readonly IReadOnlyList<string> _extraSources;
    private readonly INotifier? _notifier;
    private readonly IApplicationLogger? _logger;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private MailboxScan? _scan;
    private string? _selectedSourcePath;
    private string? _selectedMessageId;
    private string _search = string.Empty;
    private MailMessageContent? _reader;
    private string? _error;
    private string _status = string.Empty;

    public MailboxPresenter(
        IMailboxView view,
        MailboxService service,
        string homeDirectory,
        string userName,
        IReadOnlyList<string>? extraSources = null,
        INotifier? notifier = null,
        IApplicationLogger? logger = null)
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

        view.RefreshRequested += () => Observe(RefreshAsync());
        view.SourceSelected += path => Observe(SelectSourceAsync(path));
        view.MessageSelected += id => Observe(SelectMessageAsync(id));
        view.SearchChanged += text => SearchChanged(text);
        view.MarkUnreadRequested += id => Observe(MarkUnreadAsync(id));
        view.MarkAllReadRequested += () => Observe(MarkAllReadAsync());
    }

    public MailboxScan? LastScan => _scan;

    protected override ValueTask OnInitializeAsync(CancellationToken cancellationToken) =>
        new(RefreshCoreAsync(notify: true, wait: true, cancellationToken));

    public async Task RefreshAsync() =>
        await RefreshCoreAsync(notify: true, wait: true, CancellationToken.None).ConfigureAwait(true);

    public async Task PollAsync() =>
        await RefreshCoreAsync(notify: true, wait: false, CancellationToken.None).ConfigureAwait(true);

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

        SetBusy(true);
        try
        {
            var result = await Task.Run(
                () =>
                {
                    var sources = _service.DiscoverSources(_homeDirectory, _userName, _extraSources);
                    return _service.Scan(sources);
                },
                cancellationToken).ConfigureAwait(true);

            if (!result.TryGetValue(out var scan))
            {
                ShowError(result.Error.Message);
                return;
            }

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
            if (notify && scan.NewMessages.Count > 0)
            {
                await NotifyAsync(scan.NewMessages, cancellationToken).ConfigureAwait(true);
            }
        }
        finally
        {
            SetBusy(false);
            _operationGate.Release();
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
        _selectedSourcePath = path;
        Publish();
        await Task.CompletedTask.ConfigureAwait(true);
    }

    public async Task SelectMessageAsync(string? messageId)
    {
        if (messageId is null)
        {
            _selectedMessageId = null;
            _reader = null;
            Publish();
            return;
        }

        await _operationGate.WaitAsync().ConfigureAwait(true);
        SetBusy(true);
        try
        {
            var summary = _scan?.Messages.FirstOrDefault(message => string.Equals(message.Id, messageId, StringComparison.Ordinal));
            if (summary is null)
            {
                return;
            }

            _selectedMessageId = messageId;
            _error = null;
            UpdateReadState(summary, isRead: true);

            var result = await Task.Run(() => _service.ReadMessage(summary.SourcePath, messageId)).ConfigureAwait(true);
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
        finally
        {
            SetBusy(false);
            _operationGate.Release();
        }
    }

    public async Task MarkUnreadAsync(string messageId)
    {
        await _operationGate.WaitAsync().ConfigureAwait(true);
        SetBusy(true);
        try
        {
            var summary = _scan?.Messages.FirstOrDefault(message => string.Equals(message.Id, messageId, StringComparison.Ordinal));
            if (summary is null)
            {
                return;
            }

            UpdateReadState(summary, isRead: false);
            Publish();
        }
        finally
        {
            SetBusy(false);
            _operationGate.Release();
        }
    }

    public async Task MarkAllReadAsync()
    {
        await _operationGate.WaitAsync().ConfigureAwait(true);
        SetBusy(true);
        try
        {
            if (_scan is null)
            {
                return;
            }

            var ids = FilterMessages(_scan, _selectedSourcePath, _search)
                .Where(static message => !message.IsRead)
                .Select(static message => (MailMessageSummary?)message)
                .ToArray();
            if (ids.Length == 0)
            {
                return;
            }

            var result = await Task.Run(
                () => _service.MarkAllRead(ids.Select(static message => message!.Id))).ConfigureAwait(true);
            if (result.TryGetError(out var error))
            {
                ShowError(error.Message);
                return;
            }

            var idSet = ids.Select(static message => message!.Id).ToHashSet(StringComparer.Ordinal);
            _scan = _scan with
            {
                Messages = _scan.Messages
                    .Select(message => idSet.Contains(message.Id) ? message with { IsRead = true } : message)
                    .ToArray(),
            };
            _error = null;
            Publish();
        }
        finally
        {
            SetBusy(false);
            _operationGate.Release();
        }
    }

    private void UpdateReadState(MailMessageSummary summary, bool isRead)
    {
        if (summary.IsRead == isRead)
        {
            return;
        }

        var result = _service.MarkRead(summary.Id, isRead);
        if (result.TryGetError(out var error))
        {
            ShowError(error.Message);
            return;
        }

        if (_scan is null)
        {
            return;
        }

        _scan = _scan with
        {
            Messages = _scan.Messages
                .Select(message => string.Equals(message.Id, summary.Id, StringComparison.Ordinal)
                    ? message with { IsRead = isRead }
                    : message)
                .ToArray(),
        };
    }

    public void SearchChanged(string search)
    {
        _search = search ?? string.Empty;
        if (_selectedMessageId is not null && _scan is not null)
        {
            var visible = FilterMessages(_scan, _selectedSourcePath, _search);
            if (!visible.Any(message => string.Equals(message.Id, _selectedMessageId, StringComparison.Ordinal)))
            {
                _selectedMessageId = null;
                _reader = null;
            }
        }

        Publish();
    }

    private async Task NotifyAsync(IReadOnlyList<MailMessageSummary> newMessages, CancellationToken cancellationToken)
    {
        if (_notifier is null || newMessages.Count == 0)
        {
            return;
        }

        var newest = newMessages[0];
        var plural = newMessages.Count == 1 ? string.Empty : "s";
        var body = string.Create(
            CultureInfo.InvariantCulture,
            $"{newMessages.Count} new local message{plural}: {newest.Subject}");
        try
        {
            await _notifier.NotifyAsync("Mailbell", body, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            _logger?.Log(LogLevel.Warning, "The desktop notification could not be sent.");
        }
    }

    private void Publish()
    {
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
                null));
            return;
        }

        var all = _scan.Messages;
        var filtered = FilterMessages(_scan, _selectedSourcePath, _search);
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

        var sourceItems = BuildSourceItems(_scan, all);
        var messageItems = filtered
            .Select(message => new MailMessageItem(
                message.Id,
                message.SourceName,
                message.From,
                message.Subject,
                message.Preview,
                FormatDate(message.Date),
                message.IsRead))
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

        View.ShowSnapshot(new MailboxViewSnapshot(
            sourceItems,
            messageItems,
            _selectedSourcePath,
            _selectedMessageId,
            _search,
            all.Count(static message => !message.IsRead),
            all.Count,
            _status,
            _error,
            reader));
    }

    private static List<MailSourceItem> BuildSourceItems(
        MailboxScan scan,
        IReadOnlyList<MailMessageSummary> all)
    {
        var items = new List<MailSourceItem>
        {
            new(
                null,
                "All mail",
                string.Create(CultureInfo.InvariantCulture, $"{all.Count} messages"),
                all.Count(static message => !message.IsRead),
                all.Count,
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

    private static IReadOnlyList<MailMessageSummary> FilterMessages(
        MailboxScan scan,
        string? sourcePath,
        string search)
    {
        IEnumerable<MailMessageSummary> query = scan.Messages;
        if (sourcePath is not null)
        {
            query = query.Where(message => string.Equals(message.SourcePath, sourcePath, StringComparison.Ordinal));
        }

        if (search.Length > 0)
        {
            query = query.Where(message =>
                message.Subject.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                message.From.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                message.Preview.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        return [.. query];
    }

    private static string FormatDate(DateTimeOffset? date) =>
        date is { } value
            ? value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : "Unknown date";

    private void ShowError(string message)
    {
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
        catch (Exception exception)
        {
            _logger?.Log(LogLevel.Error, string.Concat("mailbox: ", exception.GetType().Name));
            ShowError("The operation failed unexpectedly.");
            Publish();
        }
    }
}
