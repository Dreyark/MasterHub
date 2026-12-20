using MasterHub.Cli;
using MasterHub.Core.Api;
using MasterHub.Core.Api.Client;
using MasterHub.Core.Profiles;
using MasterHub.Core.Security;
using MasterHub.Core.Status;

namespace MasterHub.Tests;

/// <summary>T-25: <c>masterhub-cli app-state</c>, against a real loopback server.</summary>
public sealed class AppStateCliTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_appstate_" + Guid.NewGuid().ToString("N"));
    private readonly SecretProtectionService _protection = new();
    private readonly StatusBoard _board = new();
    private readonly LocalApiServer _server;

    public AppStateCliTests()
    {
        var profiles = new ProfileService(_dir, _protection);
        _server = new LocalApiServer(profiles, _protection, options: new LocalApiOptions { PreferredPort = 0, BaseDirectory = _dir }) { Status = _board };
        _server.Start();
    }

    public void Dispose()
    {
        _server.Dispose();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private async Task<(int Code, string Error)> Run(params string[] args)
    {
        var cli = new CliRunner(() => new LocalApiClient(ApiConnection.Read(_dir, _protection)));
        var error = new StringWriter();
        int code = await cli.RunAsync(args, new StringWriter(), error);
        return (code, error.ToString());
    }

    [Fact]
    public async Task TwoJobsOfOneScript_StayNextToEachOther_AndClearRemovesBoth()
    {
        Assert.Equal(0, (await Run("app-state", "ci", "working", "--id", "build", "--label", "Build 12")).Code);
        Assert.Equal(0, (await Run("app-state", "ci", "waiting", "--id", "deploy")).Code);
        Assert.Equal(0, (await Run("app-state", "ci", "done", "--id", "build")).Code);

        Assert.Equal(new[] { ("deploy", AppState.Waiting), ("build", AppState.Done) }, _board.Items.Select(i => (i.Id, i.State)));

        Assert.Equal(0, (await Run("app-state", "ci", "--clear")).Code);
        Assert.Empty(_board.Items);
    }

    [Theory]
    [InlineData("app-state", "ci")]
    [InlineData("app-state", "ci", "busy")]
    [InlineData("app-state", "claude", "done")]
    [InlineData("app-state", "ci", "done", "--clear")]
    public async Task AWrongCall_ChangesNothing(params string[] args)
    {
        var result = await Run(args);

        Assert.Equal(1, result.Code);
        Assert.StartsWith("error", result.Error);
        Assert.Empty(_board.Items);
    }

    [Fact]
    public async Task ASource_HoldsAtMostFiftyItems_AlsoWhenTheyComeOneByOne()
    {
        for (int i = 0; i < StatusRequests.MaxItems; i++) Assert.Equal(0, (await Run("app-state", "ci", "idle", "--id", "j" + i)).Code);

        Assert.Equal(1, (await Run("app-state", "ci", "idle", "--id", "one-too-many")).Code);
        Assert.Equal(0, (await Run("app-state", "ci", "done", "--id", "j0")).Code);   // an existing item still updates
        Assert.Equal(StatusRequests.MaxItems, _board.Items.Count);
    }
}
