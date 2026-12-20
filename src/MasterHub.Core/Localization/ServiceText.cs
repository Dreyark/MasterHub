namespace MasterHub.Core.Localization;

/// <summary>What the integrations tell the user (keys <c>Msg_…</c>), in the language of the app.</summary>
public static class ServiceText
{
    public static string Of(string name) => LocalizationService.Instance.GetString("Msg_" + name, name);

    public static string Of(string name, params object?[] args) => string.Format(Of(name), args);
}
