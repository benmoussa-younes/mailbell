// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.Core.Model;

namespace Mailbell.App;

internal sealed class MailboxWatcher : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly HashSet<string> _paths = new(StringComparer.Ordinal);
    private readonly Timer _debounce;
    private readonly Action _changed;
    private int _disposed;

    internal MailboxWatcher(Action changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        _changed = changed;
        _debounce = new Timer(_ => _changed(), null, Timeout.Infinite, Timeout.Infinite);
    }

    internal void Update(IReadOnlyList<MailboxSourceInfo>? sources)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        foreach (var watcher in _watchers)
        {
            watcher.Dispose();
        }

        _watchers.Clear();
        _paths.Clear();
        if (sources is null)
        {
            return;
        }

        var directories = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in sources)
        {
            if (string.IsNullOrWhiteSpace(source.Path))
            {
                continue;
            }

            _paths.Add(source.Path);
            var directory = Path.GetDirectoryName(source.Path);
            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory) && directories.Add(directory))
            {
                _watchers.Add(CreateWatcher(directory));
            }
        }
    }

    private FileSystemWatcher CreateWatcher(string directory)
    {
        var watcher = new FileSystemWatcher(directory)
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
            IncludeSubdirectories = false,
            EnableRaisingEvents = true,
        };
        watcher.Changed += OnChanged;
        watcher.Created += OnChanged;
        watcher.Deleted += OnChanged;
        watcher.Renamed += OnRenamed;
        return watcher;
    }

    private void OnChanged(object sender, FileSystemEventArgs args)
    {
        if (_paths.Count == 0 || _paths.Contains(args.FullPath))
        {
            Trigger();
        }
    }

    private void OnRenamed(object sender, RenamedEventArgs args)
    {
        if (_paths.Count == 0 || _paths.Contains(args.FullPath) || _paths.Contains(args.OldFullPath))
        {
            Trigger();
        }
    }

    private void Trigger()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        _debounce.Change(200, Timeout.Infinite);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _debounce.Dispose();
        foreach (var watcher in _watchers)
        {
            watcher.Dispose();
        }

        _watchers.Clear();
    }
}
