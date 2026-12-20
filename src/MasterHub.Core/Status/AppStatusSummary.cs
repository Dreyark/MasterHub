using System;
using System.Collections.Generic;
using System.Linq;

namespace MasterHub.Core.Status;

/// <summary>
/// What a status key shows (T-25): the most urgent of the items it watches, and how many others are in the same state.
/// The key's parameter picks them: empty = everything, <c>source</c> = one app, <c>source/id</c> = one item.
/// </summary>
/// <param name="Found">Nothing matches (the app has not reported yet, or its items expired): <c>false</c>.</param>
public sealed record AppStatusSummary(bool Found, AppState State, string Label, string Detail, int Count)
{
    private static readonly AppStatusSummary Nothing = new(false, AppState.Offline, "", "", 0);

    public static AppStatusSummary For(IReadOnlyList<StatusItem> items, string? parameter)
    {
        string wanted = parameter?.Trim() ?? "";
        int slash = wanted.IndexOf('/');
        string source = slash < 0 ? wanted : wanted[..slash].Trim();
        string id = slash < 0 ? "" : wanted[(slash + 1)..].Trim();

        var matching = items.Where(i =>
                (source.Length == 0 || string.Equals(i.Source, source, StringComparison.OrdinalIgnoreCase)) &&
                (id.Length == 0 || string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(i => StatusBoard.Rank(i.State)).ThenByDescending(i => i.UpdatedAt).ToList();
        if (matching.Count == 0) return Nothing;

        var first = matching[0];
        return new AppStatusSummary(true, first.State, first.Label is { Length: > 0 } label ? label : first.Id,
            first.Value is { Length: > 0 } value ? value : first.Text ?? "", matching.Count(i => i.State == first.State));
    }
}
