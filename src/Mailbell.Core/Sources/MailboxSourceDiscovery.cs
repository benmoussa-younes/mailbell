// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.Core.Model;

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
                AddExisting(fileSystem, sources, seen, Path.GetFileName(path), path);
            }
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
}
