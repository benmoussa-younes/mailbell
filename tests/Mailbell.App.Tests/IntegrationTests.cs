// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Core.Platform.Linux;
using Mailbell.App.Adapters;
using Mailbell.App.Tests.Fakes;
using Mailbell.Core.Presentation;
using Mailbell.Core.Services;

namespace Mailbell.App.Tests;

public sealed class IntegrationTests : IDisposable
{
    private readonly string _root;

    public IntegrationTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "mailbell-e2e-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task A_local_mbox_is_scanned_read_marked_persisted_and_notified()
    {
        var home = Path.Combine(_root, "home");
        var mail = Path.Combine(home, "Mail");
        Directory.CreateDirectory(mail);
        var spool = Path.Combine(home, "mbox");
        File.WriteAllText(spool, Sample("first", "body one", "Thu, 01 Jan 2026 10:00:00 +0000"));
        var ops = Path.Combine(mail, "ops");
        File.WriteAllText(ops, Sample("second", "body two", "Fri, 02 Jan 2026 10:00:00 +0000"));
        var files = new LinuxMailboxFileSystem(new LinuxFileSystemAdapter());
        var store = new JsonMailStateStore(
            Path.Combine(_root, "state", "state.json"),
            new LinuxAtomicFileWriterFactory(),
            new LinuxFileSystemAdapter());
        var service = new MailboxService(files, store);
        var view = new FakeMailboxView();
        var notifier = new FakeNotifier();
        var presenter = new MailboxPresenter(view, service, home, "test", notifier: notifier);

        await presenter.InitializeAsync();

        Assert.NotNull(view.LastSnapshot);
        Assert.Equal(2, view.LastSnapshot!.Messages.Count);
        Assert.Equal(2, view.LastSnapshot.UnreadCount);
        Assert.Empty(notifier.Notifications);

        var first = view.LastSnapshot.Messages.Single(message => message.Subject == "first");
        await presenter.SelectMessageAsync(first.Id);

        Assert.Equal("body one", view.LastSnapshot!.Reader!.Body);
        Assert.Equal(1, view.LastSnapshot.UnreadCount);

        File.AppendAllText(spool, "\n" + Sample("third", "body three", "Sat, 03 Jan 2026 10:00:00 +0000"));
        await presenter.RefreshAsync();

        var notification = Assert.Single(notifier.Notifications);
        Assert.Contains("third", notification.Body, StringComparison.Ordinal);
        Assert.Equal(3, view.LastSnapshot!.TotalCount);

        var reloaded = new MailboxPresenter(
            new FakeMailboxView(),
            new MailboxService(files, new JsonMailStateStore(
                Path.Combine(_root, "state", "state.json"),
                new LinuxAtomicFileWriterFactory(),
                new LinuxFileSystemAdapter())),
            home,
            "test");
        await reloaded.InitializeAsync();

        Assert.True(reloaded.LastScan!.Messages.Single(message => message.Subject == "first").IsRead);
    }

    [Fact]
    public async Task Hiding_a_message_persists_in_state_and_never_rewrites_the_mbox()
    {
        var home = Path.Combine(_root, "home");
        Directory.CreateDirectory(home);
        var spool = Path.Combine(home, "mbox");
        var message = Sample("first", "body one", "Thu, 01 Jan 2026 10:00:00 +0000");
        File.WriteAllText(spool, message);
        var statePath = Path.Combine(_root, "state", "state.json");
        var files = new LinuxMailboxFileSystem(new LinuxFileSystemAdapter());
        JsonMailStateStore CreateStore() => new(
            statePath,
            new LinuxAtomicFileWriterFactory(),
            new LinuxFileSystemAdapter());
        var view = new FakeMailboxView();
        var presenter = new MailboxPresenter(view, new MailboxService(files, CreateStore()), home, "test");
        await presenter.InitializeAsync();
        var id = Assert.Single(view.LastSnapshot!.Messages).Id;
        await presenter.SelectMessageAsync(id);

        await presenter.DeleteAsync(id);

        Assert.Equal(message, File.ReadAllText(spool));
        Assert.Empty(view.LastSnapshot!.Messages);
        Assert.Contains(id, File.ReadAllText(statePath), StringComparison.Ordinal);

        var reloadedView = new FakeMailboxView();
        var reloaded = new MailboxPresenter(
            reloadedView,
            new MailboxService(files, CreateStore()),
            home,
            "test");
        await reloaded.InitializeAsync();
        Assert.Empty(reloadedView.LastSnapshot!.Messages);

        await reloaded.ToggleShowDeletedAsync();
        var hidden = Assert.Single(reloadedView.LastSnapshot!.Messages);
        Assert.True(hidden.IsDeleted);
        await reloaded.RestoreAsync(id);
        Assert.False(reloadedView.LastSnapshot!.Messages[0].IsDeleted);
        Assert.Equal(message, File.ReadAllText(spool));
    }

    [Fact]
    public async Task A_symlinked_default_source_is_reported_as_refused()
    {
        var home = Path.Combine(_root, "home");
        Directory.CreateDirectory(home);
        var target = Path.Combine(_root, "target.mbox");
        File.WriteAllText(target, Sample("target", "body", "Thu, 01 Jan 2026 10:00:00 +0000"));
        File.CreateSymbolicLink(Path.Combine(home, "mbox"), target);
        var files = new LinuxMailboxFileSystem(new LinuxFileSystemAdapter());
        var service = new MailboxService(
            files,
            new JsonMailStateStore(
                Path.Combine(_root, "state", "state.json"),
                new LinuxAtomicFileWriterFactory(),
                new LinuxFileSystemAdapter()));
        var view = new FakeMailboxView();
        var presenter = new MailboxPresenter(view, service, home, "test");

        await presenter.InitializeAsync();

        Assert.Empty(view.LastSnapshot!.Messages);
        Assert.Contains(view.LastSnapshot.Sources, source => source.HasError);
        Assert.NotNull(view.LastSnapshot.Error);
    }

    private static string Sample(string subject, string body, string date) =>
        string.Concat(
            "From root@example.test Mon Jan  1 10:00:00 2026\n",
            "From: root@example.test\n",
            "To: younes@example.test\n",
            "Subject: ", subject, "\n",
            "Date: ", date, "\n",
            "\n",
            body, "\n");
}
