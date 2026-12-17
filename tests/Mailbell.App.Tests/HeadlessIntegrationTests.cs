// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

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
