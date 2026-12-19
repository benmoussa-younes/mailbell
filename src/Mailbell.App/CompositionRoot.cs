// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Core.Diagnostics;
using Core.Platform.Linux;
using Core.UI.Hosting;
using Mailbell.App.Adapters;
using Mailbell.App.Notifications;
using Mailbell.Core.Notifications;
using Mailbell.Core.Services;
using Mailbell.Core.Sources;
using Mailbell.Core.State;

namespace Mailbell.App;

public sealed class CompositionRoot
{
    public CompositionRoot(
        CoreHost host,
        string homeDirectory,
        string userName,
        IReadOnlyList<string>? extraSources = null,
        IMailboxFileSystem? fileSystem = null,
        IMailboxStateStore? stateStore = null,
        INotifier? notifier = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(homeDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);

        var platformFiles = new LinuxFileSystemAdapter();
        FileSystem = fileSystem ?? new LinuxMailboxFileSystem(platformFiles);
        StateStore = stateStore ?? new JsonMailStateStore(
            host.Paths.StateFile("state.json"),
            new HardenedAtomicFileWriterFactory(),
            platformFiles);
        PreferencesStore = new JsonPreferencesStore(
            host.Paths.ConfigFile("preferences.json"),
            new HardenedAtomicFileWriterFactory(),
            platformFiles);
        Preferences = PreferencesStore.Load();
        if (host.Notifier is DesktopSystemNotifier desktopNotifier)
        {
            desktopNotifier.AttachLogger(host.Logger);
        }

        Notifier = notifier ?? new HostNotifier(host.Notifier);
        Service = new MailboxService(FileSystem, StateStore);
        HomeDirectory = homeDirectory;
        UserName = userName;
        ExtraSources = extraSources ?? [];
        Logger = host.Logger;
    }

    public string HomeDirectory { get; }

    public string UserName { get; }

    public IReadOnlyList<string> ExtraSources { get; }

    public IMailboxFileSystem FileSystem { get; }

    public IMailboxStateStore StateStore { get; }

    public INotifier Notifier { get; }

    internal JsonPreferencesStore PreferencesStore { get; }

    internal MailPreferences Preferences { get; }

    public MailboxService Service { get; }

    public IApplicationLogger Logger { get; }
}
