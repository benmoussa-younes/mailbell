// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Core.Results;

namespace Mailbell.App.Cli;

internal static class CliParser
{
    internal const int DefaultListLimit = 10;

    internal const string Usage = """
        usage: mailbell [--version | --help | --graphics]
               mailbell sources [--source PATH] [--json] [--no-state]
               mailbell list [--limit N | --limit all] [--unread] [--hidden | --all] [--source PATH] [--json] [--no-state]
               mailbell read <number | id> [--unread] [--hidden | --all] [--source PATH] [--json] [--no-state]
               mailbell search <term> [--limit N | --limit all] [--unread] [--hidden | --all] [--source PATH] [--json] [--no-state]
               mailbell mark-unread <number | id>... [--unread] [--hidden | --all] [--source PATH] [--json]
               mailbell hide <number | id>... [--unread] [--hidden | --all] [--source PATH] [--json]
               mailbell restore <number | id>... [--unread] [--hidden | --all] [--source PATH] [--json]
        """;

    internal static Result<CliCommand> Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (args.Count == 0)
        {
            return UsageError("a command is required.");
        }

        var first = args[0];
        if (first is "--version" or "-V")
        {
            return args.Count == 1
                ? Result<CliCommand>.Success(new CliCommand(CliVerb.Version, false, false, false, false, null, 0, []))
                : UsageError("--version takes no other argument.");
        }

        if (first is "--help" or "-h")
        {
            return args.Count == 1
                ? Result<CliCommand>.Success(new CliCommand(CliVerb.Help, false, false, false, false, null, 0, []))
                : UsageError("--help takes no other argument.");
        }

        if (!TryParseVerb(first, out var verb))
        {
            return UsageError(string.Concat("unknown command '", first, "'."));
        }

        var json = false;
        var noState = false;
        var unread = false;
        var includeHidden = false;
        string? sourcePath = null;
        var limit = verb is CliVerb.List or CliVerb.Search ? DefaultListLimit : 0;
        var limitSet = false;
        var arguments = new List<string>();

        for (var index = 1; index < args.Count; index++)
        {
            var token = args[index];
            if (token == "--json")
            {
                json = true;
            }
            else if (token == "--no-state")
            {
                noState = true;
            }
            else if (token == "--unread")
            {
                if (!SupportsSelection(verb))
                {
                    return UsageError("--unread is not valid for this command.");
                }

                unread = true;
            }
            else if (token is "--hidden" or "--all")
            {
                if (!SupportsSelection(verb))
                {
                    return UsageError("--hidden and --all are not valid for this command.");
                }

                includeHidden = true;
            }
            else if (token == "--limit")
            {
                if (verb is not (CliVerb.List or CliVerb.Search))
                {
                    return UsageError("--limit is only valid for list and search.");
                }

                if (limitSet)
                {
                    return UsageError("--limit may be given only once.");
                }

                if (index + 1 >= args.Count || string.IsNullOrWhiteSpace(args[index + 1]))
                {
                    return UsageError("--limit needs a positive count or 'all'.");
                }

                var value = args[++index];
                if (string.Equals(value, "all", StringComparison.OrdinalIgnoreCase))
                {
                    limit = int.MaxValue;
                }
                else if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedLimit) &&
                         parsedLimit > 0)
                {
                    limit = parsedLimit;
                }
                else
                {
                    return UsageError("--limit needs a positive count or 'all'.");
                }

                limitSet = true;
            }
            else if (token == "--source")
            {
                if (!SupportsSource(verb))
                {
                    return UsageError("--source is not valid for this command.");
                }

                if (sourcePath is not null)
                {
                    return UsageError("--source may be given only once.");
                }

                if (index + 1 >= args.Count || string.IsNullOrWhiteSpace(args[index + 1]))
                {
                    return UsageError("--source needs a path.");
                }

                sourcePath = args[++index];
            }
            else if (token.StartsWith('-'))
            {
                return UsageError(string.Concat("unknown option '", token, "'."));
            }
            else
            {
                arguments.Add(token);
            }
        }

        if (noState && IsMutatingVerb(verb))
        {
            return UsageError("--no-state cannot be used with a mutating command.");
        }

        var validation = ValidateArguments(verb, arguments);
        if (validation is { } failure)
        {
            return failure;
        }

        return Result<CliCommand>.Success(
            new CliCommand(verb, json, noState, unread, includeHidden, sourcePath, limit, arguments));
    }

    internal static string VerbName(CliVerb verb) => verb switch
    {
        CliVerb.MarkUnread => "mark-unread",
        CliVerb.Hide => "hide",
        CliVerb.Restore => "restore",
        CliVerb.Sources => "sources",
        CliVerb.List => "list",
        CliVerb.Read => "read",
        CliVerb.Search => "search",
        CliVerb.Version => "--version",
        CliVerb.Help => "--help",
        _ => string.Empty,
    };

    private static Result<CliCommand>? ValidateArguments(CliVerb verb, List<string> arguments)
    {
        switch (verb)
        {
            case CliVerb.Sources:
            case CliVerb.List:
                return arguments.Count == 0 ? null : UsageError("unexpected argument.");
            case CliVerb.Read:
                if (arguments.Count != 1 || !CliSelector.TryParse(arguments[0], out _))
                {
                    return UsageError("read needs one message number or id.");
                }

                return null;
            case CliVerb.Search:
                if (arguments.Count != 1 || string.IsNullOrWhiteSpace(arguments[0]))
                {
                    return UsageError("search needs one term.");
                }

                return null;
            default:
                if (IsMutatingVerb(verb))
                {
                    if (arguments.Count == 0)
                    {
                        return UsageError("the command needs at least one message number or id.");
                    }

                    foreach (var selector in arguments)
                    {
                        if (!CliSelector.TryParse(selector, out _))
                        {
                            return UsageError("the message selector is invalid.");
                        }
                    }
                }

                return null;
        }
    }

    private static bool IsReadVerb(CliVerb verb) =>
        verb is CliVerb.Sources or CliVerb.List or CliVerb.Read or CliVerb.Search;

    private static bool SupportsSource(CliVerb verb) => IsReadVerb(verb) || IsMutatingVerb(verb);

    private static bool SupportsSelection(CliVerb verb) =>
        verb is CliVerb.List or CliVerb.Search or CliVerb.Read || IsMutatingVerb(verb);

    private static bool IsMutatingVerb(CliVerb verb) =>
        verb is CliVerb.MarkUnread or CliVerb.Hide or CliVerb.Restore;

    private static bool TryParseVerb(string value, out CliVerb verb)
    {
        switch (value)
        {
            case "sources":
                verb = CliVerb.Sources;
                return true;
            case "list":
                verb = CliVerb.List;
                return true;
            case "read":
                verb = CliVerb.Read;
                return true;
            case "search":
                verb = CliVerb.Search;
                return true;
            case "mark-unread":
                verb = CliVerb.MarkUnread;
                return true;
            case "hide":
                verb = CliVerb.Hide;
                return true;
            case "restore":
                verb = CliVerb.Restore;
                return true;
            default:
                verb = default;
                return false;
        }
    }

    private static Result<CliCommand> UsageError(string message) =>
        Result<CliCommand>.Failure(new CoreError(CliErrorCodes.Usage, message));
}
