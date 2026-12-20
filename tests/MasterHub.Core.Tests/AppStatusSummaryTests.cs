using MasterHub.Core.Status;

namespace MasterHub.Tests;

/// <summary>Which of the reported items a status key shows (T-25).</summary>
public sealed class AppStatusSummaryTests
{
    private static readonly DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static StatusItem Item(string source, string id, AppState state, int age = 0, string? label = null) =>
        new(source, id, state, label, null, null, Now.AddSeconds(-age));

    private static readonly StatusItem[] Items =
    {
        Item("build", "main", AppState.Done), Item("claude", "a", AppState.Working, label: "site"),
        Item("claude", "b", AppState.Waiting, 60, "api"), Item("claude", "c", AppState.Waiting, 5, "app"),
    };

    [Theory]
    [InlineData("", AppState.Waiting, "app", 2)]
    [InlineData("CLAUDE", AppState.Waiting, "app", 2)]
    [InlineData("claude/a", AppState.Working, "site", 1)]
    [InlineData("build", AppState.Done, "main", 1)]
    public void TheMostUrgent_Newest_IsShown(string parameter, AppState state, string label, int count)
    {
        var summary = AppStatusSummary.For(Items, parameter);

        Assert.True(summary.Found);
        Assert.Equal((state, label, count), (summary.State, summary.Label, summary.Count));
    }

    [Theory]
    [InlineData("nothing")]
    [InlineData("claude/zz")]
    public void WhatNobodyReports_IsSaidToBeMissing(string parameter) => Assert.False(AppStatusSummary.For(Items, parameter).Found);
}
