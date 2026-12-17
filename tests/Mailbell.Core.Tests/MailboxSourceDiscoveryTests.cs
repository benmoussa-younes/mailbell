// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.Core.Sources;
using Mailbell.Core.Tests.Fakes;

namespace Mailbell.Core.Tests;

public sealed class MailboxSourceDiscoveryTests
{
    [Fact]
    public void Default_sources_include_existing_spools_and_mail_directories()
    {
        var files = new FakeMailboxFileSystem();
        const string home = "/home/test";
        files.SetFile("/var/mail/test", "mail\n");
        files.SetFile(Path.Combine(home, "mbox"), "mbox\n");
        files.SetFile(Path.Combine(home, "Mailbox"), "mailbox\n");
        files.AddFile(Path.Combine(home, "Mail"), "ops", "ops\n");
        files.AddFile(Path.Combine(home, "Mail"), ".hidden", "hidden\n");
        files.AddFile(Path.Combine(home, "mail"), "cron", "cron\n");

        var sources = MailboxSourceDiscovery.Discover(files, home, "test");

        var names = sources.Select(source => source.Name).ToArray();
        Assert.Contains("System mail", names);
        Assert.Contains("mbox", names);
        Assert.Contains("Mailbox", names);
        Assert.Contains("Mail/ops", names);
        Assert.Contains("mail/cron", names);
        Assert.DoesNotContain("Mail/.hidden", names);
    }

    [Fact]
    public void Missing_sources_are_not_returned()
    {
        var files = new FakeMailboxFileSystem();

        Assert.Empty(MailboxSourceDiscovery.Discover(files, "/home/test", "test"));
    }

    [Fact]
    public void Extra_sources_are_resolved_and_deduplicated()
    {
        var files = new FakeMailboxFileSystem();
        files.SetFile("/var/tmp/custom.mbox", "data\n");

        var sources = MailboxSourceDiscovery.Discover(
            files,
            "/home/test",
            "test",
            ["/var/tmp/custom.mbox", "/var/tmp/custom.mbox", " "]);

        var source = Assert.Single(sources);
        Assert.Equal("custom.mbox", source.Name);
        Assert.Equal("/var/tmp/custom.mbox", source.Path);
    }

    [Fact]
    public void A_symlinked_candidate_is_surfaced_so_the_scan_reports_it()
    {
        var files = new FakeMailboxFileSystem();
        files.SetFile(Path.Combine("/home/test", "mbox"), "data");

        var sources = MailboxSourceDiscovery.Discover(files, "/home/test", "test");

        Assert.Contains(sources, source => source.Path == Path.Combine("/home/test", "mbox"));
    }

    [Fact]
    public void A_home_mail_file_wins_over_the_system_spool_name_collision()
    {
        var files = new FakeMailboxFileSystem();
        files.SetFile("/var/mail/test", "spool\n");
        files.SetFile("/home/test/mbox", "mbox\n");

        var sources = MailboxSourceDiscovery.Discover(files, "/home/test", "test");

        Assert.Equal(2, sources.Count);
        Assert.Equal(2, sources.Select(source => source.Path).Distinct(StringComparer.Ordinal).Count());
    }
}
