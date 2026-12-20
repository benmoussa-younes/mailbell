// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.App.Adapters;

namespace Mailbell.App.Cli;

internal sealed record CliEnvironment(string HomeDirectory, string UserName, string StateDirectory)
{
    internal static CliEnvironment FromProcess() =>
        new(Program.HomeDirectory, Program.UserName, StateDirectoryGuard.StateDirectory());
}
