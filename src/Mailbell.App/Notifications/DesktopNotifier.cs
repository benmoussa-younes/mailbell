// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net.Sockets;
using Core.Diagnostics;
using Mailbell.Core.Notifications;
using Tmds.DBus.Protocol;

namespace Mailbell.App.Notifications;

internal sealed class DesktopNotifier : INotifier
{
    private const string Service = "org.freedesktop.Notifications";
    private const string ObjectPath = "/org/freedesktop/Notifications";
    private const string Interface = "org.freedesktop.Notifications";
    private const string Signature = "susssasa{sv}i";

    private static readonly string[] OpenActions = ["default", "Open"];

    private readonly string _service;
    private readonly string _applicationName;
    private IApplicationLogger? _logger;
    private readonly object _sync = new();
    private Task<bool> _tail = Task.FromResult(true);
    private DBusConnection? _connection;
    private IDisposable? _subscription;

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
            var connection = await GetConnectionAsync().ConfigureAwait(false);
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
            await connection.CallMethodAsync(writer.CreateMessage()).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is DBusExceptionBase or IOException or SocketException or InvalidOperationException)
        {
            ResetConnection();
            _logger?.Log(LogLevel.Warning, string.Concat("desktop notification failed: ", exception.GetType().Name));
        }
        finally
        {
            completion.SetResult(true);
        }
    }

    private async Task<DBusConnection?> GetConnectionAsync()
    {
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
            await connection.ConnectAsync().ConfigureAwait(false);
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
                state: null).ConfigureAwait(false);
            return connection;
        }
        catch (Exception exception) when (exception is DBusExceptionBase or IOException or SocketException or InvalidOperationException)
        {
            connection.Dispose();
            _logger?.Log(LogLevel.Warning, string.Concat("desktop notification connection failed: ", exception.GetType().Name));
            return null;
        }
    }

    internal event Action? Activated;

    internal bool HasActivationSubscription => _subscription is not null;

    private void ResetConnection()
    {
        _subscription?.Dispose();
        _subscription = null;
        _connection?.Dispose();
        _connection = null;
    }
}
