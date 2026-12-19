// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net.Sockets;
using Core.Diagnostics;
using Mailbell.Core.Notifications;
using Tmds.DBus.Protocol;

namespace Mailbell.App.Notifications;

internal sealed class DesktopNotifier : INotifier, IDisposable
{
    private const string Service = "org.freedesktop.Notifications";
    private const string ObjectPath = "/org/freedesktop/Notifications";
    private const string Interface = "org.freedesktop.Notifications";
    private const string Signature = "susssasa{sv}i";

    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(2);

    private static readonly string[] OpenActions = ["default", "Open"];

    private readonly string _service;
    private readonly string _applicationName;
    private IApplicationLogger? _logger;
    private readonly object _sync = new();
    private Task<bool> _tail = Task.FromResult(true);
    private DBusConnection? _connection;
    private IDisposable? _subscription;
    private int _disposed;

    internal DesktopNotifier(string service = Service, IApplicationLogger? logger = null, string applicationName = "Mail Bell")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(service);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationName);
        _service = service;
        _applicationName = applicationName;
        _logger = logger;
    }

    internal void AttachLogger(IApplicationLogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    public async Task NotifyAsync(string title, string body, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(body);

        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<bool> previous;
        lock (_sync)
        {
            previous = _tail;
            _tail = completion.Task;
        }

        try
        {
            await previous.ConfigureAwait(false);
            var connection = await GetConnectionAsync(cancellationToken).ConfigureAwait(false);
            if (connection is null)
            {
                return;
            }

            var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(_service, ObjectPath, Interface, "Notify", Signature, MessageFlags.None);
            writer.WriteString(_applicationName);
            writer.WriteUInt32(0);
            writer.WriteString(string.Empty);
            writer.WriteString(title);
            writer.WriteString(body);
            writer.WriteArray(OpenActions);
            var hints = writer.WriteArrayStart(DBusType.DictEntry);
            writer.WriteArrayEnd(hints);
            writer.WriteInt32(-1);
            await connection
                .CallMethodAsync(writer.CreateMessage())
                .WaitAsync(OperationTimeout, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is DBusExceptionBase or IOException or SocketException or InvalidOperationException or TimeoutException or OperationCanceledException)
        {
            ResetConnection();
            _logger?.Log(LogLevel.Warning, string.Concat("desktop notification failed: ", exception.GetType().Name));
        }
        finally
        {
            completion.SetResult(true);
        }
    }

    private async Task<DBusConnection?> GetConnectionAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return null;
        }

        if (_connection is { } existing)
        {
            return existing;
        }

        if (DBusAddress.Session is not { Length: > 0 } address)
        {
            return null;
        }

        var connection = new DBusConnection(address);
        try
        {
            await connection.ConnectAsync().AsTask().WaitAsync(OperationTimeout, cancellationToken).ConfigureAwait(false);
            _connection = connection;
            var rule = new MatchRule
            {
                Type = MessageType.Signal,
                Interface = Interface,
                Path = ObjectPath,
                Member = "ActionInvoked",
            };
            _subscription = await connection.AddMatchAsync(
                rule,
                _ => Activated?.Invoke(),
                emitOnCapturedContext: false,
                ObserverFlags.None,
                state: null).AsTask().WaitAsync(OperationTimeout, cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch (Exception exception) when (
            exception is DBusExceptionBase or IOException or SocketException or InvalidOperationException or TimeoutException or OperationCanceledException)
        {
            connection.Dispose();
            _logger?.Log(LogLevel.Warning, string.Concat("desktop notification connection failed: ", exception.GetType().Name));
            return null;
        }
    }

    internal event Action? Activated;

    internal bool HasActivationSubscription => _subscription is not null;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        ResetConnection();
    }

    private void ResetConnection()
    {
        lock (_sync)
        {
            _subscription?.Dispose();
            _subscription = null;
            _connection?.Dispose();
            _connection = null;
        }
    }
}
