namespace MasterHub.Core.Integrations;

/// <summary>How many people watch a stream now; nobody while it is not live.</summary>
public sealed record StreamAudience(bool IsLive, int Viewers);
