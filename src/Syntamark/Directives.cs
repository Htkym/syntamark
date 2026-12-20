using System;
using System.Collections.Generic;
using System.Linq;

namespace Syntamark;

internal static class Directives
{
    public static IReadOnlyList<string> AdmonitionKinds { get; } =
    [
        "note",
        "tip",
        "info",
        "warning",
        "danger",
        "caution",
        "important",
    ];

    public static bool IsAdmonitionName(string name) =>
        AdmonitionKinds.Contains(name, StringComparer.Ordinal);

    public static bool TryParseAlertName(string name, out string kind)
    {
        foreach (var candidate in AdmonitionKinds)
        {
            if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
            {
                kind = candidate;
                return true;
            }
        }

        kind = string.Empty;
        return false;
    }

    public static string DefaultTitle(string kind) => kind;
}
