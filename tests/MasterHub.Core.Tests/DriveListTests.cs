using System;
using System.Collections.Generic;
using MasterHub.Core.Monitoring;

namespace MasterHub.Core.Tests;

/// <summary>A mapped drive whose server is off takes some 20 s to answer: the app's start must not wait for it.</summary>
public sealed class DriveListTests
{
    [Fact]
    public void NetworkDrives_AreAskedInTheBackground_AndAddedWhenTheyAnswer()
    {
        var asked = new List<string>();
        var published = new List<List<string>>();
        Action? later = null;

        SystemMonitorService.ListDrives(new[] { "C:", "X:", "D:" }, d => d == "X:",
            d => { asked.Add(d); return d; }, published.Add, work => later = work);

        Assert.Equal(new[] { "C:", "D:" }, asked);          // the network drive was not touched
        Assert.Equal(new[] { "C:", "D:" }, Assert.Single(published));

        later!();
        Assert.Equal(new[] { "C:", "X:", "D:" }, published[^1]);
    }

    [Fact]
    public void WithoutNetworkDrives_NothingRunsInTheBackground()
    {
        SystemMonitorService.ListDrives(new[] { "C:", "E:" }, _ => false, d => d == "E:" ? null : d,
            list => Assert.Equal(new[] { "C:" }, list), _ => Assert.Fail("nothing to do later"));
    }
}
