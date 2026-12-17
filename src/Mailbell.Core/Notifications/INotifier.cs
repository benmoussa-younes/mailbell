// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.Core.Notifications;

public interface INotifier
{
    Task NotifyAsync(string title, string body, CancellationToken cancellationToken = default);
}
