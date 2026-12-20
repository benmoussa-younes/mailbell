// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text.Json;
using Core.Platform.Linux;
using Core.Results;
using Mailbell.App.Adapters;
using Mailbell.Core.Model;
using Mailbell.Core.Services;
using Mailbell.Core.State;

namespace Mailbell.App.Cli;

internal static class CliRunner
{
    internal static int Run(string[] args, TextWriter output, TextWriter error) =>
        Run(args, output, error, CliEnvironment.FromProcess());

    internal static int Run(string[] args, TextWriter output, TextWriter error, CliEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(environment);

        var parsed = CliParser.Parse(args);
        if (parsed.IsFailure)
        {
            error.WriteLine(string.Concat("mailbell: ", parsed.Error.Message));
            return 2;
        }

        var command = parsed.Value;
        return command.Verb switch
        {
            CliVerb.Help => WriteHelp(output),
            CliVerb.Version => WriteVersion(output),
            CliVerb.Sources or CliVerb.List or CliVerb.Search or CliVerb.Read =>
                RunReadCommand(command, output, error, environment),
            _ => RunMutation(command, output, error, environment),
        };
    }

    private static int WriteHelp(TextWriter output)
    {
        output.WriteLine(CliParser.Usage);
        return 0;
    }

    private static int WriteVersion(TextWriter output)
    {
        output.WriteLine(Program.Version);
        return 0;
    }

    private static int RunReadCommand(
        CliCommand command,
        TextWriter output,
        TextWriter error,
        CliEnvironment environment)
    {
        var platformFiles = new LinuxFileSystemAdapter();
        var fileSystem = new LinuxMailboxFileSystem(platformFiles);
        var stateStore = CreateReadStateStore(command, environment, platformFiles);
        var service = new MailboxService(fileSystem, stateStore);
        var explicitPath = command.SourcePath is null ? null : Path.GetFullPath(command.SourcePath);
        var extraSources = command.SourcePath is null ? null : new[] { command.SourcePath };
        var sources = service.DiscoverSources(environment.HomeDirectory, environment.UserName, extraSources);
        if (explicitPath is not null &&
            !sources.Any(source => string.Equals(source.Path, explicitPath, StringComparison.Ordinal)))
        {
            error.WriteLine(string.Concat("mailbell: source '", command.SourcePath, "' does not exist or cannot be read."));
            return 1;
        }

        var scanned = service.Scan(sources);
        if (scanned.IsFailure)
        {
            error.WriteLine(string.Concat("mailbell: ", scanned.Error.Message));
            return 1;
        }

        var scan = scanned.Value;
        var diagnostics = WriteDiagnostics(scan, error);
        var result = command.Verb switch
        {
            CliVerb.Sources => WriteSources(command, scan, output, explicitPath),
            CliVerb.List => WriteList(command, scan, output, explicitPath),
            CliVerb.Search => WriteSearch(command, scan, service, output, error, explicitPath),
            _ => WriteRead(command, scan, service, output, error, explicitPath),
        };
        return diagnostics || result != 0 ? 1 : 0;
    }

    private static IMailboxStateStore CreateReadStateStore(
        CliCommand command,
        CliEnvironment environment,
        LinuxFileSystemAdapter platformFiles)
    {
        if (command.NoState)
        {
            return new NoStateStore();
        }

        var store = new JsonMailStateStore(
            Path.Combine(environment.StateDirectory, "state.json"),
            new HardenedAtomicFileWriterFactory(),
            platformFiles);
        return new ReadOnlyMailStateStore(store);
    }

    private static bool WriteDiagnostics(MailboxScan scan, TextWriter error)
    {
        var fatal = scan.Sources.Any(static source => !source.IsReadable) ||
                    scan.Errors.Any(static item => string.Equals(item.Path, "state", StringComparison.Ordinal));
        foreach (var item in scan.Errors)
        {
            error.WriteLine(string.Concat("mailbell: ", item.Message));
        }

        foreach (var source in scan.Sources)
        {
            if (source.IsReadable)
            {
                continue;
            }

            fatal = true;
            if (!scan.Errors.Any(item => string.Equals(item.Path, source.Path, StringComparison.Ordinal)) &&
                !string.IsNullOrWhiteSpace(source.Error))
            {
                error.WriteLine(string.Concat("mailbell: ", source.Error));
            }
        }

        return fatal;
    }

    private static int WriteSources(
        CliCommand command,
        MailboxScan scan,
        TextWriter output,
        string? explicitPath)
    {
        var sources = scan.Sources
            .Where(source => explicitPath is null || string.Equals(source.Path, explicitPath, StringComparison.Ordinal))
            .ToArray();
        if (command.Json)
        {
            var items = sources.Select(static source => new CliSourceDto(
                source.Name,
                source.Path,
                source.Kind.ToString().ToLowerInvariant(),
                source.IsReadable,
                source.MessageCount,
                source.UnreadCount,
                source.Error)).ToArray();
            output.WriteLine(JsonSerializer.Serialize(items, CliJsonContext.Default.CliSourceDtoArray));
            return 0;
        }

        foreach (var source in sources)
        {
            var state = source.IsReadable ? "readable" : "unreadable";
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{source.Name}\t{source.Path}\t{source.Kind.ToString().ToLowerInvariant()}\t{state}\t{source.MessageCount}\t{source.UnreadCount}"));
        }

        return 0;
    }

    private static int WriteList(CliCommand command, MailboxScan scan, TextWriter output, string? explicitPath)
    {
        var messages = FilterMessages(command, scan, explicitPath).ToArray();
        WriteMessages(command.Json, messages, output);
        return 0;
    }

    private static int WriteSearch(
        CliCommand command,
        MailboxScan scan,
        MailboxService service,
        TextWriter output,
        TextWriter error,
        string? explicitPath)
    {
        var term = command.Arguments[0];
        var candidates = FilterMessages(command, scan, explicitPath).ToArray();
        var metadata = new HashSet<string>(StringComparer.Ordinal);
        var pending = new List<MailboxMessageCandidate>();
        foreach (var message in candidates)
        {
            if (MatchesMetadata(message, term))
            {
                metadata.Add(message.Id);
            }
            else
            {
                pending.Add(new MailboxMessageCandidate(message.SourcePath, message.Id));
            }
        }

        var bodyMatches = new HashSet<string>(StringComparer.Ordinal);
        if (pending.Count > 0)
        {
            var found = service.FindBodyMatches(term, pending);
            if (found.IsFailure)
            {
                error.WriteLine(string.Concat("mailbell: ", found.Error.Message));
                return 1;
            }

            foreach (var id in found.Value)
            {
                bodyMatches.Add(id);
            }
        }

        var matches = candidates
            .Where(message => metadata.Contains(message.Id) || bodyMatches.Contains(message.Id))
            .ToArray();
        WriteMessages(command.Json, matches, output);
        return 0;
    }

    private static int WriteRead(
        CliCommand command,
        MailboxScan scan,
        MailboxService service,
        TextWriter output,
        TextWriter error,
        string? explicitPath)
    {
        var id = command.Arguments[0];
        var summary = scan.Messages.FirstOrDefault(message =>
            string.Equals(message.Id, id, StringComparison.Ordinal) &&
            (explicitPath is null || string.Equals(message.SourcePath, explicitPath, StringComparison.Ordinal)));
        var sourcePath = summary?.SourcePath ?? explicitPath;
        if (sourcePath is null)
        {
            error.WriteLine("mailbell: no such message.");
            return 1;
        }

        var content = service.ReadMessage(sourcePath, id);
        if (content.IsFailure)
        {
            error.WriteLine(string.Concat("mailbell: ", content.Error.Message));
            return 1;
        }

        var message = content.Value;
        if (command.Json)
        {
            var dto = new CliReadDto(
                message.Id,
                message.Subject,
                message.From,
                message.To,
                message.DateText,
                message.Body,
                message.Attachments,
                message.IsHtmlConverted);
            output.WriteLine(JsonSerializer.Serialize(dto, CliJsonContext.Default.CliReadDto));
            return 0;
        }

        output.Write("Subject: ");
        output.WriteLine(message.Subject);
        output.Write("From: ");
        output.WriteLine(message.From);
        output.Write("To: ");
        output.WriteLine(message.To);
        output.Write("Date: ");
        output.WriteLine(message.DateText);
        if (message.Attachments.Count > 0)
        {
            output.Write("Attachments: ");
            output.WriteLine(string.Join(", ", message.Attachments));
        }

        output.WriteLine();
        output.WriteLine(message.Body);
        return 0;
    }

    private static IEnumerable<MailMessageSummary> FilterMessages(
        CliCommand command,
        MailboxScan scan,
        string? explicitPath)
    {
        IEnumerable<MailMessageSummary> query = scan.Messages;
        if (explicitPath is not null)
        {
            query = query.Where(message => string.Equals(message.SourcePath, explicitPath, StringComparison.Ordinal));
        }

        if (!command.IncludeHidden)
        {
            query = query.Where(static message => !message.IsDeleted);
        }

        if (command.Unread)
        {
            query = query.Where(static message => !message.IsRead);
        }

        return query;
    }

    private static bool MatchesMetadata(MailMessageSummary message, string term) =>
        message.Subject.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        message.From.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        message.Preview.Contains(term, StringComparison.OrdinalIgnoreCase);

    private static void WriteMessages(bool json, IReadOnlyList<MailMessageSummary> messages, TextWriter output)
    {
        if (json)
        {
            var items = messages.Select(static message => new CliMessageDto(
                message.Id,
                message.SourcePath,
                message.SourceName,
                message.Index,
                message.From,
                message.To,
                message.Subject,
                message.Date,
                message.Preview,
                message.SizeBytes,
                message.IsRead,
                message.IsDeleted)).ToArray();
            output.WriteLine(JsonSerializer.Serialize(items, CliJsonContext.Default.CliMessageDtoArray));
            return;
        }

        foreach (var message in messages)
        {
            var date = message.Date is { } value
                ? value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                : "Unknown";
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{message.Id} {(message.IsRead ? "R" : "U")} {(message.IsDeleted ? "hidden" : "visible")} {date} {message.From} | {message.Subject}"));
        }
    }

    private static int RunMutation(
        CliCommand command,
        TextWriter output,
        TextWriter error,
        CliEnvironment environment)
    {
        var platformFiles = new LinuxFileSystemAdapter();
        var fileSystem = new LinuxMailboxFileSystem(platformFiles);
        var store = new JsonMailStateStore(
            Path.Combine(environment.StateDirectory, "state.json"),
            new HardenedAtomicFileWriterFactory(),
            platformFiles);
        var service = new MailboxService(fileSystem, store);
        var ids = command.Arguments;
        Result<int> result = command.Verb switch
        {
            CliVerb.MarkRead => service.MarkReadMany(ids),
            CliVerb.MarkUnread => service.MarkUnreadMany(ids),
            CliVerb.Hide => service.DeleteMany(ids),
            _ => service.RestoreMany(ids),
        };
        if (result.IsFailure)
        {
            error.WriteLine(string.Concat("mailbell: ", result.Error.Message));
            return 1;
        }

        var name = CliParser.VerbName(command.Verb);
        if (command.Json)
        {
            output.WriteLine(JsonSerializer.Serialize(
                new CliMutationDto(name, result.Value),
                CliJsonContext.Default.CliMutationDto));
        }
        else
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{name}: {result.Value}"));
        }

        return 0;
    }
}
