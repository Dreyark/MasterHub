using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Profiles;

namespace MasterHub.Core.Integrations.Kick;

/// <summary>Keeps a Kick sign-in alive: hands out the stored token and renews it when Kick no longer takes it.</summary>
public interface IKickTokenSource
{
    /// <summary>The token to use now; empty when there is none.</summary>
    string Current { get; }

    /// <summary>Kick turned this token down: a new one, or <c>null</c> when it cannot be renewed.</summary>
    Task<string?> RefreshAsync(string stale, CancellationToken ct = default);
}

/// <inheritdoc />
public sealed class KickTokenSource : IKickTokenSource
{
    private readonly IProfileService _profiles;
    private readonly KickSignIn _signIn;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public KickTokenSource(IProfileService profiles, KickSignIn signIn)
    {
        _profiles = profiles;
        _signIn = signIn;
    }

    public string Current => _profiles.GetKickSettings().AuthToken?.Trim() ?? "";

    public async Task<string?> RefreshAsync(string stale, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var settings = _profiles.GetKickSettings();
            string current = Current;
            if (current != stale) return current.Length > 0 ? current : null;   // another call renewed it while this one waited
            if (string.IsNullOrEmpty(settings.RefreshToken)) return null;       // pasted by hand

            var tokens = await _signIn.RefreshAsync(settings.ClientId, settings.ClientSecret, settings.RefreshToken, ct);
            if (tokens == null) return null;

            // the new renewal token goes to disk before anything uses the new access token; Kick may keep the old one
            settings.AuthToken = tokens.AccessToken;
            if (tokens.RefreshToken.Length > 0) settings.RefreshToken = tokens.RefreshToken;
            _profiles.SaveKickSettings(settings);
            return tokens.AccessToken;
        }
        finally { _gate.Release(); }
    }
}
