using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Integrations.JetKvm;
using MasterHub.Core.Native;
using MasterHub.Core.Profiles;
using MasterHub.Core.Security;
using MasterHub.Core.SystemControl;
using Xunit;

namespace MasterHub.Core.Tests;

/// <summary>Defects B-01, B-03, B-05, B-06, B-07 and B-08 of the backlog.</summary>
public sealed class DefectFixTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_defects_" + Guid.NewGuid().ToString("N"));

    public DefectFixTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    // ---- B-03 ----

    /// <summary>Encrypts with a "user" tag; a blob of another user cannot be read, like a settings file from another PC.</summary>
    private sealed class UserProtection(string user) : ISecretProtectionService
    {
        public bool Broken;
        public bool IsProtected(string? value) => value?.StartsWith("enc:v1:") == true;

        public string? Protect(string? plainText)
        {
            if (string.IsNullOrEmpty(plainText) || IsProtected(plainText)) return plainText;
            if (Broken) throw new CryptographicException("no DPAPI");
            return $"enc:v1:{user}:{plainText}";
        }

        public string? Unprotect(string? cipherText)
        {
            if (!IsProtected(cipherText)) return cipherText;
            return cipherText!.StartsWith($"enc:v1:{user}:") ? cipherText[$"enc:v1:{user}:".Length..] : "";
        }
    }

    private string Stored(string section, string field)
        => JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, "settings.json")))![section]![field]!.GetValue<string>();

    [Fact]
    public void ASecretThisAccountCannotRead_SurvivesSaving()
    {
        var first = new ProfileService(_dir, new UserProtection("anna"));
        first.SaveObsSettings(new ObsSettingsModel { Password = "hunter2" });
        var profile = first.GetActiveProfile();
        profile.ObsPassword = "of-the-profile";
        first.SaveProfile(profile);

        var other = new ProfileService(_dir, new UserProtection("bob"));
        Assert.Equal("", other.GetObsSettings().Password);
        other.SaveObsSettings(other.GetObsSettings());
        other.SaveProfile(other.GetActiveProfile());

        var again = new ProfileService(_dir, new UserProtection("anna"));
        Assert.Equal("hunter2", again.GetObsSettings().Password);
        Assert.Equal("of-the-profile", again.GetActiveProfile().ObsPassword);
    }

    [Fact]
    public void AReadableSecret_CanStillBeCleared()
    {
        var service = new ProfileService(_dir, new UserProtection("anna"));
        service.SaveObsSettings(new ObsSettingsModel { Password = "hunter2" });
        service.SaveObsSettings(new ObsSettingsModel { Password = "" });
        Assert.Equal("", Stored("ObsSettings", "Password"));
    }

    [Fact]
    public void WhenEncryptionFails_NothingIsWrittenInPlainText()
    {
        var protection = new UserProtection("anna");
        var service = new ProfileService(_dir, protection);
        service.SaveObsSettings(new ObsSettingsModel { Password = "old-one" });

        protection.Broken = true;
        service.SaveObsSettings(new ObsSettingsModel { Password = "new-secret" });

        Assert.DoesNotContain("new-secret", File.ReadAllText(Path.Combine(_dir, "settings.json")));
        Assert.Equal("enc:v1:anna:old-one", Stored("ObsSettings", "Password"));

        var profile = service.GetActiveProfile();
        profile.TwitchOAuthToken = "token-secret";
        Assert.Throws<InvalidOperationException>(() => service.SaveProfile(profile));
    }

    // ---- B-05 ----

    [Fact]
    public void AShortReport_LeavesNoBytesOfTheLongerOneBefore()
    {
        var buffer = new byte[8];
        Assert.Equal(6, MasterHubDeviceHandle.CopyReport([1, 2, 3, 4, 5, 6], buffer));
        Assert.Equal(2, MasterHubDeviceHandle.CopyReport([9, 9], buffer));
        Assert.Equal(new byte[] { 9, 9, 0, 0, 0, 0, 0, 0 }, buffer);
    }

    // ---- B-06 ----

    private sealed class Clock : TimeProvider
    {
        public long Ticks;
        public override long GetTimestamp() => Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    [Fact]
    public void ProcessNames_AreLookedUpOnce_UntilTheyGoStale()
    {
        var clock = new Clock();
        int lookups = 0;
        var cache = new ProcessNameCache(pid => $"app{++lookups}", clock);

        Assert.Equal("app1", cache.Get(10));
        Assert.Equal("app1", cache.Get(10));
        clock.Ticks += ProcessNameCache.Lifetime.Ticks;
        Assert.Equal("app2", cache.Get(10));
    }

    // ---- B-07 ----

    [Fact]
    public void SimpleCondition_KeepsAddressesWithColonsWhole()
    {
        var model = ConditionalActionModel.Parse(
            "obs64?OpenWebsite|http://localhost:8080/a?x=1:OpenWebsite|https://example.com/");

        Assert.Equal("obs64", model.Target);
        Assert.Equal(DeckActionType.OpenWebsite, model.IfTrueAction);
        Assert.Equal("http://localhost:8080/a?x=1", model.IfTrueParameter);
        Assert.Equal(DeckActionType.OpenWebsite, model.IfFalseAction);
        Assert.Equal("https://example.com/", model.IfFalseParameter);
    }

    [Fact]
    public void SimpleCondition_WithoutASecondBranch_KeepsTheDriveLetter()
    {
        var model = ConditionalActionModel.Parse(@"obs64?OpenFile|C:\Temp\a.txt");
        Assert.Equal(@"C:\Temp\a.txt", model.IfTrueParameter);
        Assert.Equal(DeckActionType.None, model.IfFalseAction);
    }

    // ---- B-08 ----

    private sealed class FakeClipboard : IClipboardAccess
    {
        public ClipboardKind Kind = ClipboardKind.Text;
        public string Text = "mine";
        public uint Sequence { get; private set; }
        public ClipboardKind Read(out string text) { text = Kind == ClipboardKind.Text ? Text : ""; return Kind; }
        public bool SetText(string text) { Kind = ClipboardKind.Text; Text = text; Sequence++; return true; }
        public void Clear() { Kind = ClipboardKind.Empty; Text = ""; Sequence++; }
    }

    private static (ClipboardPaste Paste, List<string> Pasted, List<Action> Later) Paster(FakeClipboard clipboard)
    {
        var pasted = new List<string>();
        var later = new List<Action>();
        return (new ClipboardPaste(clipboard, () => pasted.Add(clipboard.Text), (_, a) => later.Add(a)), pasted, later);
    }

    [Fact]
    public void Paste_PutsTheUsersTextBack_EvenAfterTwoQuickPresses()
    {
        var clipboard = new FakeClipboard();
        var (paste, pasted, later) = Paster(clipboard);

        Assert.True(paste.TryPaste("one"));
        Assert.True(paste.TryPaste("two"));
        later.ForEach(a => a());

        Assert.Equal(new[] { "one", "two" }, pasted);
        Assert.Equal("mine", clipboard.Text);
    }

    [Fact]
    public void Paste_LeavesWhatWasCopiedMeanwhile()
    {
        var clipboard = new FakeClipboard();
        var (paste, _, later) = Paster(clipboard);

        paste.TryPaste("one");
        clipboard.SetText("copied just now");
        later.ForEach(a => a());

        Assert.Equal("copied just now", clipboard.Text);
    }

    [Fact]
    public void Paste_EmptiesAnEmptyClipboardAgain_AndRefusesToReplaceAPicture()
    {
        var clipboard = new FakeClipboard { Kind = ClipboardKind.Empty, Text = "" };
        var (paste, pasted, later) = Paster(clipboard);
        paste.TryPaste("one");
        later.ForEach(a => a());
        Assert.Equal(ClipboardKind.Empty, clipboard.Kind);

        clipboard.Kind = ClipboardKind.Other;
        uint before = clipboard.Sequence;
        Assert.False(paste.TryPaste("two"));
        Assert.Equal(before, clipboard.Sequence);
        Assert.Single(pasted);
    }

    // ---- B-01 ----

    private static X509Certificate2 SelfSigned()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=jetkvm", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    }

    [Fact]
    public void JetKvm_RemembersTheFirstCertificate_AndRefusesAnotherOne()
    {
        string file = Path.Combine(_dir, "pins.json");
        using var first = SelfSigned();
        using var second = SelfSigned();
        const SslPolicyErrors untrusted = SslPolicyErrors.RemoteCertificateChainErrors;

        Assert.True(new CertificatePins(file).Accept("192.168.1.9:443", first, untrusted));
        var later = new CertificatePins(file);
        Assert.True(later.Accept("192.168.1.9:443", first, untrusted));
        Assert.False(later.Accept("192.168.1.9:443", second, untrusted));
        Assert.True(later.Accept("192.168.1.10:443", second, untrusted));    // another device
        Assert.True(later.Accept("192.168.1.9:443", second, SslPolicyErrors.None));   // one Windows trusts

        later.Forget();
        Assert.True(later.Accept("192.168.1.9:443", second, untrusted));
    }
}
