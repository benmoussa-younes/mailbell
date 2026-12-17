// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.App.Cli;

internal enum CliCommand
{
    Gui,
    Help,
    Version,
    SelfTest,
    List,
    Show,
}

internal sealed record CliOptions(
    CliCommand Command,
    string? ShowId,
    IReadOnlyList<string> Sources,
    string? Error)
{
    internal static CliOptions Parse(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var command = CliCommand.Gui;
        var commandSet = false;
        string? showId = null;
        var sources = new List<string>();

        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];
            if (argument is "--help" or "-h")
            {
                if (!Select(ref command, ref commandSet, CliCommand.Help))
                {
                    return Failure("one command only");
                }
            }
            else if (argument == "--version")
            {
                if (!Select(ref command, ref commandSet, CliCommand.Version))
                {
                    return Failure("one command only");
                }
            }
            else if (argument == "--self-test")
            {
                if (!Select(ref command, ref commandSet, CliCommand.SelfTest))
                {
                    return Failure("one command only");
                }
            }
            else if (argument == "--list")
            {
                if (!Select(ref command, ref commandSet, CliCommand.List))
                {
                    return Failure("one command only");
                }
            }
            else if (argument == "--show")
            {
                if (!Select(ref command, ref commandSet, CliCommand.Show))
                {
                    return Failure("one command only");
                }

                if (index + 1 >= arguments.Count || string.IsNullOrWhiteSpace(arguments[index + 1]))
                {
                    return Failure("--show needs a message id");
                }

                showId = arguments[++index];
            }
            else if (argument == "--source")
            {
                if (index + 1 >= arguments.Count || string.IsNullOrWhiteSpace(arguments[index + 1]))
                {
                    return Failure("--source needs a path");
                }

                sources.Add(arguments[++index]);
            }
            else if (argument.StartsWith('-'))
            {
                return Failure(string.Concat("unknown option ", argument));
            }
            else
            {
                return Failure(string.Concat("unexpected argument ", argument));
            }
        }

        return new CliOptions(command, showId, sources, null);
    }

    private static bool Select(ref CliCommand command, ref bool commandSet, CliCommand selected)
    {
        if (commandSet)
        {
            return false;
        }

        command = selected;
        commandSet = true;
        return true;
    }

    private static CliOptions Failure(string message) =>
        new(CliCommand.Gui, null, [], message);
}
