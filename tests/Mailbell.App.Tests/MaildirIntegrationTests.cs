// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Core.Platform.Linux;
using Mailbell.App.Adapters;
using Mailbell.App.Tests.Fakes;
using Mailbell.Core.Presentation;
using Mailbell.Core.Services;

namespace Mailbell.App.Tests;

public sealed class MaildirIntegrationTests : IDisposable
{
    private readonly string _root;
    private readonly string _home;

    public MaildirIntegrationTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "mailbell-maildir-" + Guid.NewGuid().ToString("N"));
        _home = Path.Combine(_root, "home");
        Directory.CreateDirectory(_home);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task A_maildir_is_discovered_searched_marked_and_left_untouched()
    {
        var maildir = Path.Combine(_home, "Maildir");
        foreach (var subdirectory in new[] { "cur", "new", "tmp" })
        {
            Directory.CreateDirectory(Path.Combine(maildir, subdirectory));
        }

        var seenPath = Path.Combine(maildir, "cur", "seen:2,S");
        var freshPath = Path.Combine(maildir, "new", "fresh");
        var partialPath = Path.Combine(maildir, "tmp", "partial");
        File.WriteAllText(seenPath, Message("root@example.test", "seen subject", "hidden needle body"));
        File.WriteAllText(freshPath, Message("root@example.test", "fresh subject", "fresh body"));
        File.WriteAllText(partialPath, Message("root@example.test", "partial subject", "partial body"));
        var before = new Dictionary<string, (string Content, DateTime Modified)>(StringComparer.Ordinal)
        {
            [seenPath] = (File.ReadAllText(seenPath), File.GetLastWriteTimeUtc(seenPath)),
            [freshPath] = (File.ReadAllText(freshPath), File.GetLastWriteTimeUtc(freshPath)),
            [partialPath] = (File.ReadAllText(partialPath), File.GetLastWriteTimeUtc(partialPath)),
        };
        var platform = new LinuxFileSystemAdapter();
        var files = new LinuxMailboxFileSystem(platform);
        var store = new JsonMailStateStore(
            Path.Combine(_root, "state", "state.json"),
            new LinuxAtomicFileWriterFactory(),
            platform);
        var service = new MailboxService(files, store);
        var view = new FakeMailboxView();
        var presenter = new MailboxPresenter(
            view,
            service,
            _home,
            "mailbelltestuser",
            searchDebounce: TimeSpan.FromMilliseconds(10));
        await presenter.InitializeAsync();

        var snapshot = Assert.IsType<MailboxViewSnapshot>(view.LastSnapshot);
        var maildirSource = Assert.Single(snapshot.Sources, static source => !source.IsAll);
        Assert.Equal("Maildir", maildirSource.Name);
        Assert.Equal(2, snapshot.Messages.Count);
        var seen = Assert.Single(snapshot.Messages, static message => message.Subject == "seen subject");
        var fresh = Assert.Single(snapshot.Messages, static message => message.Subject == "fresh subject");
        Assert.True(seen.IsRead);
        Assert.False(fresh.IsRead);
        Assert.DoesNotContain(snapshot.Messages, static message => message.Subject == "partial subject");

        presenter.SearchChanged("needle");
        await Task.Delay(80);
        Assert.Equal("seen subject", Assert.Single(view.LastSnapshot!.Messages).Subject);
        await presenter.SelectMessageAsync(seen.Id);
        Assert.Contains("hidden needle", view.LastSnapshot!.Reader!.Body, StringComparison.Ordinal);

        await presenter.MarkUnreadAsync(seen.Id);
        await presenter.DeleteManyAsync([seen.Id, fresh.Id]);
        await presenter.UndoAsync();
        await presenter.DisposeAsync();

        foreach (var pair in before)
        {
            Assert.True(File.Exists(pair.Key));
            Assert.Equal(pair.Value.Content, File.ReadAllText(pair.Key));
            Assert.Equal(pair.Value.Modified, File.GetLastWriteTimeUtc(pair.Key));
        }

        Assert.Equal(["partial"], Directory.GetFiles(Path.Combine(maildir, "tmp")).Select(Path.GetFileName));
    }

    private static string Message(string sender, string subject, string body) =>
        string.Concat(
            "From: ", sender, "\n",
            "To: user@example.test\n",
            "Subject: ", subject, "\n",
            "Date: Mon, 01 Jan 2026 10:00:00 +0000\n",
            "\n",
            body, "\n");
}
