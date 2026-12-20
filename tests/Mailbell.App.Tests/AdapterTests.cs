// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Core.Platform.Linux;
using Mailbell.App.Adapters;
using Mailbell.Core.Model;
using Mailbell.Core.State;

namespace Mailbell.App.Tests;

public sealed class AdapterTests : IDisposable
{
    private readonly string _root;

    public AdapterTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "mailbell-adapter-" + Guid.NewGuid().ToString("N"));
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
    public void The_file_system_reads_a_regular_file()
    {
        var path = Path.Combine(_root, "spool");
        File.WriteAllText(path, "hello");
        var fileSystem = new LinuxMailboxFileSystem(new LinuxFileSystemAdapter());

        var result = fileSystem.ReadAllBytes(path, 1_024);

        Assert.True(result.TryGetValue(out var bytes));
        Assert.Equal("hello", System.Text.Encoding.UTF8.GetString(bytes));
        Assert.True(fileSystem.Exists(path).Value);
    }

    [Fact]
    public void The_file_system_reports_a_missing_file()
    {
        var fileSystem = new LinuxMailboxFileSystem(new LinuxFileSystemAdapter());

        var result = fileSystem.ReadAllBytes(Path.Combine(_root, "missing"), 1_024);

        Assert.False(result.IsSuccess);
        Assert.Equal(MailboxErrorCodes.SourceUnreadable, result.Error.Code);
        Assert.False(fileSystem.Exists(Path.Combine(_root, "missing")).Value);
    }

    [Fact]
    public void The_file_system_refuses_a_symbolic_link()
    {
        var target = Path.Combine(_root, "target");
        var link = Path.Combine(_root, "link");
        File.WriteAllText(target, "secret");
        File.CreateSymbolicLink(link, target);
        var fileSystem = new LinuxMailboxFileSystem(new LinuxFileSystemAdapter());

        var result = fileSystem.ReadAllBytes(link, 1_024);

        Assert.False(result.IsSuccess);
        Assert.Equal(MailboxErrorCodes.SourceRefused, result.Error.Code);
        Assert.True(fileSystem.Exists(link).Value);
    }

    [Fact]
    public void The_file_system_refuses_a_directory()
    {
        var fileSystem = new LinuxMailboxFileSystem(new LinuxFileSystemAdapter());

        var result = fileSystem.ReadAllBytes(_root, 1_024);

        Assert.False(result.IsSuccess);
        Assert.Equal(MailboxErrorCodes.SourceRefused, result.Error.Code);
    }

    [Fact]
    public void The_file_system_refuses_a_file_above_the_size_bound()
    {
        var path = Path.Combine(_root, "big");
        File.WriteAllText(path, "12345");
        var fileSystem = new LinuxMailboxFileSystem(new LinuxFileSystemAdapter());

        var result = fileSystem.ReadAllBytes(path, 4);

        Assert.False(result.IsSuccess);
        Assert.Equal(MailboxErrorCodes.SourceTooLarge, result.Error.Code);
    }

    [Fact]
    public void The_file_system_lists_only_regular_files()
    {
        var directory = Path.Combine(_root, "Mail");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "ops"), "data");
        Directory.CreateDirectory(Path.Combine(directory, "sub"));
        File.CreateSymbolicLink(Path.Combine(directory, "link"), Path.Combine(directory, "ops"));
        var fileSystem = new LinuxMailboxFileSystem(new LinuxFileSystemAdapter());

        var result = fileSystem.ListFiles(directory);

        Assert.True(result.TryGetValue(out var files));
        Assert.Contains(Path.Combine(directory, "ops"), files);
        Assert.Contains(Path.Combine(directory, "link"), files);
        Assert.DoesNotContain(Path.Combine(directory, "sub"), files);
        Assert.Empty(fileSystem.ListFiles(Path.Combine(_root, "missing")).Value);
    }

    [Fact]
    public void The_state_store_round_trips_owner_only()
    {
        var statePath = Path.Combine(_root, "state", "state.json");
        var store = new JsonMailStateStore(statePath, new LinuxAtomicFileWriterFactory(), new LinuxFileSystemAdapter());
        var state = new MailState
        {
            Initialized = true,
            KnownIds = ["one", "two"],
            ReadIds = ["two"],
            DeletedIds = ["three"],
        };

        Assert.True(store.Save(state).IsSuccess);

        var loaded = store.Load();
        Assert.True(loaded.TryGetValue(out var restored));
        Assert.True(restored.Initialized);
        Assert.Equal(["one", "two"], restored.KnownIds);
        Assert.Equal(["two"], restored.ReadIds);
        Assert.Equal(["three"], restored.DeletedIds);
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite,
            File.GetUnixFileMode(statePath));
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
            File.GetUnixFileMode(Path.GetDirectoryName(statePath)!));
    }

    [Fact]
    public void The_state_store_returns_a_new_state_when_the_file_is_missing()
    {
        var store = new JsonMailStateStore(
            Path.Combine(_root, "missing.json"),
            new LinuxAtomicFileWriterFactory(),
            new LinuxFileSystemAdapter());

        var loaded = store.Load();

        Assert.True(loaded.TryGetValue(out var state));
        Assert.False(state.Initialized);
        Assert.Empty(state.KnownIds);
    }

    [Fact]
    public void The_state_store_reports_a_corrupt_file()
    {
        var statePath = Path.Combine(_root, "state.json");
        File.WriteAllText(statePath, "{not json");
        var store = new JsonMailStateStore(statePath, new LinuxAtomicFileWriterFactory(), new LinuxFileSystemAdapter());

        var loaded = store.Load();

        Assert.False(loaded.IsSuccess);
        Assert.Equal(MailboxErrorCodes.StateUnreadable, loaded.Error.Code);
    }

    [Fact]
    public void The_state_store_rejects_null_state_lists()
    {
        var statePath = Path.Combine(_root, "state.json");
        File.WriteAllText(
            statePath,
            "{\"initialized\":true,\"knownIds\":null,\"readIds\":[],\"deletedIds\":[]}");
        var store = new JsonMailStateStore(statePath, new LinuxAtomicFileWriterFactory(), new LinuxFileSystemAdapter());

        var loaded = store.Load();

        Assert.False(loaded.IsSuccess);
        Assert.Equal(MailboxErrorCodes.StateUnreadable, loaded.Error.Code);
    }

    [Fact]
    public void The_state_store_refuses_to_overwrite_a_corrupt_or_wrong_mode_file()
    {
        var corruptDirectory = Path.Combine(_root, "corrupt-state");
        Directory.CreateDirectory(corruptDirectory);
        var corruptPath = Path.Combine(corruptDirectory, "state.json");
        File.WriteAllText(corruptPath, "{not json");
        File.SetUnixFileMode(corruptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var corruptStore = new JsonMailStateStore(
            corruptPath,
            new HardenedAtomicFileWriterFactory(),
            new LinuxFileSystemAdapter());

        var saved = corruptStore.Save(new MailState { Initialized = true, KnownIds = ["abc"] });

        Assert.False(saved.IsSuccess);
        Assert.Equal(MailboxErrorCodes.StateUnreadable, saved.Error.Code);
        Assert.Equal("{not json", File.ReadAllText(corruptPath));

        var modeDirectory = Path.Combine(_root, "mode-state");
        Directory.CreateDirectory(modeDirectory);
        var modePath = Path.Combine(modeDirectory, "state.json");
        File.WriteAllText(modePath, "{\"initialized\":true,\"knownIds\":[],\"readIds\":[],\"deletedIds\":[]}");
        File.SetUnixFileMode(
            modePath,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        var modeStore = new JsonMailStateStore(
            modePath,
            new HardenedAtomicFileWriterFactory(),
            new LinuxFileSystemAdapter());
        var before = File.ReadAllBytes(modePath);

        var refused = modeStore.Save(new MailState { Initialized = true, KnownIds = ["abc"] });

        Assert.False(refused.IsSuccess);
        Assert.Equal(MailboxErrorCodes.StateUnreadable, refused.Error.Code);
        Assert.Equal(before, File.ReadAllBytes(modePath));
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead,
            File.GetUnixFileMode(modePath));
    }

    [Fact]
    public void The_state_store_refuses_a_symbolic_link()
    {
        var target = Path.Combine(_root, "target.json");
        var link = Path.Combine(_root, "state.json");
        File.WriteAllText(target, "{}");
        File.CreateSymbolicLink(link, target);
        var store = new JsonMailStateStore(link, new LinuxAtomicFileWriterFactory(), new LinuxFileSystemAdapter());

        var loaded = store.Load();

        Assert.False(loaded.IsSuccess);
        Assert.Equal(MailboxErrorCodes.StateUnreadable, loaded.Error.Code);
    }
}
