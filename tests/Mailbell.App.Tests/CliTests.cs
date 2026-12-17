// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.App.Cli;
using Mailbell.App.Tests.Fakes;
using Mailbell.Core.Model;
using Mailbell.Core.Services;

namespace Mailbell.App.Tests;

public sealed class CliTests
{
    private const string SourcePath = "/var/mail/test";

    [Fact]
    public void The_parser_accepts_list_show_and_sources()
    {
        var list = CliOptions.Parse(["--list", "--source", "/tmp/a.mbox", "--source", "/tmp/b.mbox"]);
        Assert.Equal(CliCommand.List, list.Command);
        Assert.Equal(["/tmp/a.mbox", "/tmp/b.mbox"], list.Sources);
        Assert.Null(list.Error);

        var show = CliOptions.Parse(["--show", "abc"]);
        Assert.Equal(CliCommand.Show, show.Command);
        Assert.Equal("abc", show.ShowId);
    }

    [Theory]
    [InlineData("--nope")]
    [InlineData("positional")]
    [InlineData("--show")]
    [InlineData("--source")]
    [InlineData("--list --show abc")]
    [InlineData("--list --version")]
    public void The_parser_refuses_a_bad_command_line(string line)
    {
        var arguments = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        Assert.NotNull(CliOptions.Parse(arguments).Error);
    }

    [Fact]
    public void List_prints_one_tab_separated_line_per_message()
    {
        var (runner, files, _) = Create();
        files.SetFile(SourcePath, Sample("first", "body one"));

        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = runner.RunList(output, error);

        Assert.Equal(0, code);
        var line = Assert.Single(output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
        var fields = line.Split('\t');
        Assert.Equal(4, fields.Length);
        Assert.Equal("System mail", fields[1]);
        Assert.Equal("first", fields[3]);
        Assert.Empty(error.ToString());
    }

    [Fact]
    public void Show_prints_the_headers_and_the_body()
    {
        var (runner, files, _) = Create();
        files.SetFile(SourcePath, Sample("first", "body one"));
        using var listOutput = new StringWriter();
        using var listError = new StringWriter();
        runner.RunList(listOutput, listError);
        var id = listOutput.ToString().Split('\t')[0];

        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = runner.RunShow(id, output, error);

        Assert.Equal(0, code);
        var text = output.ToString();
        Assert.Contains("Subject: first", text, StringComparison.Ordinal);
        Assert.Contains("From: root@example.test", text, StringComparison.Ordinal);
        Assert.Contains("body one", text, StringComparison.Ordinal);
        Assert.Empty(error.ToString());
    }

    [Fact]
    public void Show_refuses_an_unknown_id()
    {
        var (runner, files, _) = Create();
        files.SetFile(SourcePath, Sample("first", "body one"));

        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = runner.RunShow("missing", output, error);

        Assert.Equal(1, code);
        Assert.Contains("not found", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void List_hides_deleted_messages_and_show_refuses_them()
    {
        var files = new FakeMailboxFileSystem();
        files.SetFile(SourcePath, Sample("first", "body one"));
        var service = new MailboxService(files, new MemoryStateStore());
        var scan = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(scan.TryGetValue(out var snapshot));
        var id = snapshot.Messages[0].Id;
        Assert.True(service.Delete(id).IsSuccess);
        var runner = new CliRunner(service, "/home/test", "test", []);

        using var listOutput = new StringWriter();
        using var listError = new StringWriter();
        Assert.Equal(0, runner.RunList(listOutput, listError));
        Assert.Equal(string.Empty, listOutput.ToString());

        using var showOutput = new StringWriter();
        using var showError = new StringWriter();
        Assert.Equal(1, runner.RunShow(id, showOutput, showError));
        Assert.Contains("not found", showError.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void List_reports_a_failed_scan()
    {
        var files = new FakeMailboxFileSystem();
        files.SetFile(SourcePath, "placeholder");
        files.Unreadable.Add(SourcePath);
        var runner = new CliRunner(
            new MailboxService(files, new MemoryStateStore()),
            "/home/test",
            "test",
            [SourcePath]);

        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = runner.RunList(output, error);

        Assert.Equal(0, code);
        Assert.Contains("not readable", error.ToString(), StringComparison.Ordinal);
        Assert.Equal(string.Empty, output.ToString());
    }

    [Fact]
    public void Show_accepts_an_extra_source()
    {
        const string extra = "/var/tmp/custom.mbox";
        var files = new FakeMailboxFileSystem();
        files.SetFile(extra, Sample("extra", "extra body"));
        var runner = new CliRunner(
            new MailboxService(files, new MemoryStateStore()),
            "/home/test",
            "test",
            [extra]);

        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = runner.RunList(output, error);

        Assert.Equal(0, code);
        Assert.Contains("extra", output.ToString(), StringComparison.Ordinal);
    }

    private static (CliRunner Runner, FakeMailboxFileSystem Files, MemoryStateStore Store) Create()
    {
        var files = new FakeMailboxFileSystem();
        var store = new MemoryStateStore();
        var service = new MailboxService(files, store);
        return (new CliRunner(service, "/home/test", "test", []), files, store);
    }

    private static string Sample(string subject, string body) =>
        string.Concat(
            "From root@example.test Mon Jan  1 10:00:00 2026\n",
            "From: root@example.test\n",
            "To: younes@example.test\n",
            "Subject: ", subject, "\n",
            "Date: Thu, 01 Jan 2026 10:00:00 +0000\n",
            "\n",
            body, "\n");
}
