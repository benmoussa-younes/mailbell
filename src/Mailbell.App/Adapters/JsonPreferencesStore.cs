// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.Versioning;
using System.Text.Json;
using Core.Platform;
using Core.Results;
using Mailbell.Core.Model;
using Mailbell.Core.State;

namespace Mailbell.App.Adapters;

[SupportedOSPlatform("linux")]
internal sealed class JsonPreferencesStore
{
    private const long MaxPreferencesBytes = 1_048_576;

    private const uint OwnerOnlyMode = 0x180;

    private readonly string _path;
    private readonly IAtomicFileWriterFactory _writer;
    private readonly IFileSystem _files;

    internal JsonPreferencesStore(string path, IAtomicFileWriterFactory writer, IFileSystem files)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(files);
        _path = path;
        _writer = writer;
        _files = files;
    }

    internal MailPreferences Load()
    {
        if (!_files.TryStat(_path, out var status) ||
            status.Type != FileType.RegularFile ||
            status.Size > MaxPreferencesBytes ||
            status.OwnerUserId != StateDirectoryGuard.CurrentUserId ||
            (status.Mode & 0x1FF) != OwnerOnlyMode)
        {
            return new MailPreferences();
        }

        if (!_files.TryOpenRead(_path, noFollow: true, out var handle) || handle is null)
        {
            return new MailPreferences();
        }

        if (!_files.TryStatDescriptor(handle, out var opened) ||
            opened.Type != FileType.RegularFile ||
            opened.Size > MaxPreferencesBytes ||
            opened.OwnerUserId != StateDirectoryGuard.CurrentUserId ||
            (opened.Mode & 0x1FF) != OwnerOnlyMode)
        {
            handle.Dispose();
            return new MailPreferences();
        }

        try
        {
            using var stream = new FileStream(handle, FileAccess.Read, 4_096, isAsync: false);
            var bytes = new byte[(int)opened.Size];
            var total = 0;
            while (total < bytes.Length)
            {
                var read = stream.Read(bytes, total, bytes.Length - total);
                if (read == 0)
                {
                    break;
                }

                total += read;
            }

            var preferences = JsonSerializer.Deserialize(
                bytes.AsSpan(0, total),
                MailStateJsonContext.Default.MailPreferences);
            if (preferences is null)
            {
                return new MailPreferences();
            }

            preferences.MutedSources ??= [];
            return preferences;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new MailPreferences();
        }
    }

    internal Result<bool> Save(MailPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        try
        {
            using var buffer = new MemoryStream();
            JsonSerializer.Serialize(buffer, preferences, MailStateJsonContext.Default.MailPreferences);
            if (buffer.Length > MaxPreferencesBytes)
            {
                return Result<bool>.Failure(new CoreError(
                    MailboxErrorCodes.StateUnwritable,
                    "The preferences file is above the size limit."));
            }

            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                _writer.EnsureDirectory(directory, ownerOnly: true);
            }

            var created = _writer.Create(_path, new AtomicFileOptions { OwnerOnly = true });
            if (!created.TryGetValue(out var writer))
            {
                return Result<bool>.Failure(created.Error);
            }

            using (writer)
            {
                buffer.Position = 0;
                buffer.CopyTo(writer.Stream);
                return writer.Commit();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Failure(new CoreError(
                MailboxErrorCodes.StateUnwritable,
                "The preferences could not be written."));
        }
    }
}
