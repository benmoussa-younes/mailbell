// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Core.Platform.Linux;
using Mailbell.App.Adapters;
using Mailbell.App.Notifications;
using Mailbell.Core.Model;
using Mailbell.Core.Services;
using Mailbell.Core.State;

namespace Mailbell.App.Tests;

public sealed class PreferencesAndStateTests : IDisposable
{
    private readonly string _root;

    public PreferencesAndStateTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "mailbell-preferences-" + Guid.NewGuid().ToString("N"));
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
    public void Preferences_round_trip_owner_only()
    {
        var path = Path.Combine(_root, "config", "preferences.json");
        var store = new JsonPreferencesStore(
            path,
            new LinuxAtomicFileWriterFactory(),
            new LinuxFileSystemAdapter());
        var preferences = new MailPreferences
        {
            NotificationsEnabled = false,
            MutedSources = ["/var/mail/test"],
        };

        Assert.True(store.Save(preferences).IsSuccess);
        var loaded = store.Load();

        Assert.False(loaded.NotificationsEnabled);
        Assert.Equal(["/var/mail/test"], loaded.MutedSources);
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite,
            File.GetUnixFileMode(path));
    }

    [Fact]
    public void Preferences_reject_a_symbolic_link_and_fall_back_to_defaults()
    {
        var target = Path.Combine(_root, "target.json");
        File.WriteAllText(target, "{\"notificationsEnabled\":false}");
        File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var link = Path.Combine(_root, "preferences.json");
        File.CreateSymbolicLink(link, target);
        var store = new JsonPreferencesStore(
            link,
            new LinuxAtomicFileWriterFactory(),
            new LinuxFileSystemAdapter());

        var loaded = store.Load();

        Assert.True(loaded.NotificationsEnabled);
        Assert.Empty(loaded.MutedSources);
    }

    [Fact]
    public void Preferences_reject_an_oversized_or_non_regular_file()
    {
        var oversized = Path.Combine(_root, "oversized.json");
        File.WriteAllBytes(oversized, new byte[1_048_577]);
        File.SetUnixFileMode(oversized, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var oversizedStore = new JsonPreferencesStore(
            oversized,
            new LinuxAtomicFileWriterFactory(),
            new LinuxFileSystemAdapter());
        Assert.True(oversizedStore.Load().NotificationsEnabled);

        var directory = Path.Combine(_root, "directory.json");
        Directory.CreateDirectory(directory);
        var directoryStore = new JsonPreferencesStore(
            directory,
            new LinuxAtomicFileWriterFactory(),
            new LinuxFileSystemAdapter());
        Assert.True(directoryStore.Load().NotificationsEnabled);
    }

    [Fact]
    public void State_load_requires_owner_only_permissions_and_save_is_bounded()
    {
        var path = Path.Combine(_root, "state", "state.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"initialized\":true,\"knownIds\":[],\"readIds\":[],\"deletedIds\":[]}");
        File.SetUnixFileMode(
            path,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        var store = new JsonMailStateStore(
            path,
            new LinuxAtomicFileWriterFactory(),
            new LinuxFileSystemAdapter());

        var refused = store.Load();
        Assert.False(refused.IsSuccess);
        Assert.Equal(MailboxErrorCodes.StateUnreadable, refused.Error.Code);

        var huge = new MailState
        {
            Initialized = true,
            KnownIds = [.. Enumerable.Range(0, 40_000).Select(_ => new string('a', 40))],
        };
        var saved = store.Save(huge);
        Assert.False(saved.IsSuccess);
        Assert.Equal(MailboxErrorCodes.StateUnwritable, saved.Error.Code);
    }


    [Fact]
    public async Task An_over_cap_state_with_a_source_error_keeps_the_real_state_file_valid()
    {
        var files = new LinuxFileSystemAdapter();
        var statePath = Path.Combine(_root, "state-cap", "state.json");
        var store = new JsonMailStateStore(
            statePath,
            new LinuxAtomicFileWriterFactory(),
            files);
        var readIds = Enumerable.Range(0, MailState.MaxTotalEntries)
            .Select(index => index.ToString("D32", System.Globalization.CultureInfo.InvariantCulture))
            .ToList();
        Assert.True(store.Save(new MailState
        {
            Initialized = true,
            ReadIds = readIds,
        }).IsSuccess);
        var messagePath = Path.Combine(_root, "spool");
        await File.WriteAllTextAsync(
            messagePath,
            "From a@b Mon Jan  1 00:00:00 2026\nFrom: a@b\nSubject: new\n\nbody\n");
        var service = new MailboxService(new LinuxMailboxFileSystem(files), store);

        var result = service.Scan(
        [
            new MailboxSource("System mail", messagePath),
            new MailboxSource("Other", Path.Combine(_root, "missing")),
        ]);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Contains(scan.Errors, static error => error.Path == "state");
        var loaded = store.Load();
        Assert.True(loaded.TryGetValue(out var state));
        Assert.Equal(readIds.Count, state.ReadIds.Count);
        Assert.True(state.Initialized);
    }

    [Fact]
    public async Task The_desktop_notifier_dispose_is_idempotent_and_notify_returns_after_dispose()
    {
        var notifier = new DesktopNotifier();

        notifier.Dispose();
        notifier.Dispose();
        await notifier.NotifyAsync("title", "body");

        Assert.False(notifier.HasActivationSubscription);
    }


    [Fact]
    public async Task An_unchanged_poll_keeps_the_json_state_file_timestamp()
    {
        var platform = new LinuxFileSystemAdapter();
        var statePath = Path.Combine(_root, "poll-state", "state.json");
        var store = new JsonMailStateStore(
            statePath,
            new LinuxAtomicFileWriterFactory(),
            platform);
        var mailPath = Path.Combine(_root, "poll-mbox");
        await File.WriteAllTextAsync(
            mailPath,
            "From a@b Mon Jan  1 00:00:00 2026\nFrom: a@b\nSubject: first\n\nbody\n");
        var service = new MailboxService(new LinuxMailboxFileSystem(platform), store);
        var sources = new[] { new MailboxSource("System mail", mailPath) };
        Assert.True(service.Scan(sources).IsSuccess);
        var before = File.GetLastWriteTimeUtc(statePath);

        await Task.Delay(30);
        for (var index = 0; index < 10; index++)
        {
            Assert.True(service.Scan(sources).IsSuccess);
        }

        Assert.Equal(before, File.GetLastWriteTimeUtc(statePath));
    }

    [Fact]
    public void Preferences_corrupt_json_falls_back_to_defaults()
    {
        var path = Path.Combine(_root, "corrupt-preferences.json");
        File.WriteAllText(path, "{not json");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var store = new JsonPreferencesStore(
            path,
            new LinuxAtomicFileWriterFactory(),
            new LinuxFileSystemAdapter());

        var loaded = store.Load();

        Assert.True(loaded.NotificationsEnabled);
        Assert.Empty(loaded.MutedSources);
    }

    [Fact]
    public void State_load_rejects_a_symbolic_link_an_oversized_file_and_overlong_ids()
    {
        var target = Path.Combine(_root, "state-target.json");
        File.WriteAllText(target, "{\"initialized\":true,\"knownIds\":[],\"readIds\":[],\"deletedIds\":[]}");
        File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var link = Path.Combine(_root, "state-link.json");
        File.CreateSymbolicLink(link, target);
        var linkStore = new JsonMailStateStore(
            link,
            new LinuxAtomicFileWriterFactory(),
            new LinuxFileSystemAdapter());
        Assert.False(linkStore.Load().IsSuccess);

        var oversized = Path.Combine(_root, "state-big.json");
        File.WriteAllBytes(oversized, new byte[1_048_577]);
        File.SetUnixFileMode(oversized, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var bigStore = new JsonMailStateStore(
            oversized,
            new LinuxAtomicFileWriterFactory(),
            new LinuxFileSystemAdapter());
        Assert.False(bigStore.Load().IsSuccess);

        var longId = Path.Combine(_root, "state-long.json");
        File.WriteAllText(
            longId,
            "{\"initialized\":true,\"knownIds\":[\"" + new string('a', MailState.MaxIdLength + 1) + "\"],\"readIds\":[],\"deletedIds\":[]}");
        File.SetUnixFileMode(longId, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var longStore = new JsonMailStateStore(
            longId,
            new LinuxAtomicFileWriterFactory(),
            new LinuxFileSystemAdapter());
        Assert.False(longStore.Load().IsSuccess);
    }
}
