// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Mailbell.App.Tests.Fakes;
using Mailbell.App.Views;
using Mailbell.Core.Presentation;
using Mailbell.Core.Services;

namespace Mailbell.App.Tests;

public sealed class HeadlessIntegrationTests
{
    [Fact]
    public async Task Selecting_sources_and_messages_through_the_view_works_end_to_end()
    {
        await HeadlessTestSession.RunAsync(async () =>
        {
            var files = new FakeMailboxFileSystem();
            files.SetFile("/home/test/mbox", Sample("root message", "root body"));
            files.AddFile("/home/test/Mail", "ops", Sample("ops message", "ops body"));
            var service = new MailboxService(files, new MemoryStateStore());
            var view = new MailbellView();
            var presenter = new MailboxPresenter(view, service, "/home/test", "test");

            await presenter.InitializeAsync();

            Assert.Equal(3, view.SourceRows.Count);
            Assert.Equal(2, view.MessageRows.Count);
            Assert.False(view.IsErrorVisible);

            view.SourceList.SelectedIndex = 2;
            await PumpUntilAsync(() => view.MessageRows.Count == 1);
            Assert.Equal("ops message", view.MessageRows[0].SubjectText);
            Assert.False(view.IsErrorVisible);

            view.MessageList.SelectedIndex = 0;
            await PumpUntilAsync(() => view.Reader.HasReader);
            Assert.Equal("ops body", view.Reader.BodyText);
            Assert.False(view.IsErrorVisible);

            view.SourceList.SelectedIndex = 0;
            await PumpUntilAsync(() => view.MessageRows.Count == 2);
            Assert.Equal(2, view.MessageRows.Count);
            Assert.False(view.IsErrorVisible);
            await presenter.DisposeAsync();
        });
    }

    [Fact]
    public async Task Rebuilding_the_sources_while_one_is_selected_does_not_throw()
    {
        await HeadlessTestSession.RunAsync(async () =>
        {
            var files = new FakeMailboxFileSystem();
            files.SetFile("/home/test/mbox", Sample("root message", "root body"));
            files.AddFile("/home/test/Mail", "ops", Sample("ops message", "ops body"));
            var service = new MailboxService(files, new MemoryStateStore());
            var view = new MailbellView();
            var presenter = new MailboxPresenter(view, service, "/home/test", "test");
            await presenter.InitializeAsync();
            view.SourceList.SelectedIndex = 1;
            await PumpUntilAsync(() => view.LastSnapshotSourcePath() == "/home/test/mbox");

            await presenter.RefreshAsync();
            await presenter.SelectSourceAsync("/home/test/Mail/ops");
            view.MessageList.SelectedIndex = 0;
            await PumpUntilAsync(() => view.Reader.HasReader);
            await presenter.RefreshAsync();

            Assert.False(view.IsErrorVisible);
            Assert.True(view.Reader.HasReader);
            await presenter.DisposeAsync();
        });
    }

    [Fact]
    public async Task A_search_and_mark_unread_round_trip_through_the_view()
    {
        await HeadlessTestSession.RunAsync(async () =>
        {
            var files = new FakeMailboxFileSystem();
            files.SetFile("/home/test/mbox", Sample("root message", "root body"));
            files.AddFile("/home/test/Mail", "ops", Sample("ops message", "ops body"));
            var service = new MailboxService(files, new MemoryStateStore());
            var view = new MailbellView();
            var presenter = new MailboxPresenter(view, service, "/home/test", "test");
            await presenter.InitializeAsync();
            view.MessageList.SelectedIndex = 0;
            await PumpUntilAsync(() => view.Reader.HasReader);
            var selectedId = view.CurrentSelectedMessageId;
            Assert.NotNull(selectedId);
            Assert.False(view.MessageRows[0].IsUnread);

            await presenter.MarkUnreadAsync(selectedId);
            Assert.True(view.MessageRows[0].IsUnread);

            view.SearchBox.Text = "ops";
            await PumpUntilAsync(() => view.MessageRows.Count == 1);
            Assert.Equal("ops message", view.MessageRows[0].SubjectText);
            await presenter.DisposeAsync();
        });
    }

    [Fact]
    public async Task The_glyph_toolbar_drives_read_unread_hide_show_and_restore_end_to_end()
    {
        await HeadlessTestSession.RunAsync(async () =>
        {
            var files = new FakeMailboxFileSystem();
            files.SetFile("/home/test/mbox", Sample("root message", "root body"));
            var service = new MailboxService(files, new MemoryStateStore());
            var view = new MailbellView();
            var presenter = new MailboxPresenter(view, service, "/home/test", "test");
            await presenter.InitializeAsync();
            var row = Assert.Single(view.MessageRows);
            Assert.True(row.IsUnread);

            view.MessageList.SelectedIndex = 0;
            await PumpUntilAsync(() => view.Reader.HasReader);
            Assert.False(view.MessageRows[0].IsUnread);
            Assert.True(view.MarkUnreadButton.IsEnabled);
            Assert.False(view.MarkReadButton.IsEnabled);

            Click(view.MarkUnreadButton);
            await PumpUntilAsync(() => view.MessageRows[0].IsUnread);
            Assert.True(view.MarkReadButton.IsEnabled);

            Click(view.MarkReadButton);
            await PumpUntilAsync(() => !view.MessageRows[0].IsUnread);

            Click(view.DeleteButton);
            await PumpUntilAsync(() => view.MessageRows.Count == 0);
            Assert.False(view.Reader.HasReader);
            Assert.Equal("0 unread \u00b7 0 total", view.UnreadText);

            Click(view.ShowDeletedButton);
            await PumpUntilAsync(() => view.MessageRows.Count == 1);
            Assert.True(view.MessageRows[0].IsDeleted);
            Assert.True(view.ShowDeletedButton.IsChecked);

            view.MessageList.SelectedIndex = 0;
            await PumpUntilAsync(() => view.Reader.HasReader);
            Assert.True(view.RestoreButton.IsEnabled);

            Click(view.RestoreButton);
            await PumpUntilAsync(() => !view.MessageRows[0].IsDeleted);
            Assert.Equal("0 unread \u00b7 1 total", view.UnreadText);

            Click(view.ShowDeletedButton);
            await PumpUntilAsync(() => view.ShowDeletedButton.IsChecked == false);
            Assert.Single(view.MessageRows);
            await presenter.DisposeAsync();
        });
    }

    [Fact]
    public async Task A_hidden_message_survives_a_new_presenter_on_the_same_state()
    {
        await HeadlessTestSession.RunAsync(async () =>
        {
            var files = new FakeMailboxFileSystem();
            files.SetFile("/home/test/mbox", Sample("root message", "root body"));
            var store = new MemoryStateStore();
            var firstView = new MailbellView();
            var first = new MailboxPresenter(firstView, new MailboxService(files, store), "/home/test", "test");
            await first.InitializeAsync();
            firstView.MessageList.SelectedIndex = 0;
            await PumpUntilAsync(() => firstView.Reader.HasReader);
            Click(firstView.DeleteButton);
            await PumpUntilAsync(() => firstView.MessageRows.Count == 0);
            await first.DisposeAsync();

            var secondView = new MailbellView();
            var second = new MailboxPresenter(secondView, new MailboxService(files, store), "/home/test", "test");
            await second.InitializeAsync();

            Assert.Empty(secondView.MessageRows);
            Assert.Equal("0 unread \u00b7 0 total", secondView.UnreadText);
            Click(secondView.ShowDeletedButton);
            await PumpUntilAsync(() => secondView.MessageRows.Count == 1);
            Assert.True(secondView.MessageRows[0].IsDeleted);
            await second.DisposeAsync();
        });
    }

    [Fact]
    public async Task Mark_all_read_from_the_toolbar_reads_only_the_visible_messages()
    {
        await HeadlessTestSession.RunAsync(async () =>
        {
            var files = new FakeMailboxFileSystem();
            files.SetFile(
                "/home/test/mbox",
                string.Concat(
                    Sample("first message", "one"),
                    "\n",
                    Sample("second message", "two")));
            var view = new MailbellView();
            var presenter = new MailboxPresenter(
                view,
                new MailboxService(files, new MemoryStateStore()),
                "/home/test",
                "test");
            await presenter.InitializeAsync();
            view.MessageList.SelectedIndex = 0;
            await PumpUntilAsync(() => view.Reader.HasReader);
            Click(view.DeleteButton);
            await PumpUntilAsync(() => view.MessageRows.Count == 1);

            Click(view.MarkAllButton);
            await PumpUntilAsync(() => view.UnreadText.StartsWith("0 unread", StringComparison.Ordinal));

            Assert.Equal("0 unread \u00b7 1 total", view.UnreadText);
            Assert.True(view.MessageRows[0].Item.IsRead);
            await presenter.DisposeAsync();
        });
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task PumpUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.True(condition());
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

internal static class MailbellViewTestExtensions
{
    internal static string? LastSnapshotSourcePath(this MailbellView view) =>
        view.CurrentSnapshotSourcePath;

    internal static string? LastMessageId(this MailbellView view) =>
        view.CurrentSelectedMessageId;
}
