// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using Core.Platform;
using Core.Platform.Linux;
using Core.Results;

namespace Mailbell.App.Adapters;

internal static class StateDirectoryGuard
{
    private const int RangeError = 34;

    [StructLayout(LayoutKind.Sequential)]
    private struct PasswdEntry
    {
        public IntPtr Name;
        public IntPtr Password;
        public uint UserId;
        public uint GroupId;
        public IntPtr Gecos;
        public IntPtr Directory;
        public IntPtr Shell;
    }

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEuid();

    [DllImport("libc", EntryPoint = "getpwuid_r", SetLastError = true)]
    private static extern int GetPwUid(
        uint uid,
        ref PasswdEntry entry,
        IntPtr buffer,
        nuint bufferLength,
        out IntPtr result);

    internal static uint CurrentUserId => GetEuid();

    internal static string StateDirectory() =>
        ResolveStateDirectory(
            CurrentUserId,
            EffectiveHome(CurrentUserId),
            Environment.GetEnvironmentVariable("XDG_STATE_HOME"));

    internal static string ResolveStateDirectory(uint euid, string euidHome, string? xdgStateHome)
    {
        var stateHome = IsUsableStateHome(xdgStateHome, euid)
            ? Path.GetFullPath(xdgStateHome!)
            : Path.Combine(string.IsNullOrWhiteSpace(euidHome) ? "/" : euidHome, ".local", "state");
        return Path.Combine(stateHome, "benmoussa", "mailbell");
    }

    internal static string EffectiveHome(uint uid)
    {
        var bufferSize = 16 * 1024;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var buffer = Marshal.AllocHGlobal(bufferSize);
            try
            {
                var entry = default(PasswdEntry);
                var code = GetPwUid(uid, ref entry, buffer, (nuint)bufferSize, out var result);
                if (code == 0 && result != IntPtr.Zero)
                {
                    var directory = Marshal.PtrToStringUTF8(entry.Directory);
                    if (!string.IsNullOrWhiteSpace(directory))
                    {
                        return directory;
                    }

                    break;
                }

                if (code != RangeError && Marshal.GetLastWin32Error() != RangeError)
                {
                    break;
                }

                bufferSize *= 4;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return uid == 0 ? "/root" : "/";
    }

    private static bool IsUsableStateHome(string? value, uint euid)
    {
        if (string.IsNullOrWhiteSpace(value) || !Path.IsPathRooted(value))
        {
            return false;
        }

        var probe = Path.GetFullPath(value);
        while (!Directory.Exists(probe))
        {
            if (File.Exists(probe) || new DirectoryInfo(probe).LinkTarget is not null)
            {
                return false;
            }

            var parent = Path.GetDirectoryName(probe);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, probe, StringComparison.Ordinal))
            {
                return false;
            }

            probe = parent;
        }

        if (new DirectoryInfo(probe).LinkTarget is not null)
        {
            return false;
        }

        return LinuxFileSystem.TryStat(probe, out var status) &&
            status.Type == LinuxFileType.Directory &&
            status.OwnerUserId == euid;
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
