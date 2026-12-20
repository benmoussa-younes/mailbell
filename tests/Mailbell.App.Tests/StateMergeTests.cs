// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Core.Platform.Linux;
using Mailbell.App.Adapters;
using Mailbell.Core.Services;
using Mailbell.Core.State;

namespace Mailbell.App.Tests;

public sealed class StateMergeTests : IDisposable
{
    private readonly string _root;

    public StateMergeTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "mailbell-state-merge-" + Guid.NewGuid().ToString("N"));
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
    public void Two_services_loaded_before_concurrent_mutations_keep_both_updates()
    {
        var platform = new LinuxFileSystemAdapter();
        var path = Path.Combine(_root, "state", "state.json");
        var storeA = CreateStore(path, platform);
        var storeB = CreateStore(path, platform);
        var serviceA = new MailboxService(new LinuxMailboxFileSystem(platform), storeA);
        var serviceB = new MailboxService(new LinuxMailboxFileSystem(platform), storeB);
        var readId = new string('a', 32);
        var hiddenId = new string('b', 32);
        Assert.True(serviceA.MarkReadMany([]).IsSuccess);
        Assert.True(serviceB.MarkReadMany([]).IsSuccess);

        Assert.True(serviceA.MarkReadMany([readId]).IsSuccess);
        Assert.True(serviceB.DeleteMany([hiddenId]).IsSuccess);

        var loaded = storeA.Load();
        Assert.True(loaded.IsSuccess);
        Assert.Contains(readId, loaded.Value.ReadIds);
        Assert.Contains(hiddenId, loaded.Value.DeletedIds);
        Assert.Contains(hiddenId, loaded.Value.KnownIds);
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite,
            File.GetUnixFileMode(path));
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite,
            File.GetUnixFileMode(string.Concat(path, ".lock")));
    }

    [Fact]
    public void A_stale_removal_and_a_concurrent_addition_are_both_merged()
    {
        var platform = new LinuxFileSystemAdapter();
        var path = Path.Combine(_root, "state", "state.json");
        var seed = CreateStore(path, platform);
        var removed = new string('c', 32);
        var kept = new string('d', 32);
        Assert.True(seed.Save(new MailState
        {
            Initialized = true,
            KnownIds = [removed, kept],
            ReadIds = [removed, kept],
        }).IsSuccess);
        var storeA = CreateStore(path, platform);
        var storeB = CreateStore(path, platform);
        var serviceA = new MailboxService(new LinuxMailboxFileSystem(platform), storeA);
        var serviceB = new MailboxService(new LinuxMailboxFileSystem(platform), storeB);
        var added = new string('e', 32);
        Assert.True(serviceA.MarkUnreadMany([]).IsSuccess);
        Assert.True(serviceB.MarkReadMany([]).IsSuccess);

        Assert.True(serviceA.MarkUnreadMany([removed]).IsSuccess);
        Assert.True(serviceB.MarkReadMany([added]).IsSuccess);

        var loaded = storeA.Load();
        Assert.True(loaded.IsSuccess);
        Assert.DoesNotContain(removed, loaded.Value.ReadIds);
        Assert.Contains(kept, loaded.Value.ReadIds);
        Assert.Contains(added, loaded.Value.ReadIds);
    }

    [Fact]
    public async Task Concurrent_saves_from_separate_stores_do_not_fail()
    {
        var platform = new LinuxFileSystemAdapter();
        var path = Path.Combine(_root, "state-race", "state.json");
        for (var round = 0; round < 20; round++)
        {
            var storeA = CreateStore(path, platform);
            var storeB = CreateStore(path, platform);
            var stateA = storeA.Load().Value;
            var stateB = storeB.Load().Value;
            var idA = new string((char)('a' + round), 32);
            var idB = new string((char)('A' + round), 32);
            stateA.Initialized = true;
            stateB.Initialized = true;
            stateA.ReadIds.Add(idA);
            stateB.DeletedIds.Add(idB);
            var taskA = Task.Run(() => storeA.Save(stateA));
            var taskB = Task.Run(() => storeB.Save(stateB));
            var results = await Task.WhenAll(taskA, taskB);
            Assert.True(results[0].IsSuccess, results[0].IsFailure ? results[0].Error.Message : string.Empty);
            Assert.True(results[1].IsSuccess, results[1].IsFailure ? results[1].Error.Message : string.Empty);
        }

        var loaded = CreateStore(path, platform).Load();
        Assert.True(loaded.IsSuccess);
        for (var round = 0; round < 20; round++)
        {
            Assert.Contains(new string((char)('a' + round), 32), loaded.Value.ReadIds);
            Assert.Contains(new string((char)('A' + round), 32), loaded.Value.DeletedIds);
        }
    }

    private static JsonMailStateStore CreateStore(string path, LinuxFileSystemAdapter platform) =>
        new(path, new HardenedAtomicFileWriterFactory(), platform);
}
