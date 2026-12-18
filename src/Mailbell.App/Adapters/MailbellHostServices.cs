// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Core.Diagnostics;
using Core.Execution;
using Core.Notifications;
using Core.Platform;
using Core.Platform.Linux;
using Mailbell.App.Notifications;

namespace Mailbell.App.Adapters;

public sealed class MailbellHostServices : ICoreHostServices
{
    private readonly LinuxCoreHostServices _inner = new();

    public IProcessRunner Processes => _inner.Processes;

    public ISystemLinkLauncher Links => _inner.Links;

    public IApplicationLogger CreateLogger(string path, long maxBytes, int retainedFiles) =>
        _inner.CreateLogger(path, maxBytes, retainedFiles);

    public IOperationJournal CreateJournal(string path, long maxBytes, int retainedFiles) =>
        _inner.CreateJournal(path, maxBytes, retainedFiles);

    public ICrashLog CreateCrashLog(string path, long maxBytes, int retainedFiles, int maximumLines) =>
        _inner.CreateCrashLog(path, maxBytes, retainedFiles, maximumLines);

    public ISingleInstance CreateSingleInstance(string socketPath)
    {
        var runtimeDirectory = Path.GetDirectoryName(socketPath) ?? socketPath;
        return new SingleInstanceLock(Program.SingleInstanceSocketPath(runtimeDirectory));
    }

    public ISystemNotifier CreateNotifier(string application) => new DesktopSystemNotifier(applicationName: Program.DisplayName);

    public void PrepareStateDirectory(string path) => _inner.PrepareStateDirectory(path);
}
