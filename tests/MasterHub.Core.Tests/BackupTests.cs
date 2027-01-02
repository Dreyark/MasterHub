using System.Text.Json.Nodes;
using MasterHub.Core.Profiles;
using MasterHub.Core.Profiles.Backup;
using MasterHub.Core.Security;

namespace MasterHub.Core.Tests;

/// <summary>T-02: snapshots, restore, retention, corrupt-file quarantine and the schema-version migration chain.</summary>
public sealed class BackupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_backup_" + Guid.NewGuid().ToString("N"));

    private sealed class PlainProtection : ISecretProtectionService
    {
        public bool IsProtected(string? value) => false;
        public string? Protect(string? plainText) => plainText;
        public string? Unprotect(string? cipherText) => cipherText;
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private ProfileService Create(ProfileMigrator? migrator = null) => new(_dir, new PlainProtection(), migrator);

    private string ProfilePath(string id) => Path.Combine(_dir, "profiles", id + ".json");

    // ── snapshots ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Snapshot_ThenRestore_RoundTripsAndDropsLaterProfiles()
    {
        var svc = Create();
        var keep = svc.CreateProfile("Keep", setAsActive: false);

        var snap = svc.Backups.CreateSnapshot("manual");
        Assert.NotNull(snap);
        Assert.Equal("manual", snap!.Reason);
        Assert.Equal(2, snap.ProfileCount); // default + Keep

        var later = svc.CreateProfile("Later", setAsActive: false);
        keep.Name = "Changed";
        svc.SaveProfile(keep);

        Assert.True(svc.RestoreBackup(snap.Name));

        var all = svc.GetAllProfiles();
        Assert.DoesNotContain(all, p => p.Id == later.Id);
        Assert.Equal("Keep", all.Single(p => p.Id == keep.Id).Name);
    }

    [Fact]
    public void Restore_TakesBeforeRestoreSnapshot_SoItCanBeUndone()
    {
        var svc = Create();
        var snap = svc.Backups.CreateSnapshot("manual")!;
        var added = svc.CreateProfile("Added after", setAsActive: false);

        Assert.True(svc.RestoreBackup(snap.Name));
        Assert.DoesNotContain(svc.GetAllProfiles(), p => p.Id == added.Id);

        var undo = svc.Backups.List().First(b => b.Reason == "before-restore");
        Assert.True(svc.RestoreBackup(undo.Name));
        Assert.Contains(svc.GetAllProfiles(), p => p.Id == added.Id);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("..\\profiles")]
    [InlineData("../profiles")]
    [InlineData("a/b")]
    [InlineData("C:\\Windows")]
    [InlineData("")]
    [InlineData("does-not-exist")]
    public void Restore_RejectsUnsafeOrUnknownNames(string name)
    {
        var svc = Create();
        svc.Backups.CreateSnapshot("manual");
        Assert.False(svc.RestoreBackup(name));
        Assert.False(svc.Backups.Delete(name));
        Assert.True(File.Exists(ProfilePath("default")));
    }

    [Fact]
    public void Restore_IgnoresUnsafeFileNamesInsideASnapshot()
    {
        var svc = Create();
        var snap = svc.Backups.CreateSnapshot("manual")!;
        File.WriteAllText(Path.Combine(snap.FullPath, "profiles", "bad name.json"), "{}");

        Assert.True(svc.RestoreBackup(snap.Name));
        Assert.False(File.Exists(Path.Combine(_dir, "profiles", "bad name.json")));
    }

    [Fact]
    public void Snapshots_SameSecond_GetUniqueFolders()
    {
        var svc = Create();
        var a = svc.Backups.CreateSnapshot("manual")!;
        var b = svc.Backups.CreateSnapshot("manual")!;
        Assert.NotEqual(a.Name, b.Name);
        Assert.Equal("manual", b.Reason); // counter suffix is not part of the reason
    }

    [Fact]
    public void Reason_IsSanitisedAndShortened()
    {
        Assert.Equal("a-b-c", BackupService.SanitizeReason("a/b\\c"));
        Assert.Equal(30, BackupService.SanitizeReason(new string('x', 80)).Length);
        Assert.Equal("manual", BackupService.SanitizeReason("   "));
    }

    [Fact]
    public void Retention_KeepsOnlyNewest30()
    {
        var svc = Create();
        for (int i = 0; i < BackupService.MaxSnapshots + 5; i++)
        {
            Assert.NotNull(svc.Backups.CreateSnapshot("manual"));
        }
        Assert.Equal(BackupService.MaxSnapshots, svc.Backups.List().Count);
    }

    [Fact]
    public void RestoringTheOldestOfThirty_BringsItBack_AndKeepsIt()
    {
        var (backups, file) = Thirty();
        var oldest = backups.List()[^1];

        Assert.True(backups.Restore(oldest.Name));

        Assert.Equal("{\"v\":0}", File.ReadAllText(file));
        Assert.True(Directory.Exists(oldest.FullPath));
        Assert.Equal("before-restore", backups.List()[0].Reason);
        Assert.Equal("{\"v\":29}", File.ReadAllText(Path.Combine(backups.List()[0].FullPath, "profiles", "mine.json")));
    }

    [Fact]
    public void Restore_WithoutASafetyCopy_ChangesNothing()
    {
        var (backups, file) = Thirty();
        string target = backups.List()[3].Name;
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))   // another program holds the profile: it cannot be copied
            Assert.False(backups.Restore(target));

        Assert.Equal("{\"v\":29}", File.ReadAllText(file));
        Assert.DoesNotContain(backups.List(), b => b.Reason == "before-restore");
    }

    /// <summary>A full set of daily backups of one profile whose text counts up from 0 to 29.</summary>
    private (BackupService Backups, string File) Thirty()
    {
        string file = ProfilePath("mine");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var now = new DateTime(2026, 11, 1, 12, 0, 0);
        var backups = new BackupService(_dir, () => now);
        for (int i = 0; i < BackupService.MaxSnapshots; i++)
        {
            File.WriteAllText(file, $"{{\"v\":{i}}}");
            backups.CreateSnapshot("daily");
            now = now.AddDays(1);
        }
        return (backups, file);
    }

    [Fact]
    public void DailySnapshot_OnlyWhenNewestIsOlderThan24Hours()
    {
        var clock = new DateTime(2026, 11, 13, 9, 0, 0);
        Directory.CreateDirectory(Path.Combine(_dir, "profiles"));
        File.WriteAllText(ProfilePath("default"), """{"Id":"default","Name":"x","IsDefault":true}""");

        var backups = new BackupService(_dir, () => clock);
        Assert.NotNull(backups.EnsureDailySnapshot());          // none yet
        clock = clock.AddHours(23);
        Assert.Null(backups.EnsureDailySnapshot());             // younger than 24 h
        clock = clock.AddHours(2);
        var second = backups.EnsureDailySnapshot();             // 25 h after the first
        Assert.NotNull(second);
        Assert.Equal("daily", second!.Reason);
    }

    [Fact]
    public void Snapshot_WithNothingToBackUp_ReturnsNull()
    {
        Assert.Null(new BackupService(_dir).CreateSnapshot("manual"));
    }

    [Fact]
    public void Snapshot_IsMirroredToTheConfiguredFolder()
    {
        string mirror = Path.Combine(_dir, "mirror");
        Directory.CreateDirectory(Path.Combine(_dir, "profiles"));
        File.WriteAllText(ProfilePath("default"), """{"Id":"default"}""");

        var snap = new BackupService(_dir, mirrorPath: () => mirror).CreateSnapshot("manual")!;

        Assert.True(File.Exists(Path.Combine(mirror, snap.Name, "profiles", "default.json")));
    }

    [Fact]
    public void DeleteAndImport_TakeSnapshotsFirst()
    {
        var svc = Create();
        var p = svc.CreateProfile("Doomed", setAsActive: false);
        svc.DeleteProfile(p.Id);
        Assert.Contains(svc.Backups.List(), b => b.Reason == "before-delete");

        svc.ImportProfileFromJson("""{"Id":"imp1","Name":"Imported"}""");
        Assert.Contains(svc.Backups.List(), b => b.Reason == "before-import");

        // the deleted profile can be brought back from the "before-delete" snapshot
        var snap = svc.Backups.List().First(b => b.Reason == "before-delete");
        Assert.True(svc.RestoreBackup(snap.Name));
        Assert.Contains(svc.GetAllProfiles(), x => x.Id == p.Id);
    }

    // ── corrupt files ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void CorruptProfile_IsQuarantinedNotDeleted_AndOthersStillLoad()
    {
        var svc = Create();
        var good = svc.CreateProfile("Good", setAsActive: false);
        File.WriteAllText(ProfilePath("broken"), "{ this is not json");

        var all = svc.GetAllProfiles();

        Assert.Contains(all, p => p.Id == good.Id);
        Assert.False(File.Exists(ProfilePath("broken")));
        var quarantined = Assert.Single(svc.QuarantinedFiles);
        Assert.Contains(".corrupt-", quarantined);
        Assert.Equal("{ this is not json", File.ReadAllText(quarantined));

        // a second read does not quarantine again
        svc.GetAllProfiles();
        Assert.Single(svc.QuarantinedFiles);
    }

    [Fact]
    public void CorruptSettings_IsQuarantined_AndNotOverwrittenSilently()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "settings.json"), "\0\0 garbage");

        var svc = Create();
        svc.SaveAppSettings(new AppSettingsModel { LanguageCode = "en" });

        Assert.Contains(svc.QuarantinedFiles, f => f.Contains("settings.json.corrupt-"));
        Assert.Equal("\0\0 garbage", File.ReadAllText(svc.QuarantinedFiles.First(f => f.Contains("settings.json.corrupt-"))));
        Assert.Equal("en", Create().GetAppSettings().LanguageCode);
    }

    [Fact]
    public void LockedProfile_IsSkippedNotQuarantined()
    {
        var svc = Create();
        var p = svc.CreateProfile("Locked", setAsActive: false);

        using (new FileStream(ProfilePath(p.Id), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.DoesNotContain(svc.GetAllProfiles(), x => x.Id == p.Id);
        }

        Assert.Empty(svc.QuarantinedFiles);
        Assert.Contains(svc.GetAllProfiles(), x => x.Id == p.Id);
    }

    // ── files another program holds ─────────────────────────────────────────────────────────

    [Fact]
    public void AProfileThatCannotBeReadRightNow_IsNeverReplacedByAnEmptyOne()
    {
        var svc = Create();
        var mine = svc.GetActiveProfile();
        mine.Name = "Mine";
        svc.SaveProfile(mine);
        string path = ProfilePath(mine.Id);
        string before = File.ReadAllText(path);

        ProfileModel standIn, atStart;
        // a virus scanner or a sync program: nobody else may read, but the file may be replaced
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Delete))
        {
            standIn = svc.GetActiveProfile();
            atStart = Create().GetActiveProfile();
        }

        Assert.NotEqual(mine.Id, standIn.Id);   // saving the stand-in would not touch the real one either
        Assert.NotEqual(mine.Id, atStart.Id);
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Equal("Mine", svc.GetActiveProfile().Name);
        Assert.Equal("Mine", Create().GetActiveProfile().Name);
        Assert.Single(svc.GetAllProfiles());
    }

    // ── the way back to an earlier version (T-32) ──────────────────────────────────────────

    private ProfileService Start(string version) => new(_dir, new PlainProtection(), null, new Version(version));

    private List<string> WayBack(ProfileService svc) => svc.Backups.List().Select(b => b.Reason).Where(r => r.StartsWith("last-state-of-")).ToList();

    [Fact]
    public void ADifferentVersion_KeepsTheStateOfTheLastOne_InBothDirections()
    {
        var first = Start("0.5.0.0");
        Assert.Empty(WayBack(first));                 // a new installation is not an update
        var profile = first.CreateProfile("Mine");
        Assert.Empty(WayBack(Start("0.5.0.0")));      // the same version again

        var newer = Start("0.6.0.0");
        Assert.Equal(new[] { "last-state-of-0-5-0" }, WayBack(newer));
        profile.Name = "Changed by 0.6";
        newer.SaveProfile(profile);
        newer.SaveAppSettings(newer.GetAppSettings());

        var back = Start("0.5.0.0");                  // the older one starts on what the newer one wrote
        Assert.Equal(new[] { "last-state-of-0-5-0", "last-state-of-0-6-0" }, WayBack(back).Order());

        Assert.True(back.RestoreBackup(back.Backups.List().Single(b => b.Reason == "last-state-of-0-5-0").Name));
        Assert.Contains(back.GetAllProfiles(), p => p.Name == "Mine");
        Assert.Equal(2, WayBack(Start("0.5.0.0")).Count);   // the restored settings are stamped with the running version
    }

    [Theory]
    [InlineData("""{"AppSettings":{"WhatsNewSeenVersion":"0.4.0"}}""", "last-state-of-0-4-0")]
    [InlineData("""{"AppSettings":{"LastRunVersion":"0.4.2","WhatsNewSeenVersion":"0.4.0"}}""", "last-state-of-0-4-2")]
    [InlineData("""{"AppSettings":{"LastRunVersion":"..\\\\x"}}""", "last-state-of-earlier")]
    [InlineData("""{"AppSettings":[1]}""", "last-state-of-earlier")]
    [InlineData("not json", "last-state-of-earlier")]
    public void SettingsOfVersionsBeforeThisFeature_AreKeptToo(string settings, string expected)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "settings.json"), settings);

        var svc = Start("0.5.0.0");

        Assert.Equal(new[] { expected }, WayBack(svc));
        var kept = svc.Backups.List().Single(b => b.Reason == expected);
        Assert.Equal(settings, File.ReadAllText(Path.Combine(kept.FullPath, "settings.json")));   // exactly as it was
    }

    [Fact]
    public void TheWayBack_IsNotPrunedAwayByOtherBackups()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "settings.json"), "{}");
        var now = new DateTime(2026, 1, 1);
        var backups = new BackupService(_dir, () => now);
        for (int i = 0; i < 5; i++) { now = now.AddDays(1); backups.CreateSnapshot(VersionBackup.ReasonFor($"0.{i}.0")); }
        for (int i = 0; i < BackupService.MaxSnapshots + 5; i++) { now = now.AddDays(1); backups.CreateSnapshot("daily"); }

        var left = backups.List();
        Assert.Equal(new[] { "last-state-of-0-4-0", "last-state-of-0-3-0", "last-state-of-0-2-0" }, left.Where(VersionBackup.Is).Select(b => b.Reason));
        Assert.Equal(BackupService.MaxSnapshots, left.Count(b => b.Reason == "daily"));
        Assert.Equal("0.4.0", VersionBackup.VersionOf(VersionBackup.Newest(left)!.Reason));
        Assert.Null(VersionBackup.VersionOf("last-state-of-earlier"));
        Assert.Null(VersionBackup.VersionOf("daily"));
    }

    [Fact]
    public void AFileOfANewerFormat_IsNotImported_AndNothingIsLost()
    {
        var svc = Create();
        string file = Path.Combine(_dir, "from-the-future.json");
        File.WriteAllText(file, """{"SchemaVersion":2,"Id":"future","Name":"Future","NewThing":{"A":1}}""");

        Assert.Throws<NewerProfileException>(() => svc.ReadProfileFile(file));
        Assert.Throws<NewerProfileException>(() => svc.ImportProfileFromJson(File.ReadAllText(file)));
        Assert.DoesNotContain(svc.GetAllProfiles(), p => p.Name.StartsWith("Future"));
        Assert.Throws<System.Text.Json.JsonException>(() => svc.ImportProfileFromJson("""{"Id":"a","Id":"b"}"""));
    }

    [Fact]
    public void AnOldFile_IsUpgradedOnImport()
    {
        var svc = Create(new ProfileMigrator([new RenameKeyMigration()], targetVersion: 2));
        Assert.Equal("From the past", svc.ImportProfileFromJson("""{"Id":"old2","Title":"From the past"}""").Name);
    }

    [Fact]
    public void AProfileOfANewerFormatOnThisPc_IsSavedInTheFormatOfThisVersion()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "profiles"));
        File.WriteAllText(ProfilePath("p"), """{"SchemaVersion":7,"Id":"p","Name":"P","IsDefault":true}""");
        var svc = Create();
        svc.SaveProfile(svc.GetAllProfiles().Single());

        // otherwise the newer version would take it for its own format and not upgrade it again
        Assert.Equal(ProfileMigrator.CurrentVersion, ProfileMigrator.ReadVersion(JsonNode.Parse(File.ReadAllText(ProfilePath("p")))!.AsObject()));
    }

    // ── schema version & migrations ────────────────────────────────────────────────────────

    private sealed class RenameKeyMigration : IProfileMigration
    {
        public int FromVersion => 1;

        public void Migrate(JsonObject profile)
        {
            // frozen v1 fixture used a field called "Title"; v2 calls it "Name"
            if (profile.Remove("Title", out var title)) profile["Name"] = title;
        }
    }

    [Fact]
    public void MissingSchemaVersion_IsVersion1_AndNewProfilesAreStamped()
    {
        Assert.Equal(1, ProfileMigrator.ReadVersion(new JsonObject { ["Id"] = "x" }));

        var svc = Create();
        var json = JsonNode.Parse(File.ReadAllText(ProfilePath("default")))!.AsObject();
        Assert.Equal(ProfileMigrator.CurrentVersion, (int)json["SchemaVersion"]!);
    }

    [Fact]
    public void Migration_RunsOnLoad_AfterASnapshot_AndRewritesTheFile()
    {
        // 1) a "v1" profile written by an older app: no SchemaVersion, old field name
        Directory.CreateDirectory(Path.Combine(_dir, "profiles"));
        File.WriteAllText(ProfilePath("old1"), """{"Id":"old1","Title":"From the past","IsDefault":true}""");

        // 2) the app now targets schema 2
        var migrator = new ProfileMigrator(new IProfileMigration[] { new RenameKeyMigration() }, targetVersion: 2);
        var svc = Create(migrator);

        var loaded = svc.GetAllProfiles().Single(p => p.Id == "old1");
        Assert.Equal("From the past", loaded.Name);
        Assert.Equal(2, loaded.SchemaVersion);

        var onDisk = JsonNode.Parse(File.ReadAllText(ProfilePath("old1")))!.AsObject();
        Assert.Equal(2, (int)onDisk["SchemaVersion"]!);
        Assert.False(onDisk.ContainsKey("Title"));

        // the snapshot holds the untouched v1 file
        var snap = svc.Backups.List().First(b => b.Reason == "before-migration");
        string original = File.ReadAllText(Path.Combine(snap.FullPath, "profiles", "old1.json"));
        Assert.Contains("\"Title\"", original);
    }

    [Fact]
    public void Migrator_ThrowsWhenAStepIsMissing()
    {
        var migrator = new ProfileMigrator(Array.Empty<IProfileMigration>(), targetVersion: 3);
        Assert.Throws<InvalidOperationException>(() => migrator.Apply(new JsonObject()));
    }
}
