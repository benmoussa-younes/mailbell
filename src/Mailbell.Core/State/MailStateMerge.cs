// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Mailbell.Core.State;

public static class MailStateMerge
{
    public static MailState Merge(MailState baseline, MailState desired, MailState current)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(desired);
        ArgumentNullException.ThrowIfNull(current);

        return new MailState
        {
            Initialized = desired.Initialized != baseline.Initialized
                ? desired.Initialized
                : current.Initialized,
            KnownIds = MergeList(baseline.KnownIds, desired.KnownIds, current.KnownIds),
            ReadIds = MergeList(baseline.ReadIds, desired.ReadIds, current.ReadIds),
            DeletedIds = MergeList(baseline.DeletedIds, desired.DeletedIds, current.DeletedIds),
        };
    }

    private static List<string> MergeList(
        List<string> baseline,
        List<string> desired,
        List<string> current)
    {
        var baselineSet = new HashSet<string>(baseline, StringComparer.Ordinal);
        var desiredSet = new HashSet<string>(desired, StringComparer.Ordinal);
        var result = new List<string>(current.Count + desired.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in current)
        {
            if (baselineSet.Contains(id) && !desiredSet.Contains(id))
            {
                continue;
            }

            if (seen.Add(id))
            {
                result.Add(id);
            }
        }

        foreach (var id in desired)
        {
            if (!baselineSet.Contains(id) && seen.Add(id))
            {
                result.Add(id);
            }
        }

        return result;
    }
}
