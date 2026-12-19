// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using Core.Platform;
using Core.Platform.Linux;
using Core.Results;

namespace Mailbell.App.Adapters;

internal static class StateDirectoryGuard
{
    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEuid();

    internal static uint CurrentUserId => GetEuid();

    internal static string StateDirectory()
    {
        var stateHome = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        if (string.IsNullOrWhiteSpace(stateHome))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            stateHome = Path.Combine(string.IsNullOrWhiteSpace(home) ? "/" : home, ".local", "state");
        }

        return Path.Combine(stateHome, "benmoussa", "mailbell");
    }

    internal static bool Ensure(string path, out CoreError? error)
    {
        error = null;
        if (!Directory.Exists(path))
        {
            if (File.Exists(path) || new DirectoryInfo(path).LinkTarget is not null)
            {
                error = new CoreError("state.unwritable", "The state path is not a directory.");
                return false;
            }

            try
            {
                Directory.CreateDirectory(path);
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                error = new CoreError("state.unwritable", "The state directory could not be created.");
                return false;
            }

            return true;
        }

        var info = new DirectoryInfo(path);
        if (info.LinkTarget is not null)
        {
            error = new CoreError("state.unwritable", "The state directory is a symbolic link.");
            return false;
        }

        if (!LinuxFileSystem.TryStat(path, out var status) ||
            status.Type != LinuxFileType.Directory ||
            status.OwnerUserId != GetEuid())
        {
            error = new CoreError("state.unwritable", "The state directory is not owned by the current user.");
            return false;
        }

        var mode = status.Mode & 0x1FF;
        if (mode != 0x1C0)
        {
            try
            {
                File.SetUnixFileMode(
                    path,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                error = new CoreError("state.unwritable", "The state directory could not be restricted to 0700.");
                return false;
            }
        }

        return true;
    }
}

internal sealed class HardenedAtomicFileWriterFactory : IAtomicFileWriterFactory
{
    private readonly LinuxAtomicFileWriterFactory _inner = new();

    public Result<IAtomicFileWriter> Create(string targetPath, AtomicFileOptions options) =>
        _inner.Create(targetPath, options);

    public void EnsureDirectory(string path, bool ownerOnly)
    {
        if (ownerOnly && !StateDirectoryGuard.Ensure(path, out var error))
        {
            throw new IOException(error?.Message ?? "The state directory could not be secured.");
        }

        _inner.EnsureDirectory(path, ownerOnly);
    }
}
