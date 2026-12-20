// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.Core.Model;
using Mailbell.Core.Presentation;
using Mailbell.Core.Services;
using Mailbell.Core.Tests.Fakes;

namespace Mailbell.Core.Tests;

public sealed class SearchIndexTests
{
    [Fact]
    public void Body_search_reads_candidates_through_indexed_slices()
    {
        var files = new FakeMailboxFileSystem();
        files.SetFile("/var/mail/a", string.Concat(
            Samples.Message("a@example.test", "one", "plain body"),
            "\n",
            Samples.Message("a@example.test", "two", "hidden needle here"),
            "\n",
            Samples.Message("a@example.test", "three", "other body")));
        files.SetFile("/var/mail/b", Samples.Message("b@example.test", "four", "no match"));
        files.SetFile("/var/mail/c", Samples.Message("c@example.test", "five", "no match"));
        var store = new MemoryStateStore();
        var service = new MailboxService(files, store);
        var sources = new[]
        {
            new MailboxSource("a", "/var/mail/a"),
            new MailboxSource("b", "/var/mail/b"),
            new MailboxSource("c", "/var/mail/c"),
        };
        var scan = service.Scan(sources);
        Assert.True(scan.TryGetValue(out var snapshot));
        var candidates = snapshot.Messages
            .Select(static message => new MailboxMessageCandidate(message.SourcePath, message.Id))
            .ToArray();
        files.ResetCounts();

        var result = service.FindBodyMatches("needle", candidates);

        Assert.True(result.TryGetValue(out var matches));
        Assert.Single(matches);
        Assert.Equal(5, files.ReadCalls);
        Assert.Equal(5, files.SliceCalls);
        Assert.Equal(3, files.ReadPaths.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            ["/var/mail/a", "/var/mail/b", "/var/mail/c"],
            files.ReadPaths.Distinct(StringComparer.Ordinal).OrderBy(static path => path, StringComparer.Ordinal));
    }


    [Fact]
    public void A_changed_source_falls_back_to_a_full_read_on_the_stale_index()
    {
        var files = new FakeMailboxFileSystem();
        files.SetFile("/var/mail/test", string.Concat(
            Samples.Message("root@example.test", "first", "one"),
            "\n",
            Samples.Message("root@example.test", "second", "two")));
        var service = new MailboxService(files, new MemoryStateStore());
        var scan = service.Scan([new MailboxSource("System mail", "/var/mail/test")]);
        Assert.True(scan.TryGetValue(out var snapshot));
        var second = Assert.Single(snapshot.Messages, static message => message.Subject == "second");
        var shifted = string.Concat(
            Samples.Message("root@example.test", "prepended", "zero"),
            "\n",
            Samples.Message("root@example.test", "first", "one"),
            "\n",
            Samples.Message("root@example.test", "second", "two"));
        files.SetFile("/var/mail/test", shifted);
        files.ResetCounts();

        var result = service.ReadMessage("/var/mail/test", second.Id);

        Assert.True(result.TryGetValue(out var content));
        Assert.Equal("second", content.Subject);
        Assert.Equal(1, files.SliceCalls);
        Assert.Equal(2, files.ReadCalls);
    }

    [Fact]
    public async Task A_superseded_search_never_publishes_its_results()
    {
        var files = new FakeMailboxFileSystem();
        var body = string.Concat(new string('x', 200), " needle");
        files.SetFile("/var/mail/test", Samples.Message("root@example.test", "first", body));
        var service = new MailboxService(files, new MemoryStateStore());
        var view = new FakeMailboxView();
        var presenter = new MailboxPresenter(
            view,
            service,
            "/home/test",
            "test",
            searchDebounce: TimeSpan.FromMilliseconds(20));
        await presenter.InitializeAsync();
        files.ResetCounts();

        presenter.SearchChanged("needle");
        presenter.SearchChanged("missing");
        await WaitUntilAsync(() => files.ReadCalls >= 1);
        await Task.Delay(50);

        Assert.Empty(view.LastSnapshot!.Messages);
        Assert.Equal(1, files.ReadCalls);
        await presenter.DisposeAsync();
    }

    [Fact]
    public void Reading_the_last_message_uses_one_slice()
    {
        var files = new FakeMailboxFileSystem();
        var text = string.Join(
            "\n",
            Enumerable.Range(0, 40).Select(index =>
                Samples.Message("root@example.test", string.Concat("subject-", index), string.Concat("body-", index))));
        files.SetFile("/var/mail/test", text);
        var service = new MailboxService(files, new MemoryStateStore());
        var scan = service.Scan([new MailboxSource("System mail", "/var/mail/test")]);
        Assert.True(scan.TryGetValue(out var snapshot));
        var last = snapshot.Messages.OrderBy(static message => message.Index).Last();
        files.ResetCounts();

        var result = service.ReadMessage("/var/mail/test", last.Id);

        Assert.True(result.TryGetValue(out var content));
        Assert.Equal("subject-39", content.Subject);
        Assert.Equal(1, files.SliceCalls);
        Assert.Equal(1, files.ReadCalls);
        Assert.Equal(["/var/mail/test"], files.ReadPaths);
    }

    [Fact]
    public async Task Search_is_debounced_and_superseded_searches_are_ignored()
    {
        var files = new FakeMailboxFileSystem();
        var body = string.Concat(new string('x', 200), " needle");
        files.SetFile("/var/mail/test", Samples.Message("root@example.test", "first", body));
        var store = new MemoryStateStore();
        var service = new MailboxService(files, store);
        var view = new FakeMailboxView();
        var presenter = new MailboxPresenter(
            view,
            service,
            "/home/test",
            "test",
            searchDebounce: TimeSpan.FromMilliseconds(20));
        await presenter.InitializeAsync();
        files.ResetCounts();

        presenter.SearchChanged("n");
        presenter.SearchChanged("ne");
        presenter.SearchChanged("nee");
        await WaitUntilAsync(() => view.LastSnapshot?.Messages.Count == 1);

        Assert.Single(view.LastSnapshot!.Messages);
        Assert.Equal(1, files.ReadCalls);

        presenter.SearchChanged("z");
        await WaitUntilAsync(() => view.LastSnapshot?.Messages.Count == 0);
        Assert.Empty(view.LastSnapshot!.Messages);
        await presenter.DisposeAsync();
    }

    [Fact]
    public async Task Unchanged_poll_does_not_restart_search_or_save_state()
    {
        var files = new FakeMailboxFileSystem();
        var body = string.Concat(new string('x', 200), " needle");
        files.SetFile("/var/mail/test", Samples.Message("root@example.test", "first", body));
        var store = new MemoryStateStore();
        var service = new MailboxService(files, store);
        var view = new FakeMailboxView();
        var presenter = new MailboxPresenter(
            view,
            service,
            "/home/test",
            "test",
            searchDebounce: TimeSpan.FromMilliseconds(20));
        await presenter.InitializeAsync();
        presenter.SearchChanged("needle");
        await WaitUntilAsync(() => view.LastSnapshot?.Messages.Count == 1);
        Assert.Single(view.LastSnapshot!.Messages);
        var saves = store.Saves;
        var snapshots = view.Snapshots.Count;
        files.ResetCounts();

        await presenter.PollAsync();
        await presenter.PollAsync();
        await Task.Delay(50);

        Assert.Equal(0, files.ReadCalls);
        Assert.Equal(saves, store.Saves);
        Assert.Equal(snapshots, view.Snapshots.Count);
        await presenter.DisposeAsync();
    }

    [Fact]
    public void Unchanged_scan_skips_reads_and_state_saves()
    {
        var files = new FakeMailboxFileSystem();
        files.SetFile("/var/mail/test", Samples.Message("root@example.test", "first", "body"));
        var store = new MemoryStateStore();
        var service = new MailboxService(files, store);
        var sources = new[] { new MailboxSource("System mail", "/var/mail/test") };
        Assert.True(service.Scan(sources).IsSuccess);
        var saves = store.Saves;
        files.ResetCounts();

        Assert.True(service.Scan(sources).IsSuccess);
        Assert.Equal(0, files.ReadCalls);
        Assert.Equal(saves, store.Saves);

        files.SetFile(
            "/var/mail/test",
            string.Concat(
                Samples.Message("root@example.test", "first", "body"),
                "\n",
                Samples.Message("root@example.test", "second", "more")));
        var changed = service.Scan(sources);
        Assert.True(changed.TryGetValue(out var scan));
        Assert.Equal(1, files.ReadCalls);
        Assert.Single(scan.NewMessages);
        Assert.Equal("second", scan.NewMessages[0].Subject);
        Assert.Equal(saves + 1, store.Saves);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.True(condition());
    }
}
