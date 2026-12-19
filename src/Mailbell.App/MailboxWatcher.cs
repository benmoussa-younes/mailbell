// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.Core.Model;

namespace Mailbell.App;

internal sealed class MailboxWatcher : IDisposable
{
    private readonly object _sync = new();
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Timer _debounce;
    private readonly Action _changed;
    private PathSnapshot _snapshot = PathSnapshot.Empty;
    private string _signature = string.Empty;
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

        lock (_sync)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            var paths = new HashSet<string>(StringComparer.Ordinal);
            var directories = new Dictionary<string, bool>(StringComparer.Ordinal);
            var watcherDirectories = new HashSet<string>(StringComparer.Ordinal);
            var signatureBuilder = new System.Text.StringBuilder();
            if (sources is not null)
            {
                foreach (var source in sources)
                {
                    if (string.IsNullOrWhiteSpace(source.Path))
                    {
                        continue;
                    }

                    signatureBuilder.Append(source.Kind).Append('|').Append(source.Path).Append('\n');
                    if (source.Kind == MailboxSourceKind.Maildir)
                    {
                        foreach (var subdirectory in new[] { "cur", "new" })
                        {
                            var directory = Path.Combine(source.Path, subdirectory);
                            directories[directory] = true;
                            if (Directory.Exists(directory) && watcherDirectories.Add(directory))
                            {
                                signatureBuilder.Append("watch|").Append(directory).Append('\n');
                            }
                        }

                        continue;
                    }

                    paths.Add(source.Path);
                    var parent = Path.GetDirectoryName(source.Path);
                    if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                    {
                        directories[parent] = true;
                        if (watcherDirectories.Add(parent))
                        {
                            signatureBuilder.Append("watch|").Append(parent).Append('\n');
                        }
                    }
                }
            }

            var signature = signatureBuilder.ToString();
            var snapshot = new PathSnapshot(paths, directories);
            Volatile.Write(ref _snapshot, snapshot);
            if (string.Equals(_signature, signature, StringComparison.Ordinal))
            {
                return;
            }

            _signature = signature;
            foreach (var watcher in _watchers)
            {
                watcher.Dispose();
            }

            _watchers.Clear();
            foreach (var directory in watcherDirectories.OrderBy(static directory => directory, StringComparer.Ordinal))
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
        watcher.Error += OnError;
        return watcher;
    }

    private void OnChanged(object sender, FileSystemEventArgs args)
    {
        if (WouldTrigger(args.FullPath, null))
        {
            Trigger();
        }
    }

    private void OnRenamed(object sender, RenamedEventArgs args)
    {
        if (WouldTrigger(args.FullPath, args.OldFullPath))
        {
            Trigger();
        }
    }

    private void OnError(object sender, ErrorEventArgs args) => Trigger();

    internal bool WouldTrigger(string fullPath, string? oldFullPath)
    {
        var snapshot = Volatile.Read(ref _snapshot);
        return snapshot.Matches(fullPath, oldFullPath);
    }

    private void Trigger()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        try
        {
            _debounce.Change(200, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        lock (_sync)
        {
            _debounce.Dispose();
            foreach (var watcher in _watchers)
            {
                watcher.Dispose();
            }

            _watchers.Clear();
            _signature = string.Empty;
            Volatile.Write(ref _snapshot, PathSnapshot.Empty);
        }
    }

    private sealed class PathSnapshot
    {
        internal static readonly PathSnapshot Empty = new([], new Dictionary<string, bool>(StringComparer.Ordinal));

        private readonly HashSet<string> _paths;
        private readonly Dictionary<string, bool> _directories;

        internal PathSnapshot(HashSet<string> paths, Dictionary<string, bool> directories)
        {
            _paths = paths;
            _directories = directories;
        }

        internal bool Matches(string fullPath, string? oldFullPath)
        {
            if (_paths.Count == 0 && _directories.Count == 0)
            {
                return true;
            }

            if (_paths.Contains(fullPath) || (oldFullPath is not null && _paths.Contains(oldFullPath)))
            {
                return true;
            }

            var directory = Path.GetDirectoryName(fullPath);
            if (directory is not null && _directories.TryGetValue(directory, out var includeNewEntries) && includeNewEntries)
            {
                return true;
            }

            if (oldFullPath is not null)
            {
                var oldDirectory = Path.GetDirectoryName(oldFullPath);
                return oldDirectory is not null &&
                       _directories.TryGetValue(oldDirectory, out includeNewEntries) &&
                       includeNewEntries;
            }

            return false;
        }
    }
}
