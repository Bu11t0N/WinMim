using AeroForge.Core;
using System.Text;
using System.Diagnostics;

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
    Assert(pack.RetroBarTheme == "Windows XP Olive Green");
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
    Assert(XpThemesCatalog.DetectRetroBarTheme(@"C:\XP\Luna\Luna.msstyles",null)=="Windows XP Blue");
    Assert(XpThemesCatalog.DetectRetroBarTheme(@"C:\XP\Luna\Homestead.msstyles",null)=="Windows XP Olive Green");
    Assert(XpThemesCatalog.DetectRetroBarTheme(@"C:\XP\Luna\Metallic.msstyles",null)=="Windows XP Silver");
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
    Assert(cpp.Contains("MulDiv(42,out.dpi,96)") && cpp.Contains("MulDiv(24,out.dpi,96)"),
        "winmim-shell-behavior 0.8.0 must render 42px footer with 24px icons per TZ 1.7");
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
    Assert(w7Mod.Version == "0.7.0", "winmim-seven-taskbar must be upgraded to 0.7.0");
    var sbMod = catalog.Modules.Single(m => m.Id == "winmim-shell-behavior");
    Assert(sbMod.Version == "0.13.0", "winmim-shell-behavior must be upgraded to 0.13.0");
    Assert(store.VerifyAll(catalog).Length == 0, "All catalog modules must verify cleanly");

    string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
    string sbCpp = File.ReadAllText(Path.Combine(repoRoot, "src/WinMim.Native/winmim-shell-behavior.wh.cpp"));
    Assert(!sbCpp.Contains("LoadMenuHook") && !sbCpp.Contains("LoadMenuW"), "winmim-shell-behavior must not hook LoadMenuW");
    Assert(sbCpp.Contains("TrackPopupMenuExHook") && sbCpp.Contains("TrackPopupMenuHook") && sbCpp.Contains("SHOpenWithDialog"), "winmim-shell-behavior 0.13.0 must clean taskbar menu in TrackPopupMenu/TrackPopupMenuEx hooks and invoke SHOpenWithDialog");

    string w7Cpp = File.ReadAllText(Path.Combine(repoRoot, "src/WinMim.Native/winmim-seven-taskbar.wh.cpp"));
    int createHookStart = w7Cpp.IndexOf("static HWND WINAPI CreateWindowExW_hook", StringComparison.Ordinal);
    int createHookEnd = w7Cpp.IndexOf("static void __cdecl CTaskBtnGroup__DrawBar_hook", createHookStart, StringComparison.Ordinal);
    string createHookBody = w7Cpp[createHookStart..createHookEnd];
    int thumbBranch = createHookBody.IndexOf("TaskListThumbnailWnd", StringComparison.Ordinal);
    Assert(thumbBranch >= 0 && !createHookBody[thumbBranch..].Contains("ApplyAeroPopupFrame"),
        "winmim-seven-taskbar must not add WS_THICKFRAME to layered TaskListThumbnailWnd");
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
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target.EndsWith(@"\Personalize", StringComparison.OrdinalIgnoreCase) && c.ValueName == "SystemUsesLightTheme" && c.Value == "0"),
        "Seven desktop plan must keep SystemUsesLightTheme=0 so Aero glass taskbar blur and white tray icons work properly");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == DesktopRegistryPolicy.Shell && c.ValueName == "GlassColor" && c.Value == 0x93652F.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        "Seven desktop plan must use translucent Sky Aero GlassColor=0x93652F");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == DesktopRegistryPolicy.Shell && c.ValueName == "GlassOpacity" && c.Value == "20"),
        "Seven desktop plan must use GlassOpacity=20 for see-through Start menu glass");
    Assert(desktopPlan.Changes.Any(c => c.Kind == ChangeKind.Registry && c.Target == DesktopRegistryPolicy.Shell && c.ValueName == "TaskbarOpacity" && c.Value == "22"),
        "Seven desktop plan must use TaskbarOpacity=22 for translucent taskbar glass");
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
        "winmim-seven-taskbar 0.7.0 must locally apply light Aero flyouts without global SystemUsesLightTheme=1");

    string sbCpp = File.ReadAllText(Path.Combine(repoRoot, "src/WinMim.Native/winmim-shell-behavior.wh.cpp"));
    Assert(sbCpp.Contains("NtUserTrackPopupMenuExHook") && sbCpp.Contains("touch keyboard") && sbCpp.Contains("lock the taskbar") && sbCpp.Contains("taskbar settings"),
        "winmim-shell-behavior 0.13.0 must hook NtUserTrackPopupMenuEx, filter touch keyboard, and match merged taskbar menu items by text");
    Assert(sbCpp.Contains("CleanShellItemContextMenu") && sbCpp.Contains("defender"),
        "winmim-shell-behavior 0.13.0 must clean folder context menu clutter while preserving Microsoft Defender");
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

Test("Release 4.0.400 versioning, branding assets and UpgradeCode preservation", () =>
{
    string repoDir = AppContext.BaseDirectory;
    while (!File.Exists(Path.Combine(repoDir, "Directory.Build.props")))
        repoDir = Directory.GetParent(repoDir)?.FullName ?? throw new DirectoryNotFoundException("Repo root not found");

    // 1. Version parsing and updater comparison: 0.3.9 < 4.0.400
    Assert(AppUpdater.TryParseReleaseVersion("v4.0.400", out var v400) && v400 == new Version(4, 0, 400),
        "TryParseReleaseVersion must parse v4.0.400");
    Assert(AppUpdater.TryParseReleaseVersion("0.3.9", out var v039) && v039 < v400,
        "0.3.9 must sort strictly lower than 4.0.400");
    Assert(AppUpdater.CurrentVersion == new Version(4, 0, 400),
        $"Expected AppUpdater.CurrentVersion 4.0.400, got {AppUpdater.CurrentVersion}");

    string release400Json = """
        [
          {"tag_name":"v4.0.400","draft":false,"prerelease":true,"name":"WinMim 4.0 Preview (Build 400)","html_url":"https://github.com/Bu11t0N/WinMim/releases/tag/v4.0.400","assets":[{"name":"WinMim-Preview-4.0.400-x64-Setup.exe","size":20000000,"browser_download_url":"https://github.com/Bu11t0N/WinMim/releases/download/v4.0.400/WinMim-Preview-4.0.400-x64-Setup.exe"}]},
          {"tag_name":"v0.3.9","draft":false,"prerelease":true,"html_url":"https://github.com/Bu11t0N/WinMim/releases/tag/v0.3.9","assets":[{"name":"WinMim-Preview-0.3.9-x64-Setup.exe","size":20000000,"browser_download_url":"https://github.com/Bu11t0N/WinMim/releases/download/v0.3.9/WinMim-Preview-0.3.9-x64-Setup.exe"}]}
        ]
        """;
    var check = AppUpdater.CheckForUpdateAsync(new StatusHandler(System.Net.HttpStatusCode.OK, Encoding.UTF8.GetBytes(release400Json)), currentOverride: new Version(0, 3, 9)).GetAwaiter().GetResult();
    Assert(check.UpdateAvailable && check.LatestVersion == new Version(4, 0, 400) && check.AssetName == "WinMim-Preview-4.0.400-x64-Setup.exe",
        "0.3.9 client must detect v4.0.400 prerelease update");

    // 2. Metadata alignment: catalog.json, sbom.cdx.json, Directory.Build.props
    using var catalogDoc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(repoDir, "content/catalog.json")));
    Assert(catalogDoc.RootElement.GetProperty("version").GetString() == "4.0.400", "catalog.json top-level version must be 4.0.400");
    using var sbomDoc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(repoDir, "sbom.cdx.json")));
    Assert(sbomDoc.RootElement.GetProperty("metadata").GetProperty("component").GetProperty("version").GetString() == "4.0.400",
        "sbom.cdx.json metadata.component.version must be 4.0.400");
    Assert(File.ReadAllText(Path.Combine(repoDir, "Directory.Build.props")).Contains("<Version>4.0.400</Version>"),
        "Directory.Build.props must declare Version 4.0.400");

    // 3. Preserved WiX UpgradeCode GUIDs for seamless upgrade from 0.3.x
    Assert(File.ReadAllText(Path.Combine(repoDir, "installer/WinMim.wxs")).Contains("{FB77EEDA-1925-4838-8EEF-A3E609BD779E}"),
        "WinMim.wxs UpgradeCode must be preserved");
    Assert(File.ReadAllText(Path.Combine(repoDir, "installer/WinMimBundle.wxs")).Contains("{9E82B41A-6B9F-4C2E-8F7A-3D4A5E61B208}"),
        "WinMimBundle.wxs UpgradeCode must be preserved");

    // 4. Clean-room 04B branding assets: 6-frame ICO + 1024/256 PNGs with exact 1px gap at 256
    string brandDir = Path.Combine(repoDir, "assets/branding");
    byte[] ico = File.ReadAllBytes(Path.Combine(brandDir, "WinMim.ico"));
    Assert(ico.Length > 6 && BitConverter.ToUInt16(ico, 2) == 1 && BitConverter.ToUInt16(ico, 4) == 6,
        "WinMim.ico must be a valid 6-frame icon");
    int[] expectedSizes = [16, 32, 48, 64, 128, 256];
    for (int i = 0; i < 6; i++)
    {
        int w = ico[6 + 16 * i] == 0 ? 256 : ico[6 + 16 * i];
        int h = ico[7 + 16 * i] == 0 ? 256 : ico[7 + 16 * i];
        Assert(w == expectedSizes[i] && h == expectedSizes[i], $"ICO frame {i} must be {expectedSizes[i]}x{expectedSizes[i]}, got {w}x{h}");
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
Console.WriteLine($"{passed} passed, {failed} failed. Scratch: {scratch}");
return failed == 0 ? 0 : 1;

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
