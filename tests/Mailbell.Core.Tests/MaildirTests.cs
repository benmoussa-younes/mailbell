// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.Core.Model;
using Mailbell.Core.Presentation;
using Mailbell.Core.Services;
using Mailbell.Core.Sources;
using Mailbell.Core.Tests.Fakes;

namespace Mailbell.Core.Tests;

public sealed class MaildirTests
{
    private const string Home = "/home/test";
    private const string Folder = "/home/test/Maildir";

    [Fact]
    public void Maildir_roots_and_dot_folders_are_discovered_in_order()
    {
        var files = CreateFolder(Folder);
        files.AddDirectory("/home/test/.maildir");
        files.AddDirectory("/home/test/.maildir/cur");
        files.AddDirectory("/home/test/.maildir/new");
        files.AddDirectory("/home/test/Maildir/.Sent");
        files.AddDirectory("/home/test/Maildir/.Sent/cur");
        files.AddDirectory("/home/test/Maildir/.Sent/new");
        files.AddDirectory("/home/test/Maildir/.Work.Projects");
        files.AddDirectory("/home/test/Maildir/.Work.Projects/cur");
        files.AddDirectory("/home/test/Maildir/.Work.Projects/new");
        files.AddDirectory("/home/test/Maildir/.NotMaildir");
        files.AddFile(Path.Combine(Folder, "cur"), "a:2,", Message("root@example.test", "cur", "body"));
        files.AddFile(Path.Combine(Folder, "tmp"), "partial", Message("root@example.test", "tmp", "body"));

        var sources = MailboxSourceDiscovery.Discover(files, Home, "test");

        var maildir = sources.Where(static source => source.Kind == MailboxSourceKind.Maildir).ToArray();
        Assert.Equal(
            [
                Folder,
                "/home/test/Maildir/.Sent",
                "/home/test/Maildir/.Work.Projects",
                "/home/test/.maildir",
            ],
            maildir.Select(static source => source.Path));
        Assert.Equal(
            ["Maildir", "Maildir/Sent", "Maildir/Work.Projects", "Maildir"],
            maildir.Select(static source => source.Name));
        Assert.DoesNotContain(maildir, source => source.Path.Contains("tmp", StringComparison.Ordinal));
        Assert.DoesNotContain(maildir, source => source.Path.EndsWith(".NotMaildir", StringComparison.Ordinal));
    }

    [Fact]
    public void A_symlinked_maildir_root_and_folder_count_are_refused()
    {
        var files = new FakeMailboxFileSystem();
        files.AddDirectory(Home);
        files.AddSymbolicLink(Home, "Maildir");
        Assert.DoesNotContain(
            MailboxSourceDiscovery.Discover(files, Home, "test"),
            source => source.Kind == MailboxSourceKind.Maildir);

        var capped = CreateFolder(Folder);
        for (var index = 0; index < MailboxService.MaxMaildirFolders + 5; index++)
        {
            var path = Path.Combine(Folder, string.Create(System.Globalization.CultureInfo.InvariantCulture, $".F{index}"));
            capped.AddDirectory(path);
            capped.AddDirectory(Path.Combine(path, "cur"));
            capped.AddDirectory(Path.Combine(path, "new"));
        }

        var discovered = MailboxSourceDiscovery.Discover(capped, Home, "test");
        Assert.InRange(
            discovered.Count(static source => source.Kind == MailboxSourceKind.Maildir),
            1,
            MailboxService.MaxMaildirFolders);
    }

    [Fact]
    public void A_maildir_scan_skips_tmp_and_seeds_seen_for_cur_only()
    {
        var files = CreateFolder(Folder);
        files.AddFile(Path.Combine(Folder, "cur"), "seen:2,S", Message("root@example.test", "seen", "body"));
        files.AddFile(Path.Combine(Folder, "new"), "fresh:2,S", Message("root@example.test", "fresh", "body"));
        files.AddFile(Path.Combine(Folder, "tmp"), "partial", Message("root@example.test", "partial", "body"));
        var store = new MemoryStateStore();
        var service = new MailboxService(files, store);

        var result = service.Scan([new MailboxSource("Maildir", Folder, MailboxSourceKind.Maildir)]);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Equal(2, scan.Messages.Count);
        var seen = Assert.Single(scan.Messages, static message => message.Subject == "seen");
        var fresh = Assert.Single(scan.Messages, static message => message.Subject == "fresh");
        Assert.True(seen.IsRead);
        Assert.False(fresh.IsRead);
        Assert.Equal(1, scan.Sources[0].UnreadCount);
        Assert.DoesNotContain(files.ReadPaths, static path => path.Contains("tmp", StringComparison.Ordinal));
        Assert.True(store.Saves > 0);
    }

    [Fact]
    public void A_new_to_cur_move_keeps_identity_and_reuses_the_summary()
    {
        var files = CreateFolder(Folder);
        var newPath = Path.Combine(Folder, "new", "uniq");
        var curPath = Path.Combine(Folder, "cur", "uniq:2,S");
        files.AddFile(Path.Combine(Folder, "new"), "uniq", Message("root@example.test", "moved", "body"));
        var store = new MemoryStateStore();
        var service = new MailboxService(files, store);
        var sources = new[] { new MailboxSource("Maildir", Folder, MailboxSourceKind.Maildir) };
        var first = service.Scan(sources);
        Assert.True(first.TryGetValue(out var firstScan));
        var id = Assert.Single(firstScan.Messages).Id;
        var saves = store.Saves;
        files.ResetCounts();

        files.MoveFile(newPath, curPath);
        var second = service.Scan(sources);

        Assert.True(second.TryGetValue(out var secondScan));
        var moved = Assert.Single(secondScan.Messages);
        Assert.Equal(id, moved.Id);
        Assert.False(moved.IsRead);
        Assert.Empty(secondScan.NewMessages);
        Assert.Equal(0, files.ReadCalls);
        Assert.Equal(saves, store.Saves);
    }

    [Fact]
    public void A_seen_flag_does_not_override_local_state_after_first_discovery()
    {
        var files = CreateFolder(Folder);
        var path = Path.Combine(Folder, "cur", "seen:2,S");
        files.AddFile(Path.Combine(Folder, "cur"), "seen:2,S", Message("root@example.test", "first", "body"));
        var store = new MemoryStateStore();
        var service = new MailboxService(files, store);
        var sources = new[] { new MailboxSource("Maildir", Folder, MailboxSourceKind.Maildir) };
        var first = service.Scan(sources);
        Assert.True(first.TryGetValue(out var firstScan));
        var id = Assert.Single(firstScan.Messages).Id;
        Assert.True(service.MarkRead(id, false).IsSuccess);

        files.MoveFile(path, Path.Combine(Folder, "cur", "seen:2,"));
        var second = service.Scan(sources);

        Assert.True(second.TryGetValue(out var secondScan));
        var message = Assert.Single(secondScan.Messages);
        Assert.Equal(id, message.Id);
        Assert.False(message.IsRead);
    }


    [Fact]
    public void A_maildir_file_modified_in_place_is_reparsed()
    {
        var files = CreateFolder(Folder);
        var path = Path.Combine(Folder, "cur", "one:2,");
        files.AddFile(Path.Combine(Folder, "cur"), "one:2,", Message("root@example.test", "before", "body"));
        var store = new MemoryStateStore();
        var service = new MailboxService(files, store);
        var sources = new[] { new MailboxSource("Maildir", Folder, MailboxSourceKind.Maildir) };
        Assert.True(service.Scan(sources).IsSuccess);
        files.ResetCounts();

        files.SetFile(path, Message("root@example.test", "after", "body changed"));
        var result = service.Scan(sources);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Equal("after", Assert.Single(scan.Messages).Subject);
        Assert.Equal(1, files.ReadCalls);
    }


    [Fact]
    public void A_removed_maildir_message_is_pruned_without_affecting_others()
    {
        var files = CreateFolder(Folder);
        var keepPath = Path.Combine(Folder, "cur", "keep:2,");
        var dropPath = Path.Combine(Folder, "cur", "drop:2,");
        files.AddFile(Path.Combine(Folder, "cur"), "keep:2,", Message("root@example.test", "keep", "body"));
        files.AddFile(Path.Combine(Folder, "cur"), "drop:2,", Message("root@example.test", "drop", "body"));
        var store = new MemoryStateStore();
        var service = new MailboxService(files, store);
        var sources = new[] { new MailboxSource("Maildir", Folder, MailboxSourceKind.Maildir) };
        var scan = service.Scan(sources);
        Assert.True(scan.TryGetValue(out var snapshot));
        var keep = Assert.Single(snapshot.Messages, static message => message.Subject == "keep");
        var drop = Assert.Single(snapshot.Messages, static message => message.Subject == "drop");
        Assert.True(service.MarkRead(keep.Id, true).IsSuccess);
        Assert.True(service.Delete(drop.Id).IsSuccess);

        files.RemoveFile(dropPath);
        var next = service.Scan(sources);

        Assert.True(next.TryGetValue(out var nextScan));
        Assert.Equal([keep.Id], nextScan.Messages.Select(static message => message.Id));
        var state = store.Load();
        Assert.True(state.TryGetValue(out var saved));
        Assert.Contains(keep.Id, saved.ReadIds);
        Assert.DoesNotContain(drop.Id, saved.ReadIds);
        Assert.DoesNotContain(drop.Id, saved.DeletedIds);
        Assert.True(files.Files.ContainsKey(keepPath));
    }

    [Fact]
    public void A_stale_maildir_index_falls_back_for_search_and_read()
    {
        var files = CreateFolder(Folder);
        var body = string.Concat(new string('x', 200), " needle");
        files.AddFile(Path.Combine(Folder, "new"), "move", Message("root@example.test", "moved", body));
        var service = new MailboxService(files, new MemoryStateStore());
        var sources = new[] { new MailboxSource("Maildir", Folder, MailboxSourceKind.Maildir) };
        var scan = service.Scan(sources);
        Assert.True(scan.TryGetValue(out var snapshot));
        var message = Assert.Single(snapshot.Messages);
        files.MoveFile(
            Path.Combine(Folder, "new", "move"),
            Path.Combine(Folder, "cur", "move:2,S"));

        var matches = service.FindBodyMatches("needle", [new MailboxMessageCandidate(Folder, message.Id)]);
        Assert.True(matches.TryGetValue(out var found));
        Assert.Equal([message.Id], found);
        var content = service.ReadMessage(Folder, message.Id);
        Assert.True(content.TryGetValue(out var read));
        Assert.Equal("moved", read.Subject);
        Assert.Contains("needle", read.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void A_maildir_message_is_searched_and_read_through_the_index()
    {
        var files = CreateFolder(Folder);
        var body = string.Concat(new string('x', 200), " needle");
        files.AddFile(Path.Combine(Folder, "cur"), "a:2,", Message("root@example.test", "indexed", body));
        var service = new MailboxService(files, new MemoryStateStore());
        var sources = new[] { new MailboxSource("Maildir", Folder, MailboxSourceKind.Maildir) };
        var scan = service.Scan(sources);
        Assert.True(scan.TryGetValue(out var snapshot));
        var message = Assert.Single(snapshot.Messages);
        files.ResetCounts();

        var matches = service.FindBodyMatches("needle", [new MailboxMessageCandidate(Folder, message.Id)]);
        Assert.True(matches.TryGetValue(out var found));
        Assert.Equal([message.Id], found);
        Assert.Equal(1, files.ReadCalls);
        Assert.Equal([Path.Combine(Folder, "cur", "a:2,")], files.ReadPaths);

        files.ResetCounts();
        var content = service.ReadMessage(Folder, message.Id);
        Assert.True(content.TryGetValue(out var read));
        Assert.Equal("indexed", read.Subject);
        Assert.Contains("needle", read.Body, StringComparison.Ordinal);
        Assert.Equal(1, files.ReadCalls);
        Assert.Equal([Path.Combine(Folder, "cur", "a:2,")], files.ReadPaths);
    }

    [Fact]
    public void Unchanged_and_incremental_maildir_scans_read_only_new_files()
    {
        var files = CreateFolder(Folder);
        files.AddFile(Path.Combine(Folder, "cur"), "one:2,", Message("root@example.test", "one", "body"));
        var store = new MemoryStateStore();
        var service = new MailboxService(files, store);
        var sources = new[] { new MailboxSource("Maildir", Folder, MailboxSourceKind.Maildir) };
        Assert.True(service.Scan(sources).IsSuccess);
        var saves = store.Saves;
        files.ResetCounts();

        Assert.True(service.Scan(sources).IsSuccess);
        Assert.Equal(0, files.ReadCalls);
        Assert.Equal(saves, store.Saves);

        files.AddFile(Path.Combine(Folder, "new"), "two", Message("root@example.test", "two", "body"));
        var changed = service.Scan(sources);
        Assert.True(changed.TryGetValue(out var scan));
        Assert.Equal(2, scan.Messages.Count);
        Assert.Equal(1, files.ReadCalls);
        Assert.Equal([Path.Combine(Folder, "new", "two")], files.ReadPaths);
        Assert.Single(scan.NewMessages);
    }

    [Fact]
    public void Symlinks_oversized_files_and_tmp_are_refused_or_ignored()
    {
        var files = CreateFolder(Folder);
        files.AddFile(Path.Combine(Folder, "cur"), "a_big", new string('x', MailboxService.MaxMessageBytes + 1));
        files.AddFile(Path.Combine(Folder, "cur"), "m_ok", Message("root@example.test", "ok", "body"));
        files.AddSymbolicLink(Path.Combine(Folder, "cur"), "z_link");
        files.AddFile(Path.Combine(Folder, "tmp"), "partial", Message("root@example.test", "partial", "body"));
        var service = new MailboxService(files, new MemoryStateStore());

        var result = service.Scan([new MailboxSource("Maildir", Folder, MailboxSourceKind.Maildir)]);

        Assert.True(result.TryGetValue(out var scan));
        var message = Assert.Single(scan.Messages);
        Assert.Equal("ok", message.Subject);
        Assert.NotEmpty(scan.Errors);
        Assert.DoesNotContain(files.ReadPaths, static path => path.Contains("tmp", StringComparison.Ordinal));
        Assert.Single(scan.Errors);
    }

    [Fact]
    public void A_maildir_folder_above_the_message_budget_stops_with_an_error()
    {
        var files = CreateFolder(Folder);
        for (var index = 0; index <= MailboxService.MaxMessagesPerSource; index++)
        {
            files.AddFile(
                Path.Combine(Folder, "cur"),
                string.Create(System.Globalization.CultureInfo.InvariantCulture, $"m{index}:2,"),
                Message("root@example.test", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"s{index}"), "b"));
        }

        var service = new MailboxService(files, new MemoryStateStore());
        var result = service.Scan([new MailboxSource("Maildir", Folder, MailboxSourceKind.Maildir)]);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Equal(MailboxService.MaxMessagesPerSource, scan.Sources[0].MessageCount);
        Assert.Contains(scan.Errors, error => error.Message.Contains("too many messages", StringComparison.Ordinal));
        Assert.Contains(scan.Messages, static message => message.Subject == "s10000");
        Assert.DoesNotContain(scan.Messages, static message => message.Subject == "s0");
    }

    [Fact]
    public async Task A_new_maildir_message_notifies_once_and_a_move_does_not_notify_again()
    {
        var files = CreateFolder(Folder);
        files.AddFile(Path.Combine(Folder, "cur"), "first:2,", Message("root@example.test", "first", "body"));
        var store = new MemoryStateStore();
        var service = new MailboxService(files, store);
        var view = new FakeMailboxView();
        var notifier = new FakeNotifier();
        var presenter = new MailboxPresenter(view, service, Home, "test", notifier: notifier);
        await presenter.InitializeAsync();
        Assert.Empty(notifier.Notifications);

        files.AddFile(Path.Combine(Folder, "new"), "fresh", Message("root@example.test", "fresh", "body"));
        await presenter.RefreshAsync();
        Assert.Single(notifier.Notifications);

        files.MoveFile(
            Path.Combine(Folder, "new", "fresh"),
            Path.Combine(Folder, "cur", "fresh:2,S"));
        await presenter.RefreshAsync();
        Assert.Single(notifier.Notifications);
        var fresh = Assert.Single(view.LastSnapshot!.Messages, static message => message.Subject == "fresh");
        Assert.False(fresh.IsRead);
        await presenter.DisposeAsync();
    }

    [Fact]
    public void Maildir_mark_hide_and_restore_never_modify_files()
    {
        var files = CreateFolder(Folder);
        var path = Path.Combine(Folder, "cur", "one:2,");
        files.AddFile(Path.Combine(Folder, "cur"), "one:2,", Message("root@example.test", "one", "body"));
        var before = files.Files[path].ToArray();
        var service = new MailboxService(files, new MemoryStateStore());
        var sources = new[] { new MailboxSource("Maildir", Folder, MailboxSourceKind.Maildir) };
        var scan = service.Scan(sources);
        Assert.True(scan.TryGetValue(out var snapshot));
        var id = Assert.Single(snapshot.Messages).Id;

        Assert.True(service.MarkRead(id, true).IsSuccess);
        Assert.True(service.Delete(id).IsSuccess);
        Assert.True(service.Restore(id).IsSuccess);
        Assert.True(service.MarkUnreadMany([id]).IsSuccess);

        Assert.Equal(before, files.Files[path]);
        Assert.Equal(["one:2,"], files.Directories[Path.Combine(Folder, "cur")]);
    }

    private static FakeMailboxFileSystem CreateFolder(string folder)
    {
        var files = new FakeMailboxFileSystem();
        files.AddDirectory(folder);
        files.AddDirectory(Path.Combine(folder, "cur"));
        files.AddDirectory(Path.Combine(folder, "new"));
        files.AddDirectory(Path.Combine(folder, "tmp"));
        return files;
    }

    private static string Message(string sender, string subject, string body) =>
        string.Concat(
            "From: ", sender, "\n",
            "To: user@example.test\n",
            "Subject: ", subject, "\n",
            "Date: Mon, 01 Jan 2026 10:00:00 +0000\n",
            "\n",
            body, "\n");

    [Fact]
    public void Mixed_mbox_and_maildir_sources_scan_together()
    {
        var files = CreateFolder(Folder);
        files.SetFile("/var/mail/test", Samples.Message("root@example.test", "mbox message", "mbox body"));
        files.AddFile(Path.Combine(Folder, "cur"), "one:2,", Message("root@example.test", "maildir message", "maildir body"));
        var service = new MailboxService(files, new MemoryStateStore());

        var result = service.Scan(
        [
            new MailboxSource("System mail", "/var/mail/test"),
            new MailboxSource("Maildir", Folder, MailboxSourceKind.Maildir),
        ]);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Equal(2, scan.Sources.Count);
        Assert.Contains(scan.Messages, static message => message.Subject == "mbox message");
        Assert.Contains(scan.Messages, static message => message.Subject == "maildir message");
    }
}
