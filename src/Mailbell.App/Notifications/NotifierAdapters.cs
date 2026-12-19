// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Core.Diagnostics;
using Core.Notifications;
using Mailbell.Core.Notifications;

namespace Mailbell.App.Notifications;

internal sealed class DesktopSystemNotifier : ISystemNotifier, IDisposable
{
    private readonly DesktopNotifier _inner;

    internal DesktopSystemNotifier(IApplicationLogger? logger = null, string applicationName = "Mail Bell")
    {
        _inner = new DesktopNotifier(logger: logger, applicationName: applicationName);
        ApplicationName = applicationName;
    }

    internal string ApplicationName { get; }

    internal void AttachLogger(IApplicationLogger logger) => _inner.AttachLogger(logger);

    internal event Action? Activated
    {
        add => _inner.Activated += value;
        remove => _inner.Activated -= value;
    }

    public ValueTask NotifyAsync(string title, string body, CancellationToken cancellationToken = default) =>
        new(_inner.NotifyAsync(title, body, cancellationToken));

    public void Dispose() => _inner.Dispose();
}

internal sealed class HostNotifier : INotifier, IDisposable
{
    private readonly ISystemNotifier _inner;

    internal HostNotifier(ISystemNotifier inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    internal event Action? Activated
    {
        add
        {
            if (_inner is DesktopSystemNotifier desktop)
            {
                desktop.Activated += value;
            }
        }

        remove
        {
            if (_inner is DesktopSystemNotifier desktop)
            {
                desktop.Activated -= value;
            }
        }
    }

    public Task NotifyAsync(string title, string body, CancellationToken cancellationToken = default) =>
        _inner.NotifyAsync(title, body, cancellationToken).AsTask();

    public void Dispose()
    {
        if (_inner is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}
