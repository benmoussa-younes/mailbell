// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.Core.Model;
using Mailbell.Core.Services;

namespace Mailbell.Core.Sources;

public static class MailboxSourceDiscovery
{
    public static IReadOnlyList<MailboxSource> Discover(
        IMailboxFileSystem fileSystem,
        string homeDirectory,
        string userName,
        IReadOnlyList<string>? extraSources = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);

        var sources = new List<MailboxSource>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(homeDirectory))
        {
            AddExisting(fileSystem, sources, seen, "mbox", Path.Combine(homeDirectory, "mbox"));
            AddExisting(fileSystem, sources, seen, "Mailbox", Path.Combine(homeDirectory, "Mailbox"));
            AddDirectory(fileSystem, sources, seen, Path.Combine(homeDirectory, "Mail"), "Mail");
            AddDirectory(fileSystem, sources, seen, Path.Combine(homeDirectory, "mail"), "mail");
        }

        AddExisting(
            fileSystem,
            sources,
            seen,
            "System mail",
            Path.Combine("/var/mail", userName));

        if (extraSources is not null)
        {
            foreach (var extra in extraSources)
            {
                if (string.IsNullOrWhiteSpace(extra))
                {
                    continue;
                }

                var path = Path.GetFullPath(extra);
                AddExtra(fileSystem, sources, seen, path);
            }
        }

        if (!string.IsNullOrWhiteSpace(homeDirectory))
        {
            AddMaildirFolders(fileSystem, sources, seen, Path.Combine(homeDirectory, "Maildir"), "Maildir");
            AddMaildirFolders(fileSystem, sources, seen, Path.Combine(homeDirectory, ".maildir"), "Maildir");
        }

        return sources;
    }

    private static void AddDirectory(
        IMailboxFileSystem fileSystem,
        List<MailboxSource> sources,
        HashSet<string> seen,
        string directory,
        string label)
    {
        if (!fileSystem.ListFiles(directory).TryGetValue(out var files))
        {
            return;
        }

        foreach (var file in files.OrderBy(static name => name, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(file);
            if (name.StartsWith('.'))
            {
                continue;
            }

            AddExisting(fileSystem, sources, seen, string.Concat(label, "/", name), file);
        }
    }

    private static void AddExisting(
        IMailboxFileSystem fileSystem,
        List<MailboxSource> sources,
        HashSet<string> seen,
        string name,
        string path)
    {
        if (!seen.Add(path))
        {
            return;
        }

        if (fileSystem.Exists(path).TryGetValue(out var exists) && exists)
        {
            sources.Add(new MailboxSource(name.Length == 0 ? Path.GetFileName(path) : name, path));
        }
    }

    private static void AddExtra(
        IMailboxFileSystem fileSystem,
        List<MailboxSource> sources,
        HashSet<string> seen,
        string path)
    {
        if (IsMaildir(fileSystem, path, requireDirectoryRoot: true))
        {
            if (seen.Add(path))
            {
                sources.Add(new MailboxSource(
                    string.IsNullOrEmpty(Path.GetFileName(path)) ? "Maildir" : Path.GetFileName(path),
                    path,
                    MailboxSourceKind.Maildir));
            }

            return;
        }

        AddExisting(fileSystem, sources, seen, Path.GetFileName(path), path);
    }

    private static void AddMaildirFolders(
        IMailboxFileSystem fileSystem,
        List<MailboxSource> sources,
        HashSet<string> seen,
        string root,
        string label)
    {
        if (!IsMaildir(fileSystem, root, requireDirectoryRoot: true) || !seen.Add(root))
        {
            return;
        }

        var maildirCount = sources.Count(static source => source.Kind == MailboxSourceKind.Maildir);
        if (maildirCount >= MailboxService.MaxMaildirFolders)
        {
            return;
        }

        sources.Add(new MailboxSource(label, root, MailboxSourceKind.Maildir));
        var added = 1;
        var entries = fileSystem.ListEntries(root);
        if (!entries.TryGetValue(out var list))
        {
            return;
        }

        foreach (var entry in list
                     .Where(static entry =>
                         entry.Kind == MailboxEntryKind.Directory &&
                         entry.Name.StartsWith('.'))
                     .OrderBy(static entry => entry.Name, StringComparer.Ordinal))
        {
            if (maildirCount + added >= MailboxService.MaxMaildirFolders)
            {
                break;
            }

            var folderPath = Path.Combine(root, entry.Name);
            if (!IsMaildir(fileSystem, folderPath) || !seen.Add(folderPath))
            {
                continue;
            }

            var name = entry.Name[1..];
            sources.Add(new MailboxSource(
                string.Concat(label, "/", name),
                folderPath,
                MailboxSourceKind.Maildir));
            added++;
        }
    }

    private static bool IsMaildir(IMailboxFileSystem fileSystem, string path, bool requireDirectoryRoot = false)
    {
        if (requireDirectoryRoot &&
            fileSystem.GetStatus(path).TryGetValue(out var root) &&
            root.Kind != MailboxEntryKind.Directory)
        {
            return false;
        }

        return fileSystem.GetStatus(Path.Combine(path, "cur")).TryGetValue(out var cur) &&
               cur.Kind == MailboxEntryKind.Directory &&
               fileSystem.GetStatus(Path.Combine(path, "new")).TryGetValue(out var fresh) &&
               fresh.Kind == MailboxEntryKind.Directory;
    }
}
