// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Core.Results;
using Mailbell.Core.State;

namespace Mailbell.App.Cli;

internal sealed class ReadOnlyMailStateStore : IMailboxStateStore
{
    private readonly IMailboxStateStore _inner;

    internal ReadOnlyMailStateStore(IMailboxStateStore inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    public Result<MailState> Load() => _inner.Load();

    public Result<bool> Save(MailState state) => Result<bool>.Success(true);
}

internal sealed class NoStateStore : IMailboxStateStore
{
    public Result<MailState> Load() => Result<MailState>.Success(new MailState());

    public Result<bool> Save(MailState state) => Result<bool>.Success(true);
}
