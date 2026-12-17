// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Core.Results;
using Mailbell.Core.Model;
using Mailbell.Core.Services;

namespace Mailbell.App.Cli;

internal sealed class CliRunner
{
    private readonly MailboxService _service;
    private readonly string _homeDirectory;
    private readonly string _userName;
    private readonly IReadOnlyList<string> _sources;

    internal CliRunner(
        MailboxService service,
        string homeDirectory,
        string userName,
        IReadOnlyList<string> sources)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentException.ThrowIfNullOrWhiteSpace(homeDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        ArgumentNullException.ThrowIfNull(sources);

        _service = service;
        _homeDirectory = homeDirectory;
        _userName = userName;
        _sources = sources;
    }

    internal int RunList(TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        var scan = Scan(error);
        if (!scan.TryGetValue(out var snapshot))
        {
            return 1;
        }

        foreach (var message in snapshot.Messages)
        {
            if (message.IsDeleted)
            {
                continue;
            }

            var date = message.Date is { } value
                ? value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                : "unknown";
            output.WriteLine(string.Join(
                '\t',
                Clean(message.Id),
                Clean(message.SourceName),
                date,
                Clean(message.Subject)));
        }

        return 0;
    }

    internal int RunShow(string messageId, TextWriter output, TextWriter error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        var scan = Scan(error);
        if (!scan.TryGetValue(out var snapshot))
        {
            return 1;
        }

        var summary = snapshot.Messages.FirstOrDefault(
            message => !message.IsDeleted && string.Equals(message.Id, messageId, StringComparison.Ordinal));
        if (summary is null)
        {
            error.WriteLine("mailbell: the message id was not found.");
            return 1;
        }

        var content = _service.ReadMessage(summary.SourcePath, messageId);
        if (!content.TryGetValue(out var message))
        {
            error.WriteLine(string.Concat("mailbell: ", content.Error.Message));
            return 1;
        }

        output.WriteLine(string.Concat("Id: ", Clean(message.Id)));
        output.WriteLine(string.Concat("Source: ", Clean(summary.SourceName)));
        output.WriteLine(string.Concat("From: ", Clean(message.From)));
        output.WriteLine(string.Concat("To: ", Clean(message.To)));
        output.WriteLine(string.Concat("Date: ", Clean(message.DateText)));
        output.WriteLine(string.Concat("Subject: ", Clean(message.Subject)));
        output.WriteLine(string.Concat(
            "Attachments: ",
            message.Attachments.Count == 0 ? "none" : Clean(string.Join(", ", message.Attachments))));
        output.WriteLine();
        output.WriteLine(CleanBody(message.Body));
        return 0;
    }

    private Result<MailboxScan> Scan(TextWriter error)
    {
        var sources = _service.DiscoverSources(_homeDirectory, _userName, _sources);
        var result = _service.Scan(sources);
        if (!result.TryGetValue(out var snapshot))
        {
            error.WriteLine(string.Concat("mailbell: ", result.Error.Message));
            return result;
        }

        foreach (var scanError in snapshot.Errors)
        {
            error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"mailbell: {scanError.Path}: {scanError.Message}"));
        }

        return result;
    }

    private static string Clean(string value)
    {
        var buffer = value.ToCharArray();
        for (var index = 0; index < buffer.Length; index++)
        {
            if (char.IsControl(buffer[index]))
            {
                buffer[index] = ' ';
            }
        }

        return new string(buffer);
    }

    private static string CleanBody(string value)
    {
        var buffer = value.ToCharArray();
        for (var index = 0; index < buffer.Length; index++)
        {
            if (buffer[index] != '\n' && char.IsControl(buffer[index]))
            {
                buffer[index] = ' ';
            }
        }

        return new string(buffer);
    }
}
