// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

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
    public void Version_and_help_exit_zero_and_unknown_usage_exits_two()
    {
        var version = Run("--version");
        Assert.Equal(0, version.Code);
        Assert.Equal(Program.Version, version.Out.Trim());
        Assert.Equal(string.Empty, version.Err);

        var help = Run("--help");
        Assert.Equal(0, help.Code);
        Assert.Contains("usage: mailbell", help.Out, StringComparison.Ordinal);

        Assert.Equal(2, Run("bogus").Code);
        Assert.Equal(2, Run("list", "--bogus").Code);
        Assert.Equal(2, Run("read").Code);
        Assert.Equal(2, Run("search").Code);
        Assert.Equal(2, Run("mark-read").Code);
        Assert.Equal(2, Run("mark-read", "abc", "--no-state").Code);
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
    public void List_filters_hidden_and_unread_and_serializes_messages()
    {
        var file = WriteMbox(
            "list.mbox",
            Message("Visible unread", "body one", "Mon, 01 Jan 2026 10:00:00 +0000"),
            Message("Visible read", "body two", "Tue, 02 Jan 2026 10:00:00 +0000"),
            Message("Hidden target", "body three", "Wed, 03 Jan 2026 10:00:00 +0000"));
        var listed = ListJson(file);
        Assert.Equal(3, listed.Length);
        var unreadId = listed.Single(item => item.Subject == "Visible unread").Id;
        var readId = listed.Single(item => item.Subject == "Visible read").Id;
        var hiddenId = listed.Single(item => item.Subject == "Hidden target").Id;

        Assert.Equal(0, Run("hide", "--json", hiddenId).Code);
        Assert.Equal(0, Run("mark-read", "--json", readId).Code);

        var defaultList = ListJson(file);
        Assert.Equal(2, defaultList.Length);
        Assert.Contains(defaultList, item => item.Id == unreadId);
        Assert.Contains(defaultList, item => item.Id == readId);

        var hidden = ListJson(file, "--hidden");
        Assert.Equal(3, hidden.Length);
        Assert.Contains(hidden, item => item.Id == hiddenId && item.IsHidden);

        var all = ListJson(file, "--all");
        Assert.Equal(3, all.Length);

        var unread = ListJson(file, "--unread");
        Assert.Equal(unreadId, Assert.Single(unread).Id);

        var withHidden = ListJson(file, "--unread", "--hidden");
        Assert.Equal(2, withHidden.Length);
        Assert.Contains(withHidden, item => item.Id == hiddenId);

        var withoutState = ListJson(file, "--no-state");
        Assert.Equal(3, withoutState.Length);
        Assert.All(withoutState, item => Assert.False(item.IsHidden));
    }

    [Fact]
    public void Read_prints_text_and_json_and_refuses_unknown_ids()
    {
        var file = WriteMbox("read.mbox", Message("Read me", "the message body"));
        var message = Assert.Single(ListJson(file));

        var text = Run("read", message.Id, "--source", file);
        Assert.Equal(0, text.Code);
        Assert.Contains("Subject: Read me", text.Out, StringComparison.Ordinal);
        Assert.Contains("the message body", text.Out, StringComparison.Ordinal);

        var json = Run("read", message.Id, "--source", file, "--json");
        Assert.Equal(0, json.Code);
        using var document = JsonDocument.Parse(json.Out);
        Assert.Equal(message.Id, document.RootElement.GetProperty("id").GetString());
        Assert.Equal("Read me", document.RootElement.GetProperty("subject").GetString());
        Assert.Equal("the message body", document.RootElement.GetProperty("body").GetString());
        Assert.False(document.RootElement.GetProperty("isHtmlConverted").GetBoolean());

        var missing = Run("read", new string('0', 32), "--source", file);
        Assert.Equal(1, missing.Code);
        Assert.NotEqual(string.Empty, missing.Err);
    }

    [Fact]
    public void Search_matches_metadata_and_body_and_respects_hidden_filter()
    {
        var file = WriteMbox(
            "search.mbox",
            Message("Subject needle", "plain body"),
            Message("Other", "body needle here"),
            Message("Hidden needle", "hidden body"));
        var listed = ListJson(file);
        var hiddenId = listed.Single(item => item.Subject == "Hidden needle").Id;
        Assert.Equal(0, Run("hide", hiddenId).Code);

        var matches = SearchJson(file, "needle");
        Assert.Equal(2, matches.Length);
        Assert.Contains(matches, item => item.Subject == "Subject needle");
        Assert.Contains(matches, item => item.Subject == "Other");
        Assert.DoesNotContain(matches, item => item.Id == hiddenId);

        var withHidden = SearchJson(file, "--hidden", "needle");
        Assert.Equal(3, withHidden.Length);
        var text = Run("search", "needle", "--source", file);
        Assert.Equal(0, text.Code);
        Assert.Contains("Other", text.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Mutating_verbs_update_owner_only_state_and_report_counts()
    {
        var id = new string('a', 32);
        var marked = Run("mark-read", id);
        Assert.Equal(0, marked.Code);
        Assert.Contains("mark-read: 1", marked.Out, StringComparison.Ordinal);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_state));
        var statePath = Path.Combine(_state, "state.json");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(statePath));
        Assert.Contains(id, LoadState().ReadIds);

        var unread = Run("mark-unread", "--json", id);
        Assert.Equal(0, unread.Code);
        Assert.Contains("\"changed\":1", unread.Out, StringComparison.Ordinal);
        Assert.DoesNotContain(id, LoadState().ReadIds);

        var hidden = Run("hide", id);
        Assert.Equal(0, hidden.Code);
        Assert.Contains(id, LoadState().DeletedIds);

        var restored = Run("restore", id);
        Assert.Equal(0, restored.Code);
        Assert.DoesNotContain(id, LoadState().DeletedIds);
    }

    [Fact]
    public void Read_verbs_leave_state_untouched_and_no_state_creates_nothing()
    {
        var file = WriteMbox("state.mbox", Message("State check", "needle body"));
        var message = Assert.Single(ListJson(file));
        Assert.False(Directory.Exists(_state));
        Assert.Equal(0, Run("sources", "--source", file).Code);
        Assert.Equal(0, Run("list", "--source", file).Code);
        Assert.Equal(0, Run("search", "needle", "--source", file).Code);
        Assert.Equal(0, Run("read", message.Id, "--source", file).Code);
        Assert.False(Directory.Exists(_state));

        Assert.Equal(0, Run("hide", message.Id).Code);
        var statePath = Path.Combine(_state, "state.json");
        var before = File.ReadAllBytes(statePath);
        var modified = File.GetLastWriteTimeUtc(statePath);
        Assert.Equal(0, Run("list", "--source", file).Code);
        Assert.Equal(0, Run("search", "needle", "--source", file).Code);
        Assert.Equal(0, Run("read", message.Id, "--source", file).Code);
        Assert.Equal(before, File.ReadAllBytes(statePath));
        Assert.Equal(modified, File.GetLastWriteTimeUtc(statePath));

        Assert.Equal(0, Run("list", "--no-state", "--source", file).Code);
        Assert.Equal(before, File.ReadAllBytes(statePath));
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
        Assert.Equal(0, Run("read", id, "--no-state", "--source", file).Code);
        Assert.False(Directory.Exists(_state));
    }

    [Fact]
    public void A_corrupt_or_foreign_owned_state_blocks_mutations_without_overwriting()
    {
        var file = WriteMbox("badstate.mbox", Message("State error", "body"));
        var id = Assert.Single(ListJson(file)).Id;
        Directory.CreateDirectory(_state);
        var statePath = Path.Combine(_state, "state.json");

        File.WriteAllText(statePath, "{not json");
        File.SetUnixFileMode(statePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var corruptBefore = File.ReadAllBytes(statePath);
        var corrupt = Run("mark-read", id);
        Assert.Equal(1, corrupt.Code);
        Assert.NotEqual(string.Empty, corrupt.Err);
        Assert.Equal(corruptBefore, File.ReadAllBytes(statePath));

        File.WriteAllText(statePath, "{\"initialized\":true,\"knownIds\":[],\"readIds\":[],\"deletedIds\":[]}");
        File.SetUnixFileMode(
            statePath,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        var modeBefore = File.ReadAllBytes(statePath);
        var mode = Run("hide", id);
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

    private (string Id, string Subject, bool IsHidden, bool IsRead)[] ListJson(string source, params string[] options)
    {
        var args = new List<string> { "list", "--source", source, "--json" };
        args.AddRange(options);
        var run = Run([.. args]);
        Assert.Equal(0, run.Code);
        using var document = JsonDocument.Parse(run.Out);
        return [.. document.RootElement.EnumerateArray().Select(item => (
            item.GetProperty("id").GetString()!,
            item.GetProperty("subject").GetString()!,
            item.GetProperty("isHidden").GetBoolean(),
            item.GetProperty("isRead").GetBoolean()))];
    }

    private (string Id, string Subject, bool IsHidden, bool IsRead)[] SearchJson(string source, params string[] arguments)
    {
        var args = new List<string> { "search" };
        args.AddRange(arguments);
        args.AddRange(["--source", source, "--json"]);
        var run = Run([.. args]);
        Assert.Equal(0, run.Code);
        using var document = JsonDocument.Parse(run.Out);
        return [.. document.RootElement.EnumerateArray().Select(item => (
            item.GetProperty("id").GetString()!,
            item.GetProperty("subject").GetString()!,
            item.GetProperty("isHidden").GetBoolean(),
            item.GetProperty("isRead").GetBoolean()))];
    }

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

    private static string Message(string subject, string body, string date = "Thu, 01 Jan 2026 10:00:00 +0000") =>
        string.Concat(
            "From a@example.test Mon Jan  1 10:00:00 2026\n",
            "From: Alice <alice@example.test>\n",
            "To: Bob <bob@example.test>\n",
            "Subject: ", subject, "\n",
            "Date: ", date, "\n",
            "\n",
            body, "\n");
}
