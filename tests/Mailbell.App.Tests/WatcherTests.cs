// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.Core.Model;

namespace Mailbell.App.Tests;

public sealed class WatcherTests : IDisposable
{
    private readonly string _root;

    public WatcherTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "mailbell-watcher-" + Guid.NewGuid().ToString("N"));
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
    public void New_files_are_matched_in_mail_and_maildir_directories_only()
    {
        var mailDirectory = Path.Combine(_root, "Mail");
        var maildir = Path.Combine(_root, "Maildir");
        Directory.CreateDirectory(mailDirectory);
        foreach (var subdirectory in new[] { "cur", "new", "tmp" })
        {
            Directory.CreateDirectory(Path.Combine(maildir, subdirectory));
        }

        var mboxPath = Path.Combine(mailDirectory, "ops");
        File.WriteAllText(mboxPath, "data");
        using var watcher = new MailboxWatcher(() => { });
        watcher.Update(
        [
            new MailboxSourceInfo("Mail/ops", mboxPath, true, 1, 0, null, MailboxSourceKind.Mbox),
            new MailboxSourceInfo("Maildir", maildir, true, 1, 0, null, MailboxSourceKind.Maildir),
        ]);

        Assert.True(watcher.WouldTrigger(mboxPath, null));
        Assert.True(watcher.WouldTrigger(Path.Combine(mailDirectory, "newfile"), null));
        Assert.True(watcher.WouldTrigger(Path.Combine(maildir, "cur", "a:2,"), null));
        Assert.True(watcher.WouldTrigger(Path.Combine(maildir, "new", "b"), null));
        Assert.False(watcher.WouldTrigger(Path.Combine(maildir, "tmp", "partial"), null));
    }



    [Fact]
    public async Task Watcher_events_trigger_for_a_new_file_in_the_mbox_directory()
    {
        var mailDirectory = Path.Combine(_root, "MailNew");
        Directory.CreateDirectory(mailDirectory);
        var existing = Path.Combine(mailDirectory, "ops");
        await File.WriteAllTextAsync(existing, "data");
        var triggered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new MailboxWatcher(() => triggered.TrySetResult(true));
        watcher.Update(
        [
            new MailboxSourceInfo("Mail/ops", existing, true, 1, 0, null, MailboxSourceKind.Mbox),
        ]);
        await Task.Delay(150);

        await File.WriteAllTextAsync(Path.Combine(mailDirectory, "newfile"), "new");
        var completed = await Task.WhenAny(triggered.Task, Task.Delay(5_000));
        Assert.Same(triggered.Task, completed);
    }

    [Fact]
    public async Task Watcher_events_trigger_for_new_but_not_tmp()
    {
        var maildir = CreateMaildir("watch-new");
        var triggered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new MailboxWatcher(() => triggered.TrySetResult(true));
        watcher.Update(
        [
            new MailboxSourceInfo("Maildir", maildir, true, 0, 0, null, MailboxSourceKind.Maildir),
        ]);
        await Task.Delay(150);

        await File.WriteAllTextAsync(Path.Combine(maildir, "tmp", "partial"), "temp");
        await Task.Delay(500);
        Assert.False(triggered.Task.IsCompleted);

        await File.WriteAllTextAsync(Path.Combine(maildir, "new", "fresh"), "mail");
        var completed = await Task.WhenAny(triggered.Task, Task.Delay(5_000));
        Assert.Same(triggered.Task, completed);
    }

    [Fact]
    public async Task Watcher_events_trigger_for_cur()
    {
        var maildir = CreateMaildir("watch-cur");
        var triggered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new MailboxWatcher(() => triggered.TrySetResult(true));
        watcher.Update(
        [
            new MailboxSourceInfo("Maildir", maildir, true, 0, 0, null, MailboxSourceKind.Maildir),
        ]);
        await Task.Delay(150);

        await File.WriteAllTextAsync(Path.Combine(maildir, "cur", "moved:2,S"), "mail");
        var completed = await Task.WhenAny(triggered.Task, Task.Delay(5_000));
        Assert.Same(triggered.Task, completed);
    }

    private string CreateMaildir(string name)
    {
        var maildir = Path.Combine(_root, name);
        foreach (var subdirectory in new[] { "cur", "new", "tmp" })
        {
            Directory.CreateDirectory(Path.Combine(maildir, subdirectory));
        }

        return maildir;
    }

    [Fact]
    public async Task Concurrent_updates_and_event_matching_do_not_throw()
    {
        var mailDirectory = Path.Combine(_root, "Mail");
        Directory.CreateDirectory(mailDirectory);
        var path = Path.Combine(mailDirectory, "ops");
        File.WriteAllText(path, "data");
        using var watcher = new MailboxWatcher(() => { });
        var sources = new[]
        {
            new MailboxSourceInfo("Mail/ops", path, true, 1, 0, null, MailboxSourceKind.Mbox),
        };

        var update = Task.Run(() =>
        {
            for (var index = 0; index < 100; index++)
            {
                watcher.Update(sources);
            }
        });
        var match = Task.Run(() =>
        {
            for (var index = 0; index < 5_000; index++)
            {
                Assert.True(watcher.WouldTrigger(Path.Combine(mailDirectory, "newfile"), null));
            }
        });

        await Task.WhenAll(update, match);
    }
}
