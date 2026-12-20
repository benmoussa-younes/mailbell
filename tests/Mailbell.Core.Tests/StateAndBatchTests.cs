// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Mailbell.Core.Model;
using Mailbell.Core.Presentation;
using Mailbell.Core.Services;
using Mailbell.Core.State;
using Mailbell.Core.Tests.Fakes;

namespace Mailbell.Core.Tests;

public sealed class StateAndBatchTests
{
    [Fact]
    public void Undated_messages_keep_the_newest_truncated_entries()
    {
        var files = new FakeMailboxFileSystem();
        var builder = new System.Text.StringBuilder();
        for (var index = 0; index <= MailboxService.MaxMessages; index++)
        {
            builder.Append("From a@b Mon Jan  1 00:00:00 2026\nSubject: s")
                .Append(index)
                .Append("\n\nbody ")
                .Append(index)
                .Append("\n\n");
        }

        files.SetFile("/var/mail/test", builder.ToString());
        var service = new MailboxService(files, new MemoryStateStore());

        var result = service.Scan([new MailboxSource("System mail", "/var/mail/test")]);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Equal(MailboxService.MaxMessages, scan.Messages.Count);
        Assert.Contains(scan.Messages, static message => message.Subject == "s5000");
        Assert.DoesNotContain(scan.Messages, static message => message.Subject == "s0");
    }

    [Fact]
    public void Read_and_hidden_state_survives_truncation_until_the_message_disappears()
    {
        var files = new FakeMailboxFileSystem();
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var initial = BuildDated(5000, 0, start);
        files.SetFile("/var/mail/test", initial);
        var store = new MemoryStateStore();
        var service = new MailboxService(files, store);
        var sources = new[] { new MailboxSource("System mail", "/var/mail/test") };
        var first = service.Scan(sources);
        Assert.True(first.TryGetValue(out var firstScan));
        var oldest = firstScan.Messages.OrderBy(static message => message.Index).First();
        Assert.True(service.MarkRead(oldest.Id, true).IsSuccess);
        Assert.True(service.Delete(oldest.Id).IsSuccess);

        files.SetFile("/var/mail/test", BuildDated(5001, 0, start));
        var second = service.Scan(sources);
        Assert.True(second.TryGetValue(out var secondScan));
        Assert.Equal(MailboxService.MaxMessages, secondScan.Messages.Count);
        Assert.DoesNotContain(secondScan.Messages, message => message.Id == oldest.Id);
        var state = store.Load();
        Assert.True(state.TryGetValue(out var saved));
        Assert.Contains(oldest.Id, saved.ReadIds);
        Assert.Contains(oldest.Id, saved.DeletedIds);

        files.SetFile("/var/mail/test", BuildDated(4999, 2, start));
        Assert.True(service.Scan(sources).TryGetValue(out _));
        Assert.True(store.Load().TryGetValue(out var after));
        Assert.DoesNotContain(oldest.Id, after.ReadIds);
        Assert.DoesNotContain(oldest.Id, after.DeletedIds);
    }


    [Fact]
    public void State_trim_does_not_drop_read_ids_when_a_source_is_unreadable()
    {
        var files = new FakeMailboxFileSystem();
        files.SetFile("/var/mail/test", Samples.Message("root@example.test", "new", "body"));
        files.Unreadable.Add("/var/mail/other");
        var readIds = Enumerable.Range(0, MailState.MaxTotalEntries)
            .Select(index => index.ToString("D32", CultureInfo.InvariantCulture))
            .ToList();
        var store = new MemoryStateStore();
        store.SetState(new MailState
        {
            Initialized = true,
            KnownIds = [],
            ReadIds = readIds,
            DeletedIds = [],
        });
        var service = new MailboxService(files, store);

        var result = service.Scan(
        [
            new MailboxSource("System mail", "/var/mail/test"),
            new MailboxSource("Other", "/var/mail/other"),
        ]);

        Assert.True(result.IsSuccess);
        var saved = store.Load();
        Assert.True(saved.TryGetValue(out var state));
        Assert.Equal(readIds.Count, state.ReadIds.Count);
    }

    [Fact]
    public async Task Batch_delete_and_undo_save_state_and_publish_once()
    {
        var files = new FakeMailboxFileSystem();
        files.SetFile("/var/mail/test", string.Join(
            "\n",
            Enumerable.Range(0, 4).Select(index =>
                Samples.Message("root@example.test", string.Concat("s", index), string.Concat("body", index)))));
        var store = new MemoryStateStore();
        var service = new MailboxService(files, store);
        var view = new FakeMailboxView();
        var presenter = new MailboxPresenter(view, service, "/home/test", "test");
        await presenter.InitializeAsync();
        var ids = view.LastSnapshot!.Messages.Take(3).Select(static message => message.Id).ToArray();
        var saves = store.Saves;
        var snapshots = view.Snapshots.Count;

        await presenter.DeleteManyAsync(ids);

        Assert.Equal(saves + 1, store.Saves);
        Assert.Equal(snapshots + 1, view.Snapshots.Count);
        Assert.Single(view.LastSnapshot!.Messages);

        await presenter.UndoAsync();

        Assert.Equal(saves + 2, store.Saves);
        Assert.Equal(snapshots + 2, view.Snapshots.Count);
        Assert.Equal(4, view.LastSnapshot!.Messages.Count);
        await presenter.DisposeAsync();
    }

    [Fact]
    public void Mutations_fail_when_the_state_cannot_be_loaded()
    {
        var files = new FakeMailboxFileSystem();
        files.SetFile("/var/mail/test", Samples.Message("root@example.test", "one", "body"));
        var store = new MemoryStateStore { FailLoad = true };
        var service = new MailboxService(files, store);

        var marked = service.MarkRead("abc", true);
        Assert.False(marked.IsSuccess);
        Assert.Equal(MailboxErrorCodes.StateUnreadable, marked.Error.Code);
        var deleted = service.Delete("abc");
        Assert.False(deleted.IsSuccess);
        Assert.Equal(MailboxErrorCodes.StateUnreadable, deleted.Error.Code);
        Assert.Equal(0, store.Saves);

        Assert.True(service.Scan([new MailboxSource("System mail", "/var/mail/test")]).IsSuccess);
        Assert.False(service.MarkRead("abc", true).IsSuccess);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public void Batch_mark_read_rolls_back_when_the_state_cannot_be_saved()
    {
        var files = new FakeMailboxFileSystem();
        files.SetFile("/var/mail/test", string.Concat(
            Samples.Message("root@example.test", "one", "body"),
            "\n",
            Samples.Message("root@example.test", "two", "body")));
        var store = new MemoryStateStore();
        var service = new MailboxService(files, store);
        var sources = new[] { new MailboxSource("System mail", "/var/mail/test") };
        var scan = service.Scan(sources);
        Assert.True(scan.TryGetValue(out var snapshot));
        var ids = snapshot.Messages.Select(static message => message.Id).ToArray();
        store.FailSave = true;

        var result = service.MarkReadMany(ids);

        Assert.False(result.IsSuccess);
        store.FailSave = false;
        var next = service.Scan(sources);
        Assert.True(next.TryGetValue(out var nextScan));
        Assert.All(nextScan.Messages, static message => Assert.False(message.IsRead));
    }


    [Fact]
    public async Task Batch_operations_of_1000_ids_save_and_publish_once()
    {
        var files = new FakeMailboxFileSystem();
        files.SetFile("/var/mail/test", string.Join(
            "\n",
            Enumerable.Range(0, 1_001).Select(index =>
                Samples.Message("root@example.test", string.Concat("s", index), string.Concat("body", index)))));
        var store = new MemoryStateStore();
        var service = new MailboxService(files, store);
        var view = new FakeMailboxView();
        var presenter = new MailboxPresenter(view, service, "/home/test", "test");
        await presenter.InitializeAsync();
        var ids = view.LastSnapshot!.Messages.Take(1_000).Select(static message => message.Id).ToArray();
        var saves = store.Saves;
        var snapshots = view.Snapshots.Count;

        await presenter.MarkReadManyAsync(ids);
        Assert.Equal(saves + 1, store.Saves);
        Assert.Equal(snapshots + 1, view.Snapshots.Count);

        await presenter.MarkUnreadManyAsync(ids);
        Assert.Equal(saves + 2, store.Saves);
        Assert.Equal(snapshots + 2, view.Snapshots.Count);

        await presenter.DeleteManyAsync(ids);
        Assert.Equal(saves + 3, store.Saves);
        Assert.Equal(snapshots + 3, view.Snapshots.Count);

        await presenter.UndoAsync();
        Assert.Equal(saves + 4, store.Saves);
        Assert.Equal(snapshots + 4, view.Snapshots.Count);
        Assert.Equal(1_001, view.LastSnapshot!.Messages.Count);
        await presenter.DisposeAsync();
    }

    [Fact]
    public async Task A_muted_source_does_not_silence_another_source()
    {
        var files = new FakeMailboxFileSystem();
        var mutedFirst = Samples.Message("root@example.test", "muted one", "body");
        var otherFirst = Samples.Message("ops@example.test", "other one", "body");
        files.SetFile("/var/mail/muted", mutedFirst);
        files.AddFile("/home/test/Mail", "other", otherFirst);
        var preferences = new MailPreferences { MutedSources = ["/var/mail/muted"] };
        var service = new MailboxService(files, new MemoryStateStore());
        var view = new FakeMailboxView();
        var notifier = new FakeNotifier();
        var presenter = new MailboxPresenter(
            view,
            service,
            "/home/test",
            "test",
            notifier: notifier,
            preferences: preferences);
        await presenter.InitializeAsync();

        files.SetFile("/var/mail/muted", string.Concat(mutedFirst, "\n", Samples.Message("root@example.test", "muted two", "body")));
        var otherPath = "/home/test/Mail/other";
        files.SetFile(otherPath, string.Concat(otherFirst, "\n", Samples.Message("ops@example.test", "other two", "body")));
        await presenter.RefreshAsync();

        var notification = Assert.Single(notifier.Notifications);
        Assert.Contains("other two", notification.Body, StringComparison.Ordinal);
        await presenter.DisposeAsync();
    }

    [Fact]
    public async Task The_selected_source_survives_a_refresh()
    {
        var files = new FakeMailboxFileSystem();
        files.SetFile("/var/mail/test", Samples.Message("root@example.test", "first", "body"));
        files.AddFile("/home/test/Mail", "ops", Samples.Message("ops@example.test", "second", "body"));
        var service = new MailboxService(files, new MemoryStateStore());
        var view = new FakeMailboxView();
        var presenter = new MailboxPresenter(view, service, "/home/test", "test");
        await presenter.InitializeAsync();
        const string secondPath = "/home/test/Mail/ops";
        await presenter.SelectSourceAsync(secondPath);

        files.SetFile("/var/mail/test", Samples.Message("root@example.test", "changed", "body"));
        await presenter.RefreshAsync();

        Assert.Equal(secondPath, view.LastSnapshot!.SelectedSourcePath);
        Assert.Equal("second", Assert.Single(view.LastSnapshot.Messages).Subject);
        await presenter.DisposeAsync();
    }

    [Fact]
    public async Task Source_filter_scopes_counts_and_mark_all_read()
    {
        var files = new FakeMailboxFileSystem();
        files.SetFile("/var/mail/test", Samples.Message("root@example.test", "first", "body"));
        files.AddFile("/home/test/Mail", "ops", Samples.Message("ops@example.test", "second", "body"));
        var service = new MailboxService(files, new MemoryStateStore());
        var view = new FakeMailboxView();
        var presenter = new MailboxPresenter(view, service, "/home/test", "test");
        await presenter.InitializeAsync();
        const string secondPath = "/home/test/Mail/ops";

        await presenter.SelectSourceAsync(secondPath);

        Assert.Equal(1, view.LastSnapshot!.TotalCount);
        Assert.Equal(1, view.LastSnapshot.UnreadCount);
        await presenter.MarkAllReadAsync();
        Assert.Equal(0, view.LastSnapshot!.UnreadCount);
        Assert.Equal(1, view.LastSnapshot.TotalCount);

        await presenter.SelectSourceAsync(null);
        Assert.Equal(2, view.LastSnapshot!.TotalCount);
        Assert.Equal(1, view.LastSnapshot.UnreadCount);
        await presenter.DisposeAsync();
    }

    [Fact]
    public async Task Notification_body_sanitizes_the_source_name()
    {
        var files = new FakeMailboxFileSystem();
        const string directory = "/home/test/Mail";
        const string name = "bad\nname";
        const string path = "/home/test/Mail/bad\nname";
        var first = Samples.Message("root@example.test", "first", "body");
        files.AddFile(directory, name, first);
        var service = new MailboxService(files, new MemoryStateStore());
        var view = new FakeMailboxView();
        var notifier = new FakeNotifier();
        var presenter = new MailboxPresenter(view, service, "/home/test", "test", notifier: notifier);
        await presenter.InitializeAsync();
        await presenter.SelectSourceAsync(path);
        files.SetFile(
            path,
            string.Concat(
                first,
                "\n",
                Samples.Message(
                    "root@example.test",
                    string.Concat("second\n", new string('S', 400)),
                    "body")));

        await presenter.RefreshAsync();

        var notification = Assert.Single(notifier.Notifications);
        Assert.DoesNotContain("\n", notification.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", notification.Body, StringComparison.Ordinal);
        Assert.True(notification.Body.Length < 300);
        await presenter.DisposeAsync();
    }

    [Fact]
    public async Task A_muted_source_does_not_notify()
    {
        var files = new FakeMailboxFileSystem();
        var first = Samples.Message("root@example.test", "first", "body");
        files.SetFile("/var/mail/test", first);
        var preferences = new MailPreferences { MutedSources = ["/var/mail/test"] };
        var service = new MailboxService(files, new MemoryStateStore());
        var view = new FakeMailboxView();
        var notifier = new FakeNotifier();
        var presenter = new MailboxPresenter(
            view,
            service,
            "/home/test",
            "test",
            notifier: notifier,
            preferences: preferences);
        await presenter.InitializeAsync();

        files.SetFile("/var/mail/test", string.Concat(first, "\n", Samples.Message("root@example.test", "second", "body")));
        await presenter.RefreshAsync();
        Assert.Empty(notifier.Notifications);

        preferences.MutedSources.Clear();
        files.SetFile(
            "/var/mail/test",
            string.Concat(
                first,
                "\n",
                Samples.Message("root@example.test", "second", "body"),
                "\n",
                Samples.Message("root@example.test", "third", "body")));
        await presenter.RefreshAsync();
        Assert.Single(notifier.Notifications);
        await presenter.DisposeAsync();
    }

    private static string BuildDated(int count, int startIndex, DateTimeOffset start)
    {
        var builder = new System.Text.StringBuilder();
        for (var index = startIndex; index < startIndex + count; index++)
        {
            var date = start.AddSeconds(index).ToString("ddd, dd MMM yyyy HH:mm:ss", CultureInfo.InvariantCulture);
            builder.Append("From a@b Mon Jan  1 00:00:00 2026\n")
                .Append("From: a@b\nSubject: s")
                .Append(index)
                .Append("\nDate: ")
                .Append(date)
                .Append(" +0000\n\nbody ")
                .Append(index)
                .Append("\n\n");
        }

        return builder.ToString();
    }
}
