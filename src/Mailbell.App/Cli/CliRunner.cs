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
        if (!TryResolveExplicitSource(command, environment, service, error, out var explicitPath))
        {
            return 1;
        }

        var sources = service.DiscoverSources(
            environment.HomeDirectory,
            environment.UserName,
            command.SourcePath is null ? null : new[] { command.SourcePath });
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
            CliVerb.List => WriteList(command, scan, output, error, explicitPath),
            CliVerb.Search => WriteSearch(command, scan, service, output, error, explicitPath),
            _ => WriteRead(command, scan, service, output, error, explicitPath, environment, platformFiles),
        };
        return diagnostics || result != 0 ? 1 : 0;
    }

    private static bool TryResolveExplicitSource(
        CliCommand command,
        CliEnvironment environment,
        MailboxService service,
        TextWriter error,
        out string? explicitPath)
    {
        explicitPath = null;
        if (command.SourcePath is null)
        {
            return true;
        }

        var fullPath = Path.GetFullPath(command.SourcePath);
        var sources = service.DiscoverSources(environment.HomeDirectory, environment.UserName, [command.SourcePath]);
        if (sources.Any(source => string.Equals(source.Path, fullPath, StringComparison.Ordinal)))
        {
            explicitPath = fullPath;
            return true;
        }

        error.WriteLine(string.Concat("mailbell: source '", command.SourcePath, "' does not exist or cannot be read."));
        return false;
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

        return new ReadOnlyMailStateStore(CreateStateStore(environment, platformFiles));
    }

    private static JsonMailStateStore CreateStateStore(
        CliEnvironment environment,
        LinuxFileSystemAdapter platformFiles) =>
        new(
            Path.Combine(environment.StateDirectory, "state.json"),
            new HardenedAtomicFileWriterFactory(),
            platformFiles);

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

    private static int WriteList(
        CliCommand command,
        MailboxScan scan,
        TextWriter output,
        TextWriter error,
        string? explicitPath)
    {
        var rows = BuildScope(command, scan, explicitPath);
        var shown = TakeLimit(rows, command.Limit);
        WriteMessages(command.Json, shown, output);
        if (shown.Count < rows.Count)
        {
            error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"mailbell: showing {shown.Count} of {rows.Count} messages; use --limit N or --limit all."));
        }

        return 0;
    }

    private static List<CliMessageRow> TakeLimit(List<CliMessageRow> rows, int limit) =>
        limit >= rows.Count ? rows : rows.GetRange(0, Math.Max(limit, 0));

    private static int WriteSearch(
        CliCommand command,
        MailboxScan scan,
        MailboxService service,
        TextWriter output,
        TextWriter error,
        string? explicitPath)
    {
        var term = command.Arguments[0];
        var rows = BuildScope(command, scan, explicitPath);
        var metadata = new HashSet<string>(StringComparer.Ordinal);
        var pending = new List<MailboxMessageCandidate>();
        foreach (var row in rows)
        {
            if (MatchesMetadata(row.Message, term))
            {
                metadata.Add(row.Message.Id);
            }
            else
            {
                pending.Add(new MailboxMessageCandidate(row.Message.SourcePath, row.Message.Id));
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

        var matches = rows
            .Where(row => metadata.Contains(row.Message.Id) || bodyMatches.Contains(row.Message.Id))
            .ToList();
        var shown = TakeLimit(matches, command.Limit);
        WriteMessages(command.Json, shown, output);
        if (shown.Count < matches.Count)
        {
            error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"mailbell: showing {shown.Count} of {matches.Count} matches; use --limit N or --limit all."));
        }

        return 0;
    }

    private static int WriteRead(
        CliCommand command,
        MailboxScan scan,
        MailboxService service,
        TextWriter output,
        TextWriter error,
        string? explicitPath,
        CliEnvironment environment,
        LinuxFileSystemAdapter platformFiles)
    {
        if (!CliSelector.TryParse(command.Arguments[0], out var selector))
        {
            error.WriteLine("mailbell: the message selector is invalid.");
            return 2;
        }

        string id;
        string sourcePath;
        if (selector.IsNumber)
        {
            var row = BuildScope(command, scan, explicitPath).FirstOrDefault(entry => entry.Number == selector.Number);
            if (row is null)
            {
                error.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"mailbell: no message at number {selector.Number}."));
                return 1;
            }

            id = row.Message.Id;
            sourcePath = row.Message.SourcePath;
        }
        else
        {
            var summary = ResolveIdSummary(scan, explicitPath, selector.Text, out var resolveError);
            if (resolveError is not null)
            {
                error.WriteLine(string.Concat("mailbell: ", resolveError));
                return 1;
            }

            if (summary is null)
            {
                if (explicitPath is null || selector.Text.Length != MailState.MaxIdLength)
                {
                    error.WriteLine(string.Concat("mailbell: no message matches '", selector.Text, "'."));
                    return 1;
                }

                id = selector.Text;
                sourcePath = explicitPath;
            }
            else
            {
                id = summary.Id;
                sourcePath = summary.SourcePath;
            }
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
        }
        else
        {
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
        }

        if (!command.NoState)
        {
            var markService = new MailboxService(new LinuxMailboxFileSystem(platformFiles), CreateStateStore(environment, platformFiles));
            var marked = markService.MarkRead(message.Id, true);
            if (marked.IsFailure)
            {
                error.WriteLine(string.Concat("mailbell: ", marked.Error.Message));
                return 1;
            }
        }

        return 0;
    }

    private static List<CliMessageRow> BuildScope(CliCommand command, MailboxScan scan, string? explicitPath)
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

        var rows = new List<CliMessageRow>();
        var number = 1;
        foreach (var message in query)
        {
            rows.Add(new CliMessageRow(number, message));
            number++;
        }

        return rows;
    }

    private static MailMessageSummary? ResolveIdSummary(
        MailboxScan scan,
        string? explicitPath,
        string selector,
        out string? error)
    {
        error = null;
        var candidates = scan.Messages
            .Where(message => explicitPath is null || string.Equals(message.SourcePath, explicitPath, StringComparison.Ordinal))
            .ToArray();
        var exact = candidates.Where(message => string.Equals(message.Id, selector, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (exact.Length == 1)
        {
            return exact[0];
        }

        var matches = candidates
            .Where(message => message.Id.StartsWith(selector, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (matches.Length == 0)
        {
            return null;
        }

        if (matches.Length > 1)
        {
            error = string.Concat(
                "message prefix '",
                selector,
                "' is ambiguous: ",
                string.Join(", ", matches.Take(5).Select(static message =>
                    message.Id.Length > 8 ? message.Id[..8] : message.Id)),
                ".");
            return null;
        }

        return matches[0];
    }

    private static bool MatchesMetadata(MailMessageSummary message, string term) =>
        message.Subject.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        message.From.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        message.Preview.Contains(term, StringComparison.OrdinalIgnoreCase);

    private static void WriteMessages(bool json, List<CliMessageRow> rows, TextWriter output)
    {
        if (json)
        {
            var items = rows.Select(static row => new CliMessageDto(
                row.Number,
                row.Message.Id,
                row.Message.SourcePath,
                row.Message.SourceName,
                row.Message.Index,
                row.Message.From,
                row.Message.To,
                row.Message.Subject,
                row.Message.Date,
                row.Message.Preview,
                row.Message.SizeBytes,
                row.Message.IsRead,
                row.Message.IsDeleted)).ToArray();
            output.WriteLine(JsonSerializer.Serialize(items, CliJsonContext.Default.CliMessageDtoArray));
            return;
        }

        if (rows.Count == 0)
        {
            return;
        }

        var table = rows.Select(static row =>
        {
            var message = row.Message;
            var date = message.Date?.ToLocalTime();
            return new TableRow(
                row.Number.ToString(CultureInfo.InvariantCulture),
                message.IsDeleted ? "Hidden" : message.IsRead ? "Read" : "Unread",
                date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "Unknown",
                date?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "--:--",
                SenderName(message.From),
                SanitizeColumn(message.Subject));
        }).ToList();
        var numberWidth = Math.Max("#".Length, table.Max(static row => row.Number.Length));
        var stateWidth = Math.Max("State".Length, table.Max(static row => row.State.Length));
        var dateWidth = Math.Max("Date".Length, table.Max(static row => row.Date.Length));
        var timeWidth = Math.Max("Time".Length, table.Max(static row => row.Time.Length));
        var fromWidth = Math.Max("From".Length, table.Max(static row => row.From.Length));
        output.WriteLine(string.Concat(
            "#".PadLeft(numberWidth),
            "  ",
            "State".PadRight(stateWidth),
            "  ",
            "Date".PadRight(dateWidth),
            "  ",
            "Time".PadRight(timeWidth),
            "  ",
            "From".PadRight(fromWidth),
            "  ",
            "Subject"));
        foreach (var row in table)
        {
            output.WriteLine(string.Concat(
                row.Number.PadLeft(numberWidth),
                "  ",
                row.State.PadRight(stateWidth),
                "  ",
                row.Date.PadRight(dateWidth),
                "  ",
                row.Time.PadRight(timeWidth),
                "  ",
                row.From.PadRight(fromWidth),
                "  ",
                row.Subject));
        }
    }

    private sealed record TableRow(string Number, string State, string Date, string Time, string From, string Subject);

    private static string SenderName(string from)
    {
        var value = from.Trim();
        var open = value.IndexOf('<', StringComparison.Ordinal);
        if (open >= 0)
        {
            var name = value[..open].Trim().Trim('"');
            if (name.Length > 0)
            {
                return SanitizeColumn(name);
            }

            var close = value.IndexOf('>', open + 1);
            var address = close > open ? value[(open + 1)..close] : value[(open + 1)..];
            return SanitizeColumn(LocalPart(address));
        }

        return SanitizeColumn(LocalPart(value));
    }

    private static string LocalPart(string address)
    {
        var value = address.Trim().Trim('"');
        if (value.Length == 0)
        {
            return "Unknown sender";
        }

        var at = value.IndexOf('@', StringComparison.Ordinal);
        return at > 0 ? value[..at] : value;
    }

    private static string SanitizeColumn(string value) =>
        value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

    private static int RunMutation(
        CliCommand command,
        TextWriter output,
        TextWriter error,
        CliEnvironment environment)
    {
        var platformFiles = new LinuxFileSystemAdapter();
        var fileSystem = new LinuxMailboxFileSystem(platformFiles);
        var selectors = new CliSelector[command.Arguments.Count];
        for (var index = 0; index < command.Arguments.Count; index++)
        {
            if (!CliSelector.TryParse(command.Arguments[index], out selectors[index]))
            {
                error.WriteLine("mailbell: the message selector is invalid.");
                return 2;
            }
        }

        var needsScan = command.SourcePath is not null ||
            selectors.Any(static selector =>
                selector.IsNumber || selector.Text.Length < MailState.MaxIdLength);
        List<string> ids;
        if (needsScan)
        {
            var resolved = ResolveMutationSelection(command, selectors, environment, platformFiles, fileSystem, error);
            if (resolved is null)
            {
                return 1;
            }

            ids = resolved;
        }
        else
        {
            ids = [.. selectors.Select(static selector => selector.Text)];
        }

        var service = new MailboxService(fileSystem, CreateStateStore(environment, platformFiles));
        Result<int> result = command.Verb switch
        {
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

    private static List<string>? ResolveMutationSelection(
        CliCommand command,
        IReadOnlyList<CliSelector> selectors,
        CliEnvironment environment,
        LinuxFileSystemAdapter platformFiles,
        LinuxMailboxFileSystem fileSystem,
        TextWriter error)
    {
        var scanService = new MailboxService(
            fileSystem,
            new ReadOnlyMailStateStore(CreateStateStore(environment, platformFiles)));
        if (!TryResolveExplicitSource(command, environment, scanService, error, out var explicitPath))
        {
            return null;
        }

        var sources = scanService.DiscoverSources(
            environment.HomeDirectory,
            environment.UserName,
            command.SourcePath is null ? null : new[] { command.SourcePath });
        var scanned = scanService.Scan(sources);
        if (scanned.IsFailure)
        {
            error.WriteLine(string.Concat("mailbell: ", scanned.Error.Message));
            return null;
        }

        var scan = scanned.Value;
        if (WriteDiagnostics(scan, error))
        {
            return null;
        }

        var scope = BuildScope(command, scan, explicitPath);
        var ids = new List<string>();
        foreach (var selector in selectors)
        {
            if (selector.IsNumber)
            {
                var row = scope.FirstOrDefault(entry => entry.Number == selector.Number);
                if (row is null)
                {
                    error.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"mailbell: no message at number {selector.Number}."));
                    return null;
                }

                ids.Add(row.Message.Id);
                continue;
            }

            if (selector.Text.Length == MailState.MaxIdLength)
            {
                ids.Add(selector.Text);
                continue;
            }

            var summary = ResolveIdSummary(scan, explicitPath, selector.Text, out var resolveError);
            if (resolveError is not null)
            {
                error.WriteLine(string.Concat("mailbell: ", resolveError));
                return null;
            }

            if (summary is null)
            {
                error.WriteLine(string.Concat("mailbell: no message matches '", selector.Text, "'."));
                return null;
            }

            ids.Add(summary.Id);
        }

        return ids;
    }
}
