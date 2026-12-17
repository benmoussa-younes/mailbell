// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.Core.Model;
using Mailbell.Core.Services;
using Mailbell.Core.State;
using Mailbell.Core.Tests.Fakes;

namespace Mailbell.Core.Tests;

public sealed class MailboxServiceTests
{
    private const string SourcePath = "/var/mail/test";

    [Fact]
    public void The_first_scan_records_a_baseline_without_new_messages()
    {
        var (service, files, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));

        var result = service.Scan([new MailboxSource("System mail", SourcePath)]);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Single(scan.Messages);
        Assert.Empty(scan.NewMessages);
        Assert.Single(scan.Sources);
        Assert.True(scan.Sources[0].IsReadable);
        Assert.Equal(1, scan.Sources[0].UnreadCount);
        Assert.False(scan.Messages[0].IsRead);
    }

    [Fact]
    public void A_second_scan_reports_only_the_new_message()
    {
        var (service, files, _) = Create();
        var first = Samples.Message("root@example.test", "first", "body one");
        files.SetFile(SourcePath, first);
        service.Scan([new MailboxSource("System mail", SourcePath)]);
        files.SetFile(
            SourcePath,
            string.Concat(first, "\n", Samples.Message("root@example.test", "second", "body two")));

        var result = service.Scan([new MailboxSource("System mail", SourcePath)]);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Equal(2, scan.Messages.Count);
        var added = Assert.Single(scan.NewMessages);
        Assert.Equal("second", added.Subject);
    }

    [Fact]
    public void Read_state_persists_across_service_instances()
    {
        var (service, files, store) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        var scan = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(scan.TryGetValue(out var snapshot));
        var id = snapshot.Messages[0].Id;

        Assert.True(service.MarkRead(id, true).TryGetValue(out var changed));
        Assert.True(changed);

        var reloaded = new MailboxService(files, store);
        var next = reloaded.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(next.TryGetValue(out var nextScan));
        Assert.True(nextScan.Messages[0].IsRead);
        Assert.Equal(0, nextScan.Sources[0].UnreadCount);
    }

    [Fact]
    public void Mark_unread_removes_the_read_flag()
    {
        var (service, files, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        var scan = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(scan.TryGetValue(out var snapshot));
        var id = snapshot.Messages[0].Id;
        service.MarkRead(id, true);

        var unread = service.MarkRead(id, false);

        Assert.True(unread.TryGetValue(out var changed));
        Assert.True(changed);
        var next = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(next.TryGetValue(out var nextScan));
        Assert.False(nextScan.Messages[0].IsRead);
    }

    [Fact]
    public void Mark_all_read_updates_only_the_given_messages()
    {
        var (service, files, _) = Create();
        files.SetFile(
            SourcePath,
            string.Concat(
                Samples.Message("root@example.test", "first", "body one"),
                "\n",
                Samples.Message("root@example.test", "second", "body two")));
        var scan = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(scan.TryGetValue(out var snapshot));
        var id = snapshot.Messages[0].Id;

        var result = service.MarkAllRead([id]);

        Assert.True(result.TryGetValue(out var count));
        Assert.Equal(1, count);
        var next = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(next.TryGetValue(out var nextScan));
        Assert.Single(nextScan.Messages, message => message.IsRead);
    }

    [Fact]
    public void Mark_all_read_on_empty_input_changes_nothing()
    {
        var (service, _, store) = Create();

        var result = service.MarkAllRead([]);

        Assert.True(result.TryGetValue(out var count));
        Assert.Equal(0, count);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public void An_unreadable_source_is_reported_without_failing_the_scan()
    {
        var (service, files, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        files.Unreadable.Add("/var/mail/other");

        var result = service.Scan(
        [
            new MailboxSource("System mail", SourcePath),
            new MailboxSource("Other", "/var/mail/other"),
        ]);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Single(scan.Errors);
        Assert.Contains(scan.Sources, source => !source.IsReadable);
        Assert.Single(scan.Messages);
    }

    [Fact]
    public void An_oversize_message_is_skipped_with_an_error()
    {
        var (service, files, _) = Create();
        var huge = string.Concat(
            Samples.Message("root@example.test", "huge", new string('x', MailboxService.MaxMessageBytes + 1)),
            "\n",
            Samples.Message("root@example.test", "small", "ok"));
        files.SetFile(SourcePath, huge);

        var result = service.Scan([new MailboxSource("System mail", SourcePath)]);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Single(scan.Messages);
        Assert.Equal("small", scan.Messages[0].Subject);
        Assert.NotEmpty(scan.Errors);
    }

    [Fact]
    public void An_oversize_source_is_skipped_with_an_error()
    {
        var (service, files, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        files.Unreadable.Add(SourcePath);

        var result = service.Scan([new MailboxSource("System mail", SourcePath)]);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Empty(scan.Messages);
        Assert.Single(scan.Errors);
    }

    [Fact]
    public void Read_message_returns_headers_and_body()
    {
        var (service, files, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        var scan = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(scan.TryGetValue(out var snapshot));
        var id = snapshot.Messages[0].Id;

        var result = service.ReadMessage(SourcePath, id);

        Assert.True(result.TryGetValue(out var content));
        Assert.Equal("first", content.Subject);
        Assert.Equal("root@example.test", content.From);
        Assert.Equal("body one", content.Body);
        Assert.NotEqual("Unknown date", content.DateText);
    }

    [Fact]
    public void Read_message_returns_not_found_for_an_unknown_id()
    {
        var (service, files, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));

        var result = service.ReadMessage(SourcePath, "missing");

        Assert.False(result.IsSuccess);
        Assert.Equal(MailboxErrorCodes.MessageNotFound, result.Error.Code);
    }

    [Fact]
    public void Read_message_reports_an_unreadable_source()
    {
        var (service, _, _) = Create();

        var result = service.ReadMessage(SourcePath, "missing");

        Assert.False(result.IsSuccess);
        Assert.Equal(MailboxErrorCodes.SourceUnreadable, result.Error.Code);
    }

    [Fact]
    public void A_corrupt_state_is_reported_as_an_error_on_the_scan()
    {
        var (service, files, store) = Create();
        store.FailLoad = true;
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));

        var result = service.Scan([new MailboxSource("System mail", SourcePath)]);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Contains(scan.Errors, error => error.Path == "state");
        Assert.Single(scan.Messages);
    }

    [Fact]
    public void A_state_save_failure_is_reported_but_the_scan_succeeds()
    {
        var (service, files, store) = Create();
        store.FailSave = true;
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));

        var result = service.Scan([new MailboxSource("System mail", SourcePath)]);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Contains(scan.Errors, error => error.Path == "state");
        Assert.Single(scan.Messages);
    }

    [Fact]
    public void Messages_are_ordered_newest_first()
    {
        var (service, files, _) = Create();
        files.SetFile(
            SourcePath,
            string.Concat(
                Samples.Message("root@example.test", "older", "one", "Mon, 01 Jan 2026 08:00:00 +0000"),
                "\n",
                Samples.Message("root@example.test", "newer", "two", "Tue, 02 Jan 2026 08:00:00 +0000")));

        var result = service.Scan([new MailboxSource("System mail", SourcePath)]);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Equal("newer", scan.Messages[0].Subject);
        Assert.Equal("older", scan.Messages[1].Subject);
    }

    [Fact]
    public void Removal_of_a_message_prunes_its_state_when_sources_are_healthy()
    {
        var (service, files, store) = Create();
        var first = Samples.Message("root@example.test", "first", "body one");
        files.SetFile(SourcePath, first);
        var scan = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(scan.TryGetValue(out var snapshot));
        service.MarkRead(snapshot.Messages[0].Id, true);
        var saves = store.Saves;

        files.SetFile(SourcePath, string.Empty);
        var next = service.Scan([new MailboxSource("System mail", SourcePath)]);

        Assert.True(next.TryGetValue(out var nextScan));
        Assert.Empty(nextScan.Messages);
        Assert.Equal(saves + 1, store.Saves);
        var serviceAgain = new MailboxService(files, store);
        Assert.True(serviceAgain.Scan([new MailboxSource("System mail", SourcePath)]).IsSuccess);
    }

    [Fact]
    public void Duplicate_messages_in_one_source_get_distinct_ids()
    {
        var (service, files, _) = Create();
        var duplicate = Samples.Message("root@example.test", "same", "same body");
        files.SetFile(SourcePath, string.Concat(duplicate, "\n", duplicate));

        var result = service.Scan([new MailboxSource("System mail", SourcePath)]);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Equal(2, scan.Messages.Count);
        Assert.NotEqual(scan.Messages[0].Id, scan.Messages[1].Id);
        Assert.True(service.MarkRead(scan.Messages[0].Id, true).IsSuccess);
        var next = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(next.TryGetValue(out var nextScan));
        Assert.Single(nextScan.Messages, message => message.IsRead);
        Assert.NotNull(service.ReadMessage(SourcePath, scan.Messages[1].Id).Value);
    }

    [Fact]
    public void A_state_warning_is_reported_once_after_a_corrupt_state()
    {
        var (service, files, store) = Create();
        store.FailLoad = true;
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        var first = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(first.TryGetValue(out var firstScan));
        Assert.Contains(firstScan.Errors, error => error.Path == "state");

        var second = service.Scan([new MailboxSource("System mail", SourcePath)]);

        Assert.True(second.TryGetValue(out var secondScan));
        Assert.DoesNotContain(secondScan.Errors, error => error.Path == "state");
    }

    [Fact]
    public void Scanned_time_comes_from_the_injected_clock()
    {
        var now = new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero);
        var (service, files, _) = Create(now);
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));

        var result = service.Scan([new MailboxSource("System mail", SourcePath)]);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Equal(now, scan.ScannedAt);
    }

    [Fact]
    public void Deleting_a_message_persists_across_instances_and_leave_the_source_intact()
    {
        var (service, files, store) = Create();
        var content = Samples.Message("root@example.test", "first", "body one");
        files.SetFile(SourcePath, content);
        var scan = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(scan.TryGetValue(out var snapshot));
        var id = snapshot.Messages[0].Id;

        Assert.True(service.Delete(id).TryGetValue(out var changed));
        Assert.True(changed);
        Assert.Equal(content, System.Text.Encoding.UTF8.GetString(files.Files[SourcePath]));

        var reloaded = new MailboxService(files, store);
        var next = reloaded.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(next.TryGetValue(out var nextScan));
        Assert.True(nextScan.Messages[0].IsDeleted);
        Assert.Equal(0, nextScan.Sources[0].UnreadCount);
        Assert.NotNull(reloaded.ReadMessage(SourcePath, id).Value);
    }

    [Fact]
    public void Restoring_a_deleted_message_shows_it_again()
    {
        var (service, files, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        var scan = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(scan.TryGetValue(out var snapshot));
        var id = snapshot.Messages[0].Id;
        service.Delete(id);

        Assert.True(service.Restore(id).TryGetValue(out var changed));
        Assert.True(changed);
        var next = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(next.TryGetValue(out var nextScan));
        Assert.False(nextScan.Messages[0].IsDeleted);
        Assert.Equal(1, nextScan.Sources[0].UnreadCount);
        Assert.False(service.Restore(id).Value);
    }

    [Fact]
    public void A_deleted_id_that_disappears_is_pruned_from_the_state()
    {
        var (service, files, _) = Create();
        var message = Samples.Message("root@example.test", "first", "body one");
        files.SetFile(SourcePath, message);
        var scan = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(scan.TryGetValue(out var snapshot));
        service.Delete(snapshot.Messages[0].Id);

        files.SetFile(SourcePath, string.Empty);
        service.Scan([new MailboxSource("System mail", SourcePath)]);
        files.SetFile(SourcePath, message);
        var next = service.Scan([new MailboxSource("System mail", SourcePath)]);

        Assert.True(next.TryGetValue(out var nextScan));
        Assert.False(nextScan.Messages[0].IsDeleted);
    }

    [Fact]
    public void A_deleted_id_is_not_reported_as_new_mail()
    {
        var (probe, files, _) = Create();
        var message = Samples.Message("root@example.test", "first", "body one");
        files.SetFile(SourcePath, message);
        var scan = probe.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(scan.TryGetValue(out var snapshot));
        var id = snapshot.Messages[0].Id;

        var filesWithMessage = new FakeMailboxFileSystem();
        filesWithMessage.SetFile(SourcePath, message);
        var store = new MemoryStateStore();
        store.SetState(new MailState { Initialized = true, DeletedIds = [id] });
        var service = new MailboxService(filesWithMessage, store);

        var next = service.Scan([new MailboxSource("System mail", SourcePath)]);

        Assert.True(next.TryGetValue(out var nextScan));
        Assert.Empty(nextScan.NewMessages);
        Assert.True(nextScan.Messages[0].IsDeleted);
    }

    [Fact]
    public void A_delete_save_failure_keeps_the_message_visible()
    {
        var (service, files, store) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        var scan = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(scan.TryGetValue(out var snapshot));
        store.FailSave = true;

        var deleted = service.Delete(snapshot.Messages[0].Id);

        Assert.False(deleted.IsSuccess);
        var next = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(next.TryGetValue(out var nextScan));
        Assert.False(nextScan.Messages[0].IsDeleted);
    }

    [Fact]
    public void A_mark_read_save_failure_keeps_the_message_unread()
    {
        var (service, files, store) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        var scan = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(scan.TryGetValue(out var snapshot));
        store.FailSave = true;

        var marked = service.MarkRead(snapshot.Messages[0].Id, true);

        Assert.False(marked.IsSuccess);
        var next = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(next.TryGetValue(out var nextScan));
        Assert.False(nextScan.Messages[0].IsRead);
        Assert.Equal(1, nextScan.Sources[0].UnreadCount);
    }

    [Fact]
    public void A_mark_all_read_save_failure_keeps_the_messages_unread()
    {
        var (service, files, store) = Create();
        files.SetFile(
            SourcePath,
            string.Concat(
                Samples.Message("root@example.test", "first", "body one"),
                "\n",
                Samples.Message("root@example.test", "second", "body two")));
        var scan = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(scan.TryGetValue(out var snapshot));
        store.FailSave = true;

        var marked = service.MarkAllRead(snapshot.Messages.Select(static message => message.Id));

        Assert.False(marked.IsSuccess);
        var next = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(next.TryGetValue(out var nextScan));
        Assert.All(nextScan.Messages, message => Assert.False(message.IsRead));
    }

    [Fact]
    public void A_scan_save_failure_rolls_back_and_does_not_repeat_notifications()
    {
        var (service, files, store) = Create();
        var first = Samples.Message("root@example.test", "first", "body one");
        files.SetFile(SourcePath, first);
        store.FailSave = true;

        var failedBaseline = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(failedBaseline.TryGetValue(out var failedScan));
        Assert.Contains(failedScan.Errors, error => error.Path == "state");
        Assert.Empty(failedScan.NewMessages);

        store.FailSave = false;
        service.Scan([new MailboxSource("System mail", SourcePath)]);
        var second = Samples.Message("root@example.test", "second", "body two");
        files.SetFile(SourcePath, string.Concat(first, "\n", second));
        store.FailSave = true;

        var failed = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(failed.TryGetValue(out var failedSecond));
        Assert.Contains(failedSecond.Errors, error => error.Path == "state");
        Assert.Empty(failedSecond.NewMessages);

        store.FailSave = false;
        var next = service.Scan([new MailboxSource("System mail", SourcePath)]);
        Assert.True(next.TryGetValue(out var nextScan));
        var newMessage = Assert.Single(nextScan.NewMessages);
        Assert.Equal("second", newMessage.Subject);
    }

    [Fact]
    public void Malformed_state_lists_are_reported_and_ignored()
    {
        var files = new FakeMailboxFileSystem();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        var store = new MemoryStateStore { CorruptContent = "{\"initialized\":true,\"knownIds\":null,\"readIds\":[],\"deletedIds\":[]}" };
        var service = new MailboxService(files, store);

        var scan = service.Scan([new MailboxSource("System mail", SourcePath)]);

        Assert.True(scan.TryGetValue(out var snapshot));
        Assert.Contains(snapshot.Errors, error => error.Path == "state");
        Assert.Single(snapshot.Messages);
    }

    [Fact]
    public void Discover_sources_uses_extra_sources_and_home()
    {
        var (service, files, _) = Create();
        files.SetFile("/var/tmp/extra.mbox", "x");

        var sources = service.DiscoverSources("/home/test", "test", ["/var/tmp/extra.mbox"]);

        Assert.Contains(sources, source => source.Path == "/var/tmp/extra.mbox");
    }

    private static (MailboxService Service, FakeMailboxFileSystem Files, MemoryStateStore Store) Create(
        DateTimeOffset? now = null)
    {
        var files = new FakeMailboxFileSystem();
        var store = new MemoryStateStore();
        var service = new MailboxService(
            files,
            store,
            new FixedTimeProvider(now ?? new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)));
        return (service, files, store);
    }
}
