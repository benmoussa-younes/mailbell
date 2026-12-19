// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Core.Mvp.Views;

namespace Mailbell.Core.Presentation;

public interface IMailboxView : IView
{
    event Action RefreshRequested;

    event Action<string?> SourceSelected;

    event Action<string?> MessageSelected;

    event Action<string> SearchChanged;

    event Action<IReadOnlyList<string>> MarkReadRequested;

    event Action<IReadOnlyList<string>> MarkUnreadRequested;

    event Action<IReadOnlyList<string>> DeleteRequested;

    event Action<IReadOnlyList<string>> RestoreRequested;

    event Action MarkAllReadRequested;

    event Action ShowDeletedToggled;

    event Action UndoRequested;

    void ShowSnapshot(MailboxViewSnapshot snapshot);

    void SetError(string? message);
}
