namespace MasterHub.Core.SystemControl;

/// <summary>The test copy never starts with Windows, and it leaves the entry of the app in use alone.</summary>
public sealed class NoStartupService : IStartupService
{
    public bool IsRunAtStartupEnabled() => false;
    public bool SetRunAtStartup(bool enable, bool startMinimized = true) => false;
    public string GetStartupExecutablePath() => "";
}
