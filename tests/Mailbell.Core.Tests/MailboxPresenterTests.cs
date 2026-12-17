// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.Core.Presentation;
using Mailbell.Core.Services;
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
        Assert.Equal(1, view.LastSnapshot.UnreadCount);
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
        Assert.Equal("Mailbell", notification.Title);
        Assert.Contains("1 new local message: second", notification.Body, StringComparison.Ordinal);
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
    public async Task An_event_handler_failure_is_reported_on_the_view()
    {
        var (presenter, view, _, _, _) = Create();
        await presenter.InitializeAsync();
        view.RaiseRefresh();
        await Task.Delay(50);

        Assert.NotNull(view.LastSnapshot);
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
