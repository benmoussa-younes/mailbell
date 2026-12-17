// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia.Headless;

[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace Mailbell.App.Tests;

internal static class HeadlessTestSession
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(
        () => HeadlessUnitTestSession.StartNew(typeof(global::Mailbell.App.App)));

    internal static Task RunAsync(Action action) =>
        Session.Value.Dispatch(action, CancellationToken.None);

    internal static Task RunAsync(Func<Task> action) =>
        Session.Value.Dispatch(
            async () =>
            {
                await action().ConfigureAwait(true);
                return true;
            },
            CancellationToken.None);
}
