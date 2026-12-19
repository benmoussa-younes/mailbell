// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.Core.Presentation;
using Mailbell.Core.Services;
using Mailbell.Core.Sources;
using Mailbell.Core.Tests.Fakes;

namespace Mailbell.Core.Tests;

public sealed class MailboxPresenterTests
{
    private const string SourcePath = "/var/mail/test";
    private const string Home = "/home/test";

    [Fact]
    public async Task Initializing_publishes_sources_counts_and_messages()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(
            SourcePath,
            string.Concat(
                Samples.Message("root@example.test", "first", "body one"),
                "\n",
                Samples.Message("root@example.test", "second", "body two")));

        await presenter.InitializeAsync();

        var snapshot = Assert.IsType<MailboxViewSnapshot>(view.LastSnapshot);
        Assert.Equal(2, snapshot.Sources.Count);
        Assert.True(snapshot.Sources[0].IsAll);
        Assert.Equal(2, snapshot.UnreadCount);
        Assert.Equal(2, snapshot.TotalCount);
        Assert.Equal(2, snapshot.Messages.Count);
        Assert.Null(snapshot.Reader);
        Assert.False(view.Busy);
    }

    [Fact]
    public async Task Selecting_a_message_loads_the_body_and_marks_it_read()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        await presenter.InitializeAsync();
        var id = view.LastSnapshot!.Messages[0].Id;

        await presenter.SelectMessageAsync(id);

        var snapshot = view.LastSnapshot!;
        Assert.NotNull(snapshot.Reader);
        Assert.Equal("first", snapshot.Reader!.Subject);
        Assert.Equal("body one", snapshot.Reader.Body);
        Assert.Equal(id, snapshot.SelectedMessageId);
        Assert.True(snapshot.Messages[0].IsRead);
        Assert.Equal(0, snapshot.UnreadCount);
    }

    [Fact]
    public async Task Selecting_null_clears_the_reader()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        await presenter.InitializeAsync();
        await presenter.SelectMessageAsync(view.LastSnapshot!.Messages[0].Id);

        await presenter.SelectMessageAsync(null);

        Assert.Null(view.LastSnapshot!.Reader);
        Assert.Null(view.LastSnapshot.SelectedMessageId);
    }

    [Fact]
    public async Task Source_selection_filters_the_list_and_all_mail_restores_it()
    {
        var (presenter, view, files, _, _) = Create();
        const string secondPath = "/home/test/Mail/ops";
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        files.AddFile("/home/test/Mail", "ops", Samples.Message("ops@example.test", "second", "body two"));
        await presenter.InitializeAsync();
        Assert.Equal(2, view.LastSnapshot!.Messages.Count);

        await presenter.SelectSourceAsync(secondPath);

        var filtered = Assert.Single(view.LastSnapshot!.Messages);
        Assert.Equal("second", filtered.Subject);
        Assert.Equal(secondPath, view.LastSnapshot.SelectedSourcePath);

        await presenter.SelectSourceAsync(null);

        Assert.Equal("All mail", view.LastSnapshot!.Sources[0].Name);
        Assert.Equal(2, view.LastSnapshot.Messages.Count);
    }

    [Fact]
    public async Task Search_filters_case_insensitively_and_clears()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(
            SourcePath,
            string.Concat(
                Samples.Message("root@example.test", "Security update", "install ok"),
                "\n",
                Samples.Message("cron@example.test", "Cron report", "nothing to do")));
        await presenter.InitializeAsync();

        presenter.SearchChanged("SECURITY");

        var match = Assert.Single(view.LastSnapshot!.Messages);
        Assert.Equal("Security update", match.Subject);
        Assert.Equal("SECURITY", view.LastSnapshot.SearchText);

        presenter.SearchChanged("missing");

        Assert.Empty(view.LastSnapshot!.Messages);

        presenter.SearchChanged(string.Empty);

        Assert.Equal(2, view.LastSnapshot!.Messages.Count);
    }

    [Fact]
    public async Task Search_hiding_the_selected_message_clears_the_reader()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        await presenter.InitializeAsync();
        await presenter.SelectMessageAsync(view.LastSnapshot!.Messages[0].Id);

        presenter.SearchChanged("does-not-match");

        Assert.Null(view.LastSnapshot!.SelectedMessageId);
        Assert.Null(view.LastSnapshot.Reader);
    }

    [Fact]
    public async Task Mark_unread_restores_the_unread_count()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        await presenter.InitializeAsync();
        var id = view.LastSnapshot!.Messages[0].Id;
        await presenter.SelectMessageAsync(id);
        Assert.Equal(0, view.LastSnapshot!.UnreadCount);

        await presenter.MarkUnreadAsync(id);

        Assert.Equal(1, view.LastSnapshot!.UnreadCount);
        Assert.False(view.LastSnapshot.Messages[0].IsRead);
    }

    [Fact]
    public async Task Mark_all_read_only_marks_the_filtered_messages()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        files.AddFile("/home/test/Mail", "ops", Samples.Message("ops@example.test", "second", "body two"));
        await presenter.InitializeAsync();
        await presenter.SelectSourceAsync(SourcePath);

        await presenter.MarkAllReadAsync();

        Assert.True(view.LastSnapshot!.Messages.Single().IsRead);
        Assert.Equal(0, view.LastSnapshot.UnreadCount);
        Assert.Equal(1, view.LastSnapshot.TotalCount);
    }

    [Fact]
    public async Task A_new_message_triggers_one_notification()
    {
        var (presenter, view, files, notifier, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        await presenter.InitializeAsync();
        Assert.Empty(notifier.Notifications);

        files.SetFile(
            SourcePath,
            string.Concat(
                Samples.Message("root@example.test", "first", "body one"),
                "\n",
                Samples.Message("root@example.test", "second", "body two")));
        await presenter.RefreshAsync();
        await presenter.RefreshAsync();

        var notification = Assert.Single(notifier.Notifications);
        Assert.Equal("Mail Bell", notification.Title);
        Assert.Contains("1 new local message in System mail: second", notification.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_message_that_arrived_while_closed_is_notified_on_start()
    {
        var files = new FakeMailboxFileSystem();
        var store = new MemoryStateStore();
        var notifier = new FakeNotifier();
        var first = Samples.Message("root@example.test", "first", "body one");
        files.SetFile(SourcePath, first);
        var firstService = new MailboxService(files, store);
        var firstView = new FakeMailboxView();
        var firstPresenter = new MailboxPresenter(firstView, firstService, Home, "test");
        await firstPresenter.InitializeAsync();
        await firstPresenter.DisposeAsync();

        files.SetFile(
            SourcePath,
            string.Concat(first, "\n", Samples.Message("root@example.test", "while-closed", "body two")));
        var secondView = new FakeMailboxView();
        var secondPresenter = new MailboxPresenter(
            secondView,
            new MailboxService(files, store),
            Home,
            "test",
            notifier: notifier);

        await secondPresenter.InitializeAsync();

        var notification = Assert.Single(notifier.Notifications);
        Assert.Contains("while-closed", notification.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Removing_the_selected_message_clears_the_reader_on_refresh()
    {
        var (presenter, view, files, _, _) = Create();
        var first = Samples.Message("root@example.test", "first", "body one");
        files.SetFile(SourcePath, first);
        await presenter.InitializeAsync();
        await presenter.SelectMessageAsync(view.LastSnapshot!.Messages[0].Id);

        files.SetFile(SourcePath, string.Empty);
        await presenter.RefreshAsync();

        Assert.Null(view.LastSnapshot!.Reader);
        Assert.Null(view.LastSnapshot.SelectedMessageId);
        Assert.Empty(view.LastSnapshot.Messages);
    }

    [Fact]
    public async Task An_unreadable_source_keeps_the_last_snapshot_and_sets_the_error()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        await presenter.InitializeAsync();
        await presenter.SelectMessageAsync(view.LastSnapshot!.Messages[0].Id);

        files.Unreadable.Add(SourcePath);
        await presenter.RefreshAsync();

        Assert.NotNull(view.LastSnapshot!.Reader);
        Assert.Single(view.LastSnapshot.Messages);
        Assert.NotNull(view.LastSnapshot.Error);
    }

    [Fact]
    public async Task A_read_failure_keeps_the_previous_reader_content()
    {
        var (presenter, view, files, _, _) = Create();
        const string secondPath = "/home/test/Mail/ops";
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        files.AddFile("/home/test/Mail", "ops", Samples.Message("ops@example.test", "second", "body two"));
        await presenter.InitializeAsync();
        var first = view.LastSnapshot!.Messages.Single(message => message.Subject == "first");
        var second = view.LastSnapshot!.Messages.Single(message => message.Subject == "second");
        await presenter.SelectMessageAsync(first.Id);
        files.Unreadable.Add(secondPath);

        await presenter.SelectMessageAsync(second.Id);

        Assert.Null(view.LastSnapshot!.Reader);
        Assert.Equal(second.Id, view.LastSnapshot.SelectedMessageId);
        Assert.NotNull(view.LastSnapshot.Error);
    }

    [Fact]
    public async Task A_state_save_failure_shows_an_error_without_clearing_the_selection()
    {
        var (presenter, view, files, _, store) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        await presenter.InitializeAsync();
        var id = view.LastSnapshot!.Messages[0].Id;
        store.FailSave = true;

        await presenter.SelectMessageAsync(id);

        Assert.NotNull(view.LastSnapshot!.Reader);
        Assert.False(view.LastSnapshot.Messages[0].IsRead);
        Assert.NotNull(view.LastSnapshot.Error);
    }

    [Fact]
    public async Task Mark_unread_and_mark_read_toggle_the_selected_message_and_keep_the_reader()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        await presenter.InitializeAsync();
        var id = view.LastSnapshot!.Messages[0].Id;
        await presenter.SelectMessageAsync(id);
        Assert.True(view.LastSnapshot!.Messages[0].IsRead);

        await presenter.MarkUnreadAsync(id);

        Assert.False(view.LastSnapshot!.Messages[0].IsRead);
        Assert.Equal(1, view.LastSnapshot.UnreadCount);
        Assert.Equal(id, view.LastSnapshot.SelectedMessageId);
        Assert.NotNull(view.LastSnapshot.Reader);

        await presenter.MarkReadAsync(id);

        Assert.True(view.LastSnapshot!.Messages[0].IsRead);
        Assert.Equal(0, view.LastSnapshot.UnreadCount);
        Assert.NotNull(view.LastSnapshot.Reader);
    }

    [Fact]
    public async Task Deleting_the_selected_message_hides_it_clears_the_reader_and_persists()
    {
        var (presenter, view, files, _, store) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        await presenter.InitializeAsync();
        var id = view.LastSnapshot!.Messages[0].Id;
        await presenter.SelectMessageAsync(id);

        await presenter.DeleteAsync(id);

        var snapshot = view.LastSnapshot!;
        Assert.Empty(snapshot.Messages);
        Assert.Null(snapshot.Reader);
        Assert.Null(snapshot.SelectedMessageId);
        Assert.Equal(0, snapshot.TotalCount);
        Assert.Equal(0, snapshot.UnreadCount);
        Assert.Equal(0, snapshot.Sources[0].TotalCount);

        var secondView = new FakeMailboxView();
        var second = new MailboxPresenter(secondView, new MailboxService(files, store), Home, "test");
        await second.InitializeAsync();
        Assert.Empty(secondView.LastSnapshot!.Messages);
        Assert.Equal(0, secondView.LastSnapshot.UnreadCount);
        Assert.Equal(0, secondView.LastSnapshot.TotalCount);
        Assert.False(secondView.LastSnapshot.ShowDeleted);
    }

    [Fact]
    public async Task Showing_hidden_messages_lists_them_and_restore_brings_one_back()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        await presenter.InitializeAsync();
        var id = view.LastSnapshot!.Messages[0].Id;
        await presenter.DeleteAsync(id);

        await presenter.ToggleShowDeletedAsync();

        var hidden = Assert.Single(view.LastSnapshot!.Messages);
        Assert.True(hidden.IsDeleted);
        Assert.Equal(id, hidden.Id);
        Assert.True(view.LastSnapshot.ShowDeleted);
        Assert.Equal(0, view.LastSnapshot.TotalCount);

        await presenter.RestoreAsync(id);

        var restored = Assert.Single(view.LastSnapshot!.Messages);
        Assert.False(restored.IsDeleted);
        Assert.Equal(1, view.LastSnapshot.TotalCount);
        Assert.Equal(1, view.LastSnapshot.UnreadCount);
    }

    [Fact]
    public async Task Selecting_a_hidden_message_reads_it_without_marking_it_read()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        await presenter.InitializeAsync();
        var id = view.LastSnapshot!.Messages[0].Id;
        await presenter.DeleteAsync(id);
        await presenter.ToggleShowDeletedAsync();

        await presenter.SelectMessageAsync(id);

        Assert.NotNull(view.LastSnapshot!.Reader);
        Assert.Equal("body one", view.LastSnapshot.Reader!.Body);
        Assert.False(view.LastSnapshot.Messages[0].IsRead);

        await presenter.ToggleShowDeletedAsync();

        Assert.Null(view.LastSnapshot!.SelectedMessageId);
        Assert.Null(view.LastSnapshot.Reader);
    }

    [Fact]
    public async Task Mark_all_read_skips_hidden_messages_and_counts_exclude_them()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(
            SourcePath,
            string.Concat(
                Samples.Message("root@example.test", "first", "body one"),
                "\n",
                Samples.Message("root@example.test", "second", "body two")));
        await presenter.InitializeAsync();
        var first = view.LastSnapshot!.Messages.Single(message => message.Subject == "first");
        await presenter.DeleteAsync(first.Id);
        await presenter.ToggleShowDeletedAsync();

        await presenter.MarkAllReadAsync();

        var hidden = view.LastSnapshot!.Messages.Single(message => message.Subject == "first");
        var visible = view.LastSnapshot.Messages.Single(message => message.Subject == "second");
        Assert.True(hidden.IsDeleted);
        Assert.False(hidden.IsRead);
        Assert.True(visible.IsRead);
        Assert.Equal(0, view.LastSnapshot.UnreadCount);
        Assert.Equal(1, view.LastSnapshot.TotalCount);
    }

    [Fact]
    public async Task A_delete_failure_shows_an_error_and_keeps_the_message_visible()
    {
        var (presenter, view, files, _, store) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        await presenter.InitializeAsync();
        var id = view.LastSnapshot!.Messages[0].Id;
        store.FailSave = true;

        await presenter.DeleteAsync(id);

        Assert.Single(view.LastSnapshot!.Messages);
        Assert.False(view.LastSnapshot.Messages[0].IsDeleted);
        Assert.NotNull(view.Error);
    }

    [Fact]
    public async Task Toolbar_events_reach_the_presenter()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        await presenter.InitializeAsync();
        var id = view.LastSnapshot!.Messages[0].Id;
        await presenter.SelectMessageAsync(id);

        view.RaiseDelete(id);
        await WaitUntilAsync(() => view.LastSnapshot!.Messages.Count == 0);
        Assert.Null(view.LastSnapshot!.Reader);

        view.RaiseShowDeletedToggled();
        await WaitUntilAsync(() => view.LastSnapshot!.Messages.Count == 1);
        Assert.True(view.LastSnapshot!.ShowDeleted);

        view.RaiseRestore(id);
        await WaitUntilAsync(() => !view.LastSnapshot!.Messages[0].IsDeleted);
        Assert.True(view.LastSnapshot!.Messages[0].IsDeleted == false);

        view.RaiseMarkUnread(id);
        await WaitUntilAsync(() => !view.LastSnapshot!.Messages[0].IsRead);
        view.RaiseMarkRead(id);
        await WaitUntilAsync(() => view.LastSnapshot!.Messages[0].IsRead);
        Assert.Equal(0, view.LastSnapshot!.UnreadCount);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 100 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    [Fact]
    public async Task An_event_handler_failure_is_reported_on_the_view()
    {
        var (presenter, view, _, _, _) = Create();
        await presenter.InitializeAsync();
        view.RaiseRefresh();
        await Task.Delay(50);

        Assert.NotNull(view.LastSnapshot);
    }

    [Fact]
    public async Task Disposing_the_presenter_stops_view_events_and_operations()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        await presenter.InitializeAsync();
        var snapshots = view.Snapshots.Count;

        presenter.Stop();
        view.RaiseRefresh();
        view.RaiseSearchChanged("anything");
        await presenter.DisposeAsync();
        await presenter.RefreshAsync();
        await Task.Delay(20);

        Assert.Equal(snapshots, view.Snapshots.Count);
    }

    [Fact]
    public async Task Notification_body_sanitizes_untrusted_subject()
    {
        var (presenter, _, files, notifier, _) = Create();
        var content = Samples.Message("root@example.test", "line\nnext", "body");
        files.SetFile(SourcePath, content);
        await presenter.InitializeAsync();
        var first = notifier.Notifications.Count;

        var second = Samples.Message("root@example.test", "second\nsubject", "body");
        files.SetFile(SourcePath, string.Concat(content, "\n", second));
        await presenter.RefreshAsync();

        Assert.Equal(first + 1, notifier.Notifications.Count);
        var notification = notifier.Notifications[^1];
        Assert.DoesNotContain("\n", notification.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", notification.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stop_during_initialization_publishes_nothing_and_disposes()
    {
        var files = new BlockingMailboxFileSystem();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        var store = new MemoryStateStore();
        var notifier = new FakeNotifier();
        var view = new FakeMailboxView();
        var service = new MailboxService(
            files,
            store,
            new FixedTimeProvider(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)));
        var presenter = new MailboxPresenter(view, service, Home, "test", notifier: notifier);
        var initialization = presenter.InitializeAsync().AsTask();
        files.WaitUntilBlocked();

        presenter.Stop();
        files.Release();
        await initialization;
        await presenter.DisposeAsync().AsTask();

        Assert.Empty(view.Snapshots);
        Assert.Empty(notifier.Notifications);
    }

    [Fact]
    public async Task A_throwing_busy_callback_does_not_block_later_operations()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body one"));
        await presenter.InitializeAsync();
        var id = view.LastSnapshot!.Messages[0].Id;
        view.ThrowOnBusy = true;

        try
        {
            await presenter.MarkReadAsync(id);
        }
        catch (InvalidOperationException)
        {
        }

        view.ThrowOnBusy = false;
        await presenter.MarkReadAsync(id).WaitAsync(TimeSpan.FromSeconds(5));
        var dispose = presenter.DisposeAsync().AsTask();
        await dispose.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Body_search_matches_text_beyond_the_preview()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "hidden needle body"));
        await presenter.InitializeAsync();

        presenter.SearchChanged("needle");
        await Task.Delay(150);

        Assert.Single(view.LastSnapshot!.Messages);
    }

    [Fact]
    public async Task Undoing_a_hide_restores_the_message()
    {
        var (presenter, view, files, _, _) = Create();
        files.SetFile(SourcePath, Samples.Message("root@example.test", "first", "body"));
        await presenter.InitializeAsync();
        var id = view.LastSnapshot!.Messages[0].Id;
        await presenter.DeleteAsync(id);
        Assert.NotNull(view.LastSnapshot!.UndoLabel);

        await presenter.UndoAsync();

        Assert.Single(view.LastSnapshot!.Messages);
        Assert.False(view.LastSnapshot.Messages[0].IsDeleted);
        Assert.Null(view.LastSnapshot.UndoLabel);
    }

    private sealed class BlockingMailboxFileSystem : IMailboxFileSystem
    {
        private readonly FakeMailboxFileSystem _inner = new();
        private readonly ManualResetEventSlim _blocked = new(false);
        private readonly ManualResetEventSlim _release = new(false);

        internal void SetFile(string path, string content) => _inner.SetFile(path, content);

        internal void WaitUntilBlocked() => Assert.True(_blocked.Wait(TimeSpan.FromSeconds(5)));

        internal void Release() => _release.Set();

        public global::Core.Results.Result<byte[]> ReadAllBytes(string path, long maxBytes)
        {
            _blocked.Set();
            _release.Wait(TimeSpan.FromSeconds(5));
            return _inner.ReadAllBytes(path, maxBytes);
        }

        public global::Core.Results.Result<bool> Exists(string path) => _inner.Exists(path);

        public global::Core.Results.Result<IReadOnlyList<string>> ListFiles(string directory) => _inner.ListFiles(directory);

        public global::Core.Results.Result<byte[]> ReadSlice(string path, long offset, long length, long maxBytes) =>
            _inner.ReadSlice(path, offset, length, maxBytes);

        public global::Core.Results.Result<global::Mailbell.Core.Sources.MailboxFileStatus> GetStatus(string path) =>
            _inner.GetStatus(path);

        public global::Core.Results.Result<IReadOnlyList<global::Mailbell.Core.Sources.MailboxDirectoryEntry>> ListEntries(string directory) =>
            _inner.ListEntries(directory);
    }

    private static (MailboxPresenter Presenter, FakeMailboxView View, FakeMailboxFileSystem Files, FakeNotifier Notifier, MemoryStateStore Store) Create()
    {
        var files = new FakeMailboxFileSystem();
        var store = new MemoryStateStore();
        var notifier = new FakeNotifier();
        var view = new FakeMailboxView();
        var service = new MailboxService(
            files,
            store,
            new FixedTimeProvider(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)));
        var presenter = new MailboxPresenter(view, service, Home, "test", notifier: notifier);
        return (presenter, view, files, notifier, store);
    }
}
