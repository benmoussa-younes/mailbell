// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Core.Diagnostics;
using Core.Notifications;
using Mailbell.Core.Notifications;

namespace Mailbell.App.Notifications;

internal sealed class DesktopSystemNotifier : ISystemNotifier
{
    private readonly DesktopNotifier _inner;

    internal DesktopSystemNotifier(IApplicationLogger? logger = null)
    {
        _inner = new DesktopNotifier(logger: logger);
    }

    internal void AttachLogger(IApplicationLogger logger) => _inner.AttachLogger(logger);

    public ValueTask NotifyAsync(string title, string body, CancellationToken cancellationToken = default) =>
        new(_inner.NotifyAsync(title, body, cancellationToken));
}

internal sealed class HostNotifier : INotifier
{
    private readonly ISystemNotifier _inner;

    internal HostNotifier(ISystemNotifier inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    public Task NotifyAsync(string title, string body, CancellationToken cancellationToken = default) =>
        _inner.NotifyAsync(title, body, cancellationToken).AsTask();
}
