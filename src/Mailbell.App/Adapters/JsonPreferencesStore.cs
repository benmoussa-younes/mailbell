// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.Versioning;
using System.Text.Json;
using Core.Platform;
using Core.Results;
using Mailbell.Core.State;

namespace Mailbell.App.Adapters;

[SupportedOSPlatform("linux")]
internal sealed class JsonPreferencesStore
{
    private readonly string _path;
    private readonly IAtomicFileWriterFactory _writer;

    internal JsonPreferencesStore(string path, IAtomicFileWriterFactory writer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(writer);
        _path = path;
        _writer = writer;
    }

    internal MailPreferences Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return new MailPreferences();
            }

            var bytes = File.ReadAllBytes(_path);
            var preferences = JsonSerializer.Deserialize(bytes, MailStateJsonContext.Default.MailPreferences);
            if (preferences is null)
            {
                return new MailPreferences();
            }

            return preferences;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new MailPreferences();
        }
    }

    internal Result<bool> Save(MailPreferences preferences)
    {
        try
        {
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
                JsonSerializer.Serialize(writer.Stream, preferences, MailStateJsonContext.Default.MailPreferences);
                return writer.Commit();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Failure(new CoreError("preferences.unwritable", "The preferences could not be written."));
        }
    }
}
