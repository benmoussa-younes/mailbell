// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text.Json;
using Core.Platform.Linux;
using Mailbell.App.Adapters;
using Mailbell.App.Cli;
using Mailbell.Core.State;

namespace Mailbell.App.Tests;

public sealed class CliTests : IDisposable
{
    private readonly string _root;

    private readonly string _state;

    private readonly CliEnvironment _env;

    public CliTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "mailbell-cli-" + Guid.NewGuid().ToString("N"));
        var home = Path.Combine(_root, "home");
        Directory.CreateDirectory(home);
        _state = Path.Combine(_root, "state");
        _env = new CliEnvironment(home, "mailbell-test-" + Guid.NewGuid().ToString("N"), _state);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void No_arguments_prints_cli_usage_and_graphics_takes_no_other_argument()
    {
        var savedOutput = Console.Out;
        var savedError = Console.Error;
        try
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            Console.SetOut(output);
            Console.SetError(error);

            Assert.Equal(0, Program.Main([]));
            Assert.Contains("usage: mailbell", output.ToString(), StringComparison.Ordinal);
            Assert.Equal(2, Program.Main(["--graphics", "extra"]));
            Assert.Contains("--graphics", error.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Console.SetOut(savedOutput);
            Console.SetError(savedError);
        }
    }

    [Fact]
    public void Version_and_help_exit_zero_and_unknown_usage_exits_two()
    {
        var version = Run("--version");
        Assert.Equal(0, version.Code);
        Assert.Equal(Program.Version, version.Out.Trim());
        Assert.Equal(string.Empty, version.Err);

        var help = Run("--help");
        Assert.Equal(0, help.Code);
        Assert.Contains("usage: mailbell", help.Out, StringComparison.Ordinal);
        Assert.Contains("--graphics", help.Out, StringComparison.Ordinal);

        Assert.Equal(2, Run("bogus").Code);
        Assert.Equal(2, Run("list", "--bogus").Code);
        Assert.Equal(2, Run("read").Code);
        Assert.Equal(2, Run("read", "0").Code);
        Assert.Equal(2, Run("read", "xyz").Code);
        Assert.Equal(2, Run("search").Code);
        Assert.Equal(2, Run("mark-read", "1").Code);
        Assert.Equal(2, Run("mark-unread").Code);
        Assert.Equal(2, Run("mark-unread", "1", "--no-state").Code);
        Assert.Equal(2, Run("read", new string('a', MailState.MaxIdLength + 1)).Code);
        Assert.False(Directory.Exists(_state));
    }

    [Fact]
    public void Sources_lists_and_serializes_the_explicit_source()
    {
        var file = WriteMbox("source.mbox", Message("First", "body one"));
        var text = Run("sources", "--source", file);
        Assert.Equal(0, text.Code);
        Assert.Contains("readable", text.Out, StringComparison.Ordinal);
        Assert.Contains(file, text.Out, StringComparison.Ordinal);

        var json = Run("sources", "--source", file, "--json");
        Assert.Equal(0, json.Code);
        using var document = JsonDocument.Parse(json.Out);
        var source = Assert.Single(document.RootElement.EnumerateArray());
        Assert.Equal("mbox", source.GetProperty("kind").GetString());
        Assert.True(source.GetProperty("readable").GetBoolean());
        Assert.Equal(1, source.GetProperty("messageCount").GetInt32());
        Assert.Equal(1, source.GetProperty("unreadCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, source.GetProperty("error").ValueKind);
        Assert.False(Directory.Exists(_state));
    }

    [Fact]
    public void List_numbers_messages_newest_first_and_filters_hidden_and_unread()
    {
        var file = WriteMbox(
            "list.mbox",
            Message("Visible unread", "body one", "Mon, 01 Jan 2026 10:00:00 +0000"),
            Message("Visible read", "body two", "Tue, 02 Jan 2026 10:00:00 +0000"),
            Message("Hidden target", "body three", "Wed, 03 Jan 2026 10:00:00 +0000"));
        var listed = ListJson(file);
        Assert.Equal(3, listed.Length);
        Assert.Equal([1, 2, 3], listed.Select(static item => item.Number).ToArray());
        Assert.Equal(
            ["Hidden target", "Visible read", "Visible unread"],
            listed.Select(static item => item.Subject).ToArray());
        var unreadId = listed.Single(item => item.Subject == "Visible unread").Id;
        var readId = listed.Single(item => item.Subject == "Visible read").Id;
        var hiddenId = listed.Single(item => item.Subject == "Hidden target").Id;

        Assert.Equal(0, Run("hide", "1", "--source", file).Code);
        Assert.Equal(0, Run("read", "1", "--source", file).Code);

        var defaultList = ListJson(file);
        Assert.Equal(2, defaultList.Length);
        Assert.Equal([1, 2], defaultList.Select(static item => item.Number).ToArray());
        Assert.Equal(readId, defaultList[0].Id);
        Assert.True(defaultList[0].IsRead);
        Assert.Equal(unreadId, defaultList[1].Id);
        Assert.False(defaultList[1].IsRead);

        var hidden = ListJson(file, "--hidden");
        Assert.Equal(3, hidden.Length);
        Assert.Equal([1, 2, 3], hidden.Select(static item => item.Number).ToArray());
        Assert.Equal(hiddenId, hidden[0].Id);
        Assert.True(hidden[0].IsHidden);

        var all = ListJson(file, "--all");
        Assert.Equal(3, all.Length);

        var unread = ListJson(file, "--unread");
        Assert.Equal(unreadId, Assert.Single(unread).Id);
        Assert.Equal(1, unread[0].Number);

        var withHidden = ListJson(file, "--unread", "--hidden");
        Assert.Equal(2, withHidden.Length);
        Assert.Contains(withHidden, item => item.Id == hiddenId);

        var withoutState = ListJson(file, "--no-state");
        Assert.Equal(3, withoutState.Length);
        Assert.All(withoutState, item => Assert.False(item.IsHidden));

        var plain = Run("list", "--source", file);
        Assert.Equal(0, plain.Code);
        Assert.DoesNotContain('\t', plain.Out);
        var table = ParseTable(plain.Out);
        Assert.Equal(["#", "State", "Date", "Time", "From", "Subject"], table.Header);
        var firstRow = table.Rows[0];
        Assert.Equal("1", firstRow[0]);
        Assert.Equal("Read", firstRow[1]);
        var firstDate = new DateTimeOffset(2026, 1, 2, 10, 0, 0, TimeSpan.Zero).ToLocalTime();
        Assert.Equal(firstDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), firstRow[2]);
        Assert.Equal(firstDate.ToString("HH:mm", CultureInfo.InvariantCulture), firstRow[3]);
        Assert.Equal("Alice", firstRow[4]);
        Assert.Equal("Visible read", firstRow[5]);
        var secondRow = table.Rows[1];
        Assert.Equal("2", secondRow[0]);
        Assert.Equal("Unread", secondRow[1]);
        Assert.Equal("Alice", secondRow[4]);
        Assert.DoesNotContain(readId, plain.Out, StringComparison.Ordinal);
        Assert.DoesNotContain(unreadId, plain.Out, StringComparison.Ordinal);

        var hiddenPlain = Run("list", "--hidden", "--source", file);
        Assert.Equal(0, hiddenPlain.Code);
        var hiddenTable = ParseTable(hiddenPlain.Out);
        Assert.Equal("1", hiddenTable.Rows[0][0]);
        Assert.Equal("Hidden", hiddenTable.Rows[0][1]);
        Assert.Equal("Hidden target", hiddenTable.Rows[0][5]);
    }

    [Fact]
    public void Read_prints_text_and_json_marks_read_by_default_and_no_state_stays_read_only()
    {
        var file = WriteMbox("read.mbox", Message("Read me", "the message body"));
        var message = Assert.Single(ListJson(file));

        var text = Run("read", "1", "--source", file);
        Assert.Equal(0, text.Code);
        Assert.Contains("Subject: Read me", text.Out, StringComparison.Ordinal);
        Assert.Contains("the message body", text.Out, StringComparison.Ordinal);
        Assert.Contains(message.Id, LoadState().ReadIds);

        var json = Run("read", message.Id[..8], "--source", file, "--json");
        Assert.Equal(0, json.Code);
        using var document = JsonDocument.Parse(json.Out);
        Assert.Equal(message.Id, document.RootElement.GetProperty("id").GetString());
        Assert.Equal("Read me", document.RootElement.GetProperty("subject").GetString());
        Assert.Equal("the message body", document.RootElement.GetProperty("body").GetString());
        Assert.False(document.RootElement.GetProperty("isHtmlConverted").GetBoolean());

        var noStateFile = WriteMbox("nostate-read.mbox", Message("No state read", "body"));
        Assert.Single(ListJson(noStateFile));
        Directory.Delete(_state, recursive: true);
        var noState = Run("read", "1", "--source", noStateFile, "--no-state");
        Assert.Equal(0, noState.Code);
        Assert.Contains("No state read", noState.Out, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_state));

        var missingNumber = Run("read", "99", "--source", file);
        Assert.Equal(1, missingNumber.Code);
        var missing = Run("read", new string('0', 32), "--source", file);
        Assert.Equal(1, missing.Code);
        Assert.NotEqual(string.Empty, missing.Err);
    }

    [Fact]
    public void Search_matches_metadata_and_body_and_keeps_list_numbers()
    {
        var file = WriteMbox(
            "search.mbox",
            Message("Subject needle", "plain body", "Mon, 01 Jan 2026 10:00:00 +0000"),
            Message("Other", "body needle here", "Tue, 02 Jan 2026 10:00:00 +0000"),
            Message("Hidden needle", "hidden body", "Wed, 03 Jan 2026 10:00:00 +0000"));
        var listed = ListJson(file);
        var hiddenId = listed.Single(item => item.Subject == "Hidden needle").Id;
        Assert.Equal(0, Run("hide", "1", "--source", file).Code);

        var matches = SearchJson(file, "needle");
        Assert.Equal(2, matches.Length);
        Assert.Equal([1, 2], matches.Select(static item => item.Number).ToArray());
        Assert.Equal("Other", matches[0].Subject);
        Assert.Equal("Subject needle", matches[1].Subject);
        Assert.DoesNotContain(matches, item => item.Id == hiddenId);

        var withHidden = SearchJson(file, "--hidden", "needle");
        Assert.Equal(3, withHidden.Length);

        var read = Run("read", "1", "--source", file);
        Assert.Equal(0, read.Code);
        Assert.Contains("Subject: Other", read.Out, StringComparison.Ordinal);

        var text = Run("search", "needle", "--source", file);
        Assert.Equal(0, text.Code);
        var table = ParseTable(text.Out);
        Assert.Equal(["#", "State", "Date", "Time", "From", "Subject"], table.Header);
        var firstRow = table.Rows[0];
        Assert.Equal("1", firstRow[0]);
        Assert.Equal("Read", firstRow[1]);
        Assert.Equal("Alice", firstRow[4]);
        Assert.Equal("Other", firstRow[5]);
    }

    [Fact]
    public void List_defaults_to_ten_rows_uses_table_columns_and_limits_on_request()
    {
        var baseDate = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
        var messages = Enumerable.Range(1, 12)
            .Select(index => Message(
                string.Create(CultureInfo.InvariantCulture, $"Subject {index}"),
                "body",
                string.Concat(
                    (baseDate.AddMinutes(index)).ToString("ddd, dd MMM yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                    " +0000")))
            .ToArray();
        var file = WriteMbox("limit.mbox", messages);

        var defaultRun = Run("list", "--source", file);
        Assert.Equal(0, defaultRun.Code);
        Assert.Equal(11, defaultRun.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        var defaultTable = ParseTable(defaultRun.Out);
        Assert.Equal(["#", "State", "Date", "Time", "From", "Subject"], defaultTable.Header);
        Assert.Equal(10, defaultTable.Rows.Count);
        Assert.Equal("Subject 12", defaultTable.Rows[0][5]);
        Assert.Equal("Subject 3", defaultTable.Rows[9][5]);
        Assert.Contains("showing 10 of 12 messages", defaultRun.Err, StringComparison.Ordinal);

        var jsonDefault = ListJson(file);
        Assert.Equal(10, jsonDefault.Length);
        Assert.Equal(10, jsonDefault[^1].Number);
        var limited = ListJson(file, "--limit", "12");
        Assert.Equal(12, limited.Length);
        var all = ListJson(file, "--limit", "all");
        Assert.Equal(12, all.Length);
        var limitedPlain = Run("list", "--source", file, "--limit", "12");
        Assert.Equal(0, limitedPlain.Code);
        Assert.Equal(13, limitedPlain.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Equal(string.Empty, limitedPlain.Err);

        var eleventh = Run("read", "11", "--source", file, "--no-state");
        Assert.Equal(0, eleventh.Code);
        Assert.Contains("Subject: Subject 2", eleventh.Out, StringComparison.Ordinal);

        Assert.Equal(2, Run("list", "--source", file, "--limit", "0").Code);
        Assert.Equal(2, Run("list", "--source", file, "--limit", "many").Code);
        Assert.Equal(2, Run("read", "1", "--source", file, "--limit", "all").Code);
    }

    [Fact]
    public void List_shows_only_the_sender_display_name_when_an_address_is_present()
    {
        var file = WriteMbox(
            "sender.mbox",
            Message("AIDE", "body", "Thu, 01 Jan 2026 10:00:00 +0000", "Advanced Intrusion Detection Environment <_aide@example.test>"),
            Message("Root", "body", "Thu, 01 Jan 2026 09:00:00 +0000", "root <root@example.test>"),
            Message("Angle only", "body", "Thu, 01 Jan 2026 08:00:00 +0000", "<daemon@example.test>"),
            Message("Bare", "body", "Thu, 01 Jan 2026 07:00:00 +0000", "bob@example.test"));
        var run = Run("list", "--source", file, "--limit", "all");

        Assert.Equal(0, run.Code);
        var table = ParseTable(run.Out);
        Assert.Equal("Advanced Intrusion Detection Environment", table.Rows[0][4]);
        Assert.Equal("root", table.Rows[1][4]);
        Assert.Equal("daemon", table.Rows[2][4]);
        Assert.Equal("bob", table.Rows[3][4]);
        var lines = run.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(table.ColumnPositions[4], lines[1].IndexOf(table.Rows[0][4], StringComparison.Ordinal));
        Assert.Equal(table.ColumnPositions[4], lines[4].IndexOf(table.Rows[3][4], StringComparison.Ordinal));
    }

    [Fact]
    public void No_state_disables_state_creation_for_every_read_verb()
    {
        var file = WriteMbox("nostate.mbox", Message("No state", "needle body"));
        var id = Assert.Single(ListJson(file)).Id;
        Assert.False(Directory.Exists(_state));

        Assert.Equal(0, Run("sources", "--no-state", "--source", file).Code);
        Assert.Equal(0, Run("list", "--no-state", "--source", file).Code);
        Assert.Equal(0, Run("search", "needle", "--no-state", "--source", file).Code);
        Assert.Equal(0, Run("read", "1", "--no-state", "--source", file).Code);
        Assert.Equal(0, Run("read", id[..8], "--no-state", "--source", file).Code);
        Assert.False(Directory.Exists(_state));
    }

    [Fact]
    public void List_and_search_leave_state_untouched_while_read_marks_the_message()
    {
        var file = WriteMbox("state.mbox", Message("State check", "needle body"));
        var message = Assert.Single(ListJson(file));
        Assert.False(Directory.Exists(_state));
        Assert.Equal(0, Run("sources", "--source", file).Code);
        Assert.Equal(0, Run("list", "--source", file).Code);
        Assert.Equal(0, Run("search", "needle", "--source", file).Code);
        Assert.False(Directory.Exists(_state));

        Assert.Equal(0, Run("hide", message.Id).Code);
        var statePath = Path.Combine(_state, "state.json");
        var before = File.ReadAllBytes(statePath);
        var modified = File.GetLastWriteTimeUtc(statePath);
        Assert.Equal(0, Run("list", "--source", file).Code);
        Assert.Equal(0, Run("search", "needle", "--source", file).Code);
        Assert.Equal(before, File.ReadAllBytes(statePath));
        Assert.Equal(modified, File.GetLastWriteTimeUtc(statePath));

        Assert.Equal(0, Run("list", "--no-state", "--source", file).Code);
        Assert.Equal(before, File.ReadAllBytes(statePath));

        var read = Run("read", "1", "--source", file, "--no-state");
        Assert.Equal(0, read.Code);
        Assert.Equal(before, File.ReadAllBytes(statePath));
    }

    [Fact]
    public void Mutating_verbs_update_owner_only_state_with_ids_and_numbers()
    {
        var file = WriteMbox(
            "mutate.mbox",
            Message("First", "one", "Mon, 01 Jan 2026 10:00:00 +0000"),
            Message("Second", "two", "Tue, 02 Jan 2026 10:00:00 +0000"));
        var first = Assert.Single(ListJson(file), item => item.Subject == "First");
        var second = Assert.Single(ListJson(file), item => item.Subject == "Second");
        Assert.Equal(0, Run("read", "2", "--source", file).Code);
        Assert.Contains(first.Id, LoadState().ReadIds);

        var unread = Run("mark-unread", "2", "--source", file, "--json");
        Assert.Equal(0, unread.Code);
        Assert.Contains("\"changed\":1", unread.Out, StringComparison.Ordinal);
        Assert.DoesNotContain(first.Id, LoadState().ReadIds);

        var hidden = Run("hide", "1", "--source", file);
        Assert.Equal(0, hidden.Code);
        Assert.Contains("hide: 1", hidden.Out, StringComparison.Ordinal);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_state));
        var statePath = Path.Combine(_state, "state.json");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(statePath));
        Assert.Contains(second.Id, LoadState().DeletedIds);

        var restored = Run("restore", "1", "--all", "--source", file);
        Assert.Equal(0, restored.Code);
        Assert.Contains("restore: 1", restored.Out, StringComparison.Ordinal);
        Assert.DoesNotContain(second.Id, LoadState().DeletedIds);

        var arbitrary = new string('b', 32);
        Assert.Equal(0, Run("hide", arbitrary).Code);
        Assert.Contains(arbitrary, LoadState().DeletedIds);
        Assert.Equal(0, Run("restore", "--json", arbitrary).Code);
        Assert.DoesNotContain(arbitrary, LoadState().DeletedIds);
    }

    [Fact]
    public void Full_id_mutations_validate_an_explicit_source_without_writing_state()
    {
        var fullId = new string('a', 32);
        var missing = Path.Combine(_root, "missing-source.mbox");
        Assert.Equal(1, Run("hide", fullId, "--source", missing).Code);
        Assert.False(Directory.Exists(_state));

        var target = WriteMbox("valid-source.mbox", Message("Target", "body"));
        var link = Path.Combine(_root, "link-source.mbox");
        File.CreateSymbolicLink(link, target);
        Assert.Equal(1, Run("mark-unread", fullId, "--source", link).Code);
        Assert.False(Directory.Exists(_state));

        var directory = Path.Combine(_root, "directory-source.mbox");
        Directory.CreateDirectory(directory);
        Assert.Equal(1, Run("restore", fullId, "--source", directory).Code);
        Assert.False(Directory.Exists(_state));
    }

    [Fact]
    public void A_corrupt_or_foreign_owned_state_blocks_reads_and_mutations_without_overwriting()
    {
        var file = WriteMbox("badstate.mbox", Message("State error", "body"));
        var id = Assert.Single(ListJson(file)).Id;
        Directory.CreateDirectory(_state);
        var statePath = Path.Combine(_state, "state.json");

        File.WriteAllText(statePath, "{not json");
        File.SetUnixFileMode(statePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var corruptBefore = File.ReadAllBytes(statePath);
        var corrupt = Run("hide", id);
        Assert.Equal(1, corrupt.Code);
        Assert.NotEqual(string.Empty, corrupt.Err);
        Assert.Equal(corruptBefore, File.ReadAllBytes(statePath));
        var corruptRead = Run("read", "1", "--source", file);
        Assert.Equal(1, corruptRead.Code);
        Assert.Equal(corruptBefore, File.ReadAllBytes(statePath));

        File.WriteAllText(statePath, "{\"initialized\":true,\"knownIds\":[],\"readIds\":[],\"deletedIds\":[]}");
        File.SetUnixFileMode(
            statePath,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        var modeBefore = File.ReadAllBytes(statePath);
        var mode = Run("mark-unread", id);
        Assert.Equal(1, mode.Code);
        Assert.NotEqual(string.Empty, mode.Err);
        Assert.Equal(modeBefore, File.ReadAllBytes(statePath));
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead,
            File.GetUnixFileMode(statePath));
    }

    [Fact]
    public void Missing_symlink_and_directory_sources_are_refused_exit_one()
    {
        var missing = Path.Combine(_root, "missing.mbox");
        var missingRun = Run("list", "--source", missing);
        Assert.Equal(1, missingRun.Code);
        Assert.Contains("does not exist", missingRun.Err, StringComparison.Ordinal);

        var target = WriteMbox("target.mbox", Message("Target", "body"));
        var link = Path.Combine(_root, "link.mbox");
        File.CreateSymbolicLink(link, target);
        var linkRun = Run("list", "--source", link);
        Assert.Equal(1, linkRun.Code);
        Assert.NotEqual(string.Empty, linkRun.Err);

        var directory = Path.Combine(_root, "directory.mbox");
        Directory.CreateDirectory(directory);
        var directoryRun = Run("list", "--source", directory);
        Assert.Equal(1, directoryRun.Code);
        Assert.NotEqual(string.Empty, directoryRun.Err);

        var maildir = Path.Combine(_root, "Maildir");
        Directory.CreateDirectory(Path.Combine(maildir, "cur"));
        Directory.CreateDirectory(Path.Combine(maildir, "new"));
        File.WriteAllText(
            Path.Combine(maildir, "cur", "one:2,"),
            string.Join("\n", "From a@example.test Mon Jan  1 10:00:00 2026", "Subject: Symlink maildir", "", "body", ""));
        var maildirLink = Path.Combine(_root, "link-maildir");
        Directory.CreateSymbolicLink(maildirLink, maildir);
        var maildirLinkRun = Run("list", "--source", maildirLink);
        Assert.Equal(1, maildirLinkRun.Code);
        Assert.NotEqual(string.Empty, maildirLinkRun.Err);
        Assert.DoesNotContain("Symlink maildir", maildirLinkRun.Out, StringComparison.Ordinal);
    }

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = CliRunner.Run(args, output, error, _env);
        return (code, output.ToString(), error.ToString());
    }

    private string WriteMbox(string name, params string[] messages)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, string.Concat(messages.Select(static message => string.Concat(message, "\n"))));
        return path;
    }

    private (int Number, string Id, string Subject, bool IsHidden, bool IsRead)[] ListJson(
        string source,
        params string[] options)
    {
        var args = new List<string> { "list", "--source", source, "--json" };
        args.AddRange(options);
        var run = Run([.. args]);
        Assert.Equal(0, run.Code);
        using var document = JsonDocument.Parse(run.Out);
        return [.. document.RootElement.EnumerateArray().Select(item => (
            item.GetProperty("number").GetInt32(),
            item.GetProperty("id").GetString()!,
            item.GetProperty("subject").GetString()!,
            item.GetProperty("isHidden").GetBoolean(),
            item.GetProperty("isRead").GetBoolean()))];
    }

    private (int Number, string Id, string Subject, bool IsHidden, bool IsRead)[] SearchJson(
        string source,
        params string[] arguments)
    {
        var args = new List<string> { "search" };
        args.AddRange(arguments);
        args.AddRange(["--source", source, "--json"]);
        var run = Run([.. args]);
        Assert.Equal(0, run.Code);
        using var document = JsonDocument.Parse(run.Out);
        return [.. document.RootElement.EnumerateArray().Select(item => (
            item.GetProperty("number").GetInt32(),
            item.GetProperty("id").GetString()!,
            item.GetProperty("subject").GetString()!,
            item.GetProperty("isHidden").GetBoolean(),
            item.GetProperty("isRead").GetBoolean()))];
    }

    private static ParsedTable ParseTable(string output)
    {
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.NotEmpty(lines);
        var headerLine = lines[0];
        var names = new[] { "State", "Date", "Time", "From", "Subject" };
        var positions = new List<int> { 0 };
        foreach (var name in names)
        {
            var position = headerLine.IndexOf(name, StringComparison.Ordinal);
            Assert.True(position > 0, name);
            positions.Add(position);
        }

        var widths = new int[positions.Count];
        widths[0] = positions[1] - 2;
        for (var index = 1; index < positions.Count - 1; index++)
        {
            widths[index] = positions[index + 1] - positions[index] - 2;
        }

        string[] Extract(string line)
        {
            var cells = new string[positions.Count];
            cells[0] = line[..widths[0]].Trim();
            for (var index = 1; index < positions.Count - 1; index++)
            {
                cells[index] = line.Substring(positions[index], widths[index]).Trim();
            }

            cells[^1] = line[positions[^1]..].TrimEnd();
            return cells;
        }

        var header = Extract(headerLine);
        var rows = lines.Skip(1).Select(Extract).ToList();
        return new ParsedTable(header, rows, positions.ToArray());
    }

    private sealed record ParsedTable(string[] Header, List<string[]> Rows, int[] ColumnPositions);

    private MailState LoadState()
    {
        var store = new JsonMailStateStore(
            Path.Combine(_state, "state.json"),
            new HardenedAtomicFileWriterFactory(),
            new LinuxFileSystemAdapter());
        var loaded = store.Load();
        Assert.True(loaded.IsSuccess);
        return loaded.Value;
    }

    private static string Message(
        string subject,
        string body,
        string date = "Thu, 01 Jan 2026 10:00:00 +0000",
        string from = "Alice <alice@example.test>") =>
        string.Concat(
            "From a@example.test Mon Jan  1 10:00:00 2026\n",
            "From: ", from, "\n",
            "To: Bob <bob@example.test>\n",
            "Subject: ", subject, "\n",
            "Date: ", date, "\n",
            "\n",
            body, "\n");
}
