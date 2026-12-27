using AeroForge.Core;
using System.Text;
using System.Diagnostics;
using System.Net.Http;

string scratch = Path.Combine(AppContext.BaseDirectory, "test-data", Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(scratch);
int passed = 0, failed = 0;
void Assert(bool condition, string reason = "Assertion failed") { if (!condition) throw new Exception(reason); }
void Test(string name, Action body)
{ try { body(); passed++; Console.WriteLine("PASS " + name); } catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex); } }
void Throws(Action action) { try { action(); } catch { return; } throw new Exception("Expected an exception"); }
Change FileChange(string name, string value) => new() { Kind = ChangeKind.File, Target = name, Content = Encoding.UTF8.GetBytes(value), Description = name };
Plan PlanOf(params Change[] changes) => new() { ProfileId = "test", Changes = changes.ToList() };
string NewState() => Path.Combine(scratch, Guid.NewGuid().ToString("N"));

Test("restart markers accept a later NT boot and migrate the legacy GUID by file time", () =>
{
    string path = Path.Combine(NewState(), "pending-restart.json");
    var installation = new DateTime(2026, 11, 22, 1, 0, 0, DateTimeKind.Utc);
    long boot = installation.AddMinutes(-5).ToFileTimeUtc();
    long nextBoot = installation.AddMinutes(5).ToFileTimeUtc();
    JsonFile.Write(path, new { BootTime = boot });
    Assert(!ThemePreparation.RestartCompleted(path, boot));
    Assert(ThemePreparation.RestartCompleted(path, nextBoot));
    JsonFile.Write(path, Guid.NewGuid());
    File.SetLastWriteTimeUtc(path, installation);
    Assert(!ThemePreparation.RestartCompleted(path, boot));
    Assert(ThemePreparation.RestartCompleted(path, nextBoot));
    JsonFile.Write(path, new { BootTime = 0L });
    Assert(!ThemePreparation.RestartCompleted(path, nextBoot));
});
(string Directory,XpThemePack Pack) XpFixture()
{
    string directory=NewState();Directory.CreateDirectory(directory);
    // An original single-pixel magenta icon is sufficient for this resource-only fixture.
    byte[] icon = Convert.FromHexString(
        "00000100010001010000010020003000000016000000" +
        "28000000010000000200000001002000000000000400000000000000000000000000000000000000FF00FFFF00000000");
    byte[] pe=new byte[128];pe[0]=77;pe[1]=90;pe[60]=64;pe[64]=80;pe[65]=69;
    File.WriteAllBytes(Path.Combine(directory,"test.msstyles"),pe);File.WriteAllBytes(Path.Combine(directory,"test.ico"),icon);
    var manifest=new XpPackManifest{Source="unit-test fixture, not a visual style",License="test only",Style="test.msstyles",
        Files=[new("test.msstyles",Hashing.Bytes(pe)),new("test.ico",Hashing.Bytes(icon))],
        Icons=new[]{"computer","documents","network","recycle-empty","recycle-full","programs","settings","search","help","run","shutdown","printers","start"}.ToDictionary(r=>r,_=>"test.ico")};
    return(directory,XpThemePack.Read(manifest,directory));
}

Test("application language defaults to Russian and persists both choices", () =>
{
    string preference = Path.Combine(NewState(), "language.json");
    try
    {
        UiText.LoadLanguage(preference);
        Assert(UiText.Language == "ru" && UiText.Get("NativeMainForm.Appearances") == "Оформления");
        UiText.SaveLanguage("en", preference);
        Assert(UiText.Language == "ru");
        UiText.LoadLanguage(preference);
        Assert(UiText.Language == "en" && UiText.Get("NativeMainForm.Appearances") == "Appearances");
        Assert(UiText.Get("Language.Tab") == "Settings");
        UiText.SaveLanguage("ru", preference);
        UiText.LoadLanguage(preference);
        Assert(UiText.Language == "ru" && UiText.Get("Language.Tab") == "Настройки");
        File.WriteAllText(preference, "{");
        UiText.LoadLanguage(preference);
        Assert(UiText.Language == "ru");
    }
    finally
    {
        UiText.LoadLanguage(NewState());
    }
});

Test("synthetic XP resources restore previous staged state without their source", () =>
{
    var fixture = XpFixture();
    var changes = fixture.Pack.Stage().ToArray();
    var stagedIcon = changes.Single(change => change.Target == "XP/test.ico");
    var backend = new MemoryBackend();
    var prior = ValueState.Desired(FileChange(stagedIcon.Target, "prior staged asset"));
    backend.Write(stagedIcon, prior);
    var journal = new TransactionManager(backend, NewState());
    var receipt = journal.Apply(PlanOf(changes));
    File.Delete(Path.Combine(fixture.Directory, "test.ico"));
    File.Delete(Path.Combine(fixture.Directory, "test.msstyles"));
    Assert(backend.Read(stagedIcon).Fingerprint != prior.Fingerprint);
    Assert(journal.Rollback(receipt.FilePath).Status == "RolledBack");
    Assert(backend.Read(stagedIcon).Fingerprint == prior.Fingerprint);
    Assert(!backend.Read(changes.Single(change => change.Target == "XP/test.msstyles")).Exists);
});

Test("Classic colors and assets build a native profile without critical process modules", () =>
{
    Assert(ClassicAppearance.ColorIndices.Length==ClassicAppearance.Colors95.Length);
    Assert(ClassicAppearance.ColorNames.Length==ClassicAppearance.Colors95.Length);
    Assert(ClassicAppearance.RgbText(ClassicAppearance.Colors95[1])=="0 128 128");
    Assert(ClassicAppearance.RgbText(ClassicAppearance.Colors95[2])=="0 0 128");
    string content=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../content"));
    var store=new ContentStore(content);var catalog=store.Load();
    var shell=new ProfilePlanner(store,catalog).Build("windows95");
    Assert(shell.Blockers.Count==0,string.Join("; ",shell.Blockers));
    Assert(!shell.Modules.Contains("classic-theme-enable")&&!shell.Modules.Contains("basic-themer"));
    var plan=Classic95Profile.Build(content,NewState(),ClassicAppearance.Read());
    Assert(plan.Exclusive && plan.Changes.Count(c=>c.Kind==ChangeKind.ClassicAppearance)==1);
    Assert(plan.Changes.Any(c=>c.Kind==ChangeKind.Wallpaper&&c.Value==""));
    Assert(plan.Changes.Any(c=>c.ValueName=="MenuStyle"&&c.Value=="Classic1"));
    Assert(plan.Changes.Select(c=>c.Identity).Distinct().Count()==plan.Changes.Count);
    var backend=new DesktopBackend(NewState());foreach(var change in plan.Changes)backend.Validate(change);
    Assert(!Classic95Profile.Allows(new(){Kind=ChangeKind.Registry,Target=Classic95Profile.ColorsKey,ValueName="Foreign"}));
});
Test("classic native snapshot ignores only theme-derived caption width", () =>
{
    var original=ClassicAppearance.Read();var bytes=Convert.FromBase64String(original.Metrics);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16),30);
    var derived=original with {Metrics=Convert.ToBase64String(bytes)};
    Assert(ClassicAppearance.StableValue(ClassicAppearance.Serialize(original))==ClassicAppearance.StableValue(ClassicAppearance.Serialize(derived)));
    derived=derived with {Colors=(int[])derived.Colors.Clone()};derived.Colors[1]^=1;
    Assert(ClassicAppearance.StableValue(ClassicAppearance.Serialize(original))!=ClassicAppearance.StableValue(ClassicAppearance.Serialize(derived)));
    var preference=new Change{Kind=ChangeKind.Registry,Target=Classic95Profile.MetricsKey,ValueName="CaptionWidth",ValueKind="String",Value="-270"};
    Assert(Classic95Profile.Allows(preference));
    Assert(ValueState.Desired(preference).Fingerprint!=new ValueState{Exists=true,Kind="String",Value="-450"}.Fingerprint);
});

Test("Classic ACL journals distinguish new logons, not just reused session numbers", () =>
{
    string a="O:BAG:SYD:(A;;CCLCRC;;;S-1-5-5-0-100)(A;;CCDCLCSWRPSDRCWDWO;;;SY)";
    string b=a.Replace("0-100","0-200");
    Assert(ClassicSession.SessionIdentity(a)!=ClassicSession.SessionIdentity(b));
    Assert(ClassicSession.SessionIdentity(a)==ClassicSession.SessionIdentity(ClassicSession.LockReadAccess(a)));
});

Test("Classic session ACL keeps original grants and requires elevation for apply/restore", () =>
{
    string original="O:BAG:SYD:(A;;CCLCRC;;;IU)(A;;CCDCLCSWRPSDRCWDWO;;;SY)";
    var locked=ClassicSession.LockReadAccess(original);
    Assert(locked.Contains("(D;;LC;;;IU)") && locked.Contains("(A;;CCLCRC;;;IU)"));
    if(!WindowsBackend.Inspect().IsAdministrator){
        Throws(()=>new ClassicSession(ClassicSession.ActiveSession).Apply());
        Throws(()=>new ClassicSession(ClassicSession.ActiveSession).Restore());
    }
});

Test("synthetic resource package prepares offline, rejects revocation and survives cache cleanup", () =>
{
    string root = NewState();
    Directory.CreateDirectory(root);
    string archive = Path.Combine(root, "original.zip");
    using (var zip = System.IO.Compression.ZipFile.Open(archive, System.IO.Compression.ZipArchiveMode.Create))
    using (var writer = new StreamWriter(zip.CreateEntry("samples/marker.txt").Open()))
        writer.Write("Synthetic WinMim test material");
    var package = new ResourcePackage("sample", "1", "local:synthetic", Hashing.File(archive), true);
    string cached = Path.Combine(root, "cache");
    var first = new ResourcePackageCache(cached, Path.Combine(root, "prepared"));
    string prepared = first.PrepareAsync(package, archive).GetAwaiter().GetResult();
    Assert(Hashing.File(archive) == package.Sha256);
    File.Delete(archive);
    Assert(first.PrepareAsync(package).GetAwaiter().GetResult() == prepared);
    var second = new ResourcePackageCache(cached, Path.Combine(root, "offline"));
    var revoked = package with { Approved = false };
    Throws(() => second.PrepareAsync(revoked).GetAwaiter().GetResult());
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    Throws(() => second.PrepareAsync(package, token: cancelled.Token).GetAwaiter().GetResult());
    var offline = second.PrepareAsync(package).GetAwaiter().GetResult();
    Assert(File.ReadAllText(Path.Combine(offline, "samples", "marker.txt")) == "Synthetic WinMim test material");
    var backend = new MemoryBackend();
    var journal = new TransactionManager(backend, Path.Combine(root, "journal"));
    var active = FileChange("test-resource", File.ReadAllText(Path.Combine(prepared, "samples", "marker.txt")));
    backend.Write(active, ValueState.Desired(FileChange("test-resource", "original")));
    var receipt = journal.Apply(PlanOf(active));
    first.ClearCachedArchive(revoked);
    Assert(!Directory.EnumerateFiles(cached).Any());
    Assert(File.Exists(Path.Combine(prepared, "samples", "marker.txt")));
    Assert(journal.Rollback(receipt.FilePath).Status == "RolledBack");
    Assert(Encoding.UTF8.GetString(backend.Read(active).Bytes!) == "original");
});

Test("configured synthetic release source caches verified data and reuses it offline", () =>
{
    using var zipBytes = new MemoryStream();
    using (var zip = new System.IO.Compression.ZipArchive(zipBytes, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
    using (var writer = new StreamWriter(zip.CreateEntry("sample.txt").Open()))
        writer.Write("Synthetic approved release");
    byte[] bytes = zipBytes.ToArray();
    string source = "https://github.com/synthetic/fixture/releases/download/v1/example.zip";
    var package = new ResourcePackage("synthetic", "1", source, Hashing.Bytes(bytes), true);
    using var transport = new SyntheticRelease(bytes);
    string root = NewState(), cache = Path.Combine(root, "cache");
    var first = new ResourcePackageCache(cache, Path.Combine(root, "first"), transport);
    first.PrepareAsync(package).GetAwaiter().GetResult();
    Assert(transport.Requests == 1);
    transport.Offline = true;
    var offline = new ResourcePackageCache(cache, Path.Combine(root, "offline"), transport);
    Assert(File.ReadAllText(Path.Combine(offline.PrepareAsync(package).GetAwaiter().GetResult(), "sample.txt")) == "Synthetic approved release");
    Throws(() => offline.PrepareAsync(package with { Approved = false }).GetAwaiter().GetResult());
    Assert(transport.Requests == 1);
});

Test("synthetic resource package rejects traversal and a mismatched hash", () =>
{
    string root=NewState();
    Directory.CreateDirectory(root);
    string archive = Path.Combine(root, "invalid.zip");
    using (var zip = System.IO.Compression.ZipFile.Open(archive, System.IO.Compression.ZipArchiveMode.Create))
    using (var writer = new StreamWriter(zip.CreateEntry("../outside.txt").Open()))
        writer.Write("synthetic");
    string cache = Path.Combine(root, "cache"), prepared = Path.Combine(root, "prepared");
    var service = new ResourcePackageCache(cache, prepared);
    var package = new ResourcePackage("sample", "1", "local:synthetic", Hashing.File(archive), true);
    Throws(() => service.PrepareAsync(package with { Sha256 = new string('0', 64) }, archive).GetAwaiter().GetResult());
    Throws(() => service.PrepareAsync(package, archive).GetAwaiter().GetResult());
    Assert(!File.Exists(Path.Combine(root, "outside.txt")));
    Assert(!Directory.EnumerateFileSystemEntries(prepared).Any());
    Assert(!Directory.EnumerateFileSystemEntries(cache).Any());
});

Test("selection of all targets remains side-effect free", () =>
{
    string[] ids=["windows-95","windows-nt4","windows-98","windows-98se","windows-me","windows-2000","windows-xp","windows-vista","windows-7","windows-8","windows-81","windows-10","windows-11"];
    Assert(AppearanceCatalog.Targets.Select(t=>t.Id).SequenceEqual(ids));
    foreach(var id in ids)
    {
        var first=AppearanceCatalog.Select(id);var second=AppearanceCatalog.Select(id);
        Assert(first==second && !first.ChangesSystem && first.Changes.Count==0);
    }
    Throws(()=>AppearanceCatalog.Select("seven")); // executable profiles cannot enter this selection API
    Throws(()=>AppearanceCatalog.Select("../windows-7"));
    Assert(AppearanceCatalog.Select("windows-7").Target.Mode == AppearanceMode.Seven);
    Assert(AppearanceCatalog.Select("windows-xp").Target.Mode == AppearanceMode.Classic);
    Assert(!AppearanceCatalog.Select("windows-vista").Target.Available);
});

Test("all classic and XP targets build distinct real plans", () =>
{
    string content=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../content"));
    var before=ClassicAppearance.Read();var snapshots=new Dictionary<string,ClassicAppearanceState>();
    var fixture=XpFixture();
    foreach(var theme in ClassicThemes.All){
        Assert(AppearanceCatalog.Select(theme.Id).Target.Available);
        var plan=Classic95Profile.Build(content,NewState(),before,target:theme.Id,xpPack:theme.Xp?fixture.Pack:null);
        Assert(ClassicThemes.FromReceipt(plan.ProfileId)==theme.Id);
        var backend=new DesktopBackend(NewState());foreach(var c in plan.Changes)backend.Validate(c);
        Assert(plan.Changes.Select(c=>c.Identity).Distinct().Count()==plan.Changes.Count);
        Assert(plan.Changes.Any(c=>c.ValueName=="MenuCaption"&&c.Value==theme.Name));
        snapshots[theme.Id]=ClassicAppearance.Parse(plan.Changes.Single(c=>c.Kind is ChangeKind.ClassicAppearance or ChangeKind.XpAppearance).Value!);
        Assert((theme.Id!="windows-95")==plan.Changes.Any(c=>c.Kind==ChangeKind.File&&c.Target.EndsWith("RetroBar.exe")));
        if(theme.Id!="windows-95")Assert(plan.Changes.Any(c=>c.Target=="QuickLaunch/Проводник.lnk"));
    }
    Assert(!snapshots["windows-95"].Gradient && snapshots["windows-98"].Gradient);
    Assert(!snapshots["windows-95"].Colors.SequenceEqual(snapshots["windows-2000"].Colors));
    Assert(snapshots["windows-95"].Metrics!=snapshots["windows-me"].Metrics);
    var xp=Classic95Profile.Build(content,NewState(),before,target:"windows-xp",xpPack:fixture.Pack);
    foreach(var (name,value) in new[]{("LaunchTo","1"),("AlwaysShowMenus","1"),("ShowStatusBar","0"),("AutoCheckSelect","0"),("ListviewShadow","1")})
    {
        var setting=xp.Changes.Single(c=>c.Target==DesktopRegistryPolicy.Advanced&&c.ValueName==name);
        Assert(setting.ValueKind=="DWord"&&setting.Value==value&&DesktopRegistryPolicy.Allows(setting));
    }
    Assert(xp.Changes.Any(c=>c.Target==@"HKCU\Software\OpenShell\StartMenu"&&c.ValueName=="ShowedStyle2"&&c.Value=="1"));
    Assert(xp.Changes.Any(c=>c.Target==DesktopRegistryPolicy.Explorer&&c.ValueName=="AltTabSettings"&&c.Value=="1"));
    Assert(xp.Changes.Any(c=>c.Target==DesktopRegistryPolicy.HiddenDesktopIcons&&c.ValueName=="{20D04FE0-3AEA-1069-A2D8-08002B30309D}"&&c.Value=="0"));
    Assert(xp.Changes.Any(c=>c.Target==DesktopRegistryPolicy.QuickAccess&&c.ValueName=="System.IsPinnedToNameSpaceTree"&&c.Value=="0"));
    Assert(xp.Changes.Any(c=>c.ValueName=="SkinC2"&&c.Value=="Windows XP Luna"));
    Assert(xp.Changes.Any(c=>c.ValueName=="MenuStyle"&&c.Value=="Classic2"));
    Assert(xp.Changes.Any(c=>c.Target==DesktopRegistryPolicy.Shell&&c.ValueName=="RecentPrograms"&&c.Value=="2"),
        "XP profile must set RecentPrograms=2 (RECENT_PROGRAMS_FREQUENT) so left column is populated");
    Assert(xp.Changes.Any(c=>c.Target==DesktopRegistryPolicy.Shell&&c.ValueName=="MaxRecentPrograms"&&c.Value=="6"),
        "XP profile must set MaxRecentPrograms=6");
    Assert(xp.Changes.Any(c=>c.Target==DesktopRegistryPolicy.Shell&&c.ValueName=="MaxMainMenuWidth"&&c.Value=="29"),
        "XP profile must cap MaxMainMenuWidth=29 so right column matches native 190px width without wrapping Recent Documents/Help while wrapping DefaultsItem");
    Assert(!xp.Changes.Any(c => c.Kind == ChangeKind.File && (c.Target.Equals("Pinned/Проводник.lnk", StringComparison.OrdinalIgnoreCase) || c.Target.Equals("Pinned/Windows Explorer.lnk", StringComparison.OrdinalIgnoreCase))),
        "409 XP profile must not duplicate Explorer in Pinned/ (already in Recent/MFU)");
    foreach (var pinned in xp.Changes.Where(c => c.Kind == ChangeKind.File && c.Target.StartsWith("Pinned/", StringComparison.OrdinalIgnoreCase) && c.Content is not null))
    {
        string lnkText = Encoding.Unicode.GetString(pinned.Content!);
        Assert(!lnkText.Contains(".exe,0\0", StringComparison.OrdinalIgnoreCase) && !lnkText.EndsWith(".exe,0", StringComparison.OrdinalIgnoreCase),
            $"Pinned shortcut '{pinned.Target}' must not embed ',0' inside its literal IconLocation path");
    }
    Assert(xp.Changes.Single(c=>c.Kind==ChangeKind.Wallpaper).Value==xp.Changes.Single(c=>c.Kind==ChangeKind.Wallpaper).Value!.ToUpperInvariant());
    Throws(()=>ClassicThemes.Get("windows-31"));Throws(()=>ClassicThemes.Get("../windows-xp"));
});
Test("XP ZIP import auto-generates manifest for minimal Luna pack and supports color schemes", () =>
{
    string root = NewState();
    Directory.CreateDirectory(root);
    string zipPath = Path.Combine(root, "luna-minimal.zip");
    byte[] pe = new byte[128]; pe[0] = 77; pe[1] = 90; pe[60] = 64; pe[64] = 80; pe[65] = 69;
    using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
    {
        using (var s = zip.CreateEntry("LunaPack/Luna.msstyles").Open()) s.Write(pe);
        using (var s = zip.CreateEntry("LunaPack/Bliss.jpg").Open()) s.Write([0xFF, 0xD8, 0xFF, 0xD9]);
    }
    string dest = Path.Combine(root, "imported");
    string selection = Path.Combine(root, "selected-pack.json");
    var pack = XpThemePack.ImportZip(zipPath, colorOverride: "Homestead", destinationRoot: dest, selectionPath: selection);
    Assert(pack.Manifest.Style == "Luna.msstyles");
    Assert(pack.Manifest.Wallpaper == "Bliss.jpg");
    Assert(pack.RetroBarTheme == RetroBarHost.XpOliveThemeName);
    Assert(pack.OpenShellVariation == "Olive Green");
    Assert(JsonFile.Read<string>(selection) == Path.Combine(pack.DirectoryPath, "manifest.json"));
    string content = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../content"));
    var plan = Classic95Profile.Build(content, NewState(), ClassicAppearance.Read(), target: "windows-xp", xpPack: pack);
    var backend = new DesktopBackend(NewState());
    foreach (var change in plan.Changes) backend.Validate(change);
    Assert(plan.Changes.Any(c => c.ValueName == "SkinVariationC2" && c.Value == "Olive Green"));
});
Test("XP repeat and failed ZIP imports preserve previous pack directories and selection", () =>
{
    string root = NewState();
    Directory.CreateDirectory(root);
    string container = Path.Combine(root, "Imported");
    string selection = Path.Combine(root, "selected-pack.json");
    byte[] pe1 = new byte[128]; pe1[0] = 77; pe1[1] = 90; pe1[60] = 64; pe1[64] = 80; pe1[65] = 69; pe1[127] = 1;
    byte[] pe2 = new byte[128]; pe2[0] = 77; pe2[1] = 90; pe2[60] = 64; pe2[64] = 80; pe2[65] = 69; pe2[127] = 2;
    byte[] badPe = new byte[128]; badPe[0] = 77; badPe[1] = 90; badPe[60] = 64; badPe[64] = 80; badPe[65] = 69; badPe[104] = 1;

    string zip1 = Path.Combine(root, "luna1.zip");
    using (var z = System.IO.Compression.ZipFile.Open(zip1, System.IO.Compression.ZipArchiveMode.Create))
        using (var s = z.CreateEntry("Luna.msstyles").Open()) s.Write(pe1);
    string zip2 = Path.Combine(root, "luna2.zip");
    using (var z = System.IO.Compression.ZipFile.Open(zip2, System.IO.Compression.ZipArchiveMode.Create))
        using (var s = z.CreateEntry("Luna.msstyles").Open()) s.Write(pe2);
    string badZip = Path.Combine(root, "bad.zip");
    using (var z = System.IO.Compression.ZipFile.Open(badZip, System.IO.Compression.ZipArchiveMode.Create))
        using (var s = z.CreateEntry("Luna.msstyles").Open()) s.Write(badPe);
    string emptyZip = Path.Combine(root, "no-style.zip");
    using (var z = System.IO.Compression.ZipFile.Open(emptyZip, System.IO.Compression.ZipArchiveMode.Create))
        using (var s = z.CreateEntry("Bliss.jpg").Open()) s.Write([0xFF, 0xD8, 0xFF, 0xD9]);

    var first = XpThemePack.ImportZip(zip1, colorOverride: "NormalColor", destinationRoot: container, selectionPath: selection);
    string firstStylePath = first.Style.Path;
    Assert(File.Exists(firstStylePath));
    Assert(JsonFile.Read<string>(selection) == Path.Combine(first.DirectoryPath, "manifest.json"));

    var second = XpThemePack.ImportZip(zip2, colorOverride: "Metallic", destinationRoot: container, selectionPath: selection);
    Assert(!second.DirectoryPath.Equals(first.DirectoryPath, StringComparison.OrdinalIgnoreCase));
    Assert(File.Exists(firstStylePath) && File.ReadAllBytes(firstStylePath).SequenceEqual(pe1), "Previous active pack must remain intact after repeat import");
    Assert(File.Exists(second.Style.Path) && File.ReadAllBytes(second.Style.Path).SequenceEqual(pe2));
    string secondManifest = Path.Combine(second.DirectoryPath, "manifest.json");
    Assert(JsonFile.Read<string>(selection) == secondManifest);

    Throws(() => XpThemePack.ImportZip(badZip, destinationRoot: container, selectionPath: selection));
    Throws(() => XpThemePack.ImportZip(emptyZip, destinationRoot: container, selectionPath: selection));
    Assert(JsonFile.Read<string>(selection) == secondManifest, "Failed import must not overwrite selected pack");
    Assert(File.Exists(firstStylePath) && File.Exists(second.Style.Path));
    Assert(!Directory.EnumerateDirectories(container, ".xp-import-*").Any(), "Staging directories must be cleaned up");
});
Test("XP machine settings restore preserves preexisting Seven or CLI settings and supports legacy journals", () =>
{
    var backend = new MemoryBackend();
    string stateDir = NewState();
    var machine = new MachineSeven(stateDir, backend, skipGuard: true);

    // Preexisting Seven/CLI settings applied before XP.
    var sevenReceipt = machine.Apply(MachineSeven.DefaultProfileId);
    Assert(sevenReceipt.ProfileId == MachineSeven.DefaultProfileId && sevenReceipt.Status == "Applied");
    Assert(machine.HasRecoveryWork && machine.HasRecoveryWorkFor(MachineSeven.DefaultProfileId) && !machine.HasRecoveryWorkFor(MachineSeven.XpProfileId));
    Assert(machine.IsCurrentConfigured());

    // XP apply sees settings already configured and does not run elevation or claim ownership.
    bool xpApplyRan = false;
    bool xpChanged = machine.EnsureConfiguredAsync(MachineSeven.XpProfileId, _ => { xpApplyRan = true; return Task.CompletedTask; }).GetAwaiter().GetResult();
    Assert(!xpChanged && !xpApplyRan && !machine.HasRecoveryWorkFor(MachineSeven.XpProfileId));

    // XP restore must NOT roll back Seven/CLI's machine-seven receipt or HKLM values.
    bool xpRestoreRan = false;
    machine.RestoreElevatedAsync(MachineSeven.XpProfileId, _ => { xpRestoreRan = true; return Task.CompletedTask; }).GetAwaiter().GetResult();
    Assert(!xpRestoreRan);
    Assert(machine.Restore(MachineSeven.XpProfileId) is null);
    Assert(machine.IsCurrentConfigured() && machine.HasRecoveryWorkFor(MachineSeven.DefaultProfileId));

    // Legacy Seven/CLI restore (no owner filter) still rolls back machine-seven cleanly.
    var undone = machine.Restore();
    Assert(undone?.Status == "RolledBack" && !machine.HasRecoveryWork && !machine.IsCurrentConfigured());
});
Test("XP machine settings own machine-xp lifecycle and recover from failure without touching Seven", () =>
{
    var backend = new MemoryBackend();
    string stateDir = NewState();
    var machine = new MachineSeven(stateDir, backend, skipGuard: true);

    // Simulate failure mid-apply on machine-xp: automatic rollback restores initial state.
    backend.FailAfterWrite = MachineSeven.Volume;
    Throws(() => machine.Apply(MachineSeven.XpProfileId));
    Assert(!machine.IsCurrentConfigured() && !machine.HasRecoveryWorkFor(MachineSeven.XpProfileId));

    // Normal XP apply creates machine-xp receipt; Seven-scoped restore leaves it untouched; XP restore rolls it back.
    bool applied = machine.EnsureConfiguredAsync(MachineSeven.XpProfileId, id => { machine.Apply(id); return Task.CompletedTask; }).GetAwaiter().GetResult();
    Assert(applied && machine.IsCurrentConfigured() && machine.HasRecoveryWorkFor(MachineSeven.XpProfileId) && !machine.HasRecoveryWorkFor(MachineSeven.DefaultProfileId));
    Assert(machine.Restore(MachineSeven.DefaultProfileId) is null && machine.IsCurrentConfigured());
    var xpUndone = machine.Restore(MachineSeven.XpProfileId);
    Assert(xpUndone?.Status == "RolledBack" && !machine.HasRecoveryWorkFor(MachineSeven.XpProfileId) && !machine.IsCurrentConfigured());
});
Test("XP plans icons from its verified personal pack without a separate icon directory", () =>
{
    string content = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../content"));
    var fixture = XpFixture();
    var manifest = fixture.Pack.Manifest;
    string icon = manifest.Icons["computer"];
    string iconPath = Path.Combine(fixture.Directory, icon);
    byte[] verified = File.ReadAllBytes(iconPath);
    manifest.Files = manifest.Files.Select(file => file with { Sha256 = file.Sha256.ToUpperInvariant() }).ToList();
    var pack = XpThemePack.Read(manifest, fixture.Directory);
    File.AppendAllText(iconPath, "tampered after validation");
    var plan = Classic95Profile.Build(content, NewState(), ClassicAppearance.Read(),
        target: "windows-xp", xpPack: pack);
    var style = plan.Changes.Single(c => c.Kind == ChangeKind.VisualStyle);
    Assert(style.Value == pack.Style.Encode());
    var asset = plan.Changes.Single(c => c.Kind == ChangeKind.File && c.Target == "Assets/" + icon);
    Assert(asset.Content!.SequenceEqual(verified));
});
Test("XP shell plan keeps visual styles and usable navigation without classic frame competitors",()=>
{
    string content=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../content"));
    var store=new ContentStore(content);var catalog=store.Load();
    var xp=new ProfilePlanner(store,catalog).Build(ClassicThemes.Get("windows-xp").ShellProfile);
    Assert(xp.ProfileId=="windowsxp"&&xp.Blockers.Count==0,string.Join(";",xp.Blockers));
    foreach(string incompatible in new[]{"classic-theme-explorer-lite","classic-theme-transparency-fix","classic-uwp-fix","classic-taskbar-buttons-lite","disable-navigation-bar","remove-command-bar"})Assert(!xp.Modules.Contains(incompatible));
    var aerexplorer=catalog.Modules.Single(m=>m.Id=="aerexplorer");
    var xpSettings=catalog.Profiles.Single(p=>p.Id=="windowsxp");
    Assert(ProfilePlanner.Ini(aerexplorer,true,xpSettings).Contains("\r\nnoup=0\r\n"),"XP preserves Explorer's Up command");
    Assert(!xp.Modules.Contains("classic-explorer-statusbar")&&xp.Modules.Contains("classic-explorer-treeview")&&xp.Modules.Contains("settings-to-control-panel")&&xp.Modules.Contains("win32-tray-clock-experience"));
    var msgbox=catalog.Modules.Single(m=>m.Id=="msg-box-font-fix");
    Assert(ProfilePlanner.Ini(msgbox,true,xpSettings).Contains("\r\nstyle=xp\r\n"),"XP uses Windows XP message box style");
    var frame=catalog.Modules.Single(m=>m.Id=="winmim-classic-frames");
    Assert(ProfilePlanner.Ini(frame,true,catalog.Profiles.Single(p=>p.Id=="windowsxp")).Contains("basicThemed=1"));
    Assert(ProfilePlanner.Ini(frame,true,catalog.Profiles.Single(p=>p.Id=="windows95")).Contains("basicThemed=0"));
});
Test("XP assets fail closed for tampering, unsupported builds, code and path traversal",()=>
{
    var fixture=XpFixture();var manifest=fixture.Pack.Manifest;
    manifest.Build=19045;_=XpThemePack.Read(manifest,fixture.Directory);
    manifest.Build=22621;Throws(()=>XpThemePack.Read(manifest,fixture.Directory));manifest.Build=19044;
    File.AppendAllText(Path.Combine(fixture.Directory,"test.ico"),"tampered");Throws(()=>XpThemePack.Read(manifest,fixture.Directory));
    Throws(()=>XpThemePack.ValidateResourcePe([77,90]));
    var code=new byte[128];code[0]=77;code[1]=90;code[60]=64;code[64]=80;code[65]=69;code[104]=1;
    Throws(()=>XpThemePack.ValidateResourcePe(code));
    manifest.Files=[new("../outside.msstyles",new string('0',64))];Throws(()=>XpThemePack.Read(manifest,fixture.Directory));
    Throws(()=>Classic95Profile.Build(NewState(),NewState(),ClassicAppearance.Read(),target:"windows-xp"));
});
Test("XP typography and geometry scale without overwriting AppliedDPI",()=>
{
    var original=ClassicAppearance.Read();
    var a=XpAppearance.PersistentMetrics(XpAppearance.Desired(original,96),96).ToArray();
    var b=XpAppearance.PersistentMetrics(XpAppearance.Desired(original,120),120).ToArray();
    string Face(Change c)=>Encoding.Unicode.GetString(Convert.FromBase64String(c.Value!),28,64).TrimEnd('\0');
    Assert(Face(a.Single(c=>c.ValueName=="CaptionFont"))=="Trebuchet MS");
    Assert(a.Where(c=>c.ValueKind=="Binary").All(c=>Convert.FromBase64String(c.Value!)[26]==0),"XP uses the same LOGFONT quality Windows persists at logon");
    Assert(Face(a.Single(c=>c.ValueName=="MenuFont"))=="Tahoma");
    Assert(a.Single(c=>c.ValueName=="CaptionHeight").Value=="-375");
    Assert(a.All(c=>c.ValueName!="AppliedDPI")&&b.All(c=>c.ValueName!="AppliedDPI"));
    Assert(a.Single(c=>c.ValueName=="CaptionFont").Value!=b.Single(c=>c.ValueName=="CaptionFont").Value);
    Assert(ClassicAppearance.Desired(original,"windows-95").Metrics!=XpAppearance.Desired(original,96).Metrics);
});
Test("XP pointer and sound plans stay within the named per-user resources",()=>
{
    var manifest=new XpPackManifest{Cursors=new(){{"Arrow","Cursors/Arrow.cur"}},Sounds=new(){{".Default/SystemAsterisk","Sounds/error.wav"}}};
    var plan=XpDesktopResources.Build(manifest,NewState()).ToArray();
    var backend=new DesktopBackend(NewState());foreach(var change in plan)backend.Validate(change);
    Assert(plan.All(c=>c.Kind==ChangeKind.Registry&&c.Target.StartsWith("HKCU\\")));
    Assert(!XpDesktopResources.Allows(new(){Kind=ChangeKind.Registry,Target=XpDesktopResources.CursorKey,ValueName="Foreign"}));
    Assert(!XpDesktopResources.Allows(new(){Kind=ChangeKind.Registry,Target=@"HKLM\Control Panel\Cursors",ValueName="Arrow"}));
    Assert(plan.Select(c=>c.Identity).Distinct().Count()==plan.Length);
});
Test("RetroBar JSON field journal preserves upstream defaults and restores original fields", () =>
{
    string root=NewState();Directory.CreateDirectory(root);string path=Path.Combine(root,"settings.json");
    File.WriteAllText(path,"{\"Theme\":\"Original\",\"Unrelated\":42}");
    var backend=new RetroBarSettingsBackend(path);var manager=new TransactionManager(backend,NewState());
    var plan=RetroBarSettingsBackend.Plan(ClassicThemes.Get("windows-xp"),Path.Combine(root,"QuickLaunch"));
    var receipt=manager.Apply(plan);var node=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
    node["RuntimeDefault"]=true;File.WriteAllText(path,node.ToJsonString());
    Assert(manager.Rollback(receipt.FilePath).Status=="RolledBack");
    node=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
    Assert(node["Theme"]!.GetValue<string>()=="Original"&&node["Unrelated"]!.GetValue<int>()==42&&node["RuntimeDefault"]!.GetValue<bool>());
    Assert(node["CheckForUpdates"]==null);
    Throws(()=>backend.Validate(FileChange("../Theme","true")));
});
Test("RetroBar modified user preference is retained on rollback", () =>
{
    string path=Path.Combine(NewState(),"settings.json");var backend=new RetroBarSettingsBackend(path);var manager=new TransactionManager(backend,NewState());
    var receipt=manager.Apply(RetroBarSettingsBackend.Plan(ClassicThemes.Get("windows-98"),NewState()));
    var node=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;node["Theme"]="User theme";File.WriteAllText(path,node.ToJsonString());
    var preserve=RetroBarSettingsBackend.Fields.Select(key=>new Change{Kind=ChangeKind.File,Target=key}.Identity).ToHashSet();
    Assert(manager.Rollback(receipt.FilePath,preserveUserChanges:preserve).Status=="RolledBack");
    Assert(System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!["Theme"]!.GetValue<string>()=="User theme");
});
Test("atomic JSON writes tolerate a short external reader lock", () =>
{
    string path=Path.Combine(NewState(),"state.json");JsonFile.Write(path,new{value=1});
    var read=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
    var release=Task.Run(async()=>{await Task.Delay(100);read.Dispose();});
    JsonFile.Write(path,new{value=2});release.GetAwaiter().GetResult();
    Assert(System.Text.Json.JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("value").GetInt32()==2);
});
Test("sound scheme allows only its named event values", () =>
{
    foreach(var path in SevenSounds.EventPaths)
    {
        Assert(SevenSounds.Allows(new(){Kind=ChangeKind.Registry,Target=path,ValueName=""}));
        Assert(!SevenSounds.Allows(new(){Kind=ChangeKind.Registry,Target=path,ValueName="foreign"}));
    }
    Assert(!SevenSounds.Allows(new(){Kind=ChangeKind.Registry,Target=@"HKCU\AppEvents\Schemes\Apps\Malware\SystemHand\.Current"}));
    Throws(()=>SevenSounds.Build(NewState()));
});
Test("sound application refuses when private assets are missing without creating state", () =>
{
    if(Directory.Exists(SevenSounds.PrivateAssets))return;
    string state = NewState();
    Throws(()=>new SevenSoundsController(state).Apply());
    Throws(()=>new SevenSoundsController(state).Restore());
    Assert(!Directory.Exists(state));
});

Test("private extra installers require elevation before creating state", () =>
{
    if(WindowsBackend.Inspect().IsAdministrator)return;
    foreach(var component in PrivateExtras.Components)
    {
        Throws(()=>PrivateExtras.InstallAsync(component.Id).GetAwaiter().GetResult());
        Throws(()=>PrivateExtras.RemoveAsync(component.Id).GetAwaiter().GetResult());
    }
});

Test("process image inspection uses a kernel query without reading target modules", () =>
{
    Assert(string.Equals(WindowsProcessInfo.ImagePath(Environment.ProcessId),Environment.ProcessPath,StringComparison.OrdinalIgnoreCase));
    Assert(WindowsProcessInfo.ImagePath(0)==null);
    Assert(WindowsProcessInfo.ImagePath(-1)==null);
});

Test("Seven setup with missing assets refuses before creating transaction state", () =>
{
    string content=NewState();Directory.CreateDirectory(content);
    JsonFile.Write(Path.Combine(content,"catalog.json"),new Catalog{Profiles=[new Profile{Id="seven"}]});
    string root=NewState(),state=NewState();
    var setup=new SevenSetup(content,root,state,NewState());
    Assert(setup.Check().Any(c=>c.Name=="Тема Windows 7"&&!c.Ready));
    Throws(()=>setup.ApplyAsync(true).GetAwaiter().GetResult());
    Assert(!Directory.Exists(root)&&!Directory.Exists(state),"Blocked setup created transaction state");
});

Test("unsafe paths cannot escape managed root", () =>
{
    foreach (string path in new[] { "../outside", "a/../../outside", "C:\\Windows\\file", "file:stream", "a//b", "a/./b", "a./b", "a /b", "CON", "NUL.txt", "path/COM1.log", "LPT².txt", "star*file", "a?b" })
        Throws(() => SafePath.Under(scratch, path));
});
Test("directory reparse target and ancestor are rejected", () =>
{
    string path = NewState(); Directory.CreateDirectory(path);
    string target = NewState(); Directory.CreateDirectory(target);
    string link = Path.Combine(path, "link");
    try { Directory.CreateSymbolicLink(link, target); }
    catch (Exception error) when (error is UnauthorizedAccessException || error is IOException && error.HResult == unchecked((int)0x80070522))
    {
        // A directory junction exercises the same reparse-point boundary without
        // requiring Developer Mode or SeCreateSymbolicLinkPrivilege on Windows.
        if ((link + target).IndexOfAny(['"', '%', '!', '\r', '\n']) >= 0)
            throw new InvalidOperationException("Unsupported test fixture path");
        using var command = Process.Start(new ProcessStartInfo("cmd.exe", "/d /s /c \"mklink /J \"" + link + "\" \"" + target + "\"\"")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        string result = command.StandardOutput.ReadToEnd() + command.StandardError.ReadToEnd();
        command.WaitForExit();
        Assert(command.ExitCode == 0, "Could not create the junction fixture: " + result);
    }
    Throws(() => SafePath.Under(path, "link/file"));
    Throws(() => SafePath.Under(Path.Combine(link, "child"), "file"));
});
Test("file deployment preserves and restores original bytes", () =>
{
    string host = NewState(), state = NewState(); Directory.CreateDirectory(host);
    File.WriteAllText(Path.Combine(host, "existing"), "original");
    var manager = new TransactionManager(new WindowsBackend(host), state);
    var receipt = manager.Apply(PlanOf(FileChange("existing", "new"), FileChange("nested/new", "created")));
    Assert(File.ReadAllText(Path.Combine(host, "existing")) == "new");
    var result = manager.Rollback(receipt.FilePath);
    Assert(result.Status == "RolledBack"); Assert(File.ReadAllText(Path.Combine(host, "existing")) == "original");
    Assert(!File.Exists(Path.Combine(host, "nested/new"))); Assert(!Directory.Exists(Path.Combine(host, "nested")));
});
Test("failure after mutation rolls back the failing step too", () =>
{
    var backend = new MemoryBackend { FailAfterWrite = "b" }; string state = NewState();
    var manager = new TransactionManager(backend, state);
    try { manager.Apply(PlanOf(FileChange("a", "1"), FileChange("b", "2"))); throw new Exception("Expected failure"); }
    catch (ApplyException ex) { Assert(ex.Receipt.Status == "RolledBack"); }
    Assert(backend.Values.Count == 0);
});
Test("rollback preserves third-party changes and records conflicts", () =>
{
    var backend = new MemoryBackend(); var manager = new TransactionManager(backend, NewState());
    var receipt = manager.Apply(PlanOf(FileChange("a", "managed")));
    backend.Write(FileChange("a", ""), new ValueState { Exists = true, Kind = "File", Bytes = Encoding.UTF8.GetBytes("external") });
    var result = manager.Rollback(receipt.FilePath);
    Assert(result.Status == "RollbackIncomplete"); Assert(Encoding.UTF8.GetString(backend.Values["a"].Bytes!) == "external");
    Throws(() => manager.Apply(PlanOf(FileChange("b", "new"))));
});
Test("crash between write and journal acknowledgement is recoverable", () =>
{
    var backend = new MemoryBackend(); string state = NewState(); Directory.CreateDirectory(state);
    var change = FileChange("a", "written"); backend.Write(change, ValueState.Desired(change));
    var receipt = new Receipt { Status = "Applying", Entries = [new JournalEntry { Change = change, Before = new(), ExpectedAfter = ValueState.Desired(change).Fingerprint }] };
    string path = Path.Combine(state, receipt.Id + ".json"); JsonFile.Write(path, receipt);
    var manager = new TransactionManager(backend, state);
    Assert(manager.Rollback(path).Status == "RolledBack"); Assert(backend.Values.Count == 0);
});
Test("cancellation after first change restores state", () =>
{
    var token = new CancellationTokenSource(); var backend = new MemoryBackend { OnWrite = () => token.Cancel() };
    var manager = new TransactionManager(backend, NewState());
    try { manager.Apply(PlanOf(FileChange("a", "a"), FileChange("b", "b")), cancellationToken: token.Token); throw new Exception("Expected cancellation"); }
    catch (ApplyException ex) { Assert(ex.Receipt.Status == "RolledBack"); }
    Assert(backend.Values.Count == 0);
});
Test("layered profiles must be rolled back newest first", () =>
{
    var backend = new MemoryBackend(); var manager = new TransactionManager(backend, NewState());
    var first = manager.Apply(PlanOf(FileChange("a", "first")));
    Thread.Sleep(3);
    var second = manager.Apply(PlanOf(FileChange("a", "second")));
    Throws(() => manager.Rollback(first.FilePath)); manager.Rollback(second.FilePath);
    Assert(Encoding.UTF8.GetString(backend.Values["a"].Bytes!) == "first");
    manager.Rollback(first.FilePath); Assert(backend.Values.Count == 0);
});
Test("recovery leaves an older profile intact and resumes after an interrupted rollback", () =>
{
    var backend = new MemoryBackend();
    string state = NewState();
    var manager = new TransactionManager(backend, state);
    var baseline = PlanOf(FileChange("appearance", "original"));
    baseline.ProfileId = "seven";
    var earlier = manager.Apply(baseline);
    var xp = PlanOf(FileChange("appearance", "luna"), FileChange("icons", "xp"));
    xp.ProfileId = "windowsxp";
    var interrupted = manager.Apply(xp);
    interrupted.Status = "RollingBack";
    JsonFile.Write(interrupted.FilePath, interrupted);
    backend.FailAfterWrite = "icons";

    bool Owned(Receipt receipt) => receipt.ProfileId == "windowsxp";
    Throws(() => new TransactionManager(backend, state).RollbackOwned(owns: Owned));
    Assert(manager.History(false).First().Status == "RollbackIncomplete");
    new TransactionManager(backend, state).RollbackOwned(owns: Owned);
    Assert(manager.History(false).First().Status == "RolledBack");
    Assert(manager.History(false).Single(receipt => receipt.Id == earlier.Id).Status == "Applied");
    Assert(Encoding.UTF8.GetString(backend.Values["appearance"].Bytes!) == "original");
    Assert(!backend.Values.ContainsKey("icons"));
});
Test("recovery refuses to rewind through a newer profile", () =>
{
    var backend = new MemoryBackend();
    var manager = new TransactionManager(backend, NewState());
    var classic = PlanOf(FileChange("appearance", "luna"));
    classic.ProfileId = "windowsxp";
    manager.Apply(classic);
    var newer = PlanOf(FileChange("appearance", "custom"));
    newer.ProfileId = "seven";
    manager.Apply(newer);
    Throws(() => manager.RollbackOwned(owns: receipt => receipt.ProfileId == "windowsxp"));
    Assert(Encoding.UTF8.GetString(backend.Values["appearance"].Bytes!) == "custom");
    Assert(manager.History(false).All(receipt => receipt.Status == "Applied"));
});
Test("duplicate writes and blocked plans cannot be applied", () =>
{
    var manager = new TransactionManager(new MemoryBackend(), NewState());
    Throws(() => manager.Apply(PlanOf(FileChange("a", "1"), FileChange("A", "2"))));
    var plan = PlanOf(FileChange("a", "1")); plan.Blockers.Add("blocked"); Throws(() => manager.Apply(plan));
});
Test("unknown HKLM and foreign startup registry targets are rejected", () =>
{
    var backend = new WindowsBackend(NewState());
    Throws(() => backend.Validate(new Change { Kind = ChangeKind.Registry, Target = "HKLM\\SOFTWARE\\Windows" }));
    Throws(() => backend.Validate(new Change { Kind = ChangeKind.Registry, Target = "HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run", ValueName = "OtherApp" }));
});
Test("corrupted content cannot enter deployment plan", () =>
{
    string content = NewState(); Directory.CreateDirectory(content); File.WriteAllText(Path.Combine(content, "file"), "tampered");
    var store = new ContentStore(content);
    Throws(() => store.ReadVerified(new ContentFile { Path = "file", Sha256 = Hashing.Text("original") }));
    Throws(() => store.ReadVerified(new ContentFile { Path = "../file", Sha256 = new string('a', 64) }));
});
Test("plan rejects conflicting and critical modules", () =>
{
    var catalog = new Catalog { Profiles = [new Profile { Id = "test", Modules = ["a", "b"] }], Modules =
        [new Module { Id = "a", Name = "a", Status = "built", CriticalProcess = true, Conflicts = ["b"] }, new Module { Id = "b", Name = "b" }] };
    var plan = new ProfilePlanner(new ContentStore(NewState()), catalog).Build("test");
    Assert(plan.Blockers.Any(s => s.Contains("VM"))); Assert(plan.Blockers.Any(s => s.Contains("конфликтует")));
});
Test("registry types and absent values are restored exactly", () =>
{
    var backend = new MemoryBackend(); var change = new Change { Kind = ChangeKind.Registry, Target = "key", ValueName = "name", ValueKind = "String", Value = "new" };
    backend.Values["key|name"] = new() { Exists = true, Kind = "ExpandString", Value = "%USERPROFILE%" };
    var manager = new TransactionManager(backend, NewState()); var receipt = manager.Apply(PlanOf(change)); manager.Rollback(receipt.FilePath);
    Assert(backend.Values["key|name"].Kind == "ExpandString" && backend.Values["key|name"].Value == "%USERPROFILE%");
});
Test("concurrent writer cannot enter the transaction directory", () =>
{
    string state = NewState(); Directory.CreateDirectory(state);
    using var file = new FileStream(Path.Combine(state, "transaction.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    Throws(() => new TransactionManager(new MemoryBackend(), state).Apply(PlanOf(FileChange("a", "a"))));
});
Test("mines first click and its neighbors are safe across seeds", () =>
{
    for (int seed = 0; seed < 100; seed++)
    {
        var game = new MinesGame(seed: seed); game.Reveal(4, 4);
        Assert(!game.Lost); Assert(game.Cells.Cast<MineCell>().Count(c => c.Mine) == 10);
        for (int r = 3; r <= 5; r++) for (int c = 3; c <= 5; c++) Assert(!game.Cells[r, c].Mine);
    }
});
Test("mines flags protect cells and victory is detected", () =>
{
    var game = new MinesGame(seed: 42); game.Flag(4, 4); game.Reveal(4, 4); Assert(!game.Started);
    game.Flag(4, 4); game.Reveal(4, 4);
    for (int r = 0; r < 9; r++) for (int c = 0; c < 9; c++) if (!game.Cells[r, c].Mine && !game.Cells[r, c].Revealed) game.Reveal(r, c);
    Assert(game.Won && !game.Lost);
});
Test("mines loss ends the board and blocks later reveals", () =>
{
    var game = new MinesGame(seed: 3); game.Reveal(0, 0);
    var mine = Enumerable.Range(0, 81).First(i => game.Cells[i / 9, i % 9].Mine);
    game.Reveal(mine / 9, mine % 9); Assert(game.Lost);
    int before = game.Cells.Cast<MineCell>().Count(c => c.Revealed);
    game.Reveal(8, 8); Assert(game.Cells.Cast<MineCell>().Count(c => c.Revealed) == before);
});
Test("INI line injection is rejected", () =>
{
    var module = new Module { Id = "test", DefaultSettings = new() { ["key"] = "value\r\n[Mod]\r\nDisabled=0" } };
    Throws(() => ProfilePlanner.Ini(module, false, new Profile()));
});
Test("classic frame styling reaches the UI but excludes recovery and critical processes",()=>
{
    string ini=ProfilePlanner.Ini(new Module{Id="winmim-classic-frames",Includes=["*"]},true,new Profile());
    var excluded=ini.Split("\r\n").Single(s=>s.StartsWith("Exclude=")).Substring(8).Split('|');
    Assert(!excluded.Contains("WinMim.exe")&&!excluded.Contains("WinMim.UiProbe.exe"));
    foreach(string name in new[]{"AeroForge.Cli.exe","AeroForge.VmSmoke.exe","dwm.exe","winlogon.exe","consent.exe","vmtoolsd.exe"})Assert(excluded.Contains(name),name);
});
Test("unverified original icon packs cannot produce a desktop plan",()=>
{
    string content=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../content"));
    string icons=NewState();Directory.CreateDirectory(icons);byte[] fake=new byte[22];fake[2]=1;fake[4]=1;
    File.WriteAllBytes(Path.Combine(icons,"computer.ico"),fake);
    Throws(()=>Classic95Profile.Build(content,NewState(),ClassicAppearance.Read(),icons));
});
Test("journal error details skip binary backups and reject outside paths",()=>
{
    string state=NewState();Directory.CreateDirectory(state);string file=Path.Combine(state,"fixture.json");
    File.WriteAllText(file,"{\"Entries\":[{\"Before\":{\"Bytes\":\"deliberately invalid base64\"},\"Error\":\"locked module\"},{\"Error\":null}]}");
    var manager=new TransactionManager(new MemoryBackend(),state);
    Assert(manager.ReadErrors(file).SequenceEqual(new[]{"locked module"}));
    Throws(()=>manager.ReadErrors(Path.Combine(state,"..","fixture.json")));
});
Test("rollback retires a mapped native DLL and preserves later edits during cleanup", () =>
{
    string root=NewState();var backend=new WindowsBackend(root);
    var manager=new TransactionManager(backend,NewState());
    var change=new Change{Kind=ChangeKind.File,Target="Data/Engine/Mods/64/mapped-fixture.dll",Content=File.ReadAllBytes(Path.Combine(Environment.SystemDirectory,"version.dll"))};
    var receipt=manager.Apply(PlanOf(change));
    nint loaded=System.Runtime.InteropServices.NativeLibrary.Load(SafePath.Under(root,change.Target));
    string retired="",foreign="";
    try
    {
        Assert(manager.Rollback(receipt.FilePath).Status=="RolledBack");
        Assert(!backend.Read(change).Exists);
        retired=Directory.GetFiles(Path.Combine(root,"Data/Engine/Retired"),"*.dll").Single();
        backend.CleanupRetiredModules();Assert(File.Exists(retired));
        foreign=Path.Combine(Path.GetDirectoryName(retired)!,Path.GetFileName(retired)[..65]+Guid.NewGuid().ToString("N")+".dll");
        File.WriteAllBytes(foreign,[1,2,3]);
    }
    finally{System.Runtime.InteropServices.NativeLibrary.Free(loaded);}
    backend.CleanupRetiredModules();
    Assert(!File.Exists(retired)&&File.Exists(foreign));
});
Test("wildcard theme modules cannot target guest recovery services", () =>
{
    var module=new Module{Id="classic-theme-transparency-fix",Includes=["*"],Excludes=["foreign.exe","VMTOOLSD.EXE"]};
    string ini=ProfilePlanner.Ini(module,true,new Profile());
    string[] excluded=ini.Split("\r\n").Single(line=>line.StartsWith("Exclude=")).Substring(8).Split('|');
    foreach(string name in new[]{"vmtoolsd.exe","vm3dservice.exe","VGAuthService.exe","vmwaretray.exe","vmwareuser.exe","WinMim.exe","foreign.exe"})
        Assert(excluded.Contains(name,StringComparer.OrdinalIgnoreCase),name);
    Assert(excluded.Count(name=>name.Equals("vmtoolsd.exe",StringComparison.OrdinalIgnoreCase))==1);
    Assert(ini.Contains("Include=*\r\n")&&!excluded.Contains("explorer.exe"));
});
Test("autostart can be explicitly disabled without affecting other values", () =>
{
    var catalog = new Catalog { Profiles = [new Profile { Id = "test" }] };
    var plan = new ProfilePlanner(new ContentStore(NewState()), catalog).Build("test", autostart: false);
    var startup = plan.Changes.Single(c => c.Kind == ChangeKind.Registry);
    Assert(startup.ValueName == "AeroForge" && startup.Value == null);
});
Test("default developer plans do not mutate the user's registry", () =>
{
    var catalog = new Catalog { Profiles = [new Profile { Id = "test" }] };
    var plan = new ProfilePlanner(new ContentStore(NewState()), catalog).Build("test");
    Assert(plan.Changes.All(c => c.Kind == ChangeKind.File));
});
Test("exclusive desktop application is idempotent and preserves its original undo snapshot", () =>
{
    var backend=new MemoryBackend();var manager=new TransactionManager(backend,NewState());
    var plan=PlanOf(FileChange("owned","seven"));plan.Exclusive=true;
    backend.Write(FileChange("owned",""),new(){Exists=true,Kind="File",Bytes=Encoding.UTF8.GetBytes("before")});
    var first=manager.Apply(plan);var again=manager.Apply(plan);
    Assert(first.Id==again.Id);Assert(manager.History().Count==1);
    manager.Rollback(first.FilePath);
    Assert(Encoding.UTF8.GetString(backend.Values["owned"].Bytes!)=="before");
    var next=manager.Apply(plan);Assert(next.Id!=first.Id);
    manager.Rollback(next.FilePath);Assert(Encoding.UTF8.GetString(backend.Values["owned"].Bytes!)=="before");
});
Test("shortcut resources are reproducible across repeat plans", () =>
{
    string target=Path.Combine(scratch,"shortcut-target.exe");File.WriteAllBytes(target,[1,2,3]);
    var first=DesktopShortcuts.Create(target,"--mines");var second=DesktopShortcuts.Create(target,"--mines");
    Assert(first.SequenceEqual(second),"Shortcut metadata changes between identical plans");
});
Test("owned profile upgrades keep the original backup and can undo just the update", () =>
{
    var backend=new MemoryBackend();var manager=new TransactionManager(backend,NewState());
    backend.Write(FileChange("owned",""),new(){Exists=true,Kind="File",Bytes=Encoding.UTF8.GetBytes("original")});
    var firstPlan=PlanOf(FileChange("owned","old look"));firstPlan.Exclusive=true;
    var first=manager.Apply(firstPlan);
    var update=PlanOf(FileChange("owned","new look"),FileChange("new asset","new"));update.Exclusive=true;
    var second=manager.Apply(update,allowProfileUpdate:true);
    Assert(second.Id!=first.Id&&manager.History().Count==2);
    Assert(manager.Apply(update,allowProfileUpdate:true).Id==second.Id);
    Assert(manager.Rollback(second.FilePath).Status=="RolledBack");
    Assert(Encoding.UTF8.GetString(backend.Values["owned"].Bytes!)=="old look");
    Assert(manager.Rollback(first.FilePath).Status=="RolledBack");
    Assert(Encoding.UTF8.GetString(backend.Values["owned"].Bytes!)=="original");
});
Test("owned profile upgrades refuse foreign modifications", () =>
{
    var backend=new MemoryBackend();var manager=new TransactionManager(backend,NewState());
    var first=PlanOf(FileChange("owned","old"));first.Exclusive=true;manager.Apply(first);
    backend.Write(FileChange("owned",""),new(){Exists=true,Kind="File",Bytes=Encoding.UTF8.GetBytes("external")});
    var update=PlanOf(FileChange("owned","new"));update.Exclusive=true;
    Throws(()=>manager.Apply(update,allowProfileUpdate:true));
    Assert(manager.History().Count==1);
    Assert(Encoding.UTF8.GetString(backend.Values["owned"].Bytes!)=="external");
});
Test("unchanged resources are verified without rewriting locked files", () =>
{
    var backend=new MemoryBackend();var manager=new TransactionManager(backend,NewState());
    var file=FileChange("loaded.dll","same bytes");
    backend.Write(file,ValueState.Desired(file));
    backend.OnWrite=()=>throw new IOException("Loaded DLL cannot be replaced");
    var receipt=manager.Apply(PlanOf(file));
    Assert(receipt.Status=="Applied");
    Assert(receipt.Entries.Count==0,"Unchanged non-exclusive files must not duplicate DLL backups");
    Assert(manager.Rollback(receipt.FilePath).Status=="RolledBack");
});
Test("private icon resources require their pinned hash and no PE entry point", () =>
{
    string root=NewState();Directory.CreateDirectory(root);
    byte[] pe=new byte[128];pe[0]=(byte)'M';pe[1]=(byte)'Z';pe[60]=64;pe[64]=(byte)'P';pe[65]=(byte)'E';
    string file=Path.Combine(root,"imageres.dll");File.WriteAllBytes(file,pe);
    var pack=new PrivateIconPack{Source="test",Files=[new PrivateIconFile{FileName="imageres.dll",Sha256=Hashing.Bytes(pe)}]};
    JsonFile.Write(Path.Combine(root,"manifest.json"),pack);
    var settings=PrivateIconPack.Settings(root);
    Assert(settings["redirectionResourcePaths[0].redirect"]==file);
    Assert(settings["allResourceRedirect"]=="0");
    pe[104]=1;File.WriteAllBytes(file,pe);
    Throws(()=>PrivateIconPack.Settings(root));
    pack.Files[0].Sha256=Hashing.Bytes(pe);JsonFile.Write(Path.Combine(root,"manifest.json"),pack);
    Throws(()=>PrivateIconPack.Settings(root));
});
Test("private icon packs reject unsupported libraries and traversal", () =>
{
    string root=NewState();Directory.CreateDirectory(root);
    foreach(string name in new[]{"../imageres.dll","user32.dll"})
    {
        JsonFile.Write(Path.Combine(root,"manifest.json"),new PrivateIconPack{Files=[new PrivateIconFile{FileName=name}]});
        Throws(()=>PrivateIconPack.Settings(root));
    }
});
Test("expanded private icon packs map executable, CPL, branding and 32-bit resource requests",()=>
{
    string root=NewState();Directory.CreateDirectory(root);
    byte[] pe=new byte[128];pe[0]=(byte)'M';pe[1]=(byte)'Z';pe[60]=64;pe[64]=(byte)'P';pe[65]=(byte)'E';
    var pack=new PrivateIconPack();
    foreach(string name in new[]{"explorer.exe.dll","appwiz.cpl.dll","basebrd.dll","imageres.dll"})
    {File.WriteAllBytes(Path.Combine(root,name),pe);pack.Files.Add(new(){FileName=name,Sha256=Hashing.Bytes(pe)});}
    JsonFile.Write(Path.Combine(root,"manifest.json"),pack);
    var settings=PrivateIconPack.Settings(root);
    var originals=settings.Where(p=>p.Key.EndsWith(".original")).Select(p=>p.Value).ToArray();
    Assert(originals.Contains(@"%SystemRoot%\explorer.exe"));
    Assert(originals.Contains(@"%SystemRoot%\System32\appwiz.cpl"));
    Assert(originals.Contains(@"%SystemRoot%\Branding\Basebrd\basebrd.dll"));
    Assert(originals.Contains(@"%SystemRoot%\SysWOW64\imageres.dll"));
    Assert(!originals.Any(p=>p.EndsWith(".exe.dll")||p.EndsWith(".cpl.dll")));
    string ini=ProfilePlanner.Ini(new Module{Id="icon-resource-redirect",Includes=["*"]},true,new Profile{Settings=new(){{"icon-resource-redirect",settings}}});
    Assert(ini.Contains("Include=*\r\n"),"Resources must also reach other user applications");
});
Test("desktop icon paths use validated private resources and restore the user's original registry value",()=>
{
    string root=NewState();Directory.CreateDirectory(root);
    byte[] pe=new byte[128];pe[0]=(byte)'M';pe[1]=(byte)'Z';pe[60]=64;pe[64]=(byte)'P';pe[65]=(byte)'E';
    File.WriteAllBytes(Path.Combine(root,"imageres.dll"),pe);
    JsonFile.Write(Path.Combine(root,"manifest.json"),new PrivateIconPack{Files=[new(){FileName="imageres.dll",Sha256=Hashing.Bytes(pe)}]});
    string computer=@"CLSID\{20D04FE0-3AEA-1069-A2D8-08002B30309D}\DefaultIcon";
    var changes=DesktopIconOverrides.Build(root,(path,name)=>path==computer && name==""?@"%SystemRoot%\System32\imageres.dll,-109":null);
    Assert(changes.Length==2 && changes.All(c=>c.Value!.EndsWith("imageres.dll,-109")));
    Assert(changes.All(DesktopRegistryPolicy.Allows));
    Assert(changes.Any(c=>c.Target.StartsWith(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\")));
    Assert(!DesktopRegistryPolicy.Allows(new(){Kind=ChangeKind.Registry,Target=@"HKLM\Software\Classes\"+computer}));
    var backend=new MemoryBackend();backend.Write(changes[0],new(){Exists=true,Kind="ExpandString",Value="user-icon-before"});
    var manager=new TransactionManager(backend,NewState());var receipt=manager.Apply(PlanOf(changes));manager.Rollback(receipt.FilePath);
    Assert(backend.Read(changes[0]).Kind=="ExpandString" && backend.Read(changes[0]).Value=="user-icon-before");
});
Test("exclusive desktop profile refuses to overwrite later external changes", () =>
{
    var backend=new MemoryBackend();var manager=new TransactionManager(backend,NewState());
    var plan=PlanOf(FileChange("owned","seven"));plan.Exclusive=true;var receipt=manager.Apply(plan);
    backend.Write(FileChange("owned",""),new(){Exists=true,Kind="File",Bytes=Encoding.UTF8.GetBytes("external")});
    Throws(()=>manager.Apply(plan));Assert(manager.History().Count==1);
    Assert(manager.Rollback(receipt.FilePath).Status=="RollbackIncomplete");
    Assert(Encoding.UTF8.GetString(backend.Values["owned"].Bytes!)=="external");
});
Test("desktop registry permission is an explicit value allowlist", () =>
{
    var good=new Change{Kind=ChangeKind.Registry,Target=DesktopRegistryPolicy.Dwm,ValueName="CaptionButtons",ValueKind="DWord",Value="2"};
    Throws(()=>new WindowsBackend(NewState()).Validate(good));
    new DesktopBackend(NewState()).Validate(good);
    foreach(var bad in new[]{new Change{Kind=ChangeKind.Registry,Target=DesktopRegistryPolicy.Dwm,ValueName="Foreign"},new Change{Kind=ChangeKind.Registry,Target=DesktopRegistryPolicy.Shell,ValueName="Unrelated"},new Change{Kind=ChangeKind.Registry,Target=@"HKLM\Software\Microsoft\Windows\DWM",ValueName="CaptionButtons"}})
        Throws(()=>new DesktopBackend(NewState()).Validate(bad));
});
Test("native appearance operations participate in failed apply rollback", () =>
{
    var backend=new MemoryBackend();var manager=new TransactionManager(backend,NewState());
    var style=new Change{Kind=ChangeKind.VisualStyle,Target="Windows.VisualStyle",ValueKind="VisualStyle",Value="seven"};
    backend.Write(style,new(){Exists=true,Kind="VisualStyle",Value="previous"});
    backend.FailAfterWrite="Windows.Wallpaper";
    Throws(()=>manager.Apply(PlanOf(style,new Change{Kind=ChangeKind.Wallpaper,Target="Windows.Wallpaper",ValueKind="Wallpaper",Value="new-wallpaper"})));
    Assert(backend.Values["Windows.VisualStyle|"].Value=="previous");
    Assert(!backend.Values.ContainsKey("Windows.Wallpaper|"));
});
Test("taskbar preferences reject invalid grouping before a journal is created",()=>
{
    Throws(()=>new TaskbarPreferences(Combine:-1).Changes().ToArray());
    Throws(()=>new TaskbarPreferences(Combine:3).Changes().ToArray());
});
Test("native taskbar customization is adopted while theme conflicts stay protected",()=>
{
    var backend=new MemoryBackend();var manager=new TransactionManager(backend,NewState());
    var setting=new TaskbarPreferences().Changes().Single(c=>c.ValueName=="TaskbarSmallIcons");
    var original=PlanOf(setting,FileChange("theme","seven"));original.Exclusive=true;
    var first=manager.Apply(original);
    backend.Write(setting,new(){Exists=true,Kind="DWord",Value="1"});
    var changed=new TaskbarPreferences(SmallIcons:true).Changes().Single(c=>c.ValueName=="TaskbarSmallIcons");
    var update=PlanOf(changed,FileChange("theme","updated"));update.Exclusive=true;
    update.AdoptUserPreferences=TaskbarPreferences.UserSettingIdentities.ToHashSet();
    var second=manager.Apply(update,allowProfileUpdate:true);
    manager.Rollback(second.FilePath,preserveUserChanges:TaskbarPreferences.UserSettingIdentities);
    var undo=manager.Rollback(first.FilePath,preserveUserChanges:TaskbarPreferences.UserSettingIdentities);
    Assert(undo.Status=="RolledBack"&&undo.Entries.Any(e=>e.State=="Preserved"));
    Assert(backend.Read(setting).Value=="1");Assert(!backend.Values.ContainsKey("theme"));
});
Test("untrusted display providers are rejected without staging files",()=>
{
    string file=Path.Combine(NewState(),"display.dll");Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllBytes(file,[77,90,0,0]);Throws(()=>ExternalDisplayProvider.Read(file));
});
Test("machine settings adapter requires elevation before touching HKLM",()=>
{
    if(WindowsBackend.Inspect().IsAdministrator)return;
    Throws(()=>new MachineSeven().Apply());
    Throws(()=>new MachineSeven().Restore());
});
Test("metadata history preserves ordering and status while full receipts still restore bytes",()=>
{
    var backend=new MemoryBackend();var manager=new TransactionManager(backend,NewState());
    var first=manager.Apply(PlanOf(FileChange("a","original")));
    var second=manager.Apply(PlanOf(FileChange("a","updated")));
    var headers=manager.History(false);var full=manager.History();
    Assert(headers.Select(r=>r.Id).SequenceEqual(full.Select(r=>r.Id)));
    Assert(headers.All(r=>r.Entries.Count==0));
    manager.Rollback(second.FilePath);
    Assert(Encoding.UTF8.GetString(backend.Values["a"].Bytes!)=="original");
    Assert(manager.History(false).Single(r=>r.Id==second.Id).Status=="RolledBack");
    manager.Rollback(first.FilePath);Assert(!backend.Values.ContainsKey("a"));
});
Test("a partial preferences update retains conflict protection for older appearance settings",()=>
{
    var backend=new MemoryBackend();var manager=new TransactionManager(backend,NewState());
    var original=PlanOf(FileChange("taskbar","default"),FileChange("menu","default"));original.Exclusive=true;
    manager.Apply(original);
    var preferences=PlanOf(FileChange("taskbar","custom"));preferences.Exclusive=true;
    manager.Apply(preferences,allowProfileUpdate:true);
    backend.Write(FileChange("menu",""),new(){Exists=true,Kind="File",Bytes=Encoding.UTF8.GetBytes("foreign")});
    Throws(()=>manager.Apply(original,allowProfileUpdate:true));
    Assert(Encoding.UTF8.GetString(backend.Values["menu"].Bytes!)=="foreign");
});
Test("taskbar changes restore both appbar state and saved preferences after failure",()=>
{
    var backend=new MemoryBackend();var manager=new TransactionManager(backend,NewState());
    var state=new Change{Kind=ChangeKind.TaskbarState,Target="Windows.TaskbarState"};
    backend.Write(state,new(){Exists=true,Kind="TaskbarState",Value="0"});
    backend.FailAfterWrite="Windows.TaskbarState";
    Throws(()=>manager.Apply(PlanOf(new TaskbarPreferences(AutoHide:true,Combine:2).Changes().ToArray())));
    Assert(backend.Read(state).Value=="0");
    Assert(!backend.Values.ContainsKey(TaskbarPreferences.SavedPath));
    Assert(manager.History().Single().Status=="RolledBack");
});
Test("saved taskbar customization survives rebuilding the Seven desktop plan",()=>
{
    string root=NewState();Directory.CreateDirectory(root);
    string style=Path.Combine(root,"test.msstyles"),wallpaper=Path.Combine(root,"test.png");
    File.WriteAllBytes(style,[0]);File.WriteAllBytes(wallpaper,[0]);
    var preferences=new TaskbarPreferences(Locked:false,AutoHide:true,SmallIcons:true,Combine:2,Peek:false);
    JsonFile.Write(SafePath.Under(root,TaskbarPreferences.SavedPath),preferences);
    var plan=DesktopProfile.BuildSeven(root,style,wallpaper);
    Assert(plan.Changes.Single(c=>c.ValueName=="TaskbarGlomLevel").Value=="2");
    Assert(plan.Changes.Single(c=>c.Kind==ChangeKind.TaskbarState).Value=="1");
    Assert(plan.Changes.Select(c=>c.Identity).Distinct().Count()==plan.Changes.Count);
});
Test("runtime status reads live delete-on-close UTF16 metadata and distinguishes loading from loaded",()=>
{
    string root=NewState(),folder=Path.Combine(root,"Data","Engine","ModsWritable","mod-status");Directory.CreateDirectory(folder);
    string path=Path.Combine(folder,"100_123456_200_local@aeroforge-aerexplorer");
    using(var writer=new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.Read,4096,FileOptions.DeleteOnClose))
    {
        writer.Write(Encoding.Unicode.GetBytes("explorer.exe|Loading..."));writer.Flush();
        var host=new ShellHost(root,new Catalog());
        Assert(host.ExplorerStates() is [{ProcessId:200,Status:"Loading...",ModuleId:"local@aeroforge-aerexplorer"}]);
        writer.SetLength(0);writer.Position=0;writer.Write(Encoding.Unicode.GetBytes("Explorer.EXE|Loaded"));writer.Flush();
        Assert(host.ExplorerStates().Single().Status=="Loaded");
    }
    Assert(new ShellHost(root,new Catalog()).ExplorerStates().Length==0);
});
Test("XP themes catalog generates Control Panel .theme files for all pack styles and maps RetroBar themes",()=>
{
    string dir=NewState(),lunaDir=Path.Combine(dir,"Luna");Directory.CreateDirectory(lunaDir);
    byte[] pe=new byte[128];pe[0]=77;pe[1]=90;pe[60]=64;pe[64]=80;pe[65]=69;
    byte[] icon=Convert.FromHexString("0000010001000101000001002000300000001600000028000000010000000200000001002000000000000400000000000000000000000000000000000000FF00FFFF00000000");
    byte[] jpg=[0xFF,0xD8,0xFF,0xD9];
    File.WriteAllBytes(Path.Combine(lunaDir,"Luna.msstyles"),pe);
    File.WriteAllBytes(Path.Combine(lunaDir,"Homestead.msstyles"),pe);
    File.WriteAllBytes(Path.Combine(lunaDir,"Metallic.msstyles"),pe);
    File.WriteAllBytes(Path.Combine(dir,"test.ico"),icon);
    File.WriteAllBytes(Path.Combine(dir,"Bliss.jpg"),jpg);
    var manifest=new XpPackManifest
    {
        Source="unit-test multi-style fixture",License="test only",Style="Luna/Luna.msstyles",Wallpaper="Bliss.jpg",
        Files=[new("Luna/Luna.msstyles",Hashing.Bytes(pe)),new("Luna/Homestead.msstyles",Hashing.Bytes(pe)),new("Luna/Metallic.msstyles",Hashing.Bytes(pe)),new("test.ico",Hashing.Bytes(icon)),new("Bliss.jpg",Hashing.Bytes(jpg))],
        Icons=new[]{"computer","documents","network","recycle-empty","recycle-full","programs","settings","search","help","run","shutdown","printers","start"}.ToDictionary(r=>r,_=>"test.ico")
    };
    var pack=XpThemePack.Read(manifest,dir);
    string stagedRoot=Path.Combine(NewState(),"Root");
    var plan=XpThemesCatalog.BuildPlan(pack,stagedRoot);
    Assert(plan.Changes.Count==3,$"Expected 3 .theme files, got {plan.Changes.Count}");
    var names=plan.Changes.Select(c=>c.Target).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
    Assert(names.SequenceEqual(["WinMim-XP-Homestead.theme","WinMim-XP-Luna.theme","WinMim-XP-Metallic.theme"]));
    string lunaTheme=Encoding.Unicode.GetString(plan.Changes.Single(c=>c.Target=="WinMim-XP-Luna.theme").Content!);
    Assert(lunaTheme.Contains("[VisualStyles]",StringComparison.Ordinal)&&lunaTheme.Contains("Luna.msstyles",StringComparison.Ordinal)&&lunaTheme.Contains("Bliss.jpg",StringComparison.Ordinal));
    Assert(XpThemesCatalog.DetectRetroBarTheme(@"C:\XP\Luna\Luna.msstyles",null)==RetroBarHost.XpBlueThemeName);
    Assert(XpThemesCatalog.DetectRetroBarTheme(@"C:\XP\Luna\Homestead.msstyles",null)==RetroBarHost.XpOliveThemeName);
    Assert(XpThemesCatalog.DetectRetroBarTheme(@"C:\XP\Luna\Metallic.msstyles",null)==RetroBarHost.XpSilverThemeName);
    Assert(XpThemesCatalog.IsStyleFromPack(pack,Path.Combine(dir,"Luna","Metallic.msstyles")));
    Assert(!XpThemesCatalog.IsStyleFromPack(pack,@"C:\Windows\Resources\Themes\Aero\Aero.msstyles"));
});
Test("Control Panel XP style switching rolls back cleanly while rejecting unrelated external styles",()=>
{
    var backend=new MemoryBackend();var manager=new TransactionManager(backend,NewState());
    var style=new Change{Kind=ChangeKind.VisualStyle,Target="Windows.VisualStyle",ValueKind="VisualStyle",Value=new VisualStyleState(@"C:\XP\Luna\Luna.msstyles","NormalColor","NormalSize").Encode()};
    backend.Write(style,new(){Exists=true,Kind="VisualStyle",Value=new VisualStyleState(@"C:\Windows\Resources\Themes\Aero\Aero.msstyles","NormalColor","NormalSize").Encode()});
    var plan=PlanOf(style);plan.Exclusive=true;
    manager.Apply(plan);
    // Simulate user switching from Luna Blue to Luna Silver inside Windows Control Panel
    backend.Write(style,new(){Exists=true,Kind="VisualStyle",Value=new VisualStyleState(@"C:\XP\Luna\Metallic.msstyles","NormalColor","NormalSize").Encode()});
    bool AcceptPackStyle(JournalEntry e,ValueState cur)=>e.Change.Kind==ChangeKind.VisualStyle&&cur.Value is not null&&VisualStyleState.Decode(cur.Value).Path.StartsWith(@"C:\XP\Luna\",StringComparison.OrdinalIgnoreCase);
    manager.RollbackOwned(acceptCurrentState:AcceptPackStyle);
    Assert(VisualStyleState.Decode(backend.Read(style).Value!).Path.Equals(@"C:\Windows\Resources\Themes\Aero\Aero.msstyles",StringComparison.OrdinalIgnoreCase));
    // Now verify an external non-XP style is still protected as a conflict
    manager.Apply(plan);
    backend.Write(style,new(){Exists=true,Kind="VisualStyle",Value=new VisualStyleState(@"C:\Custom\ThirdParty.msstyles","NormalColor","NormalSize").Encode()});
    Throws(()=>manager.RollbackOwned(acceptCurrentState:AcceptPackStyle));
    Assert(VisualStyleState.Decode(backend.Read(style).Value!).Path.Equals(@"C:\Custom\ThirdParty.msstyles",StringComparison.OrdinalIgnoreCase));
});
Test("XP pack auto-download verifies SHA-256 and imports into an immutable folder",()=>
{
    var fixture=XpFixture();
    string zipDir=NewState();Directory.CreateDirectory(zipDir);
    string zipPath=Path.Combine(zipDir,"pack.zip");
    JsonFile.Write(Path.Combine(fixture.Directory,"manifest.json"),fixture.Pack.Manifest);
    System.IO.Compression.ZipFile.CreateFromDirectory(fixture.Directory,zipPath);
    byte[] zipBytes=File.ReadAllBytes(zipPath);
    string contentDir=NewState();
    string xpDir=Path.Combine(contentDir,"xp");Directory.CreateDirectory(xpDir);
    var dep=new Dependency{Id="xp-pack",Name="WinMim XP Pack",Version="0.1.8",FileName="WinMim-XP-Pack-0.1.8.zip",DownloadUrl="https://github.com/Bu11t0N/WinMim/releases/download/v0.1.8/WinMim-XP-Pack-0.1.8.zip",Sha256=Hashing.Bytes(zipBytes)};
    JsonFile.Write(Path.Combine(xpDir,"pack-source.json"),dep);
    var transport=new SyntheticRelease(zipBytes);
    string cacheDir=NewState(),destRoot=NewState(),selPath=Path.Combine(NewState(),"xp-pack.json");
    bool downloaded=ThemePreparation.PrepareXpPackAsync(contentDir,cacheDir,transport:transport,destinationRoot:destRoot,selectionPath:selPath).GetAwaiter().GetResult();
    Assert(downloaded&&transport.Requests==1);
    Assert(File.Exists(selPath));
    string selectedManifest=JsonFile.Read<string>(selPath);
    var imported=XpThemePack.ReadPersonalManifest(selectedManifest);
    Assert(imported.Manifest.Style=="test.msstyles");
    // Corrupt SHA-256 must fail
    dep.Sha256=new string('0',64);
    JsonFile.Write(Path.Combine(xpDir,"pack-source.json"),dep);
    Throws(()=>ThemePreparation.PrepareXpPackAsync(contentDir,NewState(),transport:new SyntheticRelease(zipBytes),destinationRoot:NewState(),selectionPath:Path.Combine(NewState(),"bad.json")).GetAwaiter().GetResult());
});
Test("XP shell profile includes classic file picker and classic desktop icons without blockers",()=>
{
    string content=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../content"));
    var store=new ContentStore(content);var catalog=store.Load();
    var shell=new ProfilePlanner(store,catalog).Build("windowsxp");
    Assert(shell.Blockers.Count==0,string.Join("; ",shell.Blockers));
    Assert(shell.Modules.Contains("classic-file-picker-dialog"),"Missing classic-file-picker-dialog in windowsxp");
    Assert(shell.Modules.Contains("classic-desktop-icons"),"Missing classic-desktop-icons in windowsxp");
    Assert(shell.Modules.Contains("winmim-shell-behavior"),"Missing winmim-shell-behavior in windowsxp");
    Assert(shell.Modules.Contains("winmim-classic-frames"),"Missing winmim-classic-frames in windowsxp");
});
Test("XP pack default path stays outside USERPROFILE and failed pending entries roll back cleanly",()=>
{
    string profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
    Assert(!Path.GetFullPath(XpThemePack.UserAssets).StartsWith(profile,StringComparison.OrdinalIgnoreCase),"XpThemePack.UserAssets must not be inside USERPROFILE (DWM-1 cannot read it)");
    // A partially written Pending entry that fails read-after-write verification must roll back cleanly, not become Conflict.
    var backend=new PartialWriteBackend();
    var manager=new TransactionManager(backend,NewState());
    var change=FileChange("partial","desired");
    backend.Write(change,ValueState.Desired(FileChange("partial","before")));
    Throws(()=>manager.Apply(PlanOf(change)));
    Assert(manager.History().Single().Status=="RolledBack","Failed pending entry must roll back cleanly");
    Assert(Encoding.UTF8.GetString(backend.Read(change).Bytes!)=="before");
});
Test("XP system themes mirror and Control Panel theme-switch restore filter work cleanly",()=>
{
    var fixture=XpFixture();
    string manifestPath=Path.Combine(fixture.Directory,"manifest.json");
    JsonFile.Write(manifestPath,fixture.Pack.Manifest);
    string mirrorDir=Path.Combine(NewState(),"Mirror"),mirrorState=Path.Combine(NewState(),"MirrorState");
    var receipt=XpSystemThemesMirror.Apply(manifestPath,mirrorDir,mirrorState);
    Assert(receipt.Status=="Applied"&&File.Exists(Path.Combine(mirrorDir,"test.msstyles"))&&!File.Exists(Path.Combine(mirrorDir,"test.ico")));
    Assert(XpSystemThemesMirror.HasRecoveryWorkIn(mirrorState,mirrorDir));
    XpSystemThemesMirror.Restore(mirrorDir,mirrorState);
    Assert(!XpSystemThemesMirror.HasRecoveryWorkIn(mirrorState,mirrorDir)&&!File.Exists(Path.Combine(mirrorDir,"test.msstyles")));
    var mirrorPlan=XpThemesCatalog.BuildPlan(fixture.Pack,NewState(),useSystemThemesMirror:true);
    string themeText=Encoding.Unicode.GetString(mirrorPlan.Changes.Single().Content!);
    Assert(themeText.Contains(@"%ResourceDir%\Themes\WinMimXP\test.msstyles",StringComparison.Ordinal));
    Assert(themeText.Contains(@"Assets\test.ico,0",StringComparison.Ordinal));
    Assert(XpThemesCatalog.IsThemeSwitchManagedChange(new(){Kind=ChangeKind.Registry,Target=Classic95Profile.ColorsKey,ValueName="Hilight"}));
    Assert(XpThemesCatalog.IsThemeSwitchManagedChange(new(){Kind=ChangeKind.Registry,Target=@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\{20D04FE0-3AEA-1069-A2D8-08002B30309D}\DefaultIcon",ValueName=""}));
    Assert(XpThemesCatalog.IsThemeSwitchManagedChange(new(){Kind=ChangeKind.Registry,Target=DesktopRegistryPolicy.Shell,ValueName="SkinVariationC2"}));
    Assert(!XpThemesCatalog.IsThemeSwitchManagedChange(new(){Kind=ChangeKind.Registry,Target=@"HKCU\Software\Microsoft\Windows\CurrentVersion\Run",ValueName="AeroForge"}));
    Assert(XpThemesCatalog.DetectOpenShellVariation(@"C:\Themes\Homestead.msstyles",null)=="Olive Green");
    Assert(XpThemesCatalog.DetectOpenShellVariation(@"C:\Themes\Metallic.msstyles",null)=="Silver");
    Assert(XpThemesCatalog.DetectOpenShellVariation(@"C:\Themes\Luna.msstyles",null)=="");
});
Test("classic frame styling includes RetroBar Properties while non-frame mods still exclude RetroBar",()=>
{
    string frameIni=ProfilePlanner.Ini(new Module{Id="winmim-classic-frames",Includes=["*"]},true,new Profile());
    var frameExcluded=frameIni.Split("\r\n").Single(s=>s.StartsWith("Exclude=")).Substring(8).Split('|');
    Assert(!frameExcluded.Contains("RetroBar.exe"),"winmim-classic-frames must style RetroBar dialog frames");
    string otherIni=ProfilePlanner.Ini(new Module{Id="aerexplorer",Includes=["explorer.exe"]},true,new Profile());
    var otherExcluded=otherIni.Split("\r\n").Single(s=>s.StartsWith("Exclude=")).Substring(8).Split('|');
    Assert(otherExcluded.Contains("RetroBar.exe"),"non-frame mods must keep RetroBar excluded");
});
Test("in-app updater detects newer GitHub release, verifies installer PE, and cleans old artifacts",()=>
{
    string releaseJson="{\"tag_name\":\"v0.9.0\",\"body\":\"Bug fixes\",\"html_url\":\"https://github.com/Bu11t0N/WinMim/releases/tag/v0.9.0\",\"assets\":[{\"name\":\"WinMim-Preview-0.9.0-x64-Setup.exe\",\"size\":128,\"browser_download_url\":\"https://github.com/Bu11t0N/WinMim/releases/download/v0.9.0/WinMim-Preview-0.9.0-x64-Setup.exe\"}]}";
    var check=AppUpdater.CheckForUpdateAsync(new SyntheticRelease(Encoding.UTF8.GetBytes(releaseJson)),currentOverride:new Version(0,2,2)).GetAwaiter().GetResult();
    Assert(check.UpdateAvailable && check.LatestVersion==new Version(0,9,0) && check.AssetName=="WinMim-Preview-0.9.0-x64-Setup.exe");
    var same=AppUpdater.CheckForUpdateAsync(new SyntheticRelease(Encoding.UTF8.GetBytes(releaseJson)),currentOverride:new Version(0,9,0)).GetAwaiter().GetResult();
    Assert(!same.UpdateAvailable,"Same version must not report an update");

    string updDir=Path.Combine(NewState(),"Updates"),dlDir=Path.Combine(NewState(),"Downloads");
    Directory.CreateDirectory(updDir);Directory.CreateDirectory(dlDir);
    File.WriteAllBytes(Path.Combine(updDir,"WinMim-Preview-0.2.1-x64-Setup.exe"),new byte[64]);
    byte[] fakeExe=new byte[128];fakeExe[0]=(byte)'M';fakeExe[1]=(byte)'Z';
    string downloaded=AppUpdater.DownloadInstallerAsync(check,transport:new SyntheticRelease(fakeExe),destinationDir:updDir).GetAwaiter().GetResult();
    Assert(File.Exists(downloaded) && !File.Exists(Path.Combine(updDir,"WinMim-Preview-0.2.1-x64-Setup.exe")),"Old installer should be swept before saving new one");

    string oldPack=Path.Combine(dlDir,"WinMim-XP-Pack-0.1.9.zip"),newPack=Path.Combine(dlDir,"WinMim-XP-Pack-0.2.2.zip");
    File.WriteAllBytes(oldPack,[1,2]);File.SetLastWriteTimeUtc(oldPack,DateTime.UtcNow.AddDays(-2));
    File.WriteAllBytes(newPack,[3,4]);File.SetLastWriteTimeUtc(newPack,DateTime.UtcNow);
    int removed=AppUpdater.CleanupOldArtifacts(updDir,dlDir);
    Assert(removed>=2 && !File.Exists(downloaded) && !File.Exists(oldPack) && File.Exists(newPack),"Cleanup should remove old installers and superseded XP packs");
});
Test("rollback and overwrite retire locked windhawk.dll and .whl engine binaries cleanly", () =>
{
    string root = NewState();
    var backend = new WindowsBackend(root);
    var manager = new TransactionManager(backend, NewState());
    byte[] peBytes = File.ReadAllBytes(Path.Combine(Environment.SystemDirectory, "version.dll"));
    var windhawkDll = new Change { Kind = ChangeKind.File, Target = "Engine/1.7.3/64/windhawk.dll", Content = peBytes };
    var libcxx = new Change { Kind = ChangeKind.File, Target = "Data/Engine/Mods/64/libc++.whl", Content = peBytes };
    var libunwind = new Change { Kind = ChangeKind.File, Target = "Data/Engine/Mods/64/libunwind.whl", Content = peBytes };
    var receipt = manager.Apply(PlanOf(windhawkDll, libcxx, libunwind));
    nint h1 = 0, h2 = 0, h3 = 0, hOverwrite = 0;
    try
    {
        h1 = System.Runtime.InteropServices.NativeLibrary.Load(SafePath.Under(root, windhawkDll.Target));
        h2 = System.Runtime.InteropServices.NativeLibrary.Load(SafePath.Under(root, libcxx.Target));
        h3 = System.Runtime.InteropServices.NativeLibrary.Load(SafePath.Under(root, libunwind.Target));
        var restored = manager.Rollback(receipt.FilePath);
        Assert(restored.Status == "RolledBack", "Locked windhawk.dll and .whl files must roll back via retirement");
        Assert(!backend.Read(windhawkDll).Exists && !backend.Read(libcxx).Exists && !backend.Read(libunwind).Exists);
        Assert(Directory.GetFiles(Path.Combine(root, "Data/Engine/Retired"), "*.dll").Length == 3);

        // Also verify overwriting a mapped engine DLL retires the locked file instead of throwing AccessDenied.
        var receipt2 = manager.Apply(PlanOf(windhawkDll));
        hOverwrite = System.Runtime.InteropServices.NativeLibrary.Load(SafePath.Under(root, windhawkDll.Target));
        backend.Write(windhawkDll, new ValueState { Exists = true, Kind = "File", Bytes = peBytes });
        Assert(backend.Read(windhawkDll).Exists);
    }
    finally
    {
        if (h1 != 0) System.Runtime.InteropServices.NativeLibrary.Free(h1);
        if (h2 != 0) System.Runtime.InteropServices.NativeLibrary.Free(h2);
        if (h3 != 0) System.Runtime.InteropServices.NativeLibrary.Free(h3);
        if (hOverwrite != 0) System.Runtime.InteropServices.NativeLibrary.Free(hOverwrite);
    }
    backend.CleanupRetiredModules();
    Assert(!Directory.Exists(Path.Combine(root, "Data/Engine/Retired")), "All retired binaries should be deleted after unload");
});
Test("WiX installer schedules silent appearance restore before uninstall", () =>
{
    string dir = AppContext.BaseDirectory;
    while (dir != null && !File.Exists(Path.Combine(dir, "installer", "WinMim.wxs")))
        dir = Path.GetDirectoryName(dir)!;
    Assert(dir != null, "Could not locate installer/WinMim.wxs");
    string wxs = File.ReadAllText(Path.Combine(dir!, "installer", "WinMim.wxs"));
    Assert(wxs.Contains("WinMimRestoreOnUninstall"), "Missing uninstall restore CustomAction");
    Assert(wxs.Contains("--uninstall-restore"), "CustomAction must invoke --uninstall-restore");
    Assert(wxs.Contains("Before=\"InstallValidate\""), "Restore must run before InstallValidate");
    Assert(wxs.Contains("REMOVE=\"ALL\""), "Restore must trigger on uninstall");
    Assert(wxs.Contains("Return=\"ignore\""), "Uninstall must never be blocked if recovery fails");
});
Test("in-app updater reads prerelease GitHub releases array, skips drafts, and picks highest setup asset", () =>
{
    Assert(AppUpdater.ReleasesApiUrl.Contains("/releases?"), "Updater must query /releases list rather than /releases/latest (404 on prerelease-only repos)");
    string releasesJson = """
    [
      {"tag_name":"v0.2.5","draft":true,"prerelease":true,"assets":[{"name":"WinMim-Preview-0.2.5-x64-Setup.exe","size":100,"browser_download_url":"https://github.com/Bu11t0N/WinMim/releases/download/v0.2.5/WinMim-Preview-0.2.5-x64-Setup.exe"}]},
      {"tag_name":"v0.2.4","draft":false,"prerelease":true,"html_url":"https://github.com/Bu11t0N/WinMim/releases/tag/v0.2.4","assets":[{"name":"WinMim-XP-Pack-0.2.4.zip","size":100,"browser_download_url":"https://github.com/Bu11t0N/WinMim/releases/download/v0.2.4/WinMim-XP-Pack-0.2.4.zip"},{"name":"WinMim-Preview-0.2.4-x64-Setup.exe","size":200,"browser_download_url":"https://github.com/Bu11t0N/WinMim/releases/download/v0.2.4/WinMim-Preview-0.2.4-x64-Setup.exe"}]},
      {"tag_name":"v0.2.3","draft":false,"prerelease":true,"assets":[{"name":"WinMim-Preview-0.2.3-x64-Setup.exe","size":190,"browser_download_url":"https://github.com/Bu11t0N/WinMim/releases/download/v0.2.3/WinMim-Preview-0.2.3-x64-Setup.exe"}]}
    ]
    """;
    var check = AppUpdater.CheckForUpdateAsync(new SyntheticRelease(Encoding.UTF8.GetBytes(releasesJson)), new Version(0, 2, 3)).GetAwaiter().GetResult();
    Assert(check.UpdateAvailable && check.LatestVersion == new Version(0, 2, 4), "Expected prerelease v0.2.4 update over v0.2.3");
    Assert(check.AssetName == "WinMim-Preview-0.2.4-x64-Setup.exe");
    var upToDate = AppUpdater.CheckForUpdateAsync(new SyntheticRelease(Encoding.UTF8.GetBytes(releasesJson)), new Version(0, 2, 4)).GetAwaiter().GetResult();
    Assert(!upToDate.UpdateAvailable && upToDate.LatestVersion == new Version(0, 2, 4));
});
Test("XP Control Panel policy uses native Control Panel cleanly and codifies native-first principles", () =>
{
    string dir = AppContext.BaseDirectory;
    while (dir != null && !File.Exists(Path.Combine(dir, "content", "catalog.json")))
        dir = Path.GetDirectoryName(dir)!;
    Assert(dir != null, "Could not locate repo root");
    var store = new ContentStore(Path.Combine(dir!, "content"));
    var catalog = store.Load();
    var planner = new ProfilePlanner(store, catalog);

    var xpPlan = planner.Build("windowsxp");
    var xpIniBytes = xpPlan.Changes.Single(c => c.Kind == ChangeKind.File && c.Target.EndsWith("winmim-shell-behavior.ini", StringComparison.OrdinalIgnoreCase)).Content!;
    string xpIni = Encoding.Unicode.GetString(xpIniBytes);
    Assert(xpIni.Contains("useXpControlPanel=0"), "XP profile must keep useXpControlPanel=0 so native Control Panel is primary");

    var sevenPlan = planner.Build("seven");
    var sevenIniBytes = sevenPlan.Changes.Single(c => c.Kind == ChangeKind.File && c.Target.EndsWith("winmim-shell-behavior.ini", StringComparison.OrdinalIgnoreCase)).Content!;
    string sevenIni = Encoding.Unicode.GetString(sevenIniBytes);
    Assert(sevenIni.Contains("useXpControlPanel=0"), "Seven profile must keep useXpControlPanel=0");

    string cpp = File.ReadAllText(Path.Combine(dir!, "src", "WinMim.Native", "winmim-shell-behavior.wh.cpp"));
    Assert(!cpp.Contains("--control-panel"), "winmim-shell-behavior must not hijack native Control Panel into a custom form");
    Assert(cpp.Contains("ms-settings:") && cpp.Contains("control.exe"), "winmim-shell-behavior must route ms-settings: root to native control.exe");

    string classicProfileCs = File.ReadAllText(Path.Combine(dir!, "src", "AeroForge.Core", "Classic95Profile.cs"));
    Assert(!classicProfileCs.Contains("--control-panel"), "Classic95Profile must use native control_panel Start Menu item");
    Assert(classicProfileCs.Contains("\"AllItemsIconView\",\"0\"") && classicProfileCs.Contains("\"StartupPage\",\"0\""), "XP Control Panel must default to Category View");
    Assert(classicProfileCs.Contains("\"ShowedToolbar\",\"0\""), "Open-Shell ClassicExplorer must set ShowedToolbar=0 to auto-enable toolbar");

    string agents = File.ReadAllText(Path.Combine(dir!, "AGENTS.md"));
    string readmeEn = File.ReadAllText(Path.Combine(dir!, "README.md"));
    string readmeRu = File.ReadAllText(Path.Combine(dir!, "README.ru.md"));
    Assert(agents.Contains("Architecture & Native-First Priorities"), "AGENTS.md must codify native-first priorities");
    Assert(readmeEn.Contains("Architecture & Native-First Principles"), "README.md must codify native-first principles");
    Assert(readmeRu.Contains("приоритет штатных механизмов"), "README.ru.md must codify native-first principles");
});
Test("XP profile enables allResourceRedirect with .mun mappings and upgrades outdated XP packs", () =>
{
    string dir = AppContext.BaseDirectory;
    while (dir != null && !File.Exists(Path.Combine(dir, "content", "catalog.json")))
        dir = Path.GetDirectoryName(dir)!;
    Assert(dir != null);
    var store = new ContentStore(Path.Combine(dir!, "content"));
    var catalog = store.Load();

    byte[] resPe = new byte[128];
    resPe[0] = (byte)'M'; resPe[1] = (byte)'Z'; resPe[60] = 64;
    resPe[64] = (byte)'P'; resPe[65] = (byte)'E';
    string iconDir = Path.Combine(NewState(), "Resources");
    Directory.CreateDirectory(iconDir);
    var packFiles = new List<PrivateIconFile>();
    foreach (string dll in new[] { "pnidui.dll", "SndVolSSO.dll", "stobject.dll", "imageres.dll" })
    {
        File.WriteAllBytes(Path.Combine(iconDir, dll), resPe);
        packFiles.Add(new PrivateIconFile { FileName = dll, Sha256 = Hashing.Bytes(resPe) });
    }
    JsonFile.Write(Path.Combine(iconDir, "manifest.json"), new PrivateIconPack { Source = "test", Files = packFiles });

    var xpPlan = new ProfilePlanner(store, catalog).Build("windowsxp", privateIconPack: iconDir);
    var redirectIniBytes = xpPlan.Changes.Single(c => c.Kind == ChangeKind.File && c.Target.EndsWith("icon-resource-redirect.ini", StringComparison.OrdinalIgnoreCase)).Content!;
    string redirectIni = Encoding.Unicode.GetString(redirectIniBytes);
    Assert(redirectIni.Contains("allResourceRedirect=1"), "XP must enable allResourceRedirect=1 for LoadIconWithScaleDown tray icons");
    Assert(redirectIni.Contains(@"SystemResources\pnidui.dll.mun"), "Must map pnidui.dll.mun");
    Assert(redirectIni.Contains(@"SystemResources\SndVolSSO.dll.mun"), "Must map SndVolSSO.dll.mun");
    Assert(redirectIni.Contains(@"SystemResources\stobject.dll.mun"), "Must map stobject.dll.mun");

    // Verify official pack update detection re-downloads when pack-source hash changes.
    string packV1Dir = NewState();
    Directory.CreateDirectory(Path.Combine(packV1Dir, "Luna"));
    File.WriteAllBytes(Path.Combine(packV1Dir, "Luna", "luna.msstyles"), resPe);
    string msHash = Hashing.Bytes(resPe);
    var v1Manifest = new XpPackManifest { SchemaVersion = 1, Build = 0, Source = "v1", License = "test", Style = "Luna/luna.msstyles", Files = [new("Luna/luna.msstyles", msHash)] };
    byte[] BuildPackZip(XpPackManifest manifest)
    {
        string zpath = Path.Combine(NewState(), "pack.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(zpath)!);
        using (var za = System.IO.Compression.ZipFile.Open(zpath, System.IO.Compression.ZipArchiveMode.Create))
        {
            var e1 = za.CreateEntry("Luna/luna.msstyles"); using (var s = e1.Open()) s.Write(resPe);
            var e2 = za.CreateEntry("manifest.json"); using (var s = e2.Open()) s.Write(Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(manifest, JsonFile.Options)));
        }
        return File.ReadAllBytes(zpath);
    }
    byte[] zip1 = BuildPackZip(v1Manifest);
    var v2Manifest = new XpPackManifest { SchemaVersion = 1, Build = 0, Source = "v2", License = "test", Style = "Luna/luna.msstyles", Files = [new("Luna/luna.msstyles", msHash)] };
    byte[] zip2 = BuildPackZip(v2Manifest);

    string contentTmp = NewState(), xpTmp = Path.Combine(contentTmp, "xp");
    Directory.CreateDirectory(xpTmp);
    JsonFile.Write(Path.Combine(xpTmp, "pack-source.json"), new Dependency
    {
        Id = "winmim-xp-pack", Version = "0.2.5", Name = "XP Pack",
        DownloadUrl = "https://github.com/Bu11t0N/WinMim/releases/download/v0.2.5/WinMim-XP-Pack-0.2.5.zip",
        Sha256 = Hashing.Bytes(zip1), FileName = "WinMim-XP-Pack-0.2.5.zip"
    });
    string cacheTmp = NewState(), destTmp = NewState(), selTmp = Path.Combine(NewState(), "sel.json");
    var tr1 = new SyntheticRelease(zip1);
    Assert(ThemePreparation.PrepareXpPackAsync(contentTmp, cacheTmp, transport: tr1, destinationRoot: destTmp, selectionPath: selTmp).GetAwaiter().GetResult());
    Assert(!XpThemePack.NeedsOfficialPackUpdate(contentTmp, selTmp, destTmp));
    Assert(!ThemePreparation.PrepareXpPackAsync(contentTmp, cacheTmp, transport: tr1, destinationRoot: destTmp, selectionPath: selTmp).GetAwaiter().GetResult());

    // Simulate shipping v0.2.6 pack-source.json with new hash -> must trigger upgrade!
    JsonFile.Write(Path.Combine(xpTmp, "pack-source.json"), new Dependency
    {
        Id = "winmim-xp-pack", Version = "0.2.6", Name = "XP Pack",
        DownloadUrl = "https://github.com/Bu11t0N/WinMim/releases/download/v0.2.6/WinMim-XP-Pack-0.2.6.zip",
        Sha256 = Hashing.Bytes(zip2), FileName = "WinMim-XP-Pack-0.2.6.zip"
    });
    Assert(XpThemePack.NeedsOfficialPackUpdate(contentTmp, selTmp, destTmp), "Updated pack-source hash must require XP pack refresh");
    var tr2 = new SyntheticRelease(zip2);
    Assert(ThemePreparation.PrepareXpPackAsync(contentTmp, cacheTmp, transport: tr2, destinationRoot: destTmp, selectionPath: selTmp).GetAwaiter().GetResult());
    Assert(tr2.Requests == 1 && !XpThemePack.NeedsOfficialPackUpdate(contentTmp, selTmp, destTmp));
});
Test("XP Start Menu uses native footer overlay, compact right column, and preserves ProgramsMenu.Icon=none", () =>
{
    string dir = AppContext.BaseDirectory;
    while (dir != null && !File.Exists(Path.Combine(dir, "content", "catalog.json")))
        dir = Path.GetDirectoryName(dir)!;
    Assert(dir != null, "Could not locate repo root");
    string content = Path.Combine(dir!, "content");
    var fixture = XpFixture();
    var xp = Classic95Profile.Build(content, NewState(), ClassicAppearance.Read(), target: "windows-xp", xpPack: fixture.Pack);
    var menuItems2Change = xp.Changes.Single(c => c.Kind == ChangeKind.Registry && c.ValueName == "MenuItems2");
    string[] lines = System.Text.Json.JsonSerializer.Deserialize<string[]>(menuItems2Change.Value!)!;
    Assert(lines.Contains("ProgramsMenu.Icon=none"), "ProgramsMenu must suppress the classic folder icon via Icon=none");
    Assert(lines.Any(l => l is "ProgramsMenu.Label=Все программы" or "ProgramsMenu.Label=All Programs"), "ProgramsMenu must use XP All Programs label");
    Assert(lines.Any(l => l is "DocumentsMenu.Label=Недавние документы" or "DocumentsMenu.Label=My Recent Documents"), "DocumentsMenu must use XP My Recent Documents label");
    Assert(lines.Contains("UserMusicItem.Settings=NOEXPAND"), "Right column items must set NOEXPAND like XP");
    Assert(lines.Contains("ControlPanelItem.Command=control_panel"), "ControlPanelItem must use native control_panel");
    Assert(!lines.Any(l => l.StartsWith("LogOffItem.", StringComparison.Ordinal) || l.StartsWith("ShutdownItem.", StringComparison.Ordinal)),
        "LogOff/Shutdown must render in the 38px glossy footer bar rather than right-column MenuItems2");

    var store = new ContentStore(content);
    var catalog = store.Load();
    var planner = new ProfilePlanner(store, catalog);
    string xpIni = Encoding.Unicode.GetString(planner.Build("windowsxp").Changes.Single(c => c.Kind == ChangeKind.File && c.Target.EndsWith("winmim-shell-behavior.ini", StringComparison.OrdinalIgnoreCase)).Content!);
    string sevenIni = Encoding.Unicode.GetString(planner.Build("seven").Changes.Single(c => c.Kind == ChangeKind.File && c.Target.EndsWith("winmim-shell-behavior.ini", StringComparison.OrdinalIgnoreCase)).Content!);
    Assert(xpIni.Contains("enableXpStartFooter=1"), "XP profile must enable native footer overlay");
    Assert(sevenIni.Contains("enableXpStartFooter=0"), "Seven profile must not enable XP Start footer");

    string cpp = File.ReadAllText(Path.Combine(dir!, "src", "WinMim.Native", "winmim-shell-behavior.wh.cpp"));
    Assert(cpp.Contains("OpenShell.CMenuContainer") && cpp.Contains("--xp-logoff") && cpp.Contains("--xp-shutdown"),
        "winmim-shell-behavior must subclass OpenShell.CMenuContainer and launch --xp-logoff / --xp-shutdown");
    Assert(cpp.Contains("MulDiv(41,out.dpi,96)") && cpp.Contains("MulDiv(24,out.dpi,96)"),
        "winmim-shell-behavior must render 41px footer with 24px icons calibrated to QEMU XP SP3 01-start-1024.png");
});
Test("XP 0.2.9 visual parity sets PageSpaceControlSizer, XP toolbar icons, DefaultsItem, and disables forced status bar", () =>
{
    string dir = AppContext.BaseDirectory;
    while (dir != null && !File.Exists(Path.Combine(dir, "content", "catalog.json")))
        dir = Path.GetDirectoryName(dir)!;
    Assert(dir != null);
    string content = Path.Combine(dir!, "content");
    var store = new ContentStore(content);
    var catalog = store.Load();
    var xpCatalogProfile = catalog.Profiles.Single(p => p.Id == "windowsxp");
    Assert(!xpCatalogProfile.Modules.Contains("classic-explorer-statusbar"),
        "windowsxp profile must omit forced classic-explorer-statusbar so View -> Status Bar stays user-controlled");

    var fixture = XpFixture();
    var xp = Classic95Profile.Build(content, NewState(), ClassicAppearance.Read(), target: "windows-xp", xpPack: fixture.Pack);

    var sizer = xp.Changes.Single(c => c.Kind == ChangeKind.Registry && c.ValueName == "PageSpaceControlSizer");
    Assert(sizer.ValueKind == "Binary" && DesktopRegistryPolicy.Allows(sizer), "PageSpaceControlSizer must be Binary and allowed in policy");

    var toolbar = xp.Changes.Single(c => c.Kind == ChangeKind.Registry && c.ValueName == "ToolbarItems");
    string[] tbLines = System.Text.Json.JsonSerializer.Deserialize<string[]>(toolbar.Value!)!;
    foreach (string btn in new[] { "BackItem", "ForwardItem", "UpItem", "SearchItem", "NavPaneItem", "ViewsItem" })
        Assert(tbLines.Any(l => l.StartsWith(btn + ".Icon=", StringComparison.Ordinal)), $"Missing explicit .Icon= on toolbar button {btn}");

    var menuItems2 = System.Text.Json.JsonSerializer.Deserialize<string[]>(
        xp.Changes.Single(c => c.Kind == ChangeKind.Registry && c.ValueName == "MenuItems2").Value!)!;
    Assert(menuItems2.Contains("DefaultsItem.Command=defaults"), "XP right column must include Set Program Access and Defaults");
});
Test("XP Restore accepts OS/Explorer/Open-Shell runtime-mutated keys and offline WinMimXP styles without Conflict", () =>
{
    var runtimeKeys = new Change[]
    {
        new() { Kind = ChangeKind.Registry, Target = @"HKCU\Software\OpenShell\ClassicExplorer", ValueName = "ShowedToolbar", ValueKind = "DWord", Value = "0" },
        new() { Kind = ChangeKind.Registry, Target = @"HKCU\Software\OpenShell\StartMenu", ValueName = "ShowedStyle2", ValueKind = "DWord", Value = "1" },
        new() { Kind = ChangeKind.Registry, Target = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Modules\GlobalSettings\Sizer", ValueName = "PageSpaceControlSizer", ValueKind = "Binary", Value = "AAAA" },
        new() { Kind = ChangeKind.Registry, Target = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\ControlPanel", ValueName = "AllItemsIconView", ValueKind = "DWord", Value = "0" },
        new() { Kind = ChangeKind.Registry, Target = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\ControlPanel", ValueName = "StartupPage", ValueKind = "DWord", Value = "0" },
        new() { Kind = ChangeKind.Registry, Target = @"HKCU\Software\Microsoft\Windows\Shell\Bags\1\Desktop", ValueName = "IconSize", ValueKind = "DWord", Value = "32" },
        new() { Kind = ChangeKind.Registry, Target = DesktopRegistryPolicy.Advanced, ValueName = "ShowStatusBar", ValueKind = "DWord", Value = "0" },
        new() { Kind = ChangeKind.Registry, Target = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", ValueName = "EnableTransparency", ValueKind = "DWord", Value = "0" },
        new() { Kind = ChangeKind.Registry, Target = DesktopRegistryPolicy.Shell, ValueName = "SkinC2", ValueKind = "String", Value = "WinMim XP" },
    };
    foreach (var ch in runtimeKeys)
        Assert(XpThemesCatalog.IsThemeSwitchManagedChange(ch), $"Expected runtime-mutated key {ch.Target}\\{ch.ValueName} to be accepted on XP Restore");

    var mem = new MemoryBackend();
    var mgr = new TransactionManager(mem, NewState());
    var receipt = mgr.Apply(new Plan { ProfileId = "desktop-windows-xp", Changes = runtimeKeys.ToList() });
    // Simulate OS / Open-Shell runtime edits after Apply (e.g. ShowedToolbar=1, Classic View=1, larger IconSize)
    mem.Write(runtimeKeys[0], new() { Exists = true, Kind = "DWord", Value = "1" });
    mem.Write(runtimeKeys[3], new() { Exists = true, Kind = "DWord", Value = "1" });
    mem.Write(runtimeKeys[5], new() { Exists = true, Kind = "DWord", Value = "48" });
    mgr.RollbackOwned(acceptCurrentState: (entry, _) => XpThemesCatalog.IsThemeSwitchManagedChange(entry.Change));
    Assert(mgr.History(false).Single().Status == "RolledBack", "Runtime OS mutations must roll back cleanly without Conflict");

    string mirrorStyle = Path.Combine(XpThemesCatalog.SystemThemesMirrorDirectory, "Homestead", "Homestead.msstyles");
    string localXpStyle = Path.Combine(Classic95Setup.Data, "Classic95", "XP", "Luna", "Luna.msstyles");
    Assert(XpThemesCatalog.IsManagedXpVisualStyle(mirrorStyle, pack: null, requireExists: false), "Offline recovery must accept WinMimXP mirror style when pack is null");
    Assert(XpThemesCatalog.IsManagedXpVisualStyle(localXpStyle, pack: null, requireExists: false), "Offline recovery must accept staged Classic95 XP style");
    Assert(!XpThemesCatalog.IsManagedXpVisualStyle(@"C:\ThirdParty\AlienTheme.msstyles", pack: null, requireExists: false), "Foreign third-party visual style must remain protected");
});
Test("rollback retires locked .skin, RetroBar.exe, and XpSystemThemesMirror binaries cleanly", () =>
{
    string root = NewState();
    var backend = new WindowsBackend(root);
    var manager = new TransactionManager(backend, NewState());
    byte[] peBytes = File.ReadAllBytes(Path.Combine(Environment.SystemDirectory, "version.dll"));
    var skin = new Change { Kind = ChangeKind.File, Target = "XP/Menu/WinMim XP.skin", Content = peBytes };
    var retroBar = new Change { Kind = ChangeKind.File, Target = "Runtime/RetroBar/RetroBar.exe", Content = peBytes };
    var mirrorStyle = new Change { Kind = ChangeKind.File, Target = "Shell/NormalColor/shellstyle.dll", Content = peBytes };
    var receipt = manager.Apply(PlanOf(skin, retroBar, mirrorStyle));

    nint h1 = 0, h2 = 0, h3 = 0;
    try
    {
        h1 = System.Runtime.InteropServices.NativeLibrary.Load(SafePath.Under(root, skin.Target));
        h2 = System.Runtime.InteropServices.NativeLibrary.Load(SafePath.Under(root, retroBar.Target));
        h3 = System.Runtime.InteropServices.NativeLibrary.Load(SafePath.Under(root, mirrorStyle.Target));
        var restored = manager.Rollback(receipt.FilePath);
        Assert(restored.Status == "RolledBack", "Locked .skin, RetroBar, and mirror DLL files must roll back via retirement");
        Assert(!backend.Read(skin).Exists && !backend.Read(retroBar).Exists && !backend.Read(mirrorStyle).Exists);
    }
    finally
    {
        if (h1 != 0) System.Runtime.InteropServices.NativeLibrary.Free(h1);
        if (h2 != 0) System.Runtime.InteropServices.NativeLibrary.Free(h2);
        if (h3 != 0) System.Runtime.InteropServices.NativeLibrary.Free(h3);
    }
    backend.CleanupRetiredModules();
    Assert(!Directory.Exists(Path.Combine(root, "Data/Engine/Retired")), "All retired binaries should be deleted cleanly after unload");
});
Test("DesktopBackend resolves safe fallbacks when original wallpaper or visual style disappeared before Restore", () =>
{
    var desktopBackend = new DesktopBackend(NewState());
    string deletedWallpaper = Path.Combine(NewState(), "SpotlightTemp.jpg");
    var wallpaperChange = new Change { Kind = ChangeKind.Wallpaper, Target = "Windows.Wallpaper", ValueKind = "Wallpaper" };
    var wallpaperFallback = desktopBackend.ResolveRollbackState(wallpaperChange, new() { Exists = true, Kind = "Wallpaper", Value = deletedWallpaper });
    Assert(wallpaperFallback.Exists && wallpaperFallback.Kind == "Wallpaper");
    string stockImg0 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Web\Wallpaper\Windows\img0.jpg");
    if (File.Exists(stockImg0))
        Assert(string.Equals(wallpaperFallback.Value, Path.GetFullPath(stockImg0).ToUpperInvariant(), StringComparison.Ordinal));
    else
        Assert(wallpaperFallback.Value == "");

    var styleChange = new Change { Kind = ChangeKind.VisualStyle, Target = "Windows.VisualStyle", ValueKind = "VisualStyle" };
    var styleFallback = desktopBackend.ResolveRollbackState(styleChange, new() { Exists = false, Kind = "VisualStyle", Value = "" });
    string aeroPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Resources\Themes\Aero\aero.msstyles");
    if (File.Exists(aeroPath))
        Assert(styleFallback.Exists && VisualStyleState.Decode(styleFallback.Value!).Path.Equals(aeroPath, StringComparison.OrdinalIgnoreCase));

    // Also verify TransactionManager uses IRollbackFallbackBackend when rolling back a missing original target.
    var memWithFallback = new FallbackMemoryBackend();
    var wpPlan = new Plan { Changes = [new() { Kind = ChangeKind.Wallpaper, Target = "Windows.Wallpaper", ValueKind = "Wallpaper", Value = @"C:\XP\Bliss.bmp" }] };
    memWithFallback.Values["Windows.Wallpaper"] = new() { Exists = true, Kind = "Wallpaper", Value = deletedWallpaper };
    var mgr = new TransactionManager(memWithFallback, NewState());
    var receipt = mgr.Apply(wpPlan);
    var rb = mgr.Rollback(receipt.FilePath);
    Assert(rb.Status == "RolledBack" && memWithFallback.Read(wallpaperChange).Value == "FALLBACK_WALLPAPER");
});
Test("AppUpdater handles 403 rate limits, cleans failed .part files, rejects truncated installers, and sweeps superseded Imported packs", () =>
{
    bool threwRateLimit = false;
    try
    {
        AppUpdater.CheckForUpdateAsync(new StatusHandler(System.Net.HttpStatusCode.Forbidden, []), currentOverride: new Version(0, 3, 0)).GetAwaiter().GetResult();
    }
    catch (HttpRequestException ex)
    {
        threwRateLimit = ex.StatusCode == System.Net.HttpStatusCode.Forbidden && !string.IsNullOrWhiteSpace(ex.Message);
    }
    Assert(threwRateLimit, "GitHub 403 rate limit must surface a friendly localized HttpRequestException");

    string stableJson = "[{\"tag_name\":\"v0.3.0\",\"draft\":false,\"prerelease\":false,\"assets\":[{\"name\":\"WinMim-0.3.0-x64-Setup.exe\",\"size\":128,\"browser_download_url\":\"https://github.com/Bu11t0N/WinMim/releases/download/v0.3.0/WinMim-0.3.0-x64-Setup.exe\"}]}]";
    var stableCheck = AppUpdater.CheckForUpdateAsync(new SyntheticRelease(Encoding.UTF8.GetBytes(stableJson)), currentOverride: new Version(0, 2, 9)).GetAwaiter().GetResult();
    Assert(stableCheck.UpdateAvailable && stableCheck.AssetName == "WinMim-0.3.0-x64-Setup.exe");

    string updDir = Path.Combine(NewState(), "Updates");
    Directory.CreateDirectory(updDir);
    bool threwTruncated = false;
    try
    {
        AppUpdater.DownloadInstallerAsync(stableCheck, transport: new TruncatedInstallerHandler(), destinationDir: updDir).GetAwaiter().GetResult();
    }
    catch (InvalidDataException) { threwTruncated = true; }
    Assert(threwTruncated, "Truncated download vs Content-Length must fail verification");
    Assert(!Directory.EnumerateFiles(updDir, "*.part").Any(), "Failed download must delete leftover .part files");

    string importedRoot = Path.Combine(NewState(), "Imported");
    string oldPackDir = Path.Combine(importedRoot, "pack-old");
    string activePackDir = Path.Combine(importedRoot, "pack-active");
    Directory.CreateDirectory(oldPackDir);
    Directory.CreateDirectory(activePackDir);
    File.WriteAllText(Path.Combine(oldPackDir, "marker.txt"), "old");
    File.WriteAllText(Path.Combine(activePackDir, "marker.txt"), "active");

    AppUpdater.CleanupOldArtifacts(updDir, Path.Combine(NewState(), "Downloads"), importedPacksDir: importedRoot, activePackDir: activePackDir, hasActiveRecovery: true);
    Assert(Directory.Exists(oldPackDir), "Pack directories must be preserved while an appearance is active");
    AppUpdater.CleanupOldArtifacts(updDir, Path.Combine(NewState(), "Downloads"), importedPacksDir: importedRoot, activePackDir: activePackDir, hasActiveRecovery: false);
    Assert(!Directory.Exists(oldPackDir) && Directory.Exists(activePackDir), "Superseded pack dirs should be cleaned when inactive while keeping active pack");
});
Test("branding WinMim.ico contains valid multi-size PNG frames and WinMim.wxs sets ARPPRODUCTICON", () =>
{
    string dir = AppContext.BaseDirectory;
    while (dir != null && !File.Exists(Path.Combine(dir, "installer", "WinMim.wxs")))
        dir = Path.GetDirectoryName(dir)!;
    Assert(dir != null);
    byte[] ico = File.ReadAllBytes(Path.Combine(dir!, "assets", "branding", "WinMim.ico"));
    Assert(ico.Length > 22 && BitConverter.ToUInt16(ico, 0) == 0 && BitConverter.ToUInt16(ico, 2) == 1);
    ushort frameCount = BitConverter.ToUInt16(ico, 4);
    Assert(frameCount >= 6, $"Expected multi-resolution ICO, found {frameCount} frames");
    var widths = Enumerable.Range(0, frameCount).Select(i => ico[6 + i * 16] == 0 ? 256 : (int)ico[6 + i * 16]).ToHashSet();
    Assert(widths.Contains(16) && widths.Contains(32) && widths.Contains(256), "WinMim.ico must include 16, 32, and 256 px frames");
    string wxs = File.ReadAllText(Path.Combine(dir!, "installer", "WinMim.wxs"));
    Assert(wxs.Contains("ARPPRODUCTICON") && wxs.Contains("WinMimIcon.exe"), "WinMim.wxs must wire ARPPRODUCTICON");
});
Test("SevenThemePack imports verified Windows 7 pack ZIP, rejects tampering, and detects pack-source upgrades", () =>
{
    byte[] resPe = new byte[128];
    resPe[0] = (byte)'M'; resPe[1] = (byte)'Z'; resPe[60] = 64;
    resPe[64] = (byte)'P'; resPe[65] = (byte)'E';
    byte[] pngStub = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    byte[] aniStub = [(byte)'R', (byte)'I', (byte)'F', (byte)'F', 4, 0, 0, 0, (byte)'A', (byte)'C', (byte)'O', (byte)'N'];
    byte[] wavStub = [(byte)'R', (byte)'I', (byte)'F', (byte)'F', 36, 0, 0, 0, (byte)'W', (byte)'A', (byte)'V', (byte)'E',
        (byte)'f', (byte)'m', (byte)'t', (byte)' ', 16, 0, 0, 0, 1, 0, 1, 0, 0x22, 0x56, 0, 0, 0x44, 0xAC, 0, 0, 2, 0, 16, 0,
        (byte)'d', (byte)'a', (byte)'t', (byte)'a', 0, 0, 0, 0];
    byte[] resManifest = Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new PrivateIconPack
    {
        Source = "test",
        Files = [new PrivateIconFile { FileName = "imageres.dll", Sha256 = Hashing.Bytes(resPe) }]
    }, JsonFile.Options));

    byte[] BuildSevenZip(string sourceLabel)
    {
        var mf = new SevenPackManifest
        {
            SchemaVersion = 1,
            Source = sourceLabel,
            License = "test",
            Style = "Aero/style.msstyles",
            Wallpaper = "Wallpaper/Harmony.jpg",
            StartButton = "StartButton/6805.png",
            Cursors = new Dictionary<string, string> { ["Wait"] = "Cursors/aero_busy.ani" },
            Sounds = new Dictionary<string, string> { [".Default/WindowsLogon"] = "Media/Windows Logon Sound.wav" },
            Files =
            [
                new("Aero/style.msstyles", Hashing.Bytes(resPe)),
                new("Wallpaper/Harmony.jpg", Hashing.Bytes([0xFF, 0xD8, 0xFF, 0xD9])),
                new("StartButton/6805.png", Hashing.Bytes(pngStub)),
                new("Cursors/aero_busy.ani", Hashing.Bytes(aniStub)),
                new("Media/Windows Logon Sound.wav", Hashing.Bytes(wavStub)),
                new("Resources/imageres.dll", Hashing.Bytes(resPe)),
                new("Resources/manifest.json", Hashing.Bytes(resManifest)),
            ]
        };
        string zpath = Path.Combine(NewState(), "seven.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(zpath)!);
        using (var za = System.IO.Compression.ZipFile.Open(zpath, System.IO.Compression.ZipArchiveMode.Create))
        {
            void Add(string name, byte[] bytes) { var e = za.CreateEntry(name); using var s = e.Open(); s.Write(bytes); }
            Add("manifest.json", Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(mf, JsonFile.Options)));
            Add("Aero/style.msstyles", resPe);
            Add("Wallpaper/Harmony.jpg", [0xFF, 0xD8, 0xFF, 0xD9]);
            Add("StartButton/6805.png", pngStub);
            Add("Cursors/aero_busy.ani", aniStub);
            Add("Media/Windows Logon Sound.wav", wavStub);
            Add("Resources/imageres.dll", resPe);
            Add("Resources/manifest.json", resManifest);
        }
        return File.ReadAllBytes(zpath);
    }

    byte[] zip1 = BuildSevenZip("v031");
    byte[] zip2 = BuildSevenZip("v032");
    string contentTmp = NewState(), sevenMetaDir = Path.Combine(contentTmp, "seven");
    Directory.CreateDirectory(sevenMetaDir);
    JsonFile.Write(Path.Combine(sevenMetaDir, "pack-source.json"), new Dependency
    {
        Id = "winmim-seven-pack", Version = "0.3.1", Name = "Windows 7 Pack",
        DownloadUrl = "https://github.com/Bu11t0N/WinMim/releases/download/v0.3.1/WinMim-Seven-Pack-0.3.1.zip",
        Sha256 = Hashing.Bytes(zip1), FileName = "WinMim-Seven-Pack-0.3.1.zip"
    });
    string cacheTmp = NewState(), destTmp = NewState(), selTmp = Path.Combine(NewState(), "selected-pack.json");
    var tr1 = new SyntheticRelease(zip1);
    Assert(ThemePreparation.PrepareSevenPackAsync(contentTmp, cacheTmp, transport: tr1, destinationRoot: destTmp, selectionPath: selTmp).GetAwaiter().GetResult());
    Assert(!SevenThemePack.NeedsOfficialPackUpdate(contentTmp, selTmp, destTmp));
    Assert(!ThemePreparation.PrepareSevenPackAsync(contentTmp, cacheTmp, transport: tr1, destinationRoot: destTmp, selectionPath: selTmp).GetAwaiter().GetResult());

    var pack = SevenThemePack.ReadPersonalManifest(JsonFile.Read<string>(selTmp));
    Assert(pack.IconPackDirectory != null && Directory.Exists(pack.IconPackDirectory));
    Assert(File.Exists(pack.StylePath) && File.Exists(pack.WallpaperPath) && File.Exists(pack.StartButtonPath));

    JsonFile.Write(Path.Combine(sevenMetaDir, "pack-source.json"), new Dependency
    {
        Id = "winmim-seven-pack", Version = "0.3.2", Name = "Windows 7 Pack",
        DownloadUrl = "https://github.com/Bu11t0N/WinMim/releases/download/v0.3.2/WinMim-Seven-Pack-0.3.2.zip",
        Sha256 = Hashing.Bytes(zip2), FileName = "WinMim-Seven-Pack-0.3.2.zip"
    });
    Assert(SevenThemePack.NeedsOfficialPackUpdate(contentTmp, selTmp, destTmp), "Updated seven pack-source hash must require pack refresh");
    var tr2 = new SyntheticRelease(zip2);
    Assert(ThemePreparation.PrepareSevenPackAsync(contentTmp, cacheTmp, transport: tr2, destinationRoot: destTmp, selectionPath: selTmp).GetAwaiter().GetResult());
    Assert(tr2.Requests == 1 && !SevenThemePack.NeedsOfficialPackUpdate(contentTmp, selTmp, destTmp));
});
Test("Seven profile plans cleanly without external display.dll, enables allResourceRedirect, and accepts runtime mutations on Restore", () =>
{
    string dir = AppContext.BaseDirectory;
    while (dir != null && !File.Exists(Path.Combine(dir, "content", "catalog.json")))
        dir = Path.GetDirectoryName(dir)!;
    Assert(dir != null);
    string content = Path.Combine(dir!, "content");
    var store = new ContentStore(content);
    var catalog = store.Load();
    var planner = new ProfilePlanner(store, catalog);

    byte[] resPe = new byte[128];
    resPe[0] = (byte)'M'; resPe[1] = (byte)'Z'; resPe[60] = 64;
    resPe[64] = (byte)'P'; resPe[65] = (byte)'E';
    string iconDir = Path.Combine(NewState(), "W7Icons");
    Directory.CreateDirectory(iconDir);
    var iconList = new List<PrivateIconFile>();
    foreach (string dll in new[] { "imageres.dll", "pnidui.dll", "SndVolSSO.dll", "batmeter.dll" })
    {
        File.WriteAllBytes(Path.Combine(iconDir, dll), resPe);
        iconList.Add(new PrivateIconFile { FileName = dll, Sha256 = Hashing.Bytes(resPe) });
    }
    JsonFile.Write(Path.Combine(iconDir, "manifest.json"), new PrivateIconPack { Source = "test", Files = iconList });

    var plan = planner.Build("seven", privateIconPack: iconDir);
    Assert(plan.Blockers.Count == 0, "Standard Windows 7 plan must build with zero blockers without external display.dll: " + string.Join("; ", plan.Blockers));
    Assert(!plan.Modules.Contains("win7-display-control-panel-restorer"), "Default Seven plan must omit display restorer when external display.dll is absent");
    string redirectIni = Encoding.Unicode.GetString(plan.Changes.Single(c => c.Kind == ChangeKind.File && c.Target.EndsWith("icon-resource-redirect.ini", StringComparison.OrdinalIgnoreCase)).Content!);
    Assert(redirectIni.Contains("allResourceRedirect=1") && redirectIni.Contains(@"SystemResources\pnidui.dll.mun"), "Seven must enable allResourceRedirect=1 with .mun mappings");

    var sevenComponents = ThemePreparation.Components(AppearanceCatalog.Select("windows-7").Target);
    Assert(sevenComponents.Any(c => c.Contains("OpenGlass", StringComparison.OrdinalIgnoreCase)), "Seven components must include OpenGlass 3.0.2.3749");

    // Verify Windows 7 runtime mutations (DWM, Personalize, ShowedStyle2, Cursors, Sounds) roll back cleanly
    var runtimeSevenChanges = new Change[]
    {
        new() { Kind = ChangeKind.Registry, Target = DesktopRegistryPolicy.Dwm, ValueName = "GlassType", ValueKind = "DWord", Value = "1" },
        new() { Kind = ChangeKind.Registry, Target = @"HKCU\Control Panel\Cursors", ValueName = "Arrow", ValueKind = "String", Value = @"C:\WinMim\Cursors\aero_arrow.cur" },
        new() { Kind = ChangeKind.Registry, Target = @"HKCU\AppEvents\Schemes\Apps\.Default\WindowsLogon\.Current", ValueName = "", ValueKind = "String", Value = @"C:\WinMim\Media\Windows Logon Sound.wav" },
        new() { Kind = ChangeKind.Registry, Target = @"HKCU\Software\OpenShell\StartMenu", ValueName = "ShowedStyle2", ValueKind = "DWord", Value = "1" },
        new() { Kind = ChangeKind.Registry, Target = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", ValueName = "AppsUseLightTheme", ValueKind = "DWord", Value = "1" },
    };
    var mem = new MemoryBackend();
    var mgr = new TransactionManager(mem, NewState());
    _ = mgr.Apply(new Plan { ProfileId = "desktop-seven", Changes = runtimeSevenChanges.ToList() });
    mem.Write(runtimeSevenChanges[0], new() { Exists = true, Kind = "DWord", Value = "0" });
    mem.Write(runtimeSevenChanges[4], new() { Exists = true, Kind = "DWord", Value = "0" });
    mgr.RollbackOwned(acceptCurrentState: DesktopController.IsSevenRuntimeMutableChange);
    Assert(mgr.History(false).Single().Status == "RolledBack", "Windows 7 Restore must accept runtime OS/DWM/Personalize edits without Conflict");
});
Test("WinMim 0.3.2 Windows 7 taskbar module, OpenGlass HKLM plan, and Aero profile details", () =>
{
    string content = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../content"));
    var store = new ContentStore(content);
    var catalog = store.Load();
    var sevenProfile = catalog.Profiles.Single(p => p.Id == "seven");
    Assert(sevenProfile.Modules.Contains("winmim-seven-taskbar"), "Seven profile must include native winmim-seven-taskbar module");
    Assert(!sevenProfile.Modules.Contains("control-panel-revival"), "Seven profile must exclude Win11-only control-panel-revival on Windows 10");
    Assert(store.VerifyAll(catalog).Length == 0, "All catalog modules including winmim-seven-taskbar must verify cleanly");

    // MachineSeven DefaultProfileId must configure OpenGlass 3.0.2 Scope::Machine HKLM DWM values without touching XpProfileId.
    var sevenMachinePlan = MachineSeven.Plan(MachineSeven.DefaultProfileId);
    var xpMachinePlan = MachineSeven.Plan(MachineSeven.XpProfileId);
    Assert(xpMachinePlan.Changes.All(c => !c.Target.Equals(MachineSeven.Dwm, StringComparison.OrdinalIgnoreCase)), "XP machine plan must not include HKLM DWM keys");
    foreach (var (name, expected) in new (string, string)[] {
        ("GlassType", "1"), ("BlurDeviation", "30"), ("RoundRectRadius", "12"), ("GlassOpacity", "49"),
        ("CaptionButtons", "2"), ("TextGlowMode", "1"), ("ColorizationGlassReflectionIntensity", "15"),
        ("GlassOverrideAccent", "1"), ("DisableModernBorders", "1")
    })
    {
        var change = sevenMachinePlan.Changes.Single(c => c.Target == MachineSeven.Dwm && c.ValueName == name);
        Assert(change.Value == expected && change.ValueKind == "DWord", $"MachineSeven {name} mismatch");
    }

    var backend = new MemoryBackend();
    var machine = new MachineSeven(NewState(), backend, skipGuard: true);
    bool applied = machine.EnsureConfiguredAsync(MachineSeven.DefaultProfileId, id => { machine.Apply(id); return Task.CompletedTask; }).GetAwaiter().GetResult();
    Assert(applied && machine.IsCurrentConfigured(MachineSeven.DefaultProfileId));
    var reverted = machine.Restore(MachineSeven.DefaultProfileId);
    Assert(reverted?.Status == "RolledBack" && !machine.IsCurrentConfigured(MachineSeven.DefaultProfileId));

    // Verify DesktopProfile.BuildSeven sets Win7 Sky Aero colorization, taskbar borders, and 16x40 RGBA texture.
    string root = NewState();
    string assets = Path.Combine(root, "assets");
    Directory.CreateDirectory(assets);
    string style = Path.Combine(assets, "style.msstyles"); File.WriteAllBytes(style, []);
    string wallpaper = Path.Combine(assets, "Harmony.jpg"); File.WriteAllBytes(wallpaper, [0xFF, 0xD8, 0xFF, 0xD9]);
    var sevenDesktopPlan = DesktopProfile.BuildSeven(root, style, wallpaper);
    string ColorVal(string name) => sevenDesktopPlan.Changes.Single(c => c.Target == DesktopRegistryPolicy.Dwm && c.ValueName == name).Value!;
    Assert(ColorVal("ColorizationColor") == unchecked((int)0xC474B8FC).ToString(System.Globalization.CultureInfo.InvariantCulture));
    Assert(ColorVal("ColorizationAfterglow") == unchecked((int)0xC474B8FC).ToString(System.Globalization.CultureInfo.InvariantCulture));
    Assert(ColorVal("RoundRectRadius") == "12" && ColorVal("BlurDeviation") == "30");
    Assert(sevenDesktopPlan.Changes.Single(c => c.Target == DesktopRegistryPolicy.Shell && c.ValueName == "TaskbarBordersV").Value == "2,0");
    byte[] tex = DesktopProfile.TaskbarTexture();
    Assert(tex.Length > 33 && tex[0] == 137 && tex[1] == 80 && tex[2] == 78 && tex[3] == 71);
    Assert(System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(tex.AsSpan(16, 4)) == 16);
    Assert(System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(tex.AsSpan(20, 4)) == 40);
});
Test("WinMim 0.3.3 QA fixes: silent Windhawk config, clean Explorer, fast resume, Meet Now & cursors", () =>
{
    string content = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../content"));
    var store = new ContentStore(content);
    var catalog = store.Load();
    var planner = new ProfilePlanner(store, catalog);
    var plan = planner.Build("seven");
    Assert(!plan.Modules.Contains("control-panel-revival"), "Seven build plan on Win10 must exclude control-panel-revival");

    string whSettings = Encoding.Unicode.GetString(plan.Changes.Single(c => c.Kind == ChangeKind.File && c.Target == "Data/settings.ini").Content!);
    Assert(whSettings.Contains("HideTrayIcon=1") && whSettings.Contains("ModTasksDialogDelay=2147483647"), "Windhawk must run silently without Mod tasks popup");

    string aeroTrayIni = Encoding.Unicode.GetString(plan.Changes.Single(c => c.Kind == ChangeKind.File && c.Target == "Data/Engine/Mods/local@aeroforge-aero-tray.ini").Content!);
    Assert(aeroTrayIni.Contains("composition=aero"), "aero-tray must force Aero composition on Seven");

    string aerexplorerIni = Encoding.Unicode.GetString(plan.Changes.Single(c => c.Kind == ChangeKind.File && c.Target == "Data/Engine/Mods/local@aeroforge-aerexplorer.ini").Content!);
    Assert(aerexplorerIni.Contains("noribbon=1") && aerexplorerIni.Contains("tbst=seven"), "aerexplorer must pin noribbon=1 and seven style");

    // Verify Seven desktop plan fixes Quick Access default, ClassicExplorer toolbar/statusbar bloat, reboot delay, Meet Now & cursor scheme name.
    string root = NewState();
    string assets = Path.Combine(root, "assets");
    Directory.CreateDirectory(assets);
    byte[] resPe = new byte[128];
    resPe[0] = (byte)'M'; resPe[1] = (byte)'Z'; resPe[60] = 64;
    resPe[64] = (byte)'P'; resPe[65] = (byte)'E';
    string style = Path.Combine(assets, "style.msstyles"); File.WriteAllBytes(style, resPe);
    byte[] jpg = [0xFF, 0xD8, 0xFF, 0xD9];
    string wallpaper = Path.Combine(assets, "Harmony.jpg"); File.WriteAllBytes(wallpaper, jpg);
    Directory.CreateDirectory(Path.Combine(assets, "Cursors"));
    byte[] cur = new byte[23];
    cur[2] = 2; cur[4] = 1; cur[14] = 1; cur[18] = 22;
    File.WriteAllBytes(Path.Combine(assets, "Cursors", "aero_arrow.cur"), cur);
    var sevenManifest = new SevenPackManifest
    {
        SchemaVersion = 1,
        Source = "test",
        License = "Test",
        Style = "style.msstyles",
        Wallpaper = "Harmony.jpg",
        Cursors = new() { ["Arrow"] = "Cursors/aero_arrow.cur" },
        Files =
        [
            new("style.msstyles", Hashing.Bytes(resPe)),
            new("Harmony.jpg", Hashing.Bytes(jpg)),
            new("Cursors/aero_arrow.cur", Hashing.Bytes(cur))
        ]
    };
    var sevenPack = SevenThemePack.Read(sevenManifest, assets);

    var sevenDesktopPlan = DesktopProfile.BuildSeven(root, style, wallpaper, sevenPack: sevenPack);
    string RegVal(string target, string name) => sevenDesktopPlan.Changes.Single(c => c.Kind == ChangeKind.Registry && c.Target.Equals(target, StringComparison.OrdinalIgnoreCase) && c.ValueName == name).Value!;
    Assert(RegVal(DesktopRegistryPolicy.Advanced, "LaunchTo") == "1", "Seven Explorer must open This PC instead of Quick Access");
    Assert(RegVal(DesktopRegistryPolicy.Shell, "AutoStart") == "1", "Open-Shell AutoStart must be enabled for instant logon");
    Assert(RegVal(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec") == "0");
    Assert(RegVal(@"HKCU\Software\OpenShell\ClassicExplorer", "ShowedToolbar") == "1");
    Assert(RegVal(@"HKCU\Software\OpenShell\ClassicExplorer\Settings", "NoInitialToolbar") == "1");
    Assert(RegVal(@"HKCU\Software\OpenShell\ClassicExplorer\Settings", "ShowStatusBar") == "0");
    Assert(!sevenDesktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target.Equals(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", StringComparison.OrdinalIgnoreCase)),
        "Seven desktop plan must not write ACL-protected HKCU Policies\\Explorer in non-elevated context");
    Assert(RegVal(XpDesktopResources.CursorKey, "") == "Windows Aero" && RegVal(XpDesktopResources.CursorKey, "Scheme Source") == "1");

    var sevenMachinePlan = MachineSeven.Plan(MachineSeven.DefaultProfileId);
    Assert(sevenMachinePlan.Changes.Any(c => c.Target == MachineSeven.PoliciesExplorer && c.ValueName == "HideSCAMeetNow" && c.Value == "1"));
    Assert(MachineSeven.Plan(MachineSeven.XpProfileId).Changes.Count == 3);

    string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
    foreach (string langFile in new[] { "ru.json", "en.json" })
    {
        var loc = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(repoRoot, "src/AeroForge.Core/Localization", langFile)))!;
        Assert(loc.ContainsKey("Seven.ControlPanelReadyHint") && loc.ContainsKey("Xp.ControlPanelReadyHint"), $"Missing ReadyHint in {langFile}");
    }
});
Test("WinMim 0.3.4 Catch-22 deadlock fix, error surfacing, Win7 Control Panel redirects, and one-click UX keys", () =>
{
    string content = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../content"));
    var store = new ContentStore(content);
    var catalog = store.Load();
    var planner = new ProfilePlanner(store, catalog);
    var plan = planner.Build("seven");

    var w7Mod = catalog.Modules.Single(m => m.Id == "winmim-seven-taskbar");
    Assert(w7Mod.Version == "0.8.14", "winmim-seven-taskbar must be upgraded to 0.8.14");
    var sbMod = catalog.Modules.Single(m => m.Id == "winmim-shell-behavior");
    Assert(sbMod.Version == "0.13.8", "winmim-shell-behavior must be upgraded to 0.13.8");
    Assert(!catalog.Modules.Any(m => m.Id == "winmim-seven-jumplist"), "417 experimental winmim-seven-jumplist must not be present in 4.0.418");
    Assert(store.VerifyAll(catalog).Length == 0, "All catalog modules must verify cleanly");

    string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
    string sbCpp = File.ReadAllText(Path.Combine(repoRoot, "src/WinMim.Native/winmim-shell-behavior.wh.cpp"));
    Assert(!sbCpp.Contains("LoadMenuHook") && !sbCpp.Contains("LoadMenuW"), "winmim-shell-behavior must not hook LoadMenuW");
    Assert(sbCpp.Contains("TrackPopupMenuExHook") && sbCpp.Contains("TrackPopupMenuHook") && sbCpp.Contains("SHOpenWithDialog"), "winmim-shell-behavior 0.13.8 must clean taskbar menu in TrackPopupMenu/TrackPopupMenuEx hooks and invoke SHOpenWithDialog");
    Assert(sbCpp.Contains("std::atomic<bool> g_unloading{false};") && sbCpp.Contains("WaitForSingleObject(themeWatcherThread,INFINITE);"),
        "winmim-shell-behavior 0.13.8 must guard unloading atomically and join themeWatcherThread with INFINITE");
    Assert(sbCpp.Contains("GradientFill") && sbCpp.Contains("DetectXpLunaScheme") && sbCpp.Contains("SkinVariationC2")
        && sbCpp.Contains("PaintXpSeparatorAlignFix") && sbCpp.Contains("IsXpHoverBlue")
        && !sbCpp.Contains("SevenSearchEditSubclassProc")
        && !sbCpp.Contains("bandTopOuter=footerTop-MulDiv(38,dpi,96)")
        && !sbCpp.Contains("(lay.footerRect.left+lay.footerRect.right)/2"),
        "winmim-shell-behavior 0.13.8 must keep verified 416 XP fixes and restore 415 Seven Search behavior (no child-only Edit subclass)");
    string shellHostCs = File.ReadAllText(Path.Combine(repoRoot, "src/AeroForge.Core/ShellHost.cs"));
    Assert(!shellHostCs.Contains("EnsureAppContainerHostAccess") && !shellHostCs.Contains("S-1-15-2-1"),
        "ShellHost.cs must not grant broad ALL APPLICATION PACKAGES ACE (417 experiment reverted)");
    Assert(sbCpp.Contains("int innerH=lay.footerRect.bottom-lay.footerRect.top;")
        && sbCpp.Contains("kXpFooterBlueLut[41]")
        && sbCpp.Contains("RGB(0x0C,0x56,0xC0)"),
        "winmim-shell-behavior 0.13.5 must paint the full 41px XP footer including row 40 (#0C56C0) with exact SP3 Luna Blue LUT");
    Assert(sbCpp.Contains("kXpSubmenuSubclassId")
        && sbCpp.Contains("RemoveWindowSubclass(hwnd,XpSubmenuAnchorSubclassProc,kXpSubmenuSubclassId)")
        && sbCpp.Contains("MulDiv(145,dpi,96)")
        && sbCpp.Contains("MulDiv(47,dpi,96)")
        && sbCpp.Contains("PaintXpAllProgramsBandFix")
        && sbCpp.Contains("allProgramsTextRight")
        && sbCpp.Contains("DrawThemeTextExHook")
        && sbCpp.Contains("DrawTextWHook")
        && sbCpp.Contains("GdiAlphaBlendHook")
        && sbCpp.Contains("MatchXpRightColumnItem")
        && sbCpp.Contains("GetCachedBoldFontForDc")
        && sbCpp.Contains("GetCachedRightColumnIcon"),
        "winmim-shell-behavior 0.13.5 must include g_unloading-guarded scoped XP hooks for All Programs x=145 anchor, y=691 cascade clamp, 24px hover fix, localized arrow placement, bold right-column top 5, and crisp 24x24 right-column icons");
    int restoreDcPos = sbCpp.IndexOf("RestoreDC(drawDc,saved);", StringComparison.Ordinal);
    int delFontPos = sbCpp.IndexOf("if(normalFont)DeleteObject(normalFont);", StringComparison.Ordinal);
    Assert(restoreDcPos > 0 && delFontPos > restoreDcPos,
        "winmim-shell-behavior 0.13.5 must call RestoreDC(drawDc,saved) before deleting selected HFONT objects");

    string w7Cpp = File.ReadAllText(Path.Combine(repoRoot, "src/WinMim.Native/winmim-seven-taskbar.wh.cpp"));
    int createHookStart = w7Cpp.IndexOf("static void OnWindowCreated(", StringComparison.Ordinal);
    int createHookEnd = w7Cpp.IndexOf("static void CALLBACK OverlayWinEventProc(", createHookStart, StringComparison.Ordinal);
    string createHookBody = w7Cpp[createHookStart..createHookEnd];
    int overlayBranch = createHookBody.IndexOf("TaskListOverlayWnd", StringComparison.Ordinal);
    Assert(!createHookBody.Contains("TaskListThumbnailWnd", StringComparison.Ordinal)
        && overlayBranch >= 0 && !createHookBody[overlayBranch..].Contains("ApplyAeroPopupFrame", StringComparison.Ordinal),
        "winmim-seven-taskbar must target TaskListOverlayWnd (not wide TaskListThumbnailWnd) and must not add WS_THICKFRAME");
    Assert(w7Cpp.Contains("L\"NotifyIconOverflowWindow\"") && w7Cpp.Contains("Customize..."), "winmim-seven-taskbar must draw fallback Customize... link on NotifyIconOverflowWindow");

    string extCheckRoot = NewState(); Directory.CreateDirectory(extCheckRoot);
    string extStyle = Path.Combine(extCheckRoot, "style.msstyles"), extWall = Path.Combine(extCheckRoot, "wall.png");
    File.WriteAllBytes(extStyle, [0]); File.WriteAllBytes(extWall, [0]);
    var sevenPlan = DesktopProfile.BuildSeven(extCheckRoot, extStyle, extWall);
    Assert(sevenPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target.Equals(DesktopRegistryPolicy.ClassicExplorerToolbarExt, StringComparison.OrdinalIgnoreCase) && c.ValueName == "Flags" && c.Value == "1"),
        "Seven desktop plan must disable ClassicExplorer toolbar band via Ext\\Settings");
    Assert(sevenPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target.Equals(DesktopRegistryPolicy.ClassicExplorerBhoExt, StringComparison.OrdinalIgnoreCase) && c.ValueName == "Flags" && c.Value == "1"),
        "Seven desktop plan must disable ClassicExplorer BHO via Ext\\Settings");
    Assert(DesktopController.IsSevenRuntimeMutableChange(new JournalEntry { Change = new() { Kind = ChangeKind.Registry, Target = DesktopRegistryPolicy.ClassicExplorerToolbarExt, ValueName = "Flags" } }, new ValueState()),
        "ClassicExplorerToolbarExt Flags must be accepted as runtime-mutable during Seven Restore");
    Assert(DesktopController.IsSevenRuntimeMutableChange(new JournalEntry { Change = new() { Kind = ChangeKind.Registry, Target = DesktopRegistryPolicy.ClassicExplorerBhoExt, ValueName = "Flags" } }, new ValueState()),
        "ClassicExplorerBhoExt Flags must be accepted as runtime-mutable during Seven Restore");

    string s2cpIni = Encoding.Unicode.GetString(plan.Changes.Single(c => c.Kind == ChangeKind.File && c.Target == "Data/Engine/Mods/local@aeroforge-settings-to-control-panel.ini").Content!);
    Assert(s2cpIni.Contains("RedirectDisplayPages=1"), "settings-to-control-panel must redirect Display pages when no external display provider is configured");

    string appletIni = Encoding.Unicode.GetString(plan.Changes.Single(c => c.Kind == ChangeKind.File && c.Target == "Data/Engine/Mods/local@aeroforge-win7-legacy-applet-restorer.ini").Content!);
    Assert(appletIni.Contains("inlinePersonalizationNavigation=1"), "win7-legacy-applet-restorer must keep Personalization navigation in-place");

    string openWithIni = Encoding.Unicode.GetString(plan.Changes.Single(c => c.Kind == ChangeKind.File && c.Target == "Data/Engine/Mods/local@aeroforge-win7-open-with-dialog.ini").Content!);
    Assert(openWithIni.Contains("darkMode=light"), "win7-open-with-dialog must default to light Win7 style");

    // Verify ApplyException surfaces inner exception message instead of hiding it behind generic RolledBack text.
    var backend = new MemoryBackend();
    var manager = new TransactionManager(backend, NewState());
    var failing = new Change { Kind = ChangeKind.File, Target = "blocked.txt", Content = [1, 2, 3], Description = "blocked" };
    backend.FailAfterWrite = "blocked.txt";
    ApplyException? caught = null;
    try { manager.Apply(PlanOf(failing)); }
    catch (ApplyException ex) { caught = ex; }
    Assert(caught != null && caught.InnerException != null && caught.Message.Contains(caught.InnerException.Message),
        "ApplyException message must include inner exception details");

    foreach (string langFile in new[] { "ru.json", "en.json" })
    {
        var loc = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(repoRoot, "src/AeroForge.Core/Localization", langFile)))!;
        foreach (string key in new[] { "NativeMainForm.OneClickReady", "NativeMainForm.OneClickAlreadyActive", "NativeMainForm.OneClickAutoPrepare", "NativeMainForm.OneClickAutoSwitch", "NativeMainForm.OneClickPrepareConfirm", "NativeMainForm.OneClickRebootNeeded" })
            Assert(loc.ContainsKey(key), $"Missing {key} in {langFile}");
    }
});
Test("WinMim 0.3.5 logging, TLS diagnostics, SHA-256 update digest verification, WiX log/upgrade guard, and native polish", () =>
{
    // 1. WinMimLog structured writes, inner exception chain, tail read, and installer log mirroring
    string logDir = Path.Combine(NewState(), "Logs");
    string tempDir = Path.Combine(NewState(), "Temp");
    string mirrorDir = Path.Combine(logDir, "Installer");
    Directory.CreateDirectory(tempDir);
    WinMimLog.Configure("testlog", directoryOverride: logDir);
    WinMimLog.Info("TestComp", "hello structured log");
    var nested = new HttpRequestException("The SSL connection could not be established, see inner exception.",
        new System.Security.Authentication.AuthenticationException("Remote cert rejected",
            new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionReset)));
    WinMimLog.Error("Updater", "Update check failed", nested);
    string[] tail = WinMimLog.ReadRecentTail(50, logDir);
    string joined = string.Join("\n", tail);
    Assert(joined.Contains("hello structured log") && joined.Contains("AuthenticationException") && joined.Contains("SocketErrorCode=ConnectionReset"),
        "WinMimLog must capture full inner exception chain and socket error code");

    string fakeSetupLog = Path.Combine(tempDir, "WinMim-Setup_20261223.log");
    File.WriteAllText(fakeSetupLog, "WiX burn log line\r\n");
    int mirrored = WinMimLog.MirrorRecentInstallerLogs(tempDir, mirrorDir);
    Assert(mirrored == 1 && File.Exists(Path.Combine(mirrorDir, "WinMim-Setup_20261223.log")),
        "MirrorRecentInstallerLogs must copy recent WinMim-Setup*.log files");
    WinMimLog.Configure("winmim");

    // 2. WinMimHttp.FormatNetworkException produces actionable messages for clock/root/revocation/transport errors
    var clockTls = new TlsDiagnostic("api.github.com", "CN=*.github.com", "CN=Sectigo",
        DateTimeOffset.UtcNow.AddDays(5), DateTimeOffset.UtcNow.AddDays(90), DateTimeOffset.UtcNow,
        System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors, ["NotTimeValid: certificate is not yet valid"]);
    string clockMsg = WinMimHttp.FormatNetworkException(nested, clockTls);
    Assert(clockMsg.Contains("UTC") && clockMsg.Contains(WinMimLog.UserDirectory), "Clock TLS error must explain UTC validity and logs folder");

    var rootTls = new TlsDiagnostic("api.github.com", "CN=*.github.com", "CN=Sectigo",
        DateTimeOffset.UtcNow.AddDays(-10), DateTimeOffset.UtcNow.AddDays(90), DateTimeOffset.UtcNow,
        System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors, ["UntrustedRoot: root not trusted"]);
    string rootMsg = WinMimHttp.FormatNetworkException(nested, rootTls);
    Assert(rootMsg.Contains("Sectigo") && !rootMsg.Equals("The SSL connection could not be established, see inner exception.", StringComparison.OrdinalIgnoreCase),
        "UntrustedRoot TLS error must give actionable Sectigo/root certificate guidance");

    var revTls = new TlsDiagnostic("api.github.com", "CN=*.github.com", "CN=Sectigo",
        DateTimeOffset.UtcNow.AddDays(-10), DateTimeOffset.UtcNow.AddDays(90), DateTimeOffset.UtcNow,
        System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors, ["RevocationStatusUnknown: offline"]);
    string revMsg = WinMimHttp.FormatNetworkException(nested, revTls);
    Assert(revMsg.Contains("CRL/OCSP"), "Revocation TLS error must mention CRL/OCSP");

    string transportMsg = WinMimHttp.FormatNetworkException(nested, null);
    Assert(transportMsg.Contains("TLS 1.2") && transportMsg.Contains(WinMimLog.UserDirectory),
        "Transport TLS error must mention TLS 1.2 retries and log folder");

    // 3. AppUpdater parses asset.digest (sha256:...), verifies matching hash, rejects mismatch and deletes .part
    byte[] fakeExe = new byte[128];
    fakeExe[0] = (byte)'M'; fakeExe[1] = (byte)'Z';
    string goodHash = Hashing.Bytes(fakeExe);
    string releaseWithDigest = "[{\"tag_name\":\"v0.9.5\",\"draft\":false,\"prerelease\":true,\"assets\":[{\"name\":\"WinMim-Preview-0.9.5-x64-Setup.exe\",\"size\":128,\"digest\":\"sha256:" + goodHash + "\",\"browser_download_url\":\"https://github.com/Bu11t0N/WinMim/releases/download/v0.9.5/WinMim-Preview-0.9.5-x64-Setup.exe\"}]}]";
    var digestCheck = AppUpdater.CheckForUpdateAsync(new SyntheticRelease(Encoding.UTF8.GetBytes(releaseWithDigest)), currentOverride: new Version(0, 3, 4)).GetAwaiter().GetResult();
    Assert(digestCheck.UpdateAvailable && digestCheck.AssetSha256.Equals(goodHash, StringComparison.OrdinalIgnoreCase),
        "AppUpdater must parse asset.digest sha256 value");

    string updDir = Path.Combine(NewState(), "Updates");
    Directory.CreateDirectory(updDir);
    string verifiedPath = AppUpdater.DownloadInstallerAsync(digestCheck, transport: new SyntheticRelease(fakeExe), destinationDir: updDir).GetAwaiter().GetResult();
    Assert(File.Exists(verifiedPath), "Matching SHA-256 installer download must succeed");

    byte[] tamperedExe = (byte[])fakeExe.Clone();
    tamperedExe[64] = 0xFF;
    bool rejectedBadHash = false;
    try
    {
        AppUpdater.DownloadInstallerAsync(digestCheck, transport: new SyntheticRelease(tamperedExe), destinationDir: updDir).GetAwaiter().GetResult();
    }
    catch (InvalidDataException) { rejectedBadHash = true; }
    Assert(rejectedBadHash && !Directory.EnumerateFiles(updDir, "*.part").Any(),
        "Mismatched SHA-256 installer must throw InvalidDataException and delete .part file");

    // 4. WiX upgrade guard and installer logging + native polish checks
    string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
    string wxs = File.ReadAllText(Path.Combine(repoRoot, "installer/WinMim.wxs"));
    Assert(wxs.Contains("NOT UPGRADINGPRODUCTCODE"), "WinMim.wxs must skip uninstall restore on MajorUpgrade");
    string bundleWxs = File.ReadAllText(Path.Combine(repoRoot, "installer/WinMimBundle.wxs"));
    Assert(bundleWxs.Contains("Prefix=\"WinMim-Setup\""), "WinMimBundle.wxs must enable WinMim-Setup log prefix");

    string w7Cpp = File.ReadAllText(Path.Combine(repoRoot, "src/WinMim.Native/winmim-seven-taskbar.wh.cpp"));
    Assert(w7Cpp.Contains("RGB(0, 84, 180)") && w7Cpp.Contains("InvalidateRect(hWnd, &rcFooter, FALSE)"),
        "winmim-seven-taskbar 0.5.0 must use darker hover link color without erasing Aero footer");

    // 5. Localization parity between ru.json and en.json + new 0.3.5 keys
    var ruLoc = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(repoRoot, "src/AeroForge.Core/Localization/ru.json")))!;
    var enLoc = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(repoRoot, "src/AeroForge.Core/Localization/en.json")))!;
    var missingInEn = ruLoc.Keys.Except(enLoc.Keys).ToArray();
    var missingInRu = enLoc.Keys.Except(ruLoc.Keys).ToArray();
    Assert(missingInEn.Length == 0 && missingInRu.Length == 0,
        $"Localization key mismatch: missingInEn=[{string.Join(',', missingInEn)}] missingInRu=[{string.Join(',', missingInRu)}]");
    foreach (string key in new[] { "Updater.SslErrorClock", "Updater.SslErrorRootCert", "Updater.SslErrorRevocation", "Updater.SslErrorTransport", "Updater.Sha256Mismatch", "Updater.SeeLogsHint", "NativeMainForm.OpenLogs" })
        Assert(ruLoc.ContainsKey(key) && enLoc.ContainsKey(key), $"Missing 0.3.5 localization key: {key}");
});
Test("WinMim 0.3.6 Restore Access Denied fix, visual style verification retry, XP-only ThemeWatcher, and atomic log locking", () =>
{
    string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));

    // 1. DesktopController must not use WM_USER+436 (0x05B4) or catch filters calling process.HasExited.
    string dc = File.ReadAllText(Path.Combine(repoRoot, "src/AeroForge.Core/DesktopController.cs"));
    Assert(!dc.Contains("0x05B4"), "DesktopController must not send WM_USER+436 (0x05B4) to Shell_TrayWnd");
    Assert(!dc.Contains("when (process.HasExited)"), "DesktopController must never call process.HasExited inside a catch filter");
    Assert(dc.Contains("TryGetHasExited") && dc.Contains("ex.NativeErrorCode == 5"), "DesktopController must safely handle Win32Exception(5) during Explorer teardown");

    // Verify TryGetHasExited returns true for an exited process without throwing.
    using var shortProc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c exit 0") { CreateNoWindow = true, UseShellExecute = false })!;
    shortProc.WaitForExit(5000);
    Assert(DesktopController.TryGetHasExited(shortProc), "TryGetHasExited must return true for an exited process");

    // 2. DesktopBackend retries visual style verification after SetSystemVisualStyle.
    string db = File.ReadAllText(Path.Combine(repoRoot, "src/AeroForge.Core/DesktopBackend.cs"));
    Assert(db.Contains("InvokeSetStyle()") && db.Contains("retrying SetSystemVisualStyle"), "DesktopBackend must poll and retry SetSystemVisualStyle verification");

    // 3. winmim-shell-behavior gates ThemeWatcherMain on enableXpStartFooter (XP mode only).
    string sb = File.ReadAllText(Path.Combine(repoRoot, "src/WinMim.Native/winmim-shell-behavior.wh.cpp"));
    Assert(sb.Contains("if(ok && enableXpStartFooter && IsExplorerProcess() && !controller.empty())"), "ThemeWatcherMain must only start in XP mode");

    // 4. WinMimLog uses exclusive write share (FileShare.Read) and produces intact concurrent lines.
    string logCs = File.ReadAllText(Path.Combine(repoRoot, "src/AeroForge.Core/WinMimLog.cs"));
    Assert(logCs.Contains("FileShare.Read)"), "WinMimLog must open log files with FileShare.Read to prevent torn cross-process appends");
    string logDir = Path.Combine(NewState(), "ConcurrentLogs");
    WinMimLog.Configure("conc", directoryOverride: logDir);
    try
    {
        Task.WaitAll(Enumerable.Range(0, 8).Select(i => Task.Run(() =>
        {
            for (int j = 0; j < 10; j++)
                WinMimLog.Info("ConcTest", $"worker={i} seq={j} payload=OK");
        })).ToArray());
        var lines = WinMimLog.ReadRecentTail(200, logDir);
        Assert(lines.Length == 80 && lines.All(l => l.Contains("[INFO] [ConcTest]") && l.EndsWith("payload=OK")),
            $"Concurrent WinMimLog writes must yield 80 intact lines, got {lines.Length}");
    }
    finally
    {
        WinMimLog.Configure("winmim");
    }
});
Test("WinMim 0.3.7 disclaimer settings, autostart isolation, component cleanup, HTTP ownership, and installer options", () =>
{
    string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));

    // 1. AppSettings persists disclaimer acceptance and tolerates corrupt JSON.
    string settingsPath = Path.Combine(NewState(), "app-settings.json");
    Assert(!AppSettings.IsDisclaimerAccepted(settingsPath));
    AppSettings.MarkDisclaimerAccepted(settingsPath, "0.3.7");
    var loadedSettings = AppSettings.Load(settingsPath);
    Assert(loadedSettings.DisclaimerAccepted && loadedSettings.DisclaimerAcceptedVersion == "0.3.7");
    File.WriteAllText(settingsPath, "{not valid json");
    Assert(!AppSettings.IsDisclaimerAccepted(settingsPath), "Corrupt app-settings.json must safely fall back to unaccepted");

    // 2. AppAutostart uses HKCU WinMimApp inside an isolated test key and never touches AeroForge.
    string testRunKey = @"Software\WinMimUnitTest\Run-" + Guid.NewGuid().ToString("N");
    try
    {
        Assert(!AppAutostart.IsEnabled(testRunKey));
        AppAutostart.SetEnabled(true, @"C:\Program Files\WinMim\WinMim.exe", testRunKey);
        Assert(AppAutostart.IsEnabled(testRunKey));
        Assert(AppAutostart.ReadCommand(testRunKey) == "\"C:\\Program Files\\WinMim\\WinMim.exe\"");
        AppAutostart.SetEnabled(false, registrySubKey: testRunKey);
        Assert(!AppAutostart.IsEnabled(testRunKey));
        Assert(AppAutostart.ValueName != "AeroForge", "AppAutostart must stay distinct from AeroForge resume-shell key");
    }
    finally
    {
        Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\WinMimUnitTest", throwOnMissingSubKey: false);
    }

    // 3. ComponentCleanup validates MSI GUIDs, cleans temp downloaded folders, and generates safe post-MSI script.
    Assert(ComponentCleanup.IsValidProductCode("{12345678-1234-1234-1234-1234567890AB}"));
    Assert(!ComponentCleanup.IsValidProductCode("not-a-guid"));
    Assert(!ComponentCleanup.IsValidProductCode("{12345678-1234-1234-1234-1234567890AB}; calc.exe"));

    string fakeUser = Path.Combine(NewState(), "LocalAeroForge");
    string fakeMachine = Path.Combine(NewState(), "ProgramDataWinMim");
    Directory.CreateDirectory(Path.Combine(fakeUser, "Updates"));
    Directory.CreateDirectory(Path.Combine(fakeUser, "Preparation"));
    Directory.CreateDirectory(Path.Combine(fakeUser, "Downloads"));
    Directory.CreateDirectory(Path.Combine(fakeMachine, "Packs"));
    File.WriteAllBytes(Path.Combine(fakeUser, "Updates", "old.exe"), new byte[1024]);
    File.WriteAllBytes(Path.Combine(fakeMachine, "Packs", "pack.zip"), new byte[2048]);
    File.WriteAllText(Path.Combine(fakeUser, "app-settings.json"), "{}");

    var inv = ComponentCleanup.Inspect(fakeUser, fakeMachine);
    Assert(inv.HasDownloadedFiles && inv.DownloadedFilesBytes >= 3072 && inv.HasAppData);

    var report = ComponentCleanup.ExecuteInProcessAsync(
        new CleanupSelection(RemoveDownloadedFiles: true),
        userDataDir: fakeUser,
        machineDataDir: fakeMachine).GetAwaiter().GetResult();
    Assert(report.Errors.Length == 0 && !Directory.Exists(Path.Combine(fakeUser, "Updates")) && !Directory.Exists(Path.Combine(fakeMachine, "Packs")));
    Assert(File.Exists(Path.Combine(fakeUser, "app-settings.json")), "RemoveDownloadedFiles must preserve app-settings.json");

    var fakeInv = new CleanupInventory(
        new InstalledThirdParty("open-shell", "Open-Shell", "4.4.198", "{11111111-2222-3333-4444-555555555555}", null),
        new InstalledThirdParty("secureuxtheme", "SecureUxTheme", "4.0.0", "{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE}", null),
        new InstalledThirdParty("openglass", "OpenGlass", "3.0.2", null, @"C:\Program Files\OpenGlass\unins000.exe"),
        100, 100, true, true);
    string script = ComponentCleanup.BuildPostMsiCleanupScript(
        new CleanupSelection(true, true, true, true, true), fakeInv, fakeUser, fakeMachine, interactive: true);
    Assert(script.Contains("Global\\_MSIExecute"), "Post-MSI cleanup must wait for _MSIExecute to avoid ERROR 1618");
    Assert(script.Contains("{11111111-2222-3333-4444-555555555555}") && script.Contains("{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE}"));
    Assert(script.Contains("unins000.exe") && script.Contains("OpenGlassHost"));
    Assert(script.Contains("$PSCommandPath"), "Post-MSI cleanup script must delete itself");

    // 4. WinMimHttp returns OwnedHttpResponse and does not dispose SslStream's X509Certificate2.
    string httpCs = File.ReadAllText(Path.Combine(repoRoot, "src/AeroForge.Core/WinMimHttp.cs"));
    Assert(httpCs.Contains("public sealed class OwnedHttpResponse") && httpCs.Contains("Task<OwnedHttpResponse> SendWithRetriesAsync"));
    Assert(httpCs.Contains("if (certificate is X509Certificate2 existingCert2)"), "Must not dispose SslStream-owned X509Certificate2");

    // 5. WinMimLog mirrors machine logs (cli-*.log).
    string srcMachine = Path.Combine(NewState(), "MachineLogs");
    string dstMirror = Path.Combine(NewState(), "MirrorLogs");
    Directory.CreateDirectory(srcMachine);
    File.WriteAllText(Path.Combine(srcMachine, "cli-2026-12-24.log"), "sample cli log");
    Assert(WinMimLog.MirrorRecentMachineLogs(srcMachine, dstMirror) == 1);
    Assert(File.Exists(Path.Combine(dstMirror, "cli-2026-12-24.log")));

    // 6. WiX 6 installer options, custom theme, WXL localization, and RU/EN key parity.
    string bundleWxs = File.ReadAllText(Path.Combine(repoRoot, "installer/WinMimBundle.wxs"));
    string msiWxs = File.ReadAllText(Path.Combine(repoRoot, "installer/WinMim.wxs"));
    string themeXml = File.ReadAllText(Path.Combine(repoRoot, "installer/WinMimBundleTheme.xml"));
    string enWxl = File.ReadAllText(Path.Combine(repoRoot, "installer/WinMimBundleTheme.wxl"));
    string ruWxl = File.ReadAllText(Path.Combine(repoRoot, "installer/WinMimBundleTheme.ru.wxl"));
    Assert(bundleWxs.Contains("InstallDesktopShortcut") && bundleWxs.Contains("EnableAppAutostart") && bundleWxs.Contains("1049\\thm.wxl"));
    Assert(msiWxs.Contains("DesktopShortcut") && msiWxs.Contains("WinMimSetAutostartOnInstall") && msiWxs.Contains("--ui-level [WINMIM_BUNDLE_UI]"));
    Assert(themeXml.Contains("Name=\"InstallDesktopShortcut\"") && themeXml.Contains("Name=\"EnableAppAutostart\""));
    Assert(enWxl.Contains("InstallDesktopShortcutCheckbox") && ruWxl.Contains("InstallDesktopShortcutCheckbox"));
    string buildInstallerPs1 = File.ReadAllText(Path.Combine(repoRoot, "tools/build-installer.ps1"));
    Assert(!buildInstallerPs1.Contains("\\u$signed?") && buildInstallerPs1.Contains("'\\u' + $signed + '?'"),
        "build-installer.ps1 must concatenate RTF \\u escape without $signed? variable parsing bug");

    var ruLoc = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(repoRoot, "src/AeroForge.Core/Localization/ru.json")))!;
    var enLoc = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(repoRoot, "src/AeroForge.Core/Localization/en.json")))!;
    Assert(ruLoc.Keys.Except(enLoc.Keys).Count() == 0 && enLoc.Keys.Except(ruLoc.Keys).Count() == 0,
        "RU and EN localization keys must have 1:1 parity");
    foreach (string key in new[] { "Disclaimer.Title", "Disclaimer.OpenSystemProtection", "Cleanup.UninstallTitle", "Autostart.CheckboxLabel", "Language.RestartNowPrompt", "About.ReportBug" })
        Assert(ruLoc.ContainsKey(key) && enLoc.ContainsKey(key), $"Missing 0.3.7 localization key: {key}");
});
Test("WinMim 0.3.8 Seven audit P1 fixes: FLYOUT_LINK, NtUserTrackPopupMenuEx, SystemUsesLightTheme, Harmony name, shared DWM, and Win10 peek gate", () =>
{
    string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
    string content = Path.Combine(repoRoot, "content");
    var store = new ContentStore(content);
    var catalog = store.Load();
    var planner = new ProfilePlanner(store, catalog);

    var plan = planner.Build("seven");
    if (!OperatingSystem.IsWindows() || Environment.OSVersion.Version.Build < 22000)
        Assert(!plan.Modules.Contains("taskbar-show-desktop-button-aero-peek"),
            "Win11-only taskbar-show-desktop-button-aero-peek must be omitted on Windows 10");

    string prevDebug = Environment.GetEnvironmentVariable("WINMIM_WINDHAWK_DEBUG") ?? "";
    try
    {
        Environment.SetEnvironmentVariable("WINMIM_WINDHAWK_DEBUG", "1");
        string debugIni = ProfilePlanner.Ini(catalog.Modules.Single(m => m.Id == "winmim-shell-behavior"), true, catalog.Profiles.Single(p => p.Id == "seven"));
        Assert(debugIni.Contains("LoggingEnabled=1"), "WINMIM_WINDHAWK_DEBUG=1 must enable Windhawk mod logging");
        Environment.SetEnvironmentVariable("WINMIM_WINDHAWK_DEBUG", null);
        string normalIni = ProfilePlanner.Ini(catalog.Modules.Single(m => m.Id == "winmim-shell-behavior"), true, catalog.Profiles.Single(p => p.Id == "seven"));
        Assert(normalIni.Contains("LoggingEnabled=0"), "Default Windhawk mod logging must remain disabled");
    }
    finally
    {
        Environment.SetEnvironmentVariable("WINMIM_WINDHAWK_DEBUG", string.IsNullOrEmpty(prevDebug) ? null : prevDebug);
    }

    string root = NewState();
    string assets = Path.Combine(root, "assets");
    Directory.CreateDirectory(assets);
    string style = Path.Combine(assets, "style.msstyles"); File.WriteAllBytes(style, [0]);
    string wallpaper = Path.Combine(assets, "Harmony.jpg"); File.WriteAllBytes(wallpaper, [0xFF, 0xD8, 0xFF, 0xD9]);
    var desktopPlan = DesktopProfile.BuildSeven(root, style, wallpaper);
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target.EndsWith(@"\Personalize", StringComparison.OrdinalIgnoreCase) && c.ValueName == "SystemUsesLightTheme" && c.Value == "1"),
        "Seven desktop plan must set SystemUsesLightTheme=1 so AppContainer StartMenuExperienceHost renders Light Jump Lists natively while explorer.exe hooks keep the taskbar dark");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == DesktopRegistryPolicy.Shell && c.ValueName == "GlassOverride" && c.Value == "1"),
        "Seven desktop plan must set GlassOverride=1 so Open-Shell uses neutral Aero GlassColor instead of Windows 10 accent");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == DesktopRegistryPolicy.Shell && c.ValueName == "GlassColor" && c.Value == 0x363A42.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        "Seven desktop plan must use warm neutral slate Aero GlassColor=0x363A42");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == DesktopRegistryPolicy.Shell && c.ValueName == "GlassOpacity" && c.Value == "64"),
        "Seven desktop plan must use GlassOpacity=64 for smoky desaturated Win7 SP1 Start menu Aero glass");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == DesktopRegistryPolicy.Shell && c.ValueName == "ProgramsWidth" && c.Value == "50"),
        "Seven desktop plan must set ProgramsWidth=50 matching Windows 7 SP1 507x476 split x=310");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == DesktopRegistryPolicy.Shell && c.ValueName == "MinMainHeight" && c.Value == "21"),
        "Seven desktop plan must use MinMainHeight=21 matching Windows 7 SP1 Start menu height 476px");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == DesktopRegistryPolicy.Shell && c.ValueName == "HighlightNew" && c.Value == "0")
        && desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == DesktopRegistryPolicy.Shell && c.ValueName == "HighlightNewApps" && c.Value == "0"),
        "Seven desktop plan must disable HighlightNew/HighlightNewApps to avoid non-Aero yellow/orange highlights");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == DesktopRegistryPolicy.Shell && c.ValueName == "SearchInternet" && c.Value == "0"),
        "Seven desktop plan must hide non-Win7 SearchInternet link while keeping local search");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == DesktopRegistryPolicy.Shell && c.ValueName == "TaskbarOpacity" && c.Value == "49"),
        "Seven desktop plan must use TaskbarOpacity=49 calibrated to live Seven 410 glass comparison");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == DesktopRegistryPolicy.Shell && c.ValueName == "TaskbarColor" && c.Value == 0xEED2B0.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        "Seven desktop plan must use Aero TaskbarColor=0xEED2B0");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.LanguageBar && c.Target == "Windows.LanguageBar" && c.Value == "{\"legacy\":true}"),
        "Seven desktop plan must enable legacy Win7 language bar mode atomically");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == DesktopRegistryPolicy.LangBar && c.ValueName == "ShowStatus" && c.Value == "4")
        && desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == DesktopRegistryPolicy.LangBar && c.ValueName == "ExtraIconsOnMinimized" && c.Value == "0")
        && desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == DesktopRegistryPolicy.LangBar && c.ValueName == "Label" && c.Value == "1"),
        "Seven desktop plan must journal CTF\\LangBar DWORD values independently");
    var langBarChange = new Change { Kind = ChangeKind.LanguageBar, Target = "Windows.LanguageBar", ValueKind = "LanguageBar", Value = "{\"legacy\":true}" };
    Assert(!DesktopController.IsSevenRuntimeMutableChange(new JournalEntry { Change = langBarChange }, new ValueState { Exists = true, Kind = "LanguageBar", Value = "{\"legacy\":false}" }),
        "R401-01: IsSevenRuntimeMutableChange must NOT auto-overwrite user LanguageBar edits during Restore");
    var langLabelChange = new Change { Kind = ChangeKind.Registry, Target = DesktopRegistryPolicy.LangBar, ValueName = "Label", ValueKind = "DWord", Value = "1" };
    Assert(!DesktopController.IsSevenRuntimeMutableChange(new JournalEntry { Change = langLabelChange }, new ValueState { Exists = true, Kind = "DWord", Value = "0" }),
        "R401-01: IsSevenRuntimeMutableChange must NOT auto-overwrite user CTF\\LangBar\\Label edits during Restore");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.File && c.Target == "Assets/WinMim-Windows7.theme"),
        "Seven desktop plan must generate a named WinMim-Windows7.theme file");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes" && c.ValueName == "CurrentTheme" && c.Value!.EndsWith(@"\Assets\WinMim-Windows7.theme", StringComparison.OrdinalIgnoreCase)),
        "Seven desktop plan must set CurrentTheme to WinMim-Windows7.theme");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.File && c.Target == "Assets/Harmony.jpg"),
        "Seven desktop plan must preserve safe original wallpaper filename Harmony.jpg");
    Assert(desktopPlan.Changes.Single(c => c.Kind == ChangeKind.Wallpaper).Value!.EndsWith(@"\ASSETS\HARMONY.JPG", StringComparison.OrdinalIgnoreCase));
    var currentThemeChange = new Change { Kind = ChangeKind.Registry, Target = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes", ValueName = "CurrentTheme", ValueKind = "String", Value = "" };
    Assert(DesktopRegistryPolicy.Allows(currentThemeChange), "DesktopRegistryPolicy must allow CurrentTheme");
    Assert(DesktopController.IsSevenRuntimeMutableChange(new JournalEntry { Change = currentThemeChange }, new ValueState { Exists = true, Kind = "String", Value = "x" }),
        "IsSevenRuntimeMutableChange must allow CurrentTheme changes during Restore");

    // Shared OpenGlass DWM defaults must match identically between HKCU (DesktopProfile) and HKLM (MachineSeven).
    var machinePlan = MachineSeven.Plan(MachineSeven.DefaultProfileId);
    foreach (var dwm in machinePlan.Changes.Where(c => c.Target == MachineSeven.Dwm))
    {
        var userDwm = desktopPlan.Changes.Single(c => c.Target == DesktopRegistryPolicy.Dwm && c.ValueName == dwm.ValueName);
        Assert(userDwm.Value == dwm.Value, $"DWM drift for {dwm.ValueName}: HKLM={dwm.Value} vs HKCU={userDwm.Value}");
    }

    // Native source assertions for 0.3.8 & 0.3.9 fixes.
    string w7Cpp = File.ReadAllText(Path.Combine(repoRoot, "src/WinMim.Native/winmim-seven-taskbar.wh.cpp"));
    Assert(w7Cpp.Contains("iPartId == 3 || iPartId == 4"), "winmim-seven-taskbar must handle FLYOUT_LINK (4) in DrawThemeTextEx_hook");
    Assert(w7Cpp.Contains("iPartId == 11 || iPartId == 12"), "winmim-seven-taskbar must suppress mismatched shadow parts 11 and 12");
    Assert(w7Cpp.Contains("WM_WINDOWPOSCHANGING"), "winmim-seven-taskbar must clamp NotifyIconOverflowWindow above taskbar");
    Assert(w7Cpp.Contains("SetWindowCompositionAttribute_hook") && w7Cpp.Contains("StripDarkModePrefixForFlyout"),
        "winmim-seven-taskbar must locally apply light Aero flyouts without global SystemUsesLightTheme=1");
    Assert(w7Cpp.Contains("@version         0.8.14") && w7Cpp.Contains("PaintAeroTaskButton") && w7Cpp.Contains("PaintAeroThumbnailGlassFrame") && w7Cpp.Contains("PaintAeroThumbnailRimOnly"),
        "winmim-seven-taskbar 0.8.14 must render glossy Aero glass tiles and rounded Aero thumbnail glass frames/rims");
    Assert(w7Cpp.Contains("WinMimAdjustShowDesktopWindowPos") && w7Cpp.Contains("WinMimAdjustTrayClockWindowPos") && w7Cpp.Contains("WinMimAdjustTrayNotifyWindowPos") && w7Cpp.Contains("WinMimComputeTrayNotifyMinWidth") && w7Cpp.Contains("WinMimClampRectToVisibleTray") && w7Cpp.Contains("WinMimAdjustThumbnailFlyoutPos") && w7Cpp.Contains("WinMimAdjustTaskListWindowPos") && w7Cpp.Contains("WinMimIsEligibleThumbnailBlurRect") && w7Cpp.Contains("WinMimComputePairedThumbShift") && w7Cpp.Contains("WinMimComputePreviewRimBounds") && w7Cpp.Contains("WinMimAdjustJumpListPos") && w7Cpp.Contains("WinMimRenderAeroPreviewRimPixels") && w7Cpp.Contains("WinMimComputeJumpListLayout") && w7Cpp.Contains("WinMimRenderAeroJumpListBackgroundPixels") && w7Cpp.Contains("WinMimRenderAeroOverflowRimPixels"),
        "winmim-seven-taskbar 0.8.14 must use pure geometry helpers preserving unrequested WINDOWPOS fields, paired thumbnail shift, native Win7 Jump List layout, and preview/overflow rim rendering");
    Assert(w7Cpp.Contains("GetPrimaryTaskListFallback") && w7Cpp.Contains("TrayShowDesktopButtonWClass") && w7Cpp.Contains("ShowDesktop::Button") && w7Cpp.Contains("WinMimSevenLangBar") && w7Cpp.Contains("NeedsLangBarSync") && w7Cpp.Contains("NeedsTrayNonOverlapFix") && w7Cpp.Contains("ActivateKeyboardLayoutViaTsf") && w7Cpp.Contains("RestoreTargetForegroundAndFocus"),
        "winmim-seven-taskbar 0.8.14 must provide task list fallback, 15px Show Desktop button, and reversible native RU/EN indicator with TSF + foreground restore");
    Assert(w7Cpp.Contains("GetThemeMargins_hook") && w7Cpp.Contains("kTmtContentMargins") && w7Cpp.Contains("ImageList_DrawIndirect_hook") && w7Cpp.Contains("GdiAlphaBlend_hook") && w7Cpp.Contains("OverlayWinEventProc") && w7Cpp.Contains("WinMimSevenPreviewRim") && w7Cpp.Contains("WinMimSevenOverflowRim") && w7Cpp.Contains("WinMimSevenJumpList") && w7Cpp.Contains("WinMimIPinnedList3") && w7Cpp.Contains("origRegionSaved") && w7Cpp.Contains("ShouldSystemUseDarkMode_hook") && w7Cpp.Contains("RegGetValueW_explorerHook") && w7Cpp.Contains("PaintOverflowLinkArea") && w7Cpp.Contains("PaintCompactChevronHighlight") && w7Cpp.Contains("DrawCompactChevronGlyph") && !w7Cpp.Contains("BM_SETSTATE") && !w7Cpp.Contains("JumpListWinEventProc"),
        "winmim-seven-taskbar 0.8.14 must provide native Win7 Jump List with IPinnedList3, single Aero overflow rim, compact 20x20 chevron without BM_SETSTATE, and keep explorer.exe dark taskbar hooks");
    int applyStart = w7Cpp.IndexOf("static void ApplyOverlayRoundedRegion(", StringComparison.Ordinal);
    int applyEnd = w7Cpp.IndexOf("static LRESULT CALLBACK TaskListThumbnailSubclassProc(", applyStart, StringComparison.Ordinal);
    string applyBody = w7Cpp[applyStart..applyEnd];
    Assert(!applyBody.Contains("ACCENT_ENABLE_ACRYLICBLURBEHIND", StringComparison.Ordinal),
        "winmim-seven-taskbar 0.8.12 must not force ACCENT_ENABLE_ACRYLICBLURBEHIND onto layered TaskListOverlayWnd");

    string prepCs = File.ReadAllText(Path.Combine(repoRoot, "src/AeroForge.Core/ThemePreparation.cs"));
    Assert(prepCs.Contains("!desktopicon") && prepCs.Contains("CleanupNewOpenGlassDesktopShortcuts") && prepCs.Contains("IsOpenGlassShortcutFile"),
        "ThemePreparation must suppress desktop icon and safely back up only newly created OpenGlass shortcuts");

    string sbCpp = File.ReadAllText(Path.Combine(repoRoot, "src/WinMim.Native/winmim-shell-behavior.wh.cpp"));
    Assert(sbCpp.Contains("NtUserTrackPopupMenuExHook") && sbCpp.Contains("touch keyboard") && sbCpp.Contains("lock the taskbar") && sbCpp.Contains("taskbar settings"),
        "winmim-shell-behavior 0.13.5 must hook NtUserTrackPopupMenuEx, filter touch keyboard, and match merged taskbar menu items by text");
    Assert(sbCpp.Contains("CleanShellItemContextMenu") && sbCpp.Contains("defender"),
        "winmim-shell-behavior 0.13.5 must clean folder context menu clutter while preserving Microsoft Defender");
    int cleanStart = sbCpp.IndexOf("void CleanTaskbarMenu", StringComparison.Ordinal);
    int cleanEnd = sbCpp.IndexOf("BOOL WINAPI TrackPopupMenuExHook", cleanStart, StringComparison.Ordinal);
    string cleanBody = sbCpp[cleanStart..cleanEnd];
    Assert(cleanBody.All(ch => ch <= 127), "CleanTaskbarMenu and CleanShellItemContextMenu must use \\uXXXX escapes with no raw non-ASCII characters");

    // TaskbarBackend read/write sanity check (must handle live or StuckRects3 state cleanly).
    string backendCs = File.ReadAllText(Path.Combine(repoRoot, "src/AeroForge.Core/DesktopBackend.cs"));
    Assert(backendCs.Contains("TryReadStuckRectsAutoHide") && backendCs.Contains("PersistStuckRectsAutoHide") && backendCs.Contains("SyncLiveTaskbarAutoHide"),
        "DesktopBackend must read/persist StuckRects3 auto-hide bit and sync live Shell_TrayWnd state");
    Assert(plan.Modules.Contains("uifile-override"), "Seven profile must enable uifile-override for shellstyle UIFILE overrides");
});

Test("Release 4.0.418 Preview channel, metadata, exact 04B branding assets and UpgradeCode preservation", () =>
{
    string repoDir = AppContext.BaseDirectory;
    while (!File.Exists(Path.Combine(repoDir, "Directory.Build.props")))
        repoDir = Directory.GetParent(repoDir)?.FullName ?? throw new DirectoryNotFoundException("Repo root not found");

    // 1. Version parsing and updater comparison: 0.3.9 < 4.0.400 < ... < 4.0.416 < 4.0.417 < 4.0.418
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.418", out var v418) && v418 == new Version(4, 0, 418),
        "TryParseReleaseVersion must parse v4.0.418");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.417", out var v417) && v417 < v418,
        "4.0.417 must sort strictly lower than 4.0.418");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.416", out var v416) && v416 < v417,
        "4.0.416 must sort strictly lower than 4.0.417");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.415", out var v415) && v415 < v416,
        "4.0.415 must sort strictly lower than 4.0.416");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.414", out var v414) && v414 < v415,
        "4.0.414 must sort strictly lower than 4.0.415");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.413", out var v413) && v413 < v414,
        "4.0.413 must sort strictly lower than 4.0.414");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.412", out var v412) && v412 < v413,
        "4.0.412 must sort strictly lower than 4.0.413");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.411", out var v411) && v411 < v412,
        "4.0.411 must sort strictly lower than 4.0.412");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.410", out var v410) && v410 < v411,
        "4.0.410 must sort strictly lower than 4.0.411");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.409", out var v409) && v409 < v410,
        "4.0.409 must sort strictly lower than 4.0.410");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.408", out var v408) && v408 < v409,
        "4.0.408 must sort strictly lower than 4.0.409");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.407", out var v407) && v407 < v408,
        "4.0.407 must sort strictly lower than 4.0.408");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.406", out var v406) && v406 < v407,
        "4.0.406 must sort strictly lower than 4.0.407");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.405", out var v405) && v405 < v406,
        "4.0.405 must sort strictly lower than 4.0.406");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.404", out var v404) && v404 < v405,
        "4.0.404 must sort strictly lower than 4.0.405");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.403", out var v403) && v403 < v404,
        "4.0.403 must sort strictly lower than 4.0.404");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.402", out var v402) && v402 < v403,
        "4.0.402 must sort strictly lower than 4.0.403");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.401", out var v401) && v401 < v402,
        "4.0.401 must sort strictly lower than 4.0.402");
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.400", out var v400) && v400 < v401,
        "4.0.400 must sort strictly lower than 4.0.401");
    Assert(AppUpdater.TryParseReleaseVersion("0.3.9", out var v039) && v039 < v400,
        "0.3.9 must sort strictly lower than 4.0.400");
    Assert(AppUpdater.CurrentVersion == new Version(4, 0, 418),
        $"Expected AppUpdater.CurrentVersion 4.0.418, got {AppUpdater.CurrentVersion}");

    // Channel formatting checks (Preview & Developer Build)
    Assert(AppBuildInfo.Channel == AppBuildInfo.PreviewChannel && !AppBuildInfo.IsDeveloperBuild,
        $"Expected Preview channel, got '{AppBuildInfo.Channel}'");
    Assert(AppBuildInfo.ProductTitle == "WinMim 4.0 Preview Build 418",
        $"Expected 'WinMim 4.0 Preview Build 418', got '{AppBuildInfo.ProductTitle}'");
    Assert(AppBuildInfo.FormatProductTitle(new Version(4, 0, 418), AppBuildInfo.DeveloperBuildChannel) == "WinMim 4.0 Developer Build 418",
        "Developer Build channel title format must match WINMIM-TEAM.md");
    Assert(AppBuildInfo.FormatInstallerFileName(new Version(4, 0, 418), AppBuildInfo.PreviewChannel) == "WinMim-Preview-4.0.418-x64-Setup.exe",
        "Preview installer file name mismatch");
    Assert(AppBuildInfo.FormatInstallerFileName(new Version(4, 0, 418), AppBuildInfo.DeveloperBuildChannel) == "WinMim-DeveloperBuild-4.0.418-x64-Setup.exe",
        "Developer Build installer file name mismatch");

    string release418Json = """
        [
          {"tag_name":"v4.0.418","draft":false,"prerelease":true,"name":"WinMim 4.0 Preview Build 418","html_url":"https://github.com/Bu11t0N/WinMim/releases/tag/v4.0.418","assets":[{"name":"WinMim-Preview-4.0.418-x64-Setup.exe","size":20000000,"browser_download_url":"https://github.com/Bu11t0N/WinMim/releases/download/v4.0.418/WinMim-Preview-4.0.418-x64-Setup.exe"}]},
          {"tag_name":"v4.0.400","draft":false,"prerelease":true,"name":"WinMim 4.0 Preview Build 400","html_url":"https://github.com/Bu11t0N/WinMim/releases/tag/v4.0.400","assets":[{"name":"WinMim-Preview-4.0.400-x64-Setup.exe","size":20000000,"browser_download_url":"https://github.com/Bu11t0N/WinMim/releases/download/v4.0.400/WinMim-Preview-4.0.400-x64-Setup.exe"}]}
        ]
        """;
    var check = AppUpdater.CheckForUpdateAsync(new StatusHandler(System.Net.HttpStatusCode.OK, Encoding.UTF8.GetBytes(release418Json)), currentOverride: new Version(4, 0, 400)).GetAwaiter().GetResult();
    Assert(check.UpdateAvailable && check.LatestVersion == new Version(4, 0, 418) && check.AssetName == "WinMim-Preview-4.0.418-x64-Setup.exe",
        "4.0.400 client must detect v4.0.418 prerelease update");

    // 2. Metadata alignment: catalog.json, sbom.cdx.json, Directory.Build.props
    using var catalogDoc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(repoDir, "content/catalog.json")));
    Assert(catalogDoc.RootElement.GetProperty("version").GetString() == "4.0.418", "catalog.json top-level version must be 4.0.418");
    Assert(catalogDoc.RootElement.GetProperty("channel").GetString() == "Preview", "catalog.json top-level channel must be Preview");
    using var sbomDoc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(repoDir, "sbom.cdx.json")));
    Assert(sbomDoc.RootElement.GetProperty("metadata").GetProperty("component").GetProperty("version").GetString() == "4.0.418",
        "sbom.cdx.json metadata.component.version must be 4.0.418");
    string props = File.ReadAllText(Path.Combine(repoDir, "Directory.Build.props"));
    Assert(props.Contains("<Version>4.0.418</Version>") && props.Contains("<WinMimChannel>Preview</WinMimChannel>"),
        "Directory.Build.props must declare Version 4.0.418 and WinMimChannel Preview");

    // 414 source & edge-case audits: expanded notepad.exe.mun redirect, SHUpdateRecycleBinIcon + SysListView32 readiness + two-pass refresh, active-profile.json guard.
    string privIconCs = File.ReadAllText(Path.Combine(repoDir, "src/AeroForge.Core/PrivateIconPack.cs"));
    Assert(privIconCs.Contains(@"%SystemRoot%\notepad.exe") && privIconCs.Contains(@"%SystemRoot%\System32\notepad.exe") && privIconCs.Contains(@"%SystemRoot%\SysWOW64\notepad.exe") && privIconCs.Contains(@"SystemResources\notepad.exe.mun") && privIconCs.Contains("expandedNotepadMun=Path.GetFullPath(notepadMun)"),
        "414 PrivateIconPack must redirect %SystemRoot%, System32 and SysWOW64 notepad.exe to expanded absolute notepad.exe.mun path");
    string desktopBackendCs = File.ReadAllText(Path.Combine(repoDir, "src/AeroForge.Core/DesktopBackend.cs"));
    Assert(desktopBackendCs.Contains("TfSftDeskband = 0x00000800u") && !desktopBackendCs.Contains("E6442437-6C68-4F52-94DD-2CFED267EFB9"),
        "410 DesktopBackend must keep TF_SFT_DESKBAND (0x800) and remove broken CLSID_TrayDeskBand (REGDB_E_CLASSNOTREG on Win10)");
    string iconOverridesCs = File.ReadAllText(Path.Combine(repoDir, "src/AeroForge.Core/DesktopIconOverrides.cs"));
    Assert(iconOverridesCs.Contains("B7534046-3ECB-4C18-BE4E-64CD4CB7D6AC")
        && iconOverridesCs.Contains("0x1000")
        && iconOverridesCs.Contains("SHUpdateRecycleBinIcon")
        && iconOverridesCs.Contains("LvmGetItemCount = 0x1004")
        && iconOverridesCs.Contains("SysListView32")
        && iconOverridesCs.Contains("Pass1") && iconOverridesCs.Contains("Pass2")
        && iconOverridesCs.Contains("RefreshDesktopShellView")
        && iconOverridesCs.Contains("InterfaceIsDual")
        && iconOverridesCs.Contains("TryRefreshViaShellWindows")
        && iconOverridesCs.Contains("FcidmShviewRefresh = 0x7103")
        && iconOverridesCs.Contains("TimeSpan.FromSeconds(10)"),
        "414 DesktopIconOverrides must wait for SysListView32 items, invoke SHUpdateRecycleBinIcon, and run two settled refresh passes");
    string classic95SetupCs = File.ReadAllText(Path.Combine(repoDir, "src/AeroForge.Core/Classic95Setup.cs"));
    Assert(classic95SetupCs.Contains("File.Exists(SafePath.Under(Path.Combine(Data, \"Host\"), \"active-profile.json\"))")
        && classic95SetupCs.Contains("WaitForExplorerAsync(TimeSpan.FromSeconds(15))")
        && classic95SetupCs.Contains("WaitForDesktopShellViewReady(TimeSpan.FromSeconds(12))")
        && classic95SetupCs.Contains("DesktopIconOverrides.Refresh(waitForShellView: xp && errors.Count == 0);"),
        "414 Classic95Setup.RestoreCoreAsync must guard WaitForExplorerAsync on active-profile.json and unconditionally wait for DesktopShellViewReady");
    string txCs = File.ReadAllText(Path.Combine(repoDir, "src/AeroForge.Core/Transactions.cs"));
    Assert(txCs.Contains("catch (FileNotFoundException)") && txCs.Contains("catch (DirectoryNotFoundException)") && !txCs.Contains("if (!File.Exists(lockPath)) return TransactionLockState.Unlocked;"),
        "410 Transactions.ProbeLockState must open directly without File.Exists shortcut");
    string rbCs = File.ReadAllText(Path.Combine(repoDir, "src/AeroForge.Core/RetroBarHost.cs"));
    Assert(rbCs.Contains("Exception? lastError = null;") && rbCs.Contains("if(HasLiveInstance())") && rbCs.Contains("Не удалось завершить процесс RetroBar."),
        "410 RetroBarHost.StopAsync must surface Win32Exception and throw if RetroBar remains alive after settle");

    // Check TaskbarTexture y=1 crisp bright ice-white inner bevel
    byte[] tbPng = DesktopProfile.TaskbarTexture();
    Assert(tbPng.Length > 33 && tbPng[0] == 0x89 && tbPng[1] == (byte)'P', "TaskbarTexture must emit a valid PNG");
    using (var tbIdat = new MemoryStream())
    {
        int toff = 8;
        while (toff + 8 <= tbPng.Length)
        {
            int len = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(tbPng.AsSpan(toff, 4));
            string kind = Encoding.ASCII.GetString(tbPng, toff + 4, 4);
            if (kind == "IDAT") tbIdat.Write(tbPng, toff + 8, len);
            toff += 12 + len;
            if (kind == "IEND") break;
        }
        using var tms = new MemoryStream(tbIdat.ToArray());
        using var tz = new System.IO.Compression.ZLibStream(tms, System.IO.Compression.CompressionMode.Decompress);
        using var traw = new MemoryStream();
        tz.CopyTo(traw);
        byte[] tbytes = traw.ToArray();
        int y1 = 1 * (16 * 4 + 1) + 1;
        Assert(tbytes[y1] == 255 && tbytes[y1 + 1] == 255 && tbytes[y1 + 2] == 255 && tbytes[y1 + 3] == 255,
            "TaskbarTexture y=1 must be crisp bright white glass bevel [255,255,255,255]");
    }

    // 3. Preserved WiX UpgradeCode GUIDs for seamless upgrade from 0.3.x
    Assert(File.ReadAllText(Path.Combine(repoDir, "installer/WinMim.wxs")).Contains("{FB77EEDA-1925-4838-8EEF-A3E609BD779E}"),
        "WinMim.wxs UpgradeCode must be preserved");
    Assert(File.ReadAllText(Path.Combine(repoDir, "installer/WinMimBundle.wxs")).Contains("{9E82B41A-6B9F-4C2E-8F7A-3D4A5E61B208}"),
        "WinMimBundle.wxs UpgradeCode must be preserved");

    // 4. Exact director-approved original 04B branding assets: SHA-256 pinned PNGs and raw-byte 6-frame ICO
    string brandDir = Path.Combine(repoDir, "assets/branding");
    static string Sha256Hex(byte[] bytes) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));

    byte[] png1024Bytes = File.ReadAllBytes(Path.Combine(brandDir, "WinMim.png"));
    Assert(png1024Bytes.Length == 612522 && Sha256Hex(png1024Bytes) == "7E5F0489989857E8F44E1633AACEAC082731D84CCC73BBB3B5511102F1157FCF",
        "WinMim.png must match exact approved original 04B WinMim-1024.png");
    byte[] png256Bytes = File.ReadAllBytes(Path.Combine(brandDir, "WinMim-256.png"));
    Assert(png256Bytes.Length == 66006 && Sha256Hex(png256Bytes) == "DFBE34B0070F70C91937504CDDEFE795EA19CC1ED6CF5322ACB31C8F0F1D25F2",
        "WinMim-256.png must match exact approved original 04B WinMim-256.png");

    byte[] ico = File.ReadAllBytes(Path.Combine(brandDir, "WinMim.ico"));
    Assert(ico.Length == 98018 && Sha256Hex(ico) == "17C4DDDE46AFAC8C9505626C387886355300B9E8AF3730BBB805FBD0A4A94F31",
        "WinMim.ico must match exact 6-frame raw-byte 04B icon");
    Assert(ico.Length > 6 && BitConverter.ToUInt16(ico, 2) == 1 && BitConverter.ToUInt16(ico, 4) == 6,
        "WinMim.ico must be a valid 6-frame icon");
    (int Size, int Bytes, string Sha256)[] expectedIcoFrames =
    [
        (16,  778,   "0396C2255A83952DC819DCC975932D9E2E699653E12DBB19A55DEBD436FDBF90"),
        (32,  1954,  "DA6C8DF8A46A1180091A779C3FB1E444BC6B228849A0ADB29353186F4883B555"),
        (48,  3571,  "8B63DF53B7FA98B3BE87C5ADE25908FDB720E630F06AB1755D14F618B946C5D2"),
        (64,  5676,  "8E5095B94BF81CA41145D75437E2F5DE25B9FBE5F9800B89919BD8F08E8900DB"),
        (128, 19931, "F04E0D6C201F009AE9BB60054F77D2FCA1F53DB9A22B719DEEB6B4EA4E480126"),
        (256, 66006, "DFBE34B0070F70C91937504CDDEFE795EA19CC1ED6CF5322ACB31C8F0F1D25F2"),
    ];
    for (int i = 0; i < 6; i++)
    {
        int entry = 6 + 16 * i;
        int w = ico[entry] == 0 ? 256 : ico[entry];
        int h = ico[entry + 1] == 0 ? 256 : ico[entry + 1];
        int frameBytes = BitConverter.ToInt32(ico, entry + 8);
        int frameOffset = BitConverter.ToInt32(ico, entry + 12);
        var exp = expectedIcoFrames[i];
        Assert(w == exp.Size && h == exp.Size, $"ICO frame {i} must be {exp.Size}x{exp.Size}, got {w}x{h}");
        Assert(frameBytes == exp.Bytes && frameOffset >= 6 + 16 * 6 && frameOffset + frameBytes <= ico.Length,
            $"ICO frame {exp.Size} length/offset invalid: {frameBytes} @ {frameOffset}");
        byte[] frameData = ico[frameOffset..(frameOffset + frameBytes)];
        Assert(Sha256Hex(frameData) == exp.Sha256,
            $"ICO frame {exp.Size} bytes must match approved original 04B PNG SHA-256");
    }

    (int W, int H, byte[] IdAt) ReadPngHeaderAndIdat(string path)
    {
        byte[] b = File.ReadAllBytes(path);
        Assert(b.Length > 33 && b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G', $"Invalid PNG: {path}");
        int w = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(16, 4));
        int h = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(20, 4));
        Assert(b[24] == 8 && b[25] == 6, $"Expected 8-bit RGBA PNG: {path}");
        using var idat = new MemoryStream();
        int off = 8;
        while (off + 8 <= b.Length)
        {
            int len = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(off, 4));
            string kind = Encoding.ASCII.GetString(b, off + 4, 4);
            if (kind == "IDAT") idat.Write(b, off + 8, len);
            off += 12 + len;
            if (kind == "IEND") break;
        }
        return (w, h, idat.ToArray());
    }

    var p1024 = ReadPngHeaderAndIdat(Path.Combine(brandDir, "WinMim.png"));
    Assert(p1024.W == 1024 && p1024.H == 1024, "WinMim.png must be 1024x1024");
    var p256 = ReadPngHeaderAndIdat(Path.Combine(brandDir, "WinMim-256.png"));
    Assert(p256.W == 256 && p256.H == 256, "WinMim-256.png must be 256x256");

    // Decode 256x256 RGBA scanlines and assert row 127 & col 127 are strictly transparent (A == 0).
    using var ms = new MemoryStream(p256.IdAt);
    using var zlib = new System.IO.Compression.ZLibStream(ms, System.IO.Compression.CompressionMode.Decompress);
    using var raw = new MemoryStream();
    zlib.CopyTo(raw);
    byte[] scan = raw.ToArray();
    int stride = 256 * 4;
    byte[] pixels = new byte[256 * stride];
    static byte Paeth(byte a, byte b, byte c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return (pa <= pb && pa <= pc) ? a : (pb <= pc ? b : c);
    }
    for (int y = 0; y < 256; y++)
    {
        byte filter = scan[y * (stride + 1)];
        int srcRow = y * (stride + 1) + 1;
        int dstRow = y * stride;
        for (int x = 0; x < stride; x++)
        {
            byte val = scan[srcRow + x];
            byte a = x >= 4 ? pixels[dstRow + x - 4] : (byte)0;
            byte b = y > 0 ? pixels[dstRow - stride + x] : (byte)0;
            byte c = (x >= 4 && y > 0) ? pixels[dstRow - stride + x - 4] : (byte)0;
            pixels[dstRow + x] = filter switch
            {
                0 => val,
                1 => (byte)(val + a),
                2 => (byte)(val + b),
                3 => (byte)(val + ((a + b) >> 1)),
                4 => (byte)(val + Paeth(a, b, c)),
                _ => throw new InvalidDataException($"Unsupported PNG filter {filter}")
            };
        }
    }
    for (int p = 0; p < 256; p++)
    {
        Assert(pixels[p * stride + 127 * 4 + 3] == 0, $"WinMim-256.png column 127 must be transparent at y={p}");
        Assert(pixels[127 * stride + p * 4 + 3] == 0, $"WinMim-256.png row 127 must be transparent at x={p}");
    }
});

Test("R401-01 LanguageBar atomic separation preserves user edits and never blocks SetTaskbar", () =>
{
    void RunScenario(bool initiallyDesired)
    {
        string root = NewState();
        string assets = Path.Combine(root, "assets");
        Directory.CreateDirectory(assets);
        string style = Path.Combine(assets, "style.msstyles"); File.WriteAllBytes(style, [0]);
        string wallpaper = Path.Combine(assets, "Harmony.jpg"); File.WriteAllBytes(wallpaper, [0xFF, 0xD8, 0xFF, 0xD9]);

        var backend = new MemoryBackend();
        backend.Values["Windows.LanguageBar|"] = new ValueState
        {
            Exists = true,
            Kind = "LanguageBar",
            Value = initiallyDesired ? "{\"legacy\":true}" : "{\"legacy\":false}"
        };
        if (initiallyDesired)
        {
            backend.Values[DesktopRegistryPolicy.LangBar + "|ShowStatus"] = new ValueState { Exists = true, Kind = "DWord", Value = "4" };
            backend.Values[DesktopRegistryPolicy.LangBar + "|ExtraIconsOnMinimized"] = new ValueState { Exists = true, Kind = "DWord", Value = "0" };
            backend.Values[DesktopRegistryPolicy.LangBar + "|Label"] = new ValueState { Exists = true, Kind = "DWord", Value = "1" };
        }
        backend.Values["Windows.TaskbarState|"] = new ValueState { Exists = true, Kind = "TaskbarState", Value = "0" };
        backend.Values["Windows.VisualStyle|"] = new ValueState { Exists = true, Kind = "VisualStyle", Value = new VisualStyleState(style).Encode() };
        backend.Values["Windows.Wallpaper|"] = new ValueState { Exists = true, Kind = "Wallpaper", Value = "" };

        var mgr = new TransactionManager(backend, Path.Combine(root, "journal"));
        var plan = DesktopProfile.BuildSeven(root, style, wallpaper, taskbarPreferences: new TaskbarPreferences());
        var first = mgr.Apply(plan, allowProfileUpdate: true);
        Assert(first.Status == "Applied", "Initial Seven apply must succeed");

        // User independently edits Label (1 -> 0), ShowStatus (4 -> 3), ExtraIconsOnMinimized (0 -> 1), and legacy (true -> false).
        backend.Values[DesktopRegistryPolicy.LangBar + "|Label"] = new ValueState { Exists = true, Kind = "DWord", Value = "0" };
        backend.Values[DesktopRegistryPolicy.LangBar + "|ShowStatus"] = new ValueState { Exists = true, Kind = "DWord", Value = "3" };
        backend.Values[DesktopRegistryPolicy.LangBar + "|ExtraIconsOnMinimized"] = new ValueState { Exists = true, Kind = "DWord", Value = "1" };
        backend.Values["Windows.LanguageBar|"] = new ValueState { Exists = true, Kind = "LanguageBar", Value = "{\"legacy\":false}" };

        // Changing Peek must NOT be blocked by unrelated LanguageBar edits.
        var taskbarPlan = DesktopController.BuildTaskbarPlan(new TaskbarPreferences(Peek: false));
        var second = mgr.Apply(taskbarPlan, allowProfileUpdate: true);
        Assert(second.Status == "Applied", "SetTaskbar(Peek=false) must succeed despite user LanguageBar edits");
        Assert(backend.Values[DesktopRegistryPolicy.LangBar + "|Label"].Value == "0", "Peek update must keep Label=0");

        // R402-01: Re-applying full Seven with Peek=false MUST keep user LanguageBar choices immediately (1 -> 0 -> 0 -> 0).
        var reapplyPlan = DesktopProfile.BuildSeven(root, style, wallpaper, taskbarPreferences: new TaskbarPreferences(Peek: false));
        var reapplied = mgr.Apply(reapplyPlan, allowProfileUpdate: true);
        Assert(reapplied.Status == "Applied", "Re-applying Seven must succeed with user LanguageBar edits");
        Assert(backend.Values[DesktopRegistryPolicy.LangBar + "|Label"].Value == "0",
            $"R402-01: Label must stay 0 immediately after re-apply (initiallyDesired={initiallyDesired}), got {backend.Values[DesktopRegistryPolicy.LangBar + "|Label"].Value}");
        Assert(backend.Values[DesktopRegistryPolicy.LangBar + "|ShowStatus"].Value == "3",
            "R402-01: ShowStatus must stay 3 immediately after re-apply");
        Assert(backend.Values[DesktopRegistryPolicy.LangBar + "|ExtraIconsOnMinimized"].Value == "1",
            "R402-01: ExtraIconsOnMinimized must stay 1 immediately after re-apply");
        Assert(backend.Values["Windows.LanguageBar|"].Value == "{\"legacy\":false}",
            "R402-01: Windows.LanguageBar legacy=false must stay false immediately after re-apply");

        // Full Restore must preserve all user-edited LanguageBar fields while restoring untouched Peek.
        foreach (var layer in mgr.History(false).Where(r => r.Status != "RolledBack").ToArray())
        {
            var undone = mgr.Rollback(layer.FilePath, preserveUserChanges: DesktopController.UserPreferenceIdentities, acceptCurrentState: DesktopController.IsSevenRuntimeMutableChange);
            Assert(undone.Status == "RolledBack", $"Expected RolledBack for layer {layer.Id}, got {undone.Status}");
        }

        Assert(backend.Values.GetValueOrDefault(DesktopRegistryPolicy.LangBar + "|Label")?.Value == "0",
            $"R401-01/R402-01: User Label=0 must be preserved on Restore (initiallyDesired={initiallyDesired})");
        Assert(backend.Values.GetValueOrDefault(DesktopRegistryPolicy.LangBar + "|ShowStatus")?.Value == "3",
            "R402-01: User ShowStatus=3 must be preserved on Restore");
        Assert(backend.Values.GetValueOrDefault(DesktopRegistryPolicy.LangBar + "|ExtraIconsOnMinimized")?.Value == "1",
            "R402-01: User ExtraIconsOnMinimized=1 must be preserved on Restore");
        Assert(backend.Values["Windows.LanguageBar|"].Value == "{\"legacy\":false}",
            "R402-01: User Windows.LanguageBar legacy=false must be preserved on Restore");
        Assert(backend.Values.GetValueOrDefault(DesktopRegistryPolicy.Advanced + "|DisablePreviewDesktop")?.Exists != true,
            "Untouched Peek setting must restore to absent");
    }

    RunScenario(initiallyDesired: false);
    RunScenario(initiallyDesired: true);

    // Control scenario without user edits: everything returns to initial state.
    {
        string root = NewState();
        string assets = Path.Combine(root, "assets");
        Directory.CreateDirectory(assets);
        string style = Path.Combine(assets, "style.msstyles"); File.WriteAllBytes(style, [0]);
        string wallpaper = Path.Combine(assets, "Harmony.jpg"); File.WriteAllBytes(wallpaper, [0xFF, 0xD8, 0xFF, 0xD9]);
        var backend = new MemoryBackend();
        backend.Values["Windows.LanguageBar|"] = new ValueState { Exists = true, Kind = "LanguageBar", Value = "{\"legacy\":false}" };
        var mgr = new TransactionManager(backend, Path.Combine(root, "journal"));
        var plan = DesktopProfile.BuildSeven(root, style, wallpaper, taskbarPreferences: new TaskbarPreferences());
        var first = mgr.Apply(plan, allowProfileUpdate: true);
        var undone = mgr.Rollback(first.FilePath, preserveUserChanges: DesktopController.UserPreferenceIdentities, acceptCurrentState: DesktopController.IsSevenRuntimeMutableChange);
        Assert(undone.Status == "RolledBack", "Control rollback must succeed");
        Assert(backend.Values["Windows.LanguageBar|"].Value == "{\"legacy\":false}", "Control rollback restores legacy=false");
        Assert(!backend.Values.ContainsKey(DesktopRegistryPolicy.LangBar + "|Label"), "Control rollback removes added Label");
    }
});

Test("R401-02 LanguageBar fails closed on PowerShell error and bounds hanging child processes", () =>
{
    // Strict JSON decode rejects empty or missing boolean 'legacy'.
    bool rejected = false;
    try { _ = DesktopBackend.LanguageBarState.Decode("{}"); } catch (InvalidDataException) { rejected = true; }
    Assert(rejected, "LanguageBarState.Decode must reject missing 'legacy'");

    string root = NewState();
    var fakeLang = new FakeLanguageBarOperations(legacy: false, legacySwitch: true);
    var backend = new DesktopBackend(root, preserveStyleMetrics: false, fakeLang);
    var langChange = new Change { Kind = ChangeKind.LanguageBar, Target = "Windows.LanguageBar", ValueKind = "LanguageBar", Value = "{\"legacy\":true}" };
    var mgr = new TransactionManager(backend, Path.Combine(root, "journal"));

    // 1. Read failure before Apply must abort before mutating OS state.
    fakeLang.FailRead = true;
    bool applyFailed = false;
    try
    {
        mgr.Apply(new Plan { ProfileId = "lang-test", ProfileName = "LangTest", Changes = [langChange] });
    }
    catch (ApplyException) { applyFailed = true; }
    Assert(applyFailed && fakeLang.WriteCalls == 0, "Apply must fail closed when LanguageBar read fails");

    // 2. Apply with legacy=false, legacySwitch=true switches legacy->true while preserving switch=true.
    fakeLang.FailRead = false;
    var applied = mgr.Apply(new Plan { ProfileId = "lang-test", ProfileName = "LangTest", Changes = [langChange] });
    Assert(applied.Status == "Applied" && fakeLang.Legacy && fakeLang.LegacySwitch,
        "Apply must set legacy=true and preserve IsLegacySwitchingMode=true");

    // 3. Simulate PowerShell unavailable during Restore -> MUST NOT report false RolledBack.
    fakeLang.FailRead = true;
    var incomplete = mgr.Rollback(applied.FilePath);
    Assert(incomplete.Status == "RollbackIncomplete" && incomplete.Entries[0].State == "Conflict",
        $"R401-02: Failed read during Restore must yield RollbackIncomplete/Conflict, got {incomplete.Status}/{incomplete.Entries[0].State}");
    Assert(fakeLang.Legacy, "OS legacy mode must remain unchanged while PowerShell is unavailable");

    // 4. Retry Restore after PowerShell recovers -> completes RolledBack with legacy=false and switch=true preserved.
    fakeLang.FailRead = false;
    var recovered = mgr.Rollback(applied.FilePath);
    Assert(recovered.Status == "RolledBack" && !fakeLang.Legacy && fakeLang.LegacySwitch,
        "Retry Restore must complete cleanly and preserve IsLegacySwitchingMode=true");

    // 5. RunProcessBounded terminates hanging child process strictly within bounded wall-clock time.
    var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"))
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true
    };
    psi.ArgumentList.Add("/c");
    psi.ArgumentList.Add("ping -n 20 127.0.0.1 >nul");
    var sw = System.Diagnostics.Stopwatch.StartNew();
    bool timedOut = false;
    try { _ = DesktopBackend.RunProcessBounded(psi, 500); }
    catch (IOException ex) when (ex.InnerException is TimeoutException) { timedOut = true; }
    sw.Stop();
    Assert(timedOut && sw.ElapsedMilliseconds < 5000,
        $"RunProcessBounded must throw TimeoutException-wrapped IOException promptly, timedOut={timedOut}, elapsed={sw.ElapsedMilliseconds}ms");
});

Test("R401-04 OpenGlass shortcut cleanup preserves pre-existing/foreign shortcuts and backs up new ones", () =>
{
    string root = NewState();
    string ogDir = Path.Combine(root, "OpenGlass");
    string deskUser = Path.Combine(root, "DesktopUser");
    string deskPub = Path.Combine(root, "DesktopPublic");
    string startMenu = Path.Combine(root, "StartMenu");
    string backupDir = Path.Combine(root, "Backup");
    Directory.CreateDirectory(ogDir);
    Directory.CreateDirectory(deskUser);
    Directory.CreateDirectory(deskPub);
    Directory.CreateDirectory(startMenu);

    string ogExe = Path.Combine(ogDir, "OpenGlassGUI.exe");
    File.WriteAllBytes(ogExe, [0x4D, 0x5A]);
    string notepadExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");
    byte[] ogLnkBytes = DesktopShortcuts.Create(ogExe);
    byte[] foreignLnkBytes = DesktopShortcuts.Create(notepadExe);

    Assert(ThemePreparation.TryReadShortcutTarget(Path.Combine(root, "missing.lnk"), out _) == false, "Missing file must fail parse");

    string pubLnk = Path.Combine(deskPub, "Configure OpenGlass.lnk");
    string usrLnk = Path.Combine(deskUser, "Configure OpenGlass.lnk");
    string menuLnk = Path.Combine(startMenu, "Configure OpenGlass.lnk");
    File.WriteAllBytes(menuLnk, ogLnkBytes);

    // Case A: Pre-existing shortcuts (even pointing to OpenGlass) must NOT be removed.
    File.WriteAllBytes(pubLnk, ogLnkBytes);
    File.WriteAllBytes(usrLnk, foreignLnkBytes);
    var snapA = ThemePreparation.CaptureOpenGlassShortcutSnapshot([deskPub, deskUser]);
    var resA = ThemePreparation.CleanupNewOpenGlassDesktopShortcuts(snapA, ogDir, backupDir);
    Assert(resA.RemovedAndBackedUp.Length == 0 && resA.PreservedPreExisting.Length == 2
        && File.Exists(pubLnk) && File.Exists(usrLnk) && File.Exists(menuLnk),
        "Pre-existing desktop shortcuts and Start Menu shortcut must be preserved");

    // Case B: Newly created foreign .lnk and plain text file must NOT be removed.
    File.Delete(pubLnk);
    File.Delete(usrLnk);
    var snapB = ThemePreparation.CaptureOpenGlassShortcutSnapshot([deskPub, deskUser]);
    File.WriteAllBytes(pubLnk, foreignLnkBytes);
    File.WriteAllText(usrLnk, "not a shortcut");
    var resB = ThemePreparation.CleanupNewOpenGlassDesktopShortcuts(snapB, ogDir, backupDir);
    Assert(resB.RemovedAndBackedUp.Length == 0 && resB.PreservedForeign.Length == 2
        && File.Exists(pubLnk) && File.Exists(usrLnk),
        "Newly created foreign/unrecognized files named Configure OpenGlass.lnk must be preserved");

    // Case C: Newly created genuine OpenGlass .lnk IS backed up & removed; Start Menu untouched;
    // R402-02: conflict preserves both foreign file and backup until retry succeeds.
    File.Delete(pubLnk);
    File.Delete(usrLnk);
    var snapC = ThemePreparation.CaptureOpenGlassShortcutSnapshot([deskPub, deskUser]);
    File.WriteAllBytes(pubLnk, ogLnkBytes);
    var resC = ThemePreparation.CleanupNewOpenGlassDesktopShortcuts(snapC, ogDir, backupDir);
    Assert(resC.RemovedAndBackedUp.Length == 1 && !File.Exists(pubLnk) && File.Exists(menuLnk),
        "Newly created genuine OpenGlass shortcut must be removed while keeping Start Menu");
    Assert(Directory.GetFiles(backupDir).Length == 2, "Backup must contain .lnk and metadata .json");

    // Occupy original path with foreign content -> conflict MUST preserve both file and backup!
    File.WriteAllText(pubLnk, "other");
    var conflictRestore = ThemePreparation.RestoreOpenGlassShortcutBackupsDetailed(backupDir);
    Assert(conflictRestore.Restored.Length == 0 && conflictRestore.Conflicts.Length == 1 && conflictRestore.Errors.Length == 0,
        "R402-02: Restore with occupied path must report a conflict");
    Assert(File.ReadAllText(pubLnk) == "other", "R402-02: Existing foreign file must not be overwritten");
    Assert(Directory.GetFiles(backupDir).Length == 2, "R402-02: Backup files must be preserved on conflict");

    // Free path and retry -> restores byte-for-byte and removes backup files!
    File.Move(pubLnk, pubLnk + ".saved");
    var retryRestore = ThemePreparation.RestoreOpenGlassShortcutBackupsDetailed(backupDir);
    Assert(retryRestore.Restored.Length == 1 && retryRestore.Conflicts.Length == 0 && retryRestore.Errors.Length == 0
        && File.Exists(pubLnk) && File.ReadAllBytes(pubLnk).SequenceEqual(ogLnkBytes),
        "R402-02: Retry restore must restore exact original shortcut bytes");
    Assert(Directory.GetFiles(backupDir).Length == 0, "Backup files must be cleaned only after verified restore");

    // Case D: Read-only/locked newly created OpenGlass .lnk reports error cleanly and leaves NO orphan backups.
    string backupDirD = Path.Combine(root, "BackupD");
    File.Delete(pubLnk);
    var snapD = ThemePreparation.CaptureOpenGlassShortcutSnapshot([deskPub]);
    File.WriteAllBytes(pubLnk, ogLnkBytes);
    using (var hold = new FileStream(pubLnk, FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        var resD = ThemePreparation.CleanupNewOpenGlassDesktopShortcuts(snapD, ogDir, backupDirD);
        Assert(resD.AccessDeniedErrors.Length == 1 && File.Exists(pubLnk),
            "Locked shortcut must be recorded in AccessDeniedErrors without throwing");
        Assert(!Directory.Exists(backupDirD) || Directory.GetFiles(backupDirD).Length == 0,
            "Failed shortcut removal must not leave orphan backup files");
    }

    // Case E: Partial Write/Flush failure during Restore must NOT create a partial target file
    // or misclassify as a conflict; temp file is cleaned up, backup stays intact, and retry succeeds.
    string backupDirE = Path.Combine(root, "BackupE");
    File.Delete(pubLnk);
    var snapE = ThemePreparation.CaptureOpenGlassShortcutSnapshot([deskPub]);
    File.WriteAllBytes(pubLnk, ogLnkBytes);
    var resE = ThemePreparation.CleanupNewOpenGlassDesktopShortcuts(snapE, ogDir, backupDirE);
    Assert(resE.RemovedAndBackedUp.Length == 1 && !File.Exists(pubLnk) && Directory.GetFiles(backupDirE).Length == 2,
        "Case E setup must back up and remove newly created OpenGlass shortcut");
    var failedWrite = ThemePreparation.RestoreOpenGlassShortcutBackupsDetailed(backupDirE, (tmp, data) =>
    {
        File.WriteAllBytes(tmp, data[..Math.Min(16, data.Length)]);
        throw new IOException("Simulated disk full during Write/Flush");
    });
    Assert(failedWrite.Restored.Length == 0 && failedWrite.Conflicts.Length == 0 && failedWrite.Errors.Length == 1,
        "Partial Write/Flush failure must be reported as error, NOT conflict");
    Assert(!File.Exists(pubLnk), "Partial Write/Flush failure must never leave a partial target shortcut");
    Assert(Directory.GetFiles(deskPub, "*.winmim.tmp").Length == 0, "Temp file must be deleted after failed Write/Flush");
    Assert(Directory.GetFiles(backupDirE).Length == 2, "Backup files must remain intact after failed Write/Flush");
    var retryAfterWriteFailure = ThemePreparation.RestoreOpenGlassShortcutBackupsDetailed(backupDirE);
    Assert(retryAfterWriteFailure.Restored.Length == 1 && retryAfterWriteFailure.Conflicts.Length == 0 && retryAfterWriteFailure.Errors.Length == 0
        && File.Exists(pubLnk) && File.ReadAllBytes(pubLnk).SequenceEqual(ogLnkBytes),
        "Retry after partial Write/Flush failure must restore exact original bytes");
    Assert(Directory.GetFiles(backupDirE).Length == 0, "Backup files must be cleaned after verified retry");
});

Test("R403-01 SetTaskbar Peek succeeds when LanguageBar read fails while full Apply and Restore stay fail-closed", () =>
{
    string root = NewState();
    string assets = Path.Combine(root, "assets");
    Directory.CreateDirectory(assets);
    string style = Path.Combine(assets, "style.msstyles"); File.WriteAllBytes(style, [0]);
    string wallpaper = Path.Combine(assets, "Harmony.jpg"); File.WriteAllBytes(wallpaper, [0xFF, 0xD8, 0xFF, 0xD9]);

    var backend = new FailLanguageReadBackend();
    var tx = new TransactionManager(backend, Path.Combine(root, "journal"));
    var langChange = new Change { Kind = ChangeKind.LanguageBar, Target = "Windows.LanguageBar", ValueKind = "LanguageBar", Value = "{\"legacy\":true}" };
    var first = tx.Apply(new Plan { ProfileId = "desktop-seven", Exclusive = true, Changes = [langChange] });
    Assert(first.Status == "Applied", "Initial LanguageBar layer apply must succeed");

    // Simulate PowerShell/LanguageBar query outage between Apply and SetTaskbar(Peek=false).
    backend.LanguageUnavailable = true;
    int readsBeforePeek = backend.LanguageReadCalls;
    var peekReceipt = tx.Apply(DesktopController.BuildTaskbarPlan(new TaskbarPreferences(Peek: false)), allowProfileUpdate: true);
    Assert(peekReceipt.Status == "Applied", "R403-01: SetTaskbar(Peek=false) must succeed when LanguageBar query is unavailable");
    Assert(backend.LanguageReadCalls == readsBeforePeek, "R403-01: SetTaskbar must not query Windows.LanguageBar");
    var peekChangeId = new Change { Kind = ChangeKind.Registry, Target = DesktopRegistryPolicy.Advanced, ValueName = "DisablePreviewDesktop" }.Identity;
    Assert(backend.Values[peekChangeId].Value == "1",
        "SetTaskbar(Peek=false) must write DisablePreviewDesktop=1");

    // Full BuildSeven re-apply includes LanguageBar in PreserveUserPreferences + Changes, so it MUST still fail closed.
    var fullPlan = DesktopProfile.BuildSeven(root, style, wallpaper, taskbarPreferences: new TaskbarPreferences(Peek: false));
    bool fullReapplyBlocked = false;
    try { tx.Apply(fullPlan, allowProfileUpdate: true); }
    catch (IOException ex) when (ex.Message.Contains("language query unavailable")) { fullReapplyBlocked = true; }
    Assert(fullReapplyBlocked, "Full BuildSeven re-apply must remain fail-closed when LanguageBar read fails");

    // Restore of the LanguageBar layer MUST still fail closed with RollbackIncomplete / Conflict.
    var peekUndo = tx.Rollback(peekReceipt.FilePath, preserveUserChanges: DesktopController.UserPreferenceIdentities, acceptCurrentState: DesktopController.IsSevenRuntimeMutableChange);
    Assert(peekUndo.Status == "RolledBack", "Peek layer rollback must succeed without reading LanguageBar");
    var langUndoFail = tx.Rollback(first.FilePath, preserveUserChanges: DesktopController.UserPreferenceIdentities, acceptCurrentState: DesktopController.IsSevenRuntimeMutableChange);
    Assert(langUndoFail.Status == "RollbackIncomplete" && langUndoFail.Entries[0].State == "Conflict",
        "LanguageBar rollback must remain fail-closed when LanguageBar read fails");

    // Recovery after outage clears.
    backend.LanguageUnavailable = false;
    var langUndoOk = tx.Rollback(first.FilePath, preserveUserChanges: DesktopController.UserPreferenceIdentities, acceptCurrentState: DesktopController.IsSevenRuntimeMutableChange);
    Assert(langUndoOk.Status == "RolledBack", "LanguageBar rollback retry must succeed once LanguageBar read recovers");
});

Test("R404-01 ShellHost distinguishes missing vs hash mismatch and SevenSetup upgrades active shell layer", () =>
{
    string root = NewState();
    string hostDir = Path.Combine(root, "host");
    Directory.CreateDirectory(hostDir);
    string relDll = "Data/Engine/Mods/64/aeroforge-test-mod_0.8.4.dll";
    string absDll = SafePath.Under(hostDir, relDll);
    Directory.CreateDirectory(Path.GetDirectoryName(absDll)!);
    byte[] validBytes = [0x4D, 0x5A, 0x90, 0x00, 0x01, 0x02];
    byte[] tamperedBytes = [0x4D, 0x5A, 0x90, 0x00, 0xFF, 0xFF];
    var catalog = new Catalog
    {
        Version = "4.0.405",
        RuntimeFiles = [],
        Modules =
        [
            new Module
            {
                Id = "test-mod",
                Name = "Test Mod",
                Status = "built",
                Includes = ["explorer.exe"],
                Binaries = [new ContentFile { Target = relDll, Sha256 = Hashing.Bytes(validBytes) }]
            }
        ]
    };
    JsonFile.Write(Path.Combine(hostDir, "active-profile.json"), new { profile = "seven", modules = new[] { "test-mod" } });
    var shellHost = new ShellHost(hostDir, catalog);

    if (OperatingSystem.IsWindows())
    {
        var info = WindowsBackend.Inspect();
        if (info.KnownBase && !info.IsAdministrator)
        {
            string? missingMsg = null;
            try { shellHost.Start(); }
            catch (FileNotFoundException ex) { missingMsg = ex.Message; }
            Assert(missingMsg is not null && missingMsg.Contains(UiText.Get("ShellHost.EngineFileMissing")),
                $"ShellHost.Start must report missing file distinctly, got: {missingMsg}");

            File.WriteAllBytes(absDll, tamperedBytes);
            string? mismatchMsg = null;
            try { shellHost.Start(); }
            catch (InvalidDataException ex) { mismatchMsg = ex.Message; }
            Assert(mismatchMsg is not null && mismatchMsg.Contains(UiText.Get("ShellHost.EngineFileChanged")),
                $"ShellHost.Start must report checksum mismatch distinctly, got: {mismatchMsg}");
        }
    }

    // Verify IsSevenShellRuntimeMutableFile accepts only managed INI / settings.ini, never DLLs or EXEs.
    Assert(SevenSetup.IsSevenShellRuntimeMutableFile(
        new JournalEntry { Change = new() { Kind = ChangeKind.File, Target = "Data/Engine/Mods/local@winmim-seven-taskbar.ini" } }, new()),
        "R404-01: managed mod INI drift must be accepted on upgrade");
    Assert(SevenSetup.IsSevenShellRuntimeMutableFile(
        new JournalEntry { Change = new() { Kind = ChangeKind.File, Target = "Data/settings.ini" } }, new()),
        "R404-01: Data/settings.ini drift must be accepted on upgrade");
    Assert(!SevenSetup.IsSevenShellRuntimeMutableFile(
        new JournalEntry { Change = new() { Kind = ChangeKind.File, Target = relDll } }, new()),
        "R404-01: tampered engine DLL must NEVER be accepted as runtime-mutable");
    Assert(!SevenSetup.IsSevenShellRuntimeMutableFile(
        new JournalEntry { Change = new() { Kind = ChangeKind.File, Target = "windhawk.exe" } }, new()),
        "R404-01: tampered engine EXE must NEVER be accepted as runtime-mutable");

    // P1-2: Exercise the REAL SevenSetup shell apply/restore/rollback helpers (never passing acceptCurrentState from the test):
    // old apply -> runtime INI drift (mod INI + Data/settings.ini) -> upgrade -> runtime INI drift -> tampered DLL blocks upgrade & rollback -> restore valid DLL -> rollback unwinds both layers.
    if (File.Exists(absDll)) File.Delete(absDll);
    var wb = new WindowsBackend(hostDir);
    var tx = new TransactionManager(wb, Path.Combine(root, "shell-journal"));
    var oldMod = new Change { Kind = ChangeKind.File, Target = "Data/Engine/Mods/64/aeroforge-test-mod_0.7.0.dll", Content = [1, 2, 3] };
    var ini = new Change { Kind = ChangeKind.File, Target = "Data/Engine/Mods/local@test-mod.ini", Content = System.Text.Encoding.UTF8.GetBytes("SettingsChangeTime=1") };
    var settingsIni = new Change { Kind = ChangeKind.File, Target = "Data/settings.ini", Content = System.Text.Encoding.UTF8.GetBytes("[Settings]\nLanguage=en") };
    var layer1 = SevenSetup.ApplyShellPlan(tx, new Plan { ProfileId = "seven", Exclusive = true, Changes = [oldMod, ini, settingsIni] });
    // Simulate Windhawk rewriting SettingsChangeTime and settings.ini at runtime.
    wb.Write(ini, new ValueState { Exists = true, Kind = "File", Bytes = System.Text.Encoding.UTF8.GetBytes("SettingsChangeTime=999") });
    wb.Write(settingsIni, new ValueState { Exists = true, Kind = "File", Bytes = System.Text.Encoding.UTF8.GetBytes("[Settings]\nLanguage=ru") });
    var newMod = new Change { Kind = ChangeKind.File, Target = relDll, Content = validBytes };
    var ini2 = new Change { Kind = ChangeKind.File, Target = "Data/Engine/Mods/local@test-mod.ini", Content = System.Text.Encoding.UTF8.GetBytes("SettingsChangeTime=2") };
    var settingsIni2 = new Change { Kind = ChangeKind.File, Target = "Data/settings.ini", Content = System.Text.Encoding.UTF8.GetBytes("[Settings]\nLanguage=ru") };
    var layer2 = SevenSetup.ApplyShellPlan(tx, new Plan { ProfileId = "seven", Exclusive = true, Changes = [newMod, ini2, settingsIni2] });
    Assert(layer2.Status == "Applied" && layer2.Id != layer1.Id, "P1-2: upgrade layer must apply cleanly despite INI runtime drift");

    // Simulate runtime INI drift again after upgrade.
    wb.Write(ini2, new ValueState { Exists = true, Kind = "File", Bytes = System.Text.Encoding.UTF8.GetBytes("SettingsChangeTime=12345") });
    wb.Write(settingsIni2, new ValueState { Exists = true, Kind = "File", Bytes = System.Text.Encoding.UTF8.GetBytes("[Settings]\nLanguage=ru\nLogging=0") });

    // Tampered DLL must still fail closed on upgrade AND on both rollback paths (RollbackShellReceipt and RollbackOwnedShell).
    wb.Write(newMod, new ValueState { Exists = true, Kind = "File", Bytes = tamperedBytes });
    bool dllUpgradeBlocked = false;
    try
    {
        SevenSetup.ApplyShellPlan(tx, new Plan { ProfileId = "seven", Exclusive = true, Changes = [newMod, ini2, settingsIni2] });
    }
    catch (InvalidOperationException) { dllUpgradeBlocked = true; }
    Assert(dllUpgradeBlocked, "P1-2: tampered engine DLL must still block upgrade");

    var tamperedRollback = SevenSetup.RollbackShellReceipt(tx, layer2.FilePath);
    Assert(tamperedRollback.Status == "RollbackIncomplete",
        $"P1-2: tampered engine DLL must block RollbackShellReceipt, got {tamperedRollback.Status}");
    bool dllOwnedRollbackBlocked = false;
    try { SevenSetup.RollbackOwnedShell(tx); }
    catch (IOException) { dllOwnedRollbackBlocked = true; }
    Assert(dllOwnedRollbackBlocked, "P1-2: tampered engine DLL must block RollbackOwnedShell");

    // Restore valid DLL bytes (keeping drifted INIs!), verify RollbackShellReceipt unwinds Layer 2 cleanly (catch-rollback path).
    wb.Write(newMod, new ValueState { Exists = true, Kind = "File", Bytes = validBytes });
    var catchRollback = SevenSetup.RollbackShellReceipt(tx, layer2.FilePath);
    Assert(catchRollback.Status == "RolledBack",
        $"P1-2: RollbackShellReceipt must succeed with drifted INIs and valid DLL, got {catchRollback.Status}");
    Assert(!File.Exists(absDll), "P1-2: RollbackShellReceipt must remove Layer 2 DLL");

    // Drift Layer 1 INIs again and verify RollbackOwnedShell unwinds Layer 1 cleanly (RestoreAsync path).
    wb.Write(ini, new ValueState { Exists = true, Kind = "File", Bytes = System.Text.Encoding.UTF8.GetBytes("SettingsChangeTime=77777") });
    wb.Write(settingsIni, new ValueState { Exists = true, Kind = "File", Bytes = System.Text.Encoding.UTF8.GetBytes("[Settings]\nLanguage=en\nExtra=1") });
    SevenSetup.RollbackOwnedShell(tx);
    Assert(!File.Exists(SafePath.Under(hostDir, oldMod.Target)) && !File.Exists(absDll),
        "P1-2: RollbackOwnedShell must cleanly remove both old and new mod DLLs despite runtime INI drift");
});

Test("R404-02 NativeLanguageBarOperations reads live OS state without PowerShell and fails closed on Win32 errors", () =>
{
    if (OperatingSystem.IsWindows())
    {
        var liveOps = new DesktopBackend.NativeLanguageBarOperations();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var state = liveOps.Read();
        sw.Stop();
        Assert(sw.ElapsedMilliseconds < 1000,
            $"R404-02: native LanguageBar read must finish well under 1s (no PowerShell), took {sw.ElapsedMilliseconds}ms");
        _ = state.Legacy;
    }

    // Fail-closed read error.
    var failRead = new DesktopBackend.NativeLanguageBarOperations(
        _ => (false, 0, 5),
        (_, _) => (true, 0));
    bool readThrew = false;
    try { _ = failRead.Read(); }
    catch (IOException ex) when (ex.Message.Contains("SPI_GETSYSTEMLANGUAGEBAR")) { readThrew = true; }
    Assert(readThrew, "R404-02: failed SPI_GETSYSTEMLANGUAGEBAR must throw IOException");

    // Write preserves IsLegacySwitchingMode and rejects read-after-write mismatch.
    bool curBar = false;
    bool curSwitch = true;
    uint lastSetAction = 0;
    int lastSetVal = -1;
    var okOps = new DesktopBackend.NativeLanguageBarOperations(
        action => action == 0x1050 ? (true, curBar ? 1 : 0, 0) : (true, curSwitch ? 1 : 0, 0),
        (action, val) => { lastSetAction = action; lastSetVal = val; curBar = val != 0; return (true, 0); });
    okOps.Write(true);
    Assert(lastSetAction == 0x1051 && lastSetVal == 1 && curBar && curSwitch,
        "R404-02: native Write(true) must call SPI_SETSYSTEMLANGUAGEBAR=1 and preserve IsLegacySwitchingMode");

    var mismatchOps = new DesktopBackend.NativeLanguageBarOperations(
        action => action == 0x1050 ? (true, 0, 0) : (true, 0, 0),
        (_, _) => (true, 0));
    bool mismatchThrew = false;
    try { mismatchOps.Write(true); }
    catch (IOException ex) when (ex.Message.Contains("verification failed")) { mismatchThrew = true; }
    Assert(mismatchThrew, "R404-02: read-after-write mismatch must throw IOException");
});

Test("R404-04 repeat Apply and SetTaskbar tolerate Seven runtime-mutable keys, preserve Label=0, and block third-party drift", () =>
{
    string root = NewState();
    string assets = Path.Combine(root, "assets");
    Directory.CreateDirectory(assets);
    string style = Path.Combine(assets, "style.msstyles"); File.WriteAllBytes(style, [0]);
    string wallpaper = Path.Combine(assets, "Harmony.jpg"); File.WriteAllBytes(wallpaper, [0xFF, 0xD8, 0xFF, 0xD9]);

    var backend = new FailLanguageReadBackend();
    var tx = new TransactionManager(backend, Path.Combine(root, "journal"));
    var fullPlan = DesktopProfile.BuildSeven(root, style, wallpaper, taskbarPreferences: new TaskbarPreferences(Locked: true, AutoHide: false, Peek: true));
    var first = tx.Apply(fullPlan);
    Assert(first.Status == "Applied", "Initial Seven apply must succeed");

    // Simulate real Windows 10 runtime mutations + user editing CTF\LangBar\Label=0.
    string showedStyleId = new Change { Kind = ChangeKind.Registry, Target = @"HKCU\Software\OpenShell\StartMenu", ValueName = "ShowedStyle2" }.Identity;
    string currentThemeId = new Change { Kind = ChangeKind.Registry, Target = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes", ValueName = "CurrentTheme" }.Identity;
    string labelId = new Change { Kind = ChangeKind.Registry, Target = DesktopRegistryPolicy.LangBar, ValueName = "Label" }.Identity;
    string peekId = new Change { Kind = ChangeKind.Registry, Target = DesktopRegistryPolicy.Advanced, ValueName = "DisablePreviewDesktop" }.Identity;
    backend.Values[showedStyleId] = new ValueState { Exists = true, Kind = "DWord", Value = "0" };
    backend.Values[currentThemeId] = new ValueState { Exists = true, Kind = "String", Value = @"C:\Windows\Resources\Themes\Custom.theme" };
    backend.Values[labelId] = new ValueState { Exists = true, Kind = "DWord", Value = "0" };

    // Repeat Apply MUST succeed and preserve Label=0.
    var repeat = tx.Apply(fullPlan, allowProfileUpdate: true, acceptCurrentState: DesktopController.IsSevenRuntimeMutableChange);
    Assert(repeat.Status == "Applied", "R404-04: repeat Apply must succeed despite runtime-mutable OS keys");
    Assert(backend.Values[labelId].Value == "0", "R404-04: repeat Apply must preserve user CTF\\LangBar\\Label=0");

    // SetTaskbar (Peek-only) MUST succeed without conflict despite runtime-mutable OS keys.
    var peekOnly = tx.Apply(DesktopController.BuildTaskbarPlan(new TaskbarPreferences(Locked: true, AutoHide: false, Peek: false)),
        allowProfileUpdate: true, acceptCurrentState: DesktopController.IsSevenRuntimeMutableChange);
    Assert(peekOnly.Status == "Applied" && backend.Values[peekId].Value == "1" && backend.Values[labelId].Value == "0",
        "R404-04: Peek-only SetTaskbar must succeed and preserve Label=0");

    // Genuine third-party edit to a non-mutable, non-user-preference owned key MUST still conflict.
    string searchId = new Change { Kind = ChangeKind.Registry, Target = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Search", ValueName = "SearchboxTaskbarMode" }.Identity;
    backend.Values[searchId] = new ValueState { Exists = true, Kind = "DWord", Value = "2" };
    bool conflictThrown = false;
    try
    {
        tx.Apply(DesktopController.BuildTaskbarPlan(new TaskbarPreferences(Peek: true)),
            allowProfileUpdate: true, acceptCurrentState: DesktopController.IsSevenRuntimeMutableChange);
    }
    catch (InvalidOperationException ex) when (ex.Message == UiText.Get("Transactions.TheAppearanceIsActiveOrHasChanged"))
    {
        conflictThrown = true;
    }
    Assert(conflictThrown, "R404-04: non-mutable owned key mutation must still block SetTaskbar");

    // Restore SearchboxTaskbarMode and verify full rollback preserves Label=0.
    backend.Values[searchId] = new ValueState { Exists = true, Kind = "DWord", Value = "0" };
    tx.RollbackOwned(preserveUserChanges: DesktopController.UserPreferenceIdentities, acceptCurrentState: DesktopController.IsSevenRuntimeMutableChange);
    Assert(backend.Values[labelId].Value == "0", "R404-04: Restore must preserve user CTF\\LangBar\\Label=0");
});
Test("P1-3 XP Luna custom RetroBar themes load in real WPF and preserve WAL/Restore/Resume consistency", () =>
{
    string root = NewState();
    string themesDir = Path.Combine(root, "Themes");
    Directory.CreateDirectory(themesDir);
    string userTheme = Path.Combine(themesDir, "MyCustomTheme.xaml");
    File.WriteAllText(userTheme, "<ResourceDictionary/>");

    var plan = RetroBarHost.BuildXpThemesPlan();
    Assert(plan.Changes.Count == 3, "Expected Blue, Olive Green, and Silver custom XP RetroBar themes");
    foreach (var change in plan.Changes)
    {
        string xml = System.Text.Encoding.UTF8.GetString(change.Content!);
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        Assert(doc.Root?.Name.LocalName == "ResourceDictionary", "Theme XAML root must be ResourceDictionary");
        Assert(xml.Contains("pack://siteoforigin:,,,/Themes/Windows XP "), "Must merge built-in RetroBar XP theme via siteoforigin");
        Assert(!xml.Contains("pack://application:,,,/RetroBar;component/"), "Must NOT use broken pack://application:,,,/RetroBar;component/ URI");
        Assert(xml.Contains("FontWeight\" Value=\"Bold\"") && !xml.Contains("x:Key=\"TaskButtonMargin\"")
            && xml.Contains("Margin\" Value=\"0,0,3,-3\"") && xml.Contains("x:Key=\"Clock\""),
            "Custom XP theme must inherit base TaskButtonMargin (0px Blue/Olive, 1px Silver), calibrated 0,0,3,-3 Start margin (x=106), Bold StartLabel, and Clock");
    }

    var tx = new TransactionManager(new WindowsBackend(themesDir), Path.Combine(root, "state"));
    var applied = tx.Apply(plan, allowProfileUpdate: true);
    Assert(applied.Status == "Applied", "Custom XP RetroBar themes must apply cleanly");
    Assert(File.Exists(Path.Combine(themesDir, RetroBarHost.XpBlueThemeName + ".xaml")), "WinMim XP Blue.xaml must exist");

    // Verify REAL WPF loading against RetroBar.exe's bundled Themes/ and Resources/.
    if (OperatingSystem.IsWindows())
    {
        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
        string retroBarExe = Path.Combine(repoRoot, "content", "classic-runtime", "retrobar", "RetroBar.exe");
        Assert(File.Exists(retroBarExe), $"RetroBar.exe must exist at {retroBarExe}");
        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        var createdFiles = new List<string>();
        var createdDirs = new List<string>();
        try
        {
            byte[] bundle = File.ReadAllBytes(retroBarExe);
            byte[] sig = [0x8b, 0x12, 0x02, 0xb9, 0x6a, 0x61, 0x20, 0x38, 0x72, 0x7b, 0x93, 0x02, 0x14, 0xd7, 0xa0, 0x32,
                          0x13, 0xf5, 0xb9, 0xe6, 0xef, 0xae, 0x33, 0x18, 0xee, 0x3b, 0x2d, 0xce, 0x24, 0xb3, 0x6a, 0xae];
            int sigPos = bundle.AsSpan().IndexOf(sig);
            Assert(sigPos >= 8, "RetroBar.exe single-file bundle signature must be found");
            long headerOff = BitConverter.ToInt64(bundle, sigPos - 8);
            using var ms = new MemoryStream(bundle, (int)headerOff, bundle.Length - (int)headerOff, writable: false);
            using var br = new BinaryReader(ms, System.Text.Encoding.UTF8);
            uint major = br.ReadUInt32();
            _ = br.ReadUInt32(); // minor
            int count = br.ReadInt32();
            _ = br.ReadString(); // bundleId
            if (major >= 2) _ = br.ReadBytes(40);
            for (int i = 0; i < count; i++)
            {
                long eOff = br.ReadInt64();
                long eSize = br.ReadInt64();
                _ = br.ReadInt64(); // comp
                _ = br.ReadByte();  // type
                string ePath = br.ReadString();
                if (ePath.StartsWith("Themes/", StringComparison.Ordinal) || ePath.StartsWith("Resources/", StringComparison.Ordinal))
                {
                    string outPath = Path.Combine(baseDir, ePath.Replace('/', Path.DirectorySeparatorChar));
                    string outDir = Path.GetDirectoryName(outPath)!;
                    if (!Directory.Exists(outDir)) { Directory.CreateDirectory(outDir); createdDirs.Add(outDir); }
                    if (!File.Exists(outPath))
                    {
                        File.WriteAllBytes(outPath, bundle.AsSpan((int)eOff, (int)eSize).ToArray());
                        createdFiles.Add(outPath);
                    }
                }
            }

            Exception? wpfError = null;
            var sta = new System.Threading.Thread(() =>
            {
                try
                {
                    var app = System.Windows.Application.Current ?? new System.Windows.Application();
                    var baseDict = new System.Windows.ResourceDictionary
                    {
                        ["Taskbar"] = new System.Windows.Style(typeof(System.Windows.Controls.ContentControl)),
                        ["TaskButton"] = new System.Windows.Style(typeof(System.Windows.Controls.Button)),
                        ["TaskListScrollButton"] = new System.Windows.Style(typeof(System.Windows.Controls.Primitives.RepeatButton)),
                        ["TaskIcon"] = new System.Windows.Style(typeof(System.Windows.Controls.Image)),
                        ["TaskOverlayIcon"] = new System.Windows.Style(typeof(System.Windows.Controls.Image)),
                        ["StartIcon"] = new System.Windows.Style(typeof(System.Windows.Controls.Image)),
                        ["StartLabel"] = new System.Windows.Style(typeof(System.Windows.Controls.TextBlock)),
                        ["Clock"] = new System.Windows.Style(typeof(System.Windows.Controls.TextBlock)),
                        ["NotifyIcon"] = new System.Windows.Style(typeof(System.Windows.Controls.Image)),
                        ["NotifyIconItems"] = new System.Windows.Style(typeof(System.Windows.Controls.ItemsControl)),
                        ["ToolbarItems"] = new System.Windows.Style(typeof(System.Windows.Controls.ItemsControl)),
                        ["ToolbarButton"] = new System.Windows.Style(typeof(System.Windows.Controls.Button)),
                        ["ToolbarThumb"] = new System.Windows.Style(typeof(System.Windows.Controls.Primitives.Thumb)),
                        ["TaskListScrollViewer"] = new System.Windows.Style(typeof(System.Windows.Controls.ScrollViewer)),
                        ["NotifyBalloonCloseButton"] = new System.Windows.Style(typeof(System.Windows.Controls.Button)),
                    };
                    app.Resources.MergedDictionaries.Add(baseDict);
                    try
                    {
                        foreach (string name in new[] { RetroBarHost.XpBlueThemeName, RetroBarHost.XpOliveThemeName, RetroBarHost.XpSilverThemeName })
                        {
                            string xamlPath = Path.Combine(themesDir, name + ".xaml");
                            var rd = new System.Windows.ResourceDictionary { Source = new Uri(xamlPath, UriKind.Absolute) };
                            app.Resources.MergedDictionaries.Add(rd);
                            try
                            {
                                var sb = rd["StartButton"] as System.Windows.Style;
                                var sl = rd["StartLabel"] as System.Windows.Style;
                                var cl = rd["Clock"] as System.Windows.Style;
                                Assert(sb is { BasedOn: not null }, $"WPF: {name} StartButton must inherit BasedOn style");
                                Assert(sl is { BasedOn: not null }, $"WPF: {name} StartLabel must inherit BasedOn style");
                                Assert(cl is { BasedOn: not null }, $"WPF: {name} Clock must inherit BasedOn style");
                                double expectedGap = name == RetroBarHost.XpSilverThemeName ? 1 : 0;
                                Assert(rd["TaskButtonMargin"] is System.Windows.Thickness t && t.Right == expectedGap,
                                    $"WPF: {name} TaskButtonMargin.Right must be {expectedGap}");
                            }
                            finally { app.Resources.MergedDictionaries.Remove(rd); }
                        }
                    }
                    finally { app.Resources.MergedDictionaries.Remove(baseDict); }
                }
                catch (Exception ex) { wpfError = ex; }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();
            sta.Join();
            Assert(wpfError is null, $"Real WPF load of custom XP RetroBar XAML failed: {wpfError}");
        }
        finally
        {
            foreach (string f in createdFiles) { try { File.Delete(f); } catch { } }
            foreach (string d in createdDirs.AsEnumerable().Reverse()) { try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { } }
        }
    }

    tx.RollbackOwned();
    Assert(!File.Exists(Path.Combine(themesDir, RetroBarHost.XpBlueThemeName + ".xaml"))
        && !File.Exists(Path.Combine(themesDir, RetroBarHost.XpOliveThemeName + ".xaml"))
        && !File.Exists(Path.Combine(themesDir, RetroBarHost.XpSilverThemeName + ".xaml")),
        "Restore must remove all WinMim XP custom RetroBar themes");
    Assert(File.Exists(userTheme), "Restore must preserve user-created RetroBar themes");

    // Verify P1-3 Restore & Resume consistency helpers on Classic95Setup:
    var xpTheme = ClassicThemes.Get("windows-xp");
    string? ReadSettingTheme(string settingsFile)
    {
        if (!File.Exists(settingsFile)) return null;
        var obj = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(settingsFile))?.AsObject();
        return obj?["Theme"]?.GetValue<string>();
    }

    // (a) Pre-existing "Windows 2000" -> Apply XP Blue -> switch to WinMim XP Silver -> Restore MUST restore "Windows 2000" and delete XAML files.
    {
        string cRoot = NewState();
        string cThemes = Path.Combine(cRoot, "Themes"); Directory.CreateDirectory(cThemes);
        string settingsPath = Path.Combine(cRoot, "settings.json");
        File.WriteAllText(settingsPath, "{\"Theme\":\"Windows 2000\"}");
        var pBackend = new RetroBarSettingsBackend(settingsPath);
        var pTx = new TransactionManager(pBackend, Path.Combine(cRoot, "panel-state"));
        var tTx = new TransactionManager(new WindowsBackend(cThemes), Path.Combine(cRoot, "theme-state"));
        tTx.Apply(RetroBarHost.BuildXpThemesPlan(), allowProfileUpdate: true);
        pTx.Apply(RetroBarSettingsBackend.Plan(xpTheme, Path.Combine(cRoot, "QL"), RetroBarHost.XpBlueThemeName));
        Assert(Classic95Setup.SyncRetroBarXpThemeAsync(tTx, pBackend, cThemes, RetroBarHost.XpSilverThemeName).GetAwaiter().GetResult(),
            "P1-3(a): switching to WinMim XP Silver must update settings.json");
        Assert(ReadSettingTheme(settingsPath) == RetroBarHost.XpSilverThemeName, "P1-3(a): Silver must be active");
        Classic95Setup.RollbackRetroBarPanelAndThemes(pTx, tTx);
        Assert(ReadSettingTheme(settingsPath) == "Windows 2000",
            $"P1-3(a): Restore must revert WinMim XP Silver back to pre-WinMim 'Windows 2000', got '{ReadSettingTheme(settingsPath)}'");
        Assert(!File.Exists(Path.Combine(cThemes, RetroBarHost.XpSilverThemeName + ".xaml")),
            "P1-3(a): Restore must remove WinMim XP Silver.xaml");
    }

    // (b) No pre-existing settings.json -> Apply XP Blue -> switch to WinMim XP Olive Green -> Restore MUST delete settings.json and XAML files.
    {
        string cRoot = NewState();
        string cThemes = Path.Combine(cRoot, "Themes"); Directory.CreateDirectory(cThemes);
        string settingsPath = Path.Combine(cRoot, "settings.json");
        var pBackend = new RetroBarSettingsBackend(settingsPath);
        var pTx = new TransactionManager(pBackend, Path.Combine(cRoot, "panel-state"));
        var tTx = new TransactionManager(new WindowsBackend(cThemes), Path.Combine(cRoot, "theme-state"));
        tTx.Apply(RetroBarHost.BuildXpThemesPlan(), allowProfileUpdate: true);
        pTx.Apply(RetroBarSettingsBackend.Plan(xpTheme, Path.Combine(cRoot, "QL"), RetroBarHost.XpBlueThemeName));
        Classic95Setup.SyncRetroBarXpThemeAsync(tTx, pBackend, cThemes, RetroBarHost.XpOliveThemeName).GetAwaiter().GetResult();
        Classic95Setup.RollbackRetroBarPanelAndThemes(pTx, tTx);
        Assert(!File.Exists(settingsPath), "P1-3(b): Restore must remove settings.json when absent before WinMim");
        Assert(!File.Exists(Path.Combine(cThemes, RetroBarHost.XpOliveThemeName + ".xaml")),
            "P1-3(b): Restore must remove WinMim XP Olive Green.xaml");
    }

    // (c) User selects genuine third-party theme "MyCustomTheme" -> Restore MUST preserve "MyCustomTheme" while deleting WinMim XAML files.
    {
        string cRoot = NewState();
        string cThemes = Path.Combine(cRoot, "Themes"); Directory.CreateDirectory(cThemes);
        string settingsPath = Path.Combine(cRoot, "settings.json");
        File.WriteAllText(settingsPath, "{\"Theme\":\"Windows 2000\"}");
        var pBackend = new RetroBarSettingsBackend(settingsPath);
        var pTx = new TransactionManager(pBackend, Path.Combine(cRoot, "panel-state"));
        var tTx = new TransactionManager(new WindowsBackend(cThemes), Path.Combine(cRoot, "theme-state"));
        tTx.Apply(RetroBarHost.BuildXpThemesPlan(), allowProfileUpdate: true);
        pTx.Apply(RetroBarSettingsBackend.Plan(xpTheme, Path.Combine(cRoot, "QL"), RetroBarHost.XpBlueThemeName));
        pBackend.Write(new Change { Kind = ChangeKind.File, Target = "Theme" },
            new ValueState { Exists = true, Kind = "File", Bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes("MyCustomTheme") });
        Classic95Setup.RollbackRetroBarPanelAndThemes(pTx, tTx);
        Assert(ReadSettingTheme(settingsPath) == "MyCustomTheme",
            $"P1-3(c): Restore must preserve genuine user theme 'MyCustomTheme', got '{ReadSettingTheme(settingsPath)}'");
        Assert(!File.Exists(Path.Combine(cThemes, RetroBarHost.XpBlueThemeName + ".xaml")),
            "P1-3(c): Restore must remove WinMim XP Blue.xaml even when preserving user theme");
    }

    // (d) Active 404->406 upgrade (--resume-shell): panelTx has built-in "Windows XP Blue", themesDir is EMPTY.
    // SyncRetroBarXpThemeAsync MUST WAL-stage all 3 custom XAML files BEFORE selecting "WinMim XP Blue", and Restore cleans up everything.
    {
        string cRoot = NewState();
        string cThemes = Path.Combine(cRoot, "Themes"); Directory.CreateDirectory(cThemes);
        string settingsPath = Path.Combine(cRoot, "settings.json");
        File.WriteAllText(settingsPath, "{\"Theme\":\"Windows 2000\"}");
        var pBackend = new RetroBarSettingsBackend(settingsPath);
        var pTx = new TransactionManager(pBackend, Path.Combine(cRoot, "panel-state"));
        var tTx = new TransactionManager(new WindowsBackend(cThemes), Path.Combine(cRoot, "theme-state"));
        pTx.Apply(RetroBarSettingsBackend.Plan(xpTheme, Path.Combine(cRoot, "QL"), "Windows XP Blue"));
        Assert(!RetroBarHost.AreCustomXpThemesStaged(cThemes), "P1-3(d): themes must start missing (404 active XP upgrade)");
        Assert(Classic95Setup.SyncRetroBarXpThemeAsync(tTx, pBackend, cThemes, RetroBarHost.XpBlueThemeName).GetAwaiter().GetResult(),
            "P1-3(d): SyncRetroBarXpThemeAsync must upgrade active 404 XP panel to WinMim XP Blue");
        Assert(RetroBarHost.AreCustomXpThemesStaged(cThemes) && ReadSettingTheme(settingsPath) == RetroBarHost.XpBlueThemeName,
            "P1-3(d): all 3 WinMim XP XAML files must be staged BEFORE settings.json selects WinMim XP Blue");
        Classic95Setup.RollbackRetroBarPanelAndThemes(pTx, tTx);
        Assert(!RetroBarHost.AreCustomXpThemesStaged(cThemes)
            && !File.Exists(Path.Combine(cThemes, RetroBarHost.XpBlueThemeName + ".xaml"))
            && ReadSettingTheme(settingsPath) == "Windows 2000",
            "P1-3(d): Restore after 404->406 resume upgrade must remove XAML files and restore Windows 2000");
    }

    // (e) 407 active 405->407 upgrade: stale pack://application:,,, XAML exists on disk -> MUST update via WAL + trigger reload, and refuse non-WinMim XAML.
    {
        string cRoot = NewState();
        string cThemes = Path.Combine(cRoot, "Themes"); Directory.CreateDirectory(cThemes);
        string settingsPath = Path.Combine(cRoot, "settings.json");
        File.WriteAllText(settingsPath, "{\"Theme\":\"Windows 2000\"}");
        var pBackend = new RetroBarSettingsBackend(settingsPath);
        var pTx = new TransactionManager(pBackend, Path.Combine(cRoot, "panel-state"));
        var tTx = new TransactionManager(new WindowsBackend(cThemes), Path.Combine(cRoot, "theme-state"));
        var stalePlan = new Plan { ProfileId = "winmim-xp-retrobar-themes", ProfileName = "stale 405", Exclusive = true };
        foreach (var (customName, baseName) in new[]
        {
            (RetroBarHost.XpBlueThemeName, "Windows XP Blue"),
            (RetroBarHost.XpOliveThemeName, "Windows XP Olive Green"),
            (RetroBarHost.XpSilverThemeName, "Windows XP Silver")
        })
        {
            string staleXaml = $"<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"pack://application:,,,/RetroBar;component/Themes/{baseName}.xaml\" /></ResourceDictionary.MergedDictionaries></ResourceDictionary>";
            stalePlan.Changes.Add(new Change { Kind = ChangeKind.File, Target = customName + ".xaml", Content = System.Text.Encoding.UTF8.GetBytes(staleXaml) });
        }
        tTx.Apply(stalePlan, allowProfileUpdate: true);
        pTx.Apply(RetroBarSettingsBackend.Plan(xpTheme, Path.Combine(cRoot, "QL"), RetroBarHost.XpBlueThemeName));
        Assert(RetroBarHost.AreCustomXpThemesStaged(cThemes) && !RetroBarHost.AreCustomXpThemesCurrent(cThemes),
            "P1-3(e): stale 405 XAML must be staged=true but current=false");
        bool beforeWriteCalled = false;
        Assert(Classic95Setup.SyncRetroBarXpThemeAsync(tTx, pBackend, cThemes, RetroBarHost.XpBlueThemeName,
            beforeWriteAsync: async () => { await Task.Yield(); beforeWriteCalled = true; }).GetAwaiter().GetResult(),
            "P1-3(e): stale 405 XAML must return true so live RetroBar reloads updated pack://siteoforigin XAML");
        Assert(beforeWriteCalled && RetroBarHost.AreCustomXpThemesCurrent(cThemes),
            "P1-3(e): beforeWriteAsync must run asynchronously and all 3 XAML files must match current 407 content");
        Classic95Setup.RollbackRetroBarPanelAndThemes(pTx, tTx);
        Assert(!RetroBarHost.AreCustomXpThemesStaged(cThemes) && ReadSettingTheme(settingsPath) == "Windows 2000",
            "P1-3(e): Restore after 405->407 XAML upgrade must clean up all XAML files and restore Windows 2000");

        // Refuse user-edited XAML even when it STILL contains the base pack://siteoforigin URI.
        string conflictRoot = NewState();
        string conflictThemes = Path.Combine(conflictRoot, "Themes"); Directory.CreateDirectory(conflictThemes);
        string conflictSettings = Path.Combine(conflictRoot, "settings.json");
        File.WriteAllText(conflictSettings, "{\"Theme\":\"Windows 2000\"}");
        var cpBackend = new RetroBarSettingsBackend(conflictSettings);
        var ctTx = new TransactionManager(new WindowsBackend(conflictThemes), Path.Combine(conflictRoot, "theme-state"));
        ctTx.Apply(stalePlan, allowProfileUpdate: true);
        string blueFile = Path.Combine(conflictThemes, RetroBarHost.XpBlueThemeName + ".xaml");
        const string userCustomXaml = "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><ResourceDictionary.MergedDictionaries><ResourceDictionary Source=\"pack://siteoforigin:,,,/Themes/Windows XP Blue.xaml\" /></ResourceDictionary.MergedDictionaries><SolidColorBrush Color=\"Red\"/></ResourceDictionary>";
        File.WriteAllText(blueFile, userCustomXaml);
        Assert(!RetroBarHost.IsExactManagedXpThemeXaml(System.Text.Encoding.UTF8.GetBytes(userCustomXaml)),
            "408: user-edited XAML containing base siteoforigin URI MUST NOT be classified as managed WinMim XP XAML");
        Assert(RetroBarHost.ResolveXpThemeForSettings(RetroBarHost.XpBlueThemeName, conflictThemes) == "Windows XP Blue",
            "408: ResolveXpThemeForSettings must fall back to built-in 'Windows XP Blue' when custom XAML hash does not match current WinMim theme");
        Classic95Setup.SyncRetroBarXpThemeAsync(ctTx, cpBackend, conflictThemes, RetroBarHost.XpBlueThemeName).GetAwaiter().GetResult();
        Assert(File.ReadAllText(blueFile) == userCustomXaml,
            "408: user's conflicting XAML (even with base URI) must stay completely untouched");

        // Verify StopAsync/beforeWriteAsync failure propagates and does NOT write XAML or settings.json while live.
        string failRoot = NewState();
        string failThemes = Path.Combine(failRoot, "Themes"); Directory.CreateDirectory(failThemes);
        string failSettings = Path.Combine(failRoot, "settings.json");
        File.WriteAllText(failSettings, "{\"Theme\":\"Windows 2000\"}");
        var fpBackend = new RetroBarSettingsBackend(failSettings);
        var ftTx = new TransactionManager(new WindowsBackend(failThemes), Path.Combine(failRoot, "theme-state"));
        bool stopFailed = false;
        try
        {
            Classic95Setup.SyncRetroBarXpThemeAsync(ftTx, fpBackend, failThemes, RetroBarHost.XpBlueThemeName,
                beforeWriteAsync: () => Task.FromException(new IOException("RetroBar refused to stop"))).GetAwaiter().GetResult();
        }
        catch (IOException) { stopFailed = true; }
        Assert(stopFailed, "408: beforeWriteAsync failure must propagate instead of being suppressed");
        Assert(!RetroBarHost.AreCustomXpThemesStaged(failThemes) && ReadSettingTheme(failSettings) == "Windows 2000",
            "408: neither XAML nor settings.json may be modified when RetroBar stop fails");
    }
});
Test("REVIEW-405 step ordering runs MachineSeven before desktop.Apply and honors CancellationToken", () =>
{
    string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
    string sevenCs = File.ReadAllText(Path.Combine(repoRoot, "src/AeroForge.Core/SevenSetup.cs"));
    int applyStart = sevenCs.IndexOf("public async Task<SevenSetupResult> ApplyAsync(", StringComparison.Ordinal);
    Assert(applyStart >= 0, "SevenSetup.ApplyAsync must exist");
    string applyBody = sevenCs[applyStart..];
    int machinePos = applyBody.IndexOf("EnsureConfiguredAsync(", StringComparison.Ordinal);
    int shellPos = applyBody.IndexOf("shellReceipt=ApplyShellPlan(", StringComparison.Ordinal);
    int desktopPos = applyBody.IndexOf("desktopReceipt=desktop.Apply(", StringComparison.Ordinal);
    Assert(machinePos > 0 && shellPos > machinePos && desktopPos > shellPos,
        $"MachineSeven must run before ApplyShellPlan and desktop.Apply (machine={machinePos}, shell={shellPos}, desktop={desktopPos})");

    using var cts = new CancellationTokenSource();
    cts.Cancel();
    var machine = new MachineSeven(NewState(), new FailLanguageReadBackend(), skipGuard: true);
    bool cancelled = false;
    try
    {
        machine.EnsureConfiguredAsync(MachineSeven.DefaultProfileId,
            elevatedRunner: _ => throw new InvalidOperationException("Must not spawn elevated runner when cancelled"),
            cancellationToken: cts.Token).GetAwaiter().GetResult();
    }
    catch (OperationCanceledException) { cancelled = true; }
    Assert(cancelled, "MachineSeven.EnsureConfiguredAsync must throw OperationCanceledException when token is pre-cancelled");
});
Test("REVIEW-405 P1 MachineSeven timeout quiescence and state-aware rollback (applied, partial, layered, non-quiescent)", () =>
{
    var fullPlan = MachineSeven.Plan(MachineSeven.DefaultProfileId);
    string Snapshot(FailLanguageReadBackend b) => string.Join("|", fullPlan.Changes
        .Select(c => $"{c.Identity}={b.Read(c).Fingerprint}"));

    // (1) Timeout after child ALREADY committed full Applied receipt (17 entries — exact PID 1148 scenario).
    {
        string state = NewState();
        var backend = new FailLanguageReadBackend();
        foreach (var c in fullPlan.Changes)
            backend.Values[c.Identity] = new ValueState { Exists = true, Kind = "DWord", Value = "0" };
        string before = Snapshot(backend);
        var tx = new TransactionManager(backend, state);
        var machine = new MachineSeven(state, backend, skipGuard: true, processStarter: _ =>
            new FakeElevatedChild(() => tx.Apply(fullPlan, allowProfileUpdate: true), exitOnKill: true))
        {
            ElevatedTimeout = TimeSpan.FromMilliseconds(120),
            QuiescenceTimeout = TimeSpan.FromSeconds(5)
        };
        var prevIds = machine.ReceiptIds(MachineSeven.DefaultProfileId);
        MachineOperationTimeoutException? timeout = null;
        try { machine.EnsureConfiguredAsync(MachineSeven.DefaultProfileId).GetAwaiter().GetResult(); }
        catch (MachineOperationTimeoutException ex) { timeout = ex; }
        Assert(timeout is { Quiescent: true } && timeout.NewReceiptIds.Length == 1,
            $"Scenario 1: expected quiescent timeout with 1 new receipt, got q={timeout?.Quiescent} n={timeout?.NewReceiptIds.Length}");

        var recoveryErrors = new List<Exception>();
        SevenSetup.RollbackFailedApplyMachineStateAsync(machine, MachineSeven.DefaultProfileId, prevIds, timeout!, recoveryErrors).GetAwaiter().GetResult();
        Assert(recoveryErrors.Count == 0, $"Scenario 1: unexpected recovery errors: {string.Join("; ", recoveryErrors.Select(e => e.Message))}");
        Assert(!machine.HasRecoveryWorkFor(MachineSeven.DefaultProfileId), "Scenario 1: new Applied machine-seven receipt must be rolled back");
        Assert(Snapshot(backend) == before, "Scenario 1: all 17 HKLM values must match pre-apply snapshot after rollback");
    }

    // (2) Timeout during PARTIAL apply (Status=Applying, 3 Applied + 1 Pending mutated).
    {
        string state = NewState();
        var backend = new FailLanguageReadBackend();
        foreach (var c in fullPlan.Changes)
            backend.Values[c.Identity] = new ValueState { Exists = true, Kind = "DWord", Value = "0" };
        string before = Snapshot(backend);
        var machine = new MachineSeven(state, backend, skipGuard: true, processStarter: _ =>
            new FakeElevatedChild(() =>
            {
                var partial = new Receipt
                {
                    ProfileId = MachineSeven.DefaultProfileId,
                    ProfileName = fullPlan.ProfileName,
                    Status = "Applying"
                };
                partial.FilePath = Path.Combine(state, partial.Id + ".json");
                for (int i = 0; i < 4; i++)
                {
                    var c = fullPlan.Changes[i];
                    var orig = backend.Read(c);
                    var desired = ValueState.Desired(c);
                    backend.Write(c, desired);
                    partial.Entries.Add(new JournalEntry
                    {
                        Change = new Change { Kind = c.Kind, Target = c.Target, ValueName = c.ValueName, ValueKind = c.ValueKind, Description = c.Description },
                        Before = orig,
                        ExpectedAfter = desired.Fingerprint,
                        State = i < 3 ? "Applied" : "Pending"
                    });
                }
                Directory.CreateDirectory(state);
                JsonFile.Write(partial.FilePath, partial);
            }, exitOnKill: true))
        {
            ElevatedTimeout = TimeSpan.FromMilliseconds(120),
            QuiescenceTimeout = TimeSpan.FromSeconds(5)
        };
        var prevIds = machine.ReceiptIds(MachineSeven.DefaultProfileId);
        MachineOperationTimeoutException? timeout = null;
        try { machine.EnsureConfiguredAsync(MachineSeven.DefaultProfileId).GetAwaiter().GetResult(); }
        catch (MachineOperationTimeoutException ex) { timeout = ex; }
        Assert(timeout is { Quiescent: true } && timeout.NewReceiptIds.Length == 1,
            "Scenario 2: expected quiescent timeout with 1 partial Applying receipt");

        var recoveryErrors = new List<Exception>();
        SevenSetup.RollbackFailedApplyMachineStateAsync(machine, MachineSeven.DefaultProfileId, prevIds, timeout!, recoveryErrors).GetAwaiter().GetResult();
        Assert(recoveryErrors.Count == 0, $"Scenario 2: unexpected recovery errors: {string.Join("; ", recoveryErrors.Select(e => e.Message))}");
        Assert(!machine.HasRecoveryWorkFor(MachineSeven.DefaultProfileId), "Scenario 2: partial Applying receipt must be rolled back");
        Assert(Snapshot(backend) == before, "Scenario 2: all 4 mutated values must be restored cleanly");
    }

    // (3) Timeout when a PRE-EXISTING older machine-seven layer is active: rollback ONLY new Layer 2, preserve Layer 1.
    {
        string state = NewState();
        var backend = new FailLanguageReadBackend();
        foreach (var c in fullPlan.Changes)
            backend.Values[c.Identity] = new ValueState { Exists = true, Kind = "DWord", Value = "0" };
        var tx = new TransactionManager(backend, state);
        var layer1 = tx.Apply(fullPlan);
        string afterLayer1 = Snapshot(backend);

        // Simulate drift in a Layer 1-managed value that triggers Layer 2 creation via EnsureConfiguredAsync.
        var glassOpacity = fullPlan.Changes.First(c => c.ValueName == "GlassOpacity");
        backend.Values[glassOpacity.Identity] = new ValueState { Exists = true, Kind = "DWord", Value = "77" };
        var machine = new MachineSeven(state, backend, skipGuard: true, processStarter: _ =>
            new FakeElevatedChild(() =>
            {
                var layer2 = new Receipt
                {
                    ProfileId = MachineSeven.DefaultProfileId,
                    ProfileName = fullPlan.ProfileName,
                    Status = "Applied",
                    Created = DateTimeOffset.UtcNow.AddSeconds(1)
                };
                layer2.FilePath = Path.Combine(state, layer2.Id + ".json");
                var beforeOp = backend.Read(glassOpacity);
                var desiredOp = ValueState.Desired(glassOpacity);
                backend.Write(glassOpacity, desiredOp);
                layer2.Entries.Add(new JournalEntry
                {
                    Change = new Change { Kind = glassOpacity.Kind, Target = glassOpacity.Target, ValueName = glassOpacity.ValueName, ValueKind = glassOpacity.ValueKind, Description = glassOpacity.Description },
                    Before = beforeOp,
                    ExpectedAfter = desiredOp.Fingerprint,
                    State = "Applied"
                });
                JsonFile.Write(layer2.FilePath, layer2);
            }, exitOnKill: true))
        {
            ElevatedTimeout = TimeSpan.FromMilliseconds(120),
            QuiescenceTimeout = TimeSpan.FromSeconds(5)
        };
        var prevIds = machine.ReceiptIds(MachineSeven.DefaultProfileId);
        Assert(prevIds.Contains(layer1.Id), "Scenario 3: previous IDs must include pre-existing Layer 1");
        MachineOperationTimeoutException? timeout = null;
        try { machine.EnsureConfiguredAsync(MachineSeven.DefaultProfileId).GetAwaiter().GetResult(); }
        catch (MachineOperationTimeoutException ex) { timeout = ex; }
        Assert(timeout is { Quiescent: true } && timeout.NewReceiptIds.Length == 1 && timeout.NewReceiptIds[0] != layer1.Id,
            "Scenario 3: timeout must identify only newly created Layer 2");

        var recoveryErrors = new List<Exception>();
        SevenSetup.RollbackFailedApplyMachineStateAsync(machine, MachineSeven.DefaultProfileId, prevIds, timeout!, recoveryErrors).GetAwaiter().GetResult();
        Assert(recoveryErrors.Count == 0, $"Scenario 3: unexpected recovery errors: {string.Join("; ", recoveryErrors.Select(e => e.Message))}");
        var history = tx.History(false);
        Assert(history.Single(r => r.Id == timeout!.NewReceiptIds[0]).Status == "RolledBack",
            "Scenario 3: new Layer 2 must be RolledBack");
        Assert(history.Single(r => r.Id == layer1.Id).Status == "Applied",
            "Scenario 3: pre-existing Layer 1 MUST remain Applied");
        Assert(backend.Read(glassOpacity).Value == "77",
            "Scenario 3: Layer 2 rollback must restore only Layer 2's pre-state without unwinding Layer 1");
        _ = afterLayer1;
    }

    // (4) Timeout when helper refuses to exit (NOT quiescent): fail closed and refuse to touch journal.
    {
        string state = NewState();
        var backend = new FailLanguageReadBackend();
        foreach (var c in fullPlan.Changes)
            backend.Values[c.Identity] = new ValueState { Exists = true, Kind = "DWord", Value = "0" };
        var tx = new TransactionManager(backend, state);
        var machine = new MachineSeven(state, backend, skipGuard: true, processStarter: _ =>
            new FakeElevatedChild(() => tx.Apply(fullPlan, allowProfileUpdate: true), exitOnKill: false))
        {
            ElevatedTimeout = TimeSpan.FromMilliseconds(100),
            QuiescenceTimeout = TimeSpan.FromMilliseconds(180)
        };
        var prevIds = machine.ReceiptIds(MachineSeven.DefaultProfileId);
        MachineOperationTimeoutException? timeout = null;
        try { machine.EnsureConfiguredAsync(MachineSeven.DefaultProfileId).GetAwaiter().GetResult(); }
        catch (MachineOperationTimeoutException ex) { timeout = ex; }
        Assert(timeout is { Quiescent: false } && timeout.NewReceiptIds.Length == 1,
            $"Scenario 4: expected non-quiescent timeout, got q={timeout?.Quiescent}");

        var recoveryErrors = new List<Exception>();
        SevenSetup.RollbackFailedApplyMachineStateAsync(machine, MachineSeven.DefaultProfileId, prevIds, timeout!, recoveryErrors).GetAwaiter().GetResult();
        Assert(recoveryErrors.Count == 1 && recoveryErrors[0].Message.Contains("still running"),
            "Scenario 4: non-quiescent helper must block rollback fail-closed");
        Assert(tx.History(false).Single(r => r.Id == timeout!.NewReceiptIds[0]).Status == "Applied",
            "Scenario 4: journal must remain untouched while helper is still running");
    }
});
Test("410 OpenShellSkinAdapter adapts XP Luna and Win7 Aero skin text and real resource-only PE cleanly", () =>
{
    string xpSample = string.Join("\n", [
        "Main_opacity=alpha",
        "Main_font=\"Segoe UI\",normal,-10",
        "Submenu_font=\"Segoe UI\",normal,-10",
        "Submenu_padding=7,2,2,2",
        "Main_text_padding=2,4,34,4,100%",
        "Main2_icon_padding=6,7,6,7,100%",
        "Main2_text_padding=2,7,14,7,100%",
        "Main_padding=4,67,2,43",
        "Main2_padding=3,67,4,43",
        "User_frame_position=10,8",
        "User_name_position=68,15,-12,55",
        "User_font=\"Franklin Gothic Medium\",normal,22",
        "User_glow_size=2"
    ]);
    string xpAdapted = OpenShellSkinAdapter.TransformXpSkinText(xpSample);
    Assert(xpAdapted.Contains("Main_opacity=region", StringComparison.Ordinal)
        && xpAdapted.Contains("Main_font=\"Tahoma\",normal,-8", StringComparison.Ordinal)
        && xpAdapted.Contains("Submenu_font=\"Tahoma\",normal,-8", StringComparison.Ordinal)
        && xpAdapted.Contains("Submenu_padding=6,2,2,2", StringComparison.Ordinal)
        && xpAdapted.Contains("Main_text_padding=2,4,19,4,100%", StringComparison.Ordinal)
        && xpAdapted.Contains("Main_icon_padding=4,4,4,4,100%", StringComparison.Ordinal)
        && xpAdapted.Contains("Main2_icon_padding=10,7,5,7,100%", StringComparison.Ordinal)
        && xpAdapted.Contains("Main2_text_padding=2,3,13,3,100%", StringComparison.Ordinal)
        && xpAdapted.Contains("Submenu_text_padding=3,2,6,2,100%", StringComparison.Ordinal)
        && xpAdapted.Contains("Submenu_icon_padding=6,3,5,4,100%", StringComparison.Ordinal)
        && xpAdapted.Contains("Main_padding=4,69,2,41", StringComparison.Ordinal)
        && xpAdapted.Contains("Main2_padding=3,71,4,61", StringComparison.Ordinal)
        && xpAdapted.Contains("User_frame_position=7,7", StringComparison.Ordinal)
        && xpAdapted.Contains("User_name_position=65,17,-12,55", StringComparison.Ordinal)
        && xpAdapted.Contains("User_font=\"Franklin Gothic Medium\",normal,18", StringComparison.Ordinal)
        && xpAdapted.Contains("User_glow_size=3", StringComparison.Ordinal),
        "415 XP skin text transformation must preserve 30px right step, header alignment, 23px submenu rows, and restore exact [0,260,385,738) bbox");

    string blueXaml = RetroBarHost.RenderXpThemeXaml("Windows XP Blue");
    string oliveXaml = RetroBarHost.RenderXpThemeXaml("Windows XP Olive Green");
    string silverXaml = RetroBarHost.RenderXpThemeXaml("Windows XP Silver");
    Assert(blueXaml.Contains("Value=\"0,0,3,-3\"", StringComparison.Ordinal)
        && blueXaml.Contains("<DrawingBrush x:Key=\"TaskbarBackground\"", StringComparison.Ordinal)
        && blueXaml.Contains("<DrawingBrush x:Key=\"TaskbarBackgroundTall\"", StringComparison.Ordinal)
        && blueXaml.Contains("#3888E9", StringComparison.Ordinal)
        && blueXaml.Contains("#4993E6", StringComparison.Ordinal)
        && blueXaml.Contains("#1941A5", StringComparison.Ordinal)
        && blueXaml.Contains("#316CE4", StringComparison.Ordinal)
        && blueXaml.Contains("#1E64D3", StringComparison.Ordinal)
        && blueXaml.Contains("#1F55B8", StringComparison.Ordinal),
        "XP Blue RetroBar XAML must set Start margin 0,0,3,-3 and exact 29-row DrawingBrush Luna Blue taskbar/tile overrides");
    Assert(!oliveXaml.Contains("#3888E9", StringComparison.Ordinal) && !silverXaml.Contains("#3888E9", StringComparison.Ordinal),
        "Olive Green and Silver RetroBar XAMLs must not inherit Blue TaskbarBackground overrides");

    // Verify 407 XAML legacy hashes are recognized for active 407->408 upgrades (with entry: null, real rendered bytes!).
    static string Render407NonBlue(string baseThemeName, string nl) => ($$"""
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <ResourceDictionary.MergedDictionaries>
        <ResourceDictionary Source="pack://siteoforigin:,,,/Themes/{{baseThemeName}}.xaml" />
    </ResourceDictionary.MergedDictionaries>

    <!-- Authentic Windows XP SP3 Luna taskbar refinements: inherit base inter-button gap (0px Blue/Olive, 1px Silver), crisp Bold Italic Start label, exact Start->Task1 gap (x=106), centered clock. -->

    <DropShadowEffect x:Key="StartLabelShadow"
                      Color="#454c10"
                      Direction="315"
                      ShadowDepth="1"
                      BlurRadius="2"
                      Opacity="0.95" />

    <Style TargetType="ToggleButton"
           x:Key="StartButton"
           BasedOn="{StaticResource StartButton}">
        <Setter Property="Height" Value="32" />
        <Setter Property="Margin" Value="0,0,3,-3" />
    </Style>

    <Style TargetType="TextBlock"
           x:Key="StartLabel"
           BasedOn="{StaticResource StartLabel}">
        <Setter Property="FontWeight" Value="Bold" />
        <Setter Property="Margin" Value="0,0,22,1" />
        <Setter Property="Effect" Value="{DynamicResource StartLabelShadow}" />
    </Style>

    <Style TargetType="TextBlock"
           x:Key="Clock"
           BasedOn="{StaticResource Clock}">
        <Setter Property="Margin" Value="8,0,10,1" />
    </Style>
</ResourceDictionary>
""").Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", nl, StringComparison.Ordinal);

    foreach (string nl in new[] { "\n", "\r\n" })
    {
        Assert(RetroBarHost.IsExactManagedXpThemeXaml(System.Text.Encoding.UTF8.GetBytes(Render407NonBlue("Windows XP Olive Green", nl))),
            $"407 Olive Green XAML ({(nl == "\n" ? "LF" : "CRLF")}) must match LegacyManagedXpThemeHashes");
        Assert(RetroBarHost.IsExactManagedXpThemeXaml(System.Text.Encoding.UTF8.GetBytes(Render407NonBlue("Windows XP Silver", nl))),
            $"407 Silver XAML ({(nl == "\n" ? "LF" : "CRLF")}) must match LegacyManagedXpThemeHashes");
    }
    string blue407Hash = "18390c344e57ae8b694a95fce49b9ebdb4974b4f475a5824911eda3247e8d6bd";
    string blue407Check = blueXaml;
    Assert(blue407Check.Contains("Viewbox=\"0,0,1,29\"", StringComparison.Ordinal)
        && !RetroBarHost.IsExactManagedXpThemeXaml(System.Text.Encoding.UTF8.GetBytes(blue407Check.Replace("#3888E9", "#FF0000", StringComparison.Ordinal))),
        $"408 Blue XAML must reject user-tampered color edits (407 legacy hash {blue407Hash})");

    // Real WPF XamlReader.Load + RenderTargetBitmap pixel test for TaskbarBackground DrawingBrush (29/29 exact rows, max diff == 0).
    string[] expectedRows = [
        "#3888E9", "#4993E6", "#307BE5", "#286ADD", "#245DD7", "#2359D6", "#2257D5", "#2257D5", "#2257D6", "#2157D7",
        "#2259D7", "#225AD9", "#235BD9", "#235CDB", "#245DDB", "#245EDC", "#245DDB", "#245EDC", "#255FDC", "#2660DD",
        "#2661DD", "#2662DF", "#2662DF", "#2663E0", "#2663E0", "#2561DE", "#235BD9", "#1E50C4", "#1941A5"
    ];
    int brushStart = blueXaml.IndexOf("<DrawingBrush x:Key=\"TaskbarBackground\"", StringComparison.Ordinal);
    int brushEnd = blueXaml.IndexOf("</DrawingBrush>", brushStart, StringComparison.Ordinal) + "</DrawingBrush>".Length;
    string brushXml = blueXaml[brushStart..brushEnd]
        .Replace(" x:Key=\"TaskbarBackground\"", "", StringComparison.Ordinal)
        .Replace("<DrawingBrush ", "<DrawingBrush xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" ", StringComparison.Ordinal);
    Exception? wpfErr = null;
    int maxDiff = -1;
    string worstRow = "";
    var sta = new System.Threading.Thread(() =>
    {
        try
        {
            var brush = (System.Windows.Media.Brush)System.Windows.Markup.XamlReader.Parse(brushXml);
            var visual = new System.Windows.Media.DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(brush, null, new System.Windows.Rect(0, 0, 16, 29));
            }
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(16, 29, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(visual);
            byte[] pixels = new byte[16 * 29 * 4];
            rtb.CopyPixels(pixels, 16 * 4, 0);
            int localMax = 0;
            for (int y = 0; y < 29; y++)
            {
                int idx = (y * 16 + 8) * 4;
                int b = pixels[idx], g = pixels[idx + 1], r = pixels[idx + 2];
                var exp = expectedRows[y];
                int er = Convert.ToInt32(exp.Substring(1, 2), 16);
                int eg = Convert.ToInt32(exp.Substring(3, 2), 16);
                int eb = Convert.ToInt32(exp.Substring(5, 2), 16);
                int d = Math.Max(Math.Abs(r - er), Math.Max(Math.Abs(g - eg), Math.Abs(b - eb)));
                if (d > localMax)
                {
                    localMax = d;
                    worstRow = $"y={y} got=#{r:X2}{g:X2}{b:X2} exp={exp}";
                }
            }
            maxDiff = localMax;
        }
        catch (Exception ex) { wpfErr = ex; }
    });
    sta.SetApartmentState(System.Threading.ApartmentState.STA);
    sta.Start();
    sta.Join();
    Assert(wpfErr is null, $"WPF DrawingBrush render failed: {wpfErr}");
    Assert(maxDiff == 0, $"WPF TaskbarBackground DrawingBrush must match all 29 XP Luna Blue rows exactly (maxDiff={maxDiff}, {worstRow})");

    string win7Sample = string.Join("\n", [
        "Main_padding=10,10,3,8",
        "Main2_padding=1,24,4,8",
        "Main2_text_padding=1,7,8,7,100%",
        "Shutdown_padding=0,9,0,4,100%",
        "Search_padding=6,16,10,6,100%,100%,0%,100%",
        "Search_background_padding=1,-3,1,1",
        "Programs_text_padding=0,2,0,2,100%",
        "Programs_indent=-5",
        "Programs_icon_padding=2,2,2,2,100%",
        "Programs_button_text_padding=1,5,8,5,100%",
        "Main_search_padding=10,10,10,8",
        "Main_search_indent=16",
        "List_separator_text_color=#003399,#003399",
        "List_separator_text_padding=3,0,0,0,100%",
        "Main2_text_padding=1,3,8,4,100%"
    ]);
    string win7Adapted = OpenShellSkinAdapter.TransformWin7AeroSkinText(win7Sample);
    Assert(win7Adapted.Contains("Main_padding=10,6,1,8", StringComparison.Ordinal)
        && win7Adapted.Contains("Main2_padding=1,20,4,8", StringComparison.Ordinal)
        && win7Adapted.Contains("Main2_text_padding=1,9,8,10,100%", StringComparison.Ordinal)
        && win7Adapted.Contains("Shutdown_padding=0,9,0,9,100%", StringComparison.Ordinal)
        && win7Adapted.Contains("Search_padding=12,16,26,13,100%,100%,100%,100%", StringComparison.Ordinal)
        && win7Adapted.Contains("Search_background_padding=1,-1,0,1", StringComparison.Ordinal)
        && win7Adapted.Contains("Programs_text_padding=0,2,0,2,100%", StringComparison.Ordinal)
        && win7Adapted.Contains("Programs_indent=-2", StringComparison.Ordinal)
        && win7Adapted.Contains("Programs_icon_padding=0,1,2,1,100%", StringComparison.Ordinal)
        && win7Adapted.Contains("Programs_button_text_padding=1,1,8,1,100%", StringComparison.Ordinal)
        && win7Adapted.Contains("Main_search_padding=10,25,21,8", StringComparison.Ordinal)
        && win7Adapted.Contains("Main_search_indent=15", StringComparison.Ordinal)
        && win7Adapted.Contains("List_separator_text_padding=-9,1,0,1,100%", StringComparison.Ordinal)
        && win7Adapted.Contains("List_separator_arrow_color=#FFFFFF,#FFFFFF", StringComparison.Ordinal)
        && win7Adapted.Contains("List_separator_split_arrow_color=#FFFFFF,#FFFFFF", StringComparison.Ordinal)
        && win7Adapted.Contains("Main2_text_padding=1,3,8,4,100%", StringComparison.Ordinal),
        "415 Win7 Aero skin text transformation must prevent white spill past x=309, shrink search box, and keep REVIEW-414 PASS metrics");

    // Verify ScaleWin7GlassBitmapAlpha applies neutral slate tinting + bottom lightening (rawHeight=8 bottom-up: y=4 is upper half, y=1 is bottom).
    byte[] dib = new byte[40 + 8 * 8 * 4];
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(0, 4), 40);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4, 4), 8);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8, 4), 8);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(12, 2), 1);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(14, 2), 32);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(16, 4), 0);
    void SetBgra(byte[] buf, int x, int y, byte b, byte g, byte r, byte a)
    {
        int i = 40 + (y * 8 + x) * 4;
        buf[i] = b; buf[i + 1] = g; buf[i + 2] = r; buf[i + 3] = a;
    }
    byte GetAlpha(byte[] buf, int x, int y) => buf[40 + (y * 8 + x) * 4 + 3];
    SetBgra(dib, 0, 4, 200, 180, 160, 192); // outer 2px rim
    SetBgra(dib, 4, 4, 200, 180, 160, 192); // interior glass upper half (tFromTop=3/7)
    SetBgra(dib, 4, 2, 200, 180, 160, 192); // interior glass lower area (tFromTop=5/7 -> no boost)
    SetBgra(dib, 5, 4, 255, 255, 255, 255); // opaque white pane
    // Use taller 12x12 bottom-up DIB to verify bottom lightening at y=2 (tFromTop=9/11=0.818 > 0.75) vs y=6 (tFromTop=5/11).
    byte[] dibTall = new byte[40 + 12 * 12 * 4];
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(dibTall.AsSpan(0, 4), 40);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(dibTall.AsSpan(4, 4), 12);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(dibTall.AsSpan(8, 4), 12);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(dibTall.AsSpan(12, 2), 1);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(dibTall.AsSpan(14, 2), 32);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(dibTall.AsSpan(16, 4), 0);
    int pTop = 40 + (6 * 12 + 5) * 4;
    int pBot = 40 + (2 * 12 + 5) * 4;
    dibTall[pTop] = 200; dibTall[pTop + 1] = 180; dibTall[pTop + 2] = 160; dibTall[pTop + 3] = 192;
    dibTall[pBot] = 200; dibTall[pBot + 1] = 180; dibTall[pBot + 2] = 160; dibTall[pBot + 3] = 192;
    byte[] scaledTall = OpenShellSkinAdapter.ScaleWin7GlassBitmapAlpha(dibTall);
    Assert(scaledTall[pBot] > scaledTall[pTop] && scaledTall[pBot + 1] > scaledTall[pTop + 1] && scaledTall[pBot + 2] > scaledTall[pTop + 2],
        "416 ScaleWin7GlassBitmapAlpha must lighten bottom glass toward Shutdown (tFromTop > 0.75)");
    byte[] scaledDib = OpenShellSkinAdapter.ScaleWin7GlassBitmapAlpha(dib);
    int intIdx = 40 + (4 * 8 + 4) * 4;
    Assert(GetAlpha(scaledDib, 0, 4) == 192 && GetAlpha(scaledDib, 4, 4) == 103 && GetAlpha(scaledDib, 5, 4) == 255
        && scaledDib[intIdx] == 64 && scaledDib[intIdx + 1] == 65 && scaledDib[intIdx + 2] == 83,
        $"416 ScaleWin7GlassBitmapAlpha must apply neutral slate tint only to interior translucent pixels (got BGRA={scaledDib[intIdx]}/{scaledDib[intIdx + 1]}/{scaledDib[intIdx + 2]}/{GetAlpha(scaledDib, 4, 4)}, border={GetAlpha(scaledDib, 0, 4)}, white={GetAlpha(scaledDib, 5, 4)})");

    string? xpPackZip = Environment.GetEnvironmentVariable("WINMIM_XP_REFERENCE_PACK");
    if (!string.IsNullOrWhiteSpace(xpPackZip) && File.Exists(xpPackZip))
    {
        using var zip = System.IO.Compression.ZipFile.OpenRead(xpPackZip);
        var entry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".skin", StringComparison.OrdinalIgnoreCase));
        Assert(entry is not null, "XP reference pack must contain a .skin resource PE");
        using var ms = new MemoryStream();
        using (var s = entry!.Open()) s.CopyTo(ms);
        byte[] adapted = OpenShellSkinAdapter.AdaptXpSkinBytes(ms.ToArray());
        XpThemePack.ValidateResourcePe(adapted);
        string adaptedText = System.Text.Encoding.UTF8.GetString(adapted);
        Assert(adaptedText.Contains("Main_text_padding=2,4,19,4,100%", StringComparison.Ordinal)
            && adaptedText.Contains("Main_icon_padding=4,4,4,4,100%", StringComparison.Ordinal)
            && adaptedText.Contains("Main2_icon_padding=10,7,5,7,100%", StringComparison.Ordinal)
            && adaptedText.Contains("Main2_text_padding=2,3,13,3,100%", StringComparison.Ordinal)
            && adaptedText.Contains("Submenu_padding=6,2,2,2", StringComparison.Ordinal)
            && adaptedText.Contains("Submenu_text_padding=3,2,6,2,100%", StringComparison.Ordinal)
            && adaptedText.Contains("Submenu_icon_padding=6,3,5,4,100%", StringComparison.Ordinal)
            && adaptedText.Contains("User_frame_position=7,7", StringComparison.Ordinal)
            && adaptedText.Contains("User_name_position=65,17,-12,55", StringComparison.Ordinal)
            && adaptedText.Contains("User_font=\"Franklin Gothic Medium\",normal,18", StringComparison.Ordinal)
            && adaptedText.Contains("User_glow_size=3", StringComparison.Ordinal)
            && adaptedText.Contains("Main_padding=4,69,2,41", StringComparison.Ordinal)
            && adaptedText.Contains("Main2_padding=3,71,4,61", StringComparison.Ordinal),
            "415 adapted real XP .skin PE must preserve 30px right step, header alignment, 23px submenu rows, and restore exact [0,260,385,738) bbox");
    }
    else
    {
        Console.WriteLine("SKIP optional real XP .skin PE check (set WINMIM_XP_REFERENCE_PACK to a local XP pack ZIP to run)");
    }
});
Test("407 SevenSetup !engineStopped still rolls back independent MachineSeven domain and IsLockHeld uses Read probe", () =>
{
    bool machineRolledBack = false;
    bool desktopRolledBack = false;
    bool engineRestarted = false;
    var original = new InvalidOperationException("Apply failed after MachineSeven");
    AggregateException? agg = null;
    try
    {
        SevenSetup.RollbackFailedApplyDomainsAsync(
            original,
            wasRunning: true,
            stopEngineAndRollbackShellAsync: _ => throw new TimeoutException("Engine refused to stop"),
            rollbackMachineAsync: _ => { machineRolledBack = true; return Task.CompletedTask; },
            rollbackDesktop: _ => { desktopRolledBack = true; },
            restartEngine: () => { engineRestarted = true; }).GetAwaiter().GetResult();
    }
    catch (AggregateException ex) { agg = ex; }

    Assert(agg is not null && agg.InnerExceptions.Count == 2,
        $"Expected AggregateException with original + engine stop error, got {agg?.InnerExceptions.Count}");
    Assert(machineRolledBack, "MachineSeven independent recovery domain MUST still be rolled back when !engineStopped");
    Assert(desktopRolledBack, "Desktop recovery domain MUST still be rolled back when !engineStopped");
    Assert(!engineRestarted, "Previous engine MUST NOT be restarted when !engineStopped or recovery errors exist");

    // Verify ProbeLockState / IsLockHeld fail-closed contract.
    string lockState = NewState();
    Directory.CreateDirectory(lockState);
    string lockFile = Path.Combine(lockState, "transaction.lock");
    var tx = new TransactionManager(new FailLanguageReadBackend(), lockState);
    Assert(tx.ProbeLockState() == TransactionManager.TransactionLockState.Unlocked && !tx.IsLockHeld(),
        "ProbeLockState must return Unlocked when lock file does not exist");
    using (var holder = new FileStream(lockFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
    {
        Assert(tx.ProbeLockState() == TransactionManager.TransactionLockState.Held && tx.IsLockHeld(),
            "ProbeLockState must return Held while exclusive writer holds transaction.lock");
    }
    Assert(tx.ProbeLockState() == TransactionManager.TransactionLockState.Unlocked && !tx.IsLockHeld(),
        "ProbeLockState must return Unlocked after exclusive writer releases transaction.lock");
    string txCs = File.ReadAllText(Path.Combine(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../..")), "src/AeroForge.Core/Transactions.cs"));
    Assert(txCs.Contains("return TransactionLockState.Unknown;") && txCs.Contains("internal bool IsLockHeld() => ProbeLockState() != TransactionLockState.Unlocked;"),
        "408 Transactions.cs must return Unknown on UnauthorizedAccessException and fail closed in IsLockHeld");
});
Console.WriteLine($"{passed} passed, {failed} failed. Scratch: {scratch}");
return failed == 0 ? 0 : 1;

sealed class FakeElevatedChild : IElevatedChild
{
    private readonly TaskCompletionSource exitTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly bool exitOnKill;
    public int Id => 4242;
    public bool HasExited => exitTcs.Task.IsCompleted;
    public int ExitCode => 0;
    public FakeElevatedChild(Action onStart, bool exitOnKill)
    {
        this.exitOnKill = exitOnKill;
        onStart();
    }
    public Task WaitForExitAsync(CancellationToken cancellationToken) => exitTcs.Task.WaitAsync(cancellationToken);
    public void TryKill()
    {
        if (exitOnKill)
            exitTcs.TrySetResult();
    }
    public void Dispose() { }
}

sealed class FailLanguageReadBackend : IChangeBackend
{
    public Dictionary<string, ValueState> Values { get; } = [];
    public bool LanguageUnavailable { get; set; }
    public int LanguageReadCalls { get; private set; }
    public void Validate(Change change) { }
    public ValueState Read(Change c)
    {
        if (c.Kind == ChangeKind.LanguageBar)
        {
            LanguageReadCalls++;
            if (LanguageUnavailable)
                throw new IOException("language query unavailable");
        }
        return Values.GetValueOrDefault(c.Identity) ?? new();
    }
    public void Write(Change c, ValueState s)
    {
        if (s.Exists) Values[c.Identity] = s;
        else Values.Remove(c.Identity);
    }
}

sealed class FakeLanguageBarOperations(bool legacy, bool legacySwitch) : ILanguageBarOperations
{
    public bool Legacy { get; private set; } = legacy;
    public bool LegacySwitch { get; private set; } = legacySwitch;
    public bool FailRead { get; set; }
    public int WriteCalls { get; private set; }

    public LanguageBarOptionState Read()
    {
        if (FailRead)
            throw new IOException("Simulated PowerShell unavailability");
        return new LanguageBarOptionState(Legacy, LegacySwitch);
    }

    public void Write(bool legacy)
    {
        WriteCalls++;
        var before = Read();
        Legacy = legacy;
        LegacySwitch = before.LegacySwitch;
    }
}

sealed class FallbackMemoryBackend : IChangeBackend, IRollbackFallbackBackend
{
    public Dictionary<string, ValueState> Values { get; } = [];
    public void Validate(Change change) { }
    public ValueState Read(Change c) => Values.GetValueOrDefault(c.Target) ?? new();
    public void Write(Change c, ValueState s) { if (s.Exists) Values[c.Target] = s; else Values.Remove(c.Target); }
    public ValueState ResolveRollbackState(Change c, ValueState recordedBefore) =>
        new() { Exists = true, Kind = "Wallpaper", Value = "FALLBACK_WALLPAPER" };
}

sealed class StatusHandler(System.Net.HttpStatusCode statusCode, byte[] body) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(statusCode) { Content = new ByteArrayContent(body) });
}

sealed class TruncatedInstallerHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        byte[] actual = new byte[128];
        actual[0] = (byte)'M'; actual[1] = (byte)'Z';
        var msg = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StreamContent(new MemoryStream(actual))
        };
        msg.Content.Headers.ContentLength = 4096; // Advertise larger size than delivered to simulate truncated transfer
        return Task.FromResult(msg);
    }
}

sealed class MemoryBackend : IChangeBackend
{
    public Dictionary<string, ValueState> Values { get; } = [];
    public string? FailAfterWrite { get; set; }
    public Action? OnWrite { get; set; }
    private string Key(Change c) => c.Kind == ChangeKind.File ? c.Target : c.Kind==ChangeKind.RegistryKey?"key:"+c.Target:c.Target + "|" + c.ValueName;
    public void Validate(Change change) { }
    public ValueState Read(Change c) => Values.GetValueOrDefault(Key(c)) ?? new();
    public void Write(Change c, ValueState s)
    {
        if (s.Exists) Values[Key(c)] = s; else Values.Remove(Key(c));
        OnWrite?.Invoke();
        if (c.Target == FailAfterWrite) { FailAfterWrite = null; throw new IOException("Injected failure after mutation"); }
    }
}

sealed class SyntheticRelease(byte[] bytes) : HttpMessageHandler
{
    public int Requests { get; private set; }
    public bool Offline { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests++;
        if (Offline) throw new HttpRequestException("Synthetic connection failure");
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
    }
}

sealed class PartialWriteBackend : IChangeBackend
{
    private readonly Dictionary<string, ValueState> values = [];
    private bool corrupted;
    public void Validate(Change change) { }
    public ValueState Read(Change c) => values.GetValueOrDefault(c.Target) ?? new();
    public void Write(Change c, ValueState s)
    {
        if (!corrupted && s.Bytes is not null && Encoding.UTF8.GetString(s.Bytes) == "desired")
        {
            corrupted = true;
            values[c.Target] = new() { Exists = true, Kind = "File", Bytes = Encoding.UTF8.GetBytes("mutated-by-os") };
            return;
        }
        if (s.Exists) values[c.Target] = s; else values.Remove(c.Target);
    }
}
