using System.Text;
using DriverTuner.Core.Applier;
using DriverTuner.Core.DiffEngine;
using DriverTuner.Core.ExtensionInf;
using DriverTuner.Core.Extraction;
using DriverTuner.Core.Hardware;
using DriverTuner.Core.InfParser;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;
using DriverTuner.Core.Profiles;
using DriverTuner.Core.RegistryOps;
using DriverTuner.Core.Safety;
using DriverTuner.Core.Workflow;
using Xunit;

namespace DriverTuner.Core.Tests;

public sealed class DeepArchitectureTests
{
    private static InMemoryRegistryStore CreateSeededHybridLaptopRegistry(bool nvidiaUsesParameters = false)
    {
        var reg = new InMemoryRegistryStore();
        reg.SeedValue(RegistryHiveKind.Hklm, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", RegistryValueKindEx.String, "26300");

        // GPU 0000: NVIDIA RTX 3050
        const string nvClass = HardwareDetector.DisplayClassPath + @"\0000";
        reg.SeedValue(RegistryHiveKind.Hklm, nvClass, "DriverDesc", RegistryValueKindEx.String, "NVIDIA GeForce RTX 3050 6GB Laptop GPU");
        reg.SeedValue(RegistryHiveKind.Hklm, nvClass, "MatchingDeviceId", RegistryValueKindEx.String, @"PCI\VEN_10DE&DEV_25AC&SUBSYS_17581025");
        reg.SeedValue(RegistryHiveKind.Hklm, nvClass, "DriverVersion", RegistryValueKindEx.String, "31.0.15.5176");
        reg.SeedValue(RegistryHiveKind.Hklm, nvClass, "InfPath", RegistryValueKindEx.String, "oem8.inf");
        reg.SeedValue(RegistryHiveKind.Hklm, nvClass, "InfSection", RegistryValueKindEx.String, "Section138");
        reg.SeedValue(RegistryHiveKind.Hklm, nvClass, "VarBusLinkWidth", RegistryValueKindEx.DWord, "0x0");
        reg.SeedValue(RegistryHiveKind.Hklm, @"SYSTEM\CurrentControlSet\Enum\PCI\VEN_10DE&DEV_25AC&SUBSYS_17581025&REV_A1\inst0", "Driver", RegistryValueKindEx.String, @"{4d36e968-e325-11ce-bfc1-08002be10318}\0000");
        reg.SeedValue(RegistryHiveKind.Hklm, @"SYSTEM\CurrentControlSet\Enum\PCI\VEN_10DE&DEV_25AC&SUBSYS_17581025&REV_A1\inst0", "Service", RegistryValueKindEx.String, "nvlddmkm");

        var ftsSubkey = nvidiaUsesParameters
            ? @"SYSTEM\CurrentControlSet\Services\nvlddmkm\Parameters\FTS"
            : @"SYSTEM\CurrentControlSet\Services\nvlddmkm\FTS";
        reg.SeedValue(RegistryHiveKind.Hklm, ftsSubkey, "EnableDDC15", RegistryValueKindEx.DWord, nvidiaUsesParameters ? "0x1" : "0x0");

        // GPU 0001: AMD Rembrandt
        const string amdClass = HardwareDetector.DisplayClassPath + @"\0001";
        reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "DriverDesc", RegistryValueKindEx.String, "AMD Radeon(TM) Graphics");
        reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "MatchingDeviceId", RegistryValueKindEx.String, @"PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9");
        reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "DriverVersion", RegistryValueKindEx.String, "32.0.11038.15002");
        reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "InfPath", RegistryValueKindEx.String, "oem11.inf");
        reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "InfSection", RegistryValueKindEx.String, "ati2mtag_Rembrandt");
        reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "GXODisablePFREQCHG", RegistryValueKindEx.DWord, "0x1");
        reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "AllowRSOverlay", RegistryValueKindEx.String, "false");
        reg.SeedValue(RegistryHiveKind.Hklm, @"SYSTEM\CurrentControlSet\Enum\PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9\inst1", "Driver", RegistryValueKindEx.String, @"{4d36e968-e325-11ce-bfc1-08002be10318}\0001");
        reg.SeedValue(RegistryHiveKind.Hklm, @"SYSTEM\CurrentControlSet\Enum\PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9\inst1", "Service", RegistryValueKindEx.String, "amduw23g");

        // AMD ACP Audio
        reg.SeedValue(RegistryHiveKind.Hklm, @"SYSTEM\CurrentControlSet\Enum\PCI\VEN_1022&DEV_15E2&SUBSYS_17581025&REV_60\inst2", "DeviceDesc", RegistryValueKindEx.String, "@oem20.inf;AMD Audio CoProcessor");
        reg.SeedValue(RegistryHiveKind.Hklm, @"SYSTEM\CurrentControlSet\Enum\PCI\VEN_1022&DEV_15E2&SUBSYS_17581025&REV_60\inst2", "HardwareID", RegistryValueKindEx.MultiString, @"PCI\VEN_1022&DEV_15E2&SUBSYS_17581025&REV_60");

        return reg;
    }

    [Fact]
    public void InMemoryRegistryStore_DrivesHardwareDetectionSnapshotAndDrift()
    {
        var reg = CreateSeededHybridLaptopRegistry(nvidiaUsesParameters: true);
        var detector = new HardwareDetector(reg);

        Assert.Equal(26300, detector.GetWindowsBuildNumber());
        var gpus = detector.DetectGpus();
        Assert.Equal(2, gpus.Count);
        Assert.True(gpus.Single(g => g.Vendor == GpuVendor.Nvidia).UsesParametersSubkey);
        Assert.Single(detector.DetectAmdAcpAudioDevices());

        var drs = new FakeNvApiDrsService();
        var snapSvc = new LiveSnapshotService(registry: reg, hardware: detector, drsService: drs);
        var snap = snapSvc.CaptureCurrentSystem("In-Memory Test");
        Assert.Contains(snap.Entries, e => e.Vendor == GpuVendor.Amd && e.ValueName == "GXODisablePFREQCHG" && e.FormattedValue == "0x1");
        Assert.Contains(snap.Entries, e => e.Vendor == GpuVendor.Nvidia && e.Scope == "SVC:nvlddmkm" && e.SubKey == "FTS" && e.ValueName == "EnableDDC15");

        var pm = new ProfileManager(hardware: detector, registry: reg);
        var profile = new DriverProfile
        {
            Name = "OEM 17581025",
            SubsystemId = "17581025",
            Gpus =
            [
                new GpuProfileSection
                {
                    Vendor = GpuVendor.Amd,
                    HardwareId = @"PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9",
                    LastAppliedDriverVersion = "32.0.11038.15002",
                    Tunings =
                    [
                        new TuningDeltaItem
                        {
                            Id = "1", Vendor = GpuVendor.Amd, Kind = DeltaKind.OemOnly, Tier = SafetyTier.Recommended,
                            Category = TuningCategory.PowerAndClocks, Scope = "DEV", Root = "HKR", SubKey = "",
                            ValueName = "GXODisablePFREQCHG", ValueKind = RegistryValueKindEx.DWord, OemValue = "0x1", IsSelected = true
                        },
                        new TuningDeltaItem
                        {
                            Id = "2", Vendor = GpuVendor.Amd, Kind = DeltaKind.OemOnly, Tier = SafetyTier.Recommended,
                            Category = TuningCategory.DisplayAndPanel, Scope = "DEV", Root = "HKR", SubKey = "",
                            ValueName = "DisableFBCSupport", ValueKind = RegistryValueKindEx.DWord, OemValue = "0x1", IsSelected = true
                        }
                    ]
                }
            ]
        };

        var drift = pm.EvaluateDrift(profile, gpus);
        Assert.Equal(1, drift.SyncedCount);
        Assert.Equal(1, drift.MissingCount);
        Assert.True(drift.NeedsReapply);
    }

    [Fact]
    public async Task SafeTuningApplier_RollsBackAtomicallyAndWritesEmergencyReg()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "DriverTunerC2_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var reg = CreateSeededHybridLaptopRegistry();
            var effects = new FakeSystemEffects();
            var detector = new HardwareDetector(reg);
            var backupSvc = new RegistryBackupService(tmp, reg);
            var applier = new SafeTuningApplier(backupService: backupSvc, registry: reg, effects: effects);
            var gpus = detector.DetectGpus();

            // Simulate write failure on the 2nd key -> 1st key MUST atomically revert!
            reg.FailOnWriteValueName = "DisableFBCSupport";
            var items = new List<TuningDeltaItem>
            {
                new()
                {
                    Id = "k1", Vendor = GpuVendor.Amd, Kind = DeltaKind.Changed, Tier = SafetyTier.Recommended,
                    Category = TuningCategory.DisplayAndPanel, Scope = "DEV", Root = "HKR", SubKey = "",
                    ValueName = "AllowRSOverlay", ValueKind = RegistryValueKindEx.String, OemValue = "true", IsSelected = true
                },
                new()
                {
                    Id = "k2", Vendor = GpuVendor.Amd, Kind = DeltaKind.OemOnly, Tier = SafetyTier.Recommended,
                    Category = TuningCategory.DisplayAndPanel, Scope = "DEV", Root = "HKR", SubKey = "",
                    ValueName = "DisableFBCSupport", ValueKind = RegistryValueKindEx.DWord, OemValue = "0x1", IsSelected = true
                }
            };

            var (failRes, noWatchdog) = await applier.ApplyAsync(items, gpus, dryRun: false);
            Assert.False(failRes.Success);
            Assert.True(failRes.RolledBack);
            Assert.Null(noWatchdog);
            // AllowRSOverlay must be restored to original "false"
            Assert.Equal("false", reg.ReadValue(RegistryHiveKind.Hklm, HardwareDetector.DisplayClassPath + @"\0001", "AllowRSOverlay")?.FormattedValue);
            Assert.True(File.Exists(failRes.Backup!.EmergencyRegFilePath));
            var regContent = File.ReadAllText(failRes.Backup.EmergencyRegFilePath, Encoding.Unicode);
            Assert.Contains("\"DisableFBCSupport\"=-", regContent);
            Assert.Contains("\"AllowRSOverlay\"=\"false\"", regContent);
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task WatchdogSession_AutoRevertsOnTimeoutAndKeepsOnConfirm()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "DriverTunerWD_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var reg = CreateSeededHybridLaptopRegistry();
            var effects = new FakeSystemEffects();
            var detector = new HardwareDetector(reg);
            var backupSvc = new RegistryBackupService(tmp, reg);
            var applier = new SafeTuningApplier(backupService: backupSvc, registry: reg, effects: effects);
            var gpus = detector.DetectGpus();

            var item = new TuningDeltaItem
            {
                Id = "fbc", Vendor = GpuVendor.Amd, Kind = DeltaKind.OemOnly, Tier = SafetyTier.Recommended,
                Category = TuningCategory.DisplayAndPanel, Scope = "DEV", Root = "HKR", SubKey = "",
                ValueName = "DisableFBCSupport", ValueKind = RegistryValueKindEx.DWord, OemValue = "0x1", IsSelected = true
            };

            // 1) Timeout auto-revert path (instant with FakeSystemEffects)
            var (res1, wd1) = await applier.ApplyAsync([item], gpus, dryRun: false, watchdogSeconds: 3);
            Assert.True(res1.Success);
            Assert.NotNull(wd1);
            Assert.Equal("0x1", reg.ReadValue(RegistryHiveKind.Hklm, HardwareDetector.DisplayClassPath + @"\0001", "DisableFBCSupport")?.FormattedValue);

            await using (wd1!)
            {
                await wd1.StartCountdownAsync();
                var (kept1, _) = await wd1.Completion;
                Assert.False(kept1);
                Assert.True(wd1.IsReverted);
            }
            // Key did not exist before apply -> auto-revert deleted it
            Assert.Null(reg.ReadValue(RegistryHiveKind.Hklm, HardwareDetector.DisplayClassPath + @"\0001", "DisableFBCSupport"));
            Assert.Equal(2, effects.RestartedDevices.Count); // 1 on apply, 1 on auto-revert

            // 2) Confirm path keeps written value
            var gate = new TaskCompletionSource();
            effects.DelayHook = ct => gate.Task.WaitAsync(ct);
            var (res2, wd2) = await applier.ApplyAsync([item], gpus, dryRun: false, watchdogSeconds: 15);
            Assert.True(res2.Success);
            Assert.NotNull(wd2);
            await using (wd2)
            {
                _ = wd2.StartCountdownAsync();
                wd2.ConfirmKeepChanges();
                var (kept2, _) = await wd2.Completion;
                Assert.True(kept2);
                Assert.True(wd2.IsConfirmed);
            }
            Assert.Equal("0x1", reg.ReadValue(RegistryHiveKind.Hklm, HardwareDetector.DisplayClassPath + @"\0001", "DisableFBCSupport")?.FormattedValue);
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task ExtensionInfManager_RunsPreFlightStageRollbackAndExtractorFallback()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "DriverTunerC4_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            var reg = CreateSeededHybridLaptopRegistry();
            var detector = new HardwareDetector(reg);

            // Create real INF + dummy .cat on disk
            var infPath = Path.Combine(tmp, "amduw23e.inf");
            File.WriteAllText(infPath, """
                [Version]
                Signature="$Windows NT$"
                Class=Extension
                ExtensionId={07A2A561-D001-4503-B239-EF2FE0379EFB}
                CatalogFile=amduw23e.cat
                DriverVer=12/11/2024, 32.0.11038.15002
                [Manufacturer]
                %ATI% = ATI.Mfg, NTamd64.10.0
                [ATI.Mfg.NTamd64.10.0]
                "%AMD%" = ati2mtag_Rembrandt, PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9
                [Strings]
                ATI="AMD"
                AMD="AMD Radeon(TM) Graphics"
                """);
            File.WriteAllBytes(Path.Combine(tmp, "amduw23e.cat"), [0x30, 0x82]);

            var proc = new ScriptedProcessRunner((exe, args) =>
            {
                if (exe.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase))
                    return new ProcessResult(0, "Valid|CN=Microsoft Windows Hardware Compatibility Publisher", "");
                if (exe.Equals("pnputil.exe", StringComparison.OrdinalIgnoreCase) && args.Contains("/enum-drivers"))
                    return new ProcessResult(0, "Published Name: oem12.inf\nOriginal Name: amduw23e.inf\nExtension ID: {07A2A561-D001-4503-B239-EF2FE0379EFB}\n", "");
                if (exe.Equals("pnputil.exe", StringComparison.OrdinalIgnoreCase) && args.Contains("/add-driver"))
                    return new ProcessResult(0, "Published Name: oem15.inf\nDriver package added successfully.", "");
                if (exe.Equals("pnputil.exe", StringComparison.OrdinalIgnoreCase) && args.Contains("/delete-driver"))
                    return new ProcessResult(0, "Driver package deleted successfully.", "");
                return new ProcessResult(1, "", "unexpected");
            });

            var extMgr = new ExtensionInfManager(detector, proc);
            var discovered = extMgr.DiscoverOemExtensions(tmp, "17581025");
            var ext = Assert.Single(discovered);

            var pre = await extMgr.RunPreFlightCheckAsync(ext);
            Assert.True(pre.IsSafeToStage);
            Assert.True(pre.HasExtensionIdConflict);
            Assert.Equal("oem12.inf", pre.ExistingPublishedName);

            var (stagedOk, pubName, _) = await extMgr.StageAndInstallAsync(ext);
            Assert.True(stagedOk);
            Assert.Equal("oem15.inf", pubName);

            var (unOk, _) = await extMgr.UninstallRollbackAsync("oem15.inf");
            Assert.True(unOk);

            // PackageExtractor 7-Zip failure -> tar.exe fallback
            var fakeExe = Path.Combine(tmp, "retail.exe");
            File.WriteAllBytes(fakeExe, [0x4D, 0x5A, 0x00, 0x00, 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0x00, 0x04]);
            var workDir = Path.Combine(tmp, "work");

            var extractProc = new ScriptedProcessRunner((exe, args) =>
            {
                if (exe.EndsWith("7z.exe", StringComparison.OrdinalIgnoreCase))
                    return new ProcessResult(2, "", "7z simulated failure");
                if (exe.EndsWith("tar.exe", StringComparison.OrdinalIgnoreCase) && args.Contains("-tf"))
                    return new ProcessResult(0, "Display.Driver/nvaci.inf\nDisplay.Driver/nvaci.cat\n", "");
                if (exe.EndsWith("tar.exe", StringComparison.OrdinalIgnoreCase) && args.Contains("-xf"))
                {
                    var outIdx = Array.IndexOf(args.ToArray(), "-C") + 1;
                    Directory.CreateDirectory(Path.Combine(args[outIdx], "Display.Driver"));
                    File.WriteAllText(Path.Combine(args[outIdx], "Display.Driver", "nvaci.inf"), "[Version]");
                    return new ProcessResult(0, "", "");
                }
                return new ProcessResult(1, "", "unexpected");
            });

            var extractor = new PackageExtractor(extractProc, () => "7z.exe", () => "tar.exe");
            var extractedDir = await extractor.ResolveOrExtractAsync(fakeExe, workDir);
            Assert.True(File.Exists(Path.Combine(extractedDir, "Display.Driver", "nvaci.inf")));
            Assert.Contains(extractProc.Invocations, i => i.FileName == "7z.exe");
            Assert.Contains(extractProc.Invocations, i => i.FileName == "tar.exe" && i.Args.Contains("-xf"));
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task DriverTunerWorkspace_RunsEndToEndInMemory()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "DriverTunerC3_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var reg = CreateSeededHybridLaptopRegistry();
            var effects = new FakeSystemEffects();
            var drs = new FakeNvApiDrsService();
            var workspace = new DriverTunerWorkspace(reg, effects, drsService: drs, dataRootDirectory: tmp);

            var scan = workspace.ScanHardware();
            Assert.Equal(2, scan.Gpus.Count);

            var (snap, snapPath) = workspace.CaptureLiveSnapshot("OEM");
            Assert.True(File.Exists(snapPath));
            Assert.True(snap.Entries.Count >= 5);

            // Simulate AMD retail upgrade removing GXODisablePFREQCHG and bumping DriverVersion
            reg.DeleteValue(RegistryHiveKind.Hklm, HardwareDetector.DisplayClassPath + @"\0001", "GXODisablePFREQCHG");
            reg.WriteValue(RegistryHiveKind.Hklm, HardwareDetector.DisplayClassPath + @"\0001", "DriverVersion", RegistryValueKindEx.String, "32.0.21045.29003");

            var diff = workspace.DiffAgainstSnapshot(snapPath, GpuVendor.Amd);
            Assert.NotNull(diff);
            Assert.Contains(diff!.Items, i => i.ValueName == "GXODisablePFREQCHG" && i.Tier == SafetyTier.Recommended);

            var (profile, profPath) = workspace.SaveProfileFromDiff(null, diff, drsSettings: []);
            var (applyRes, wd) = await workspace.ApplyTuningsAsync(
                diff.Items.Where(i => i.IsSelected).ToList(),
                watchdogSeconds: 15);

            Assert.True(applyRes.Success);
            wd!.ConfirmKeepChanges();
            workspace.FinalizeApplyOutcome(profile, profPath, changesKept: true, applyProfileDrs: false);

            var driftAfter = workspace.EvaluateDrift(profile);
            Assert.False(driftAfter.NeedsReapply);
            Assert.False(driftAfter.HasDriverVersionChanged);
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void ProfileManager_EvaluateDriftResolvesHkrGpuPresetsAndHklmTweaks()
    {
        var reg = CreateSeededHybridLaptopRegistry();
        var detector = new HardwareDetector(reg);
        var pm = new ProfileManager(hardware: detector, registry: reg);

        var presets = EscalationPresetCatalog.GetKnownSystemTweaksCatalog();
        var ulps = presets.Single(p => p.ValueName == "EnableUlps");
        ulps.IsSelected = true; // Root = HKR, Scope = DEV, Vendor = Amd
        var mpo = presets.Single(p => p.ValueName == "OverlayTestMode");
        mpo.IsSelected = true;  // Root = HKLM, Scope = SYS

        var profile = new DriverProfile
        {
            Name = "Escalation Test",
            SystemTweaks = [ulps, mpo]
        };

        var drift = pm.EvaluateDrift(profile);
        Assert.Equal(2, drift.Items.Count);
        Assert.Equal(2, drift.MissingCount);
        Assert.Contains(drift.Items, i => i.Expected.ValueName == "EnableUlps" && i.Status == DriftStatus.Missing);
        Assert.Contains(drift.Items, i => i.Expected.ValueName == "OverlayTestMode" && i.Status == DriftStatus.Missing);
    }

    [Fact]
    public async Task RegistryBackupService_HandlesQWordBestEffortRollbackAndTargetedGpuRestore()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "DriverTunerRF2_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var reg = CreateSeededHybridLaptopRegistry();
            const string amdClass = HardwareDetector.DisplayClassPath + @"\0001";
            reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "QwordSetting", RegistryValueKindEx.QWord, "0x1122334455667788");

            var effects = new FakeSystemEffects();
            var drs = new FakeNvApiDrsService();
            var workspace = new DriverTunerWorkspace(reg, effects, drsService: drs, dataRootDirectory: tmp);

            // Capture backup of a QWORD + another key, overwrite both, then fail revert on one -> other MUST still revert
            var backupSvc = new RegistryBackupService(Path.Combine(tmp, "backups"), reg);
            var manifest = backupSvc.CapturePreApplyBackup("QWord + BestEffort", [
                (RegistryHiveKind.Hklm, amdClass, "QwordSetting", RegistryValueKindEx.QWord, "0x1"),
                (RegistryHiveKind.Hklm, amdClass, "AllowRSOverlay", RegistryValueKindEx.String, "true")
            ]);

            var regText = File.ReadAllText(manifest.EmergencyRegFilePath, Encoding.Unicode);
            Assert.Contains("\"QwordSetting\"=hex(b):88,77,66,55,44,33,22,11", regText);

            reg.WriteValue(RegistryHiveKind.Hklm, amdClass, "QwordSetting", RegistryValueKindEx.QWord, "0x1");
            reg.WriteValue(RegistryHiveKind.Hklm, amdClass, "AllowRSOverlay", RegistryValueKindEx.String, "true");

            // Simulate failure restoring QwordSetting -> AllowRSOverlay must still revert!
            reg.FailOnWriteValueName = "QwordSetting";
            var (partialCount, partialLogs) = backupSvc.RestoreBackup(manifest);
            Assert.Equal(1, partialCount);
            Assert.Contains(partialLogs, l => l.StartsWith("[REVERT-ERROR]"));
            Assert.Equal("false", reg.ReadValue(RegistryHiveKind.Hklm, amdClass, "AllowRSOverlay")?.FormattedValue);

            // Now allow QwordSetting restore via workspace.RestoreBackupAsync -> ONLY AMD GPU restarted (not NVIDIA!)
            reg.FailOnWriteValueName = null;
            await workspace.RestoreBackupAsync(manifest);
            var restoredQword = reg.ReadValue(RegistryHiveKind.Hklm, amdClass, "QwordSetting");
            Assert.NotNull(restoredQword);
            Assert.Equal(RegistryValueKindEx.QWord, restoredQword!.Kind);
            Assert.Equal("0x1122334455667788", restoredQword.FormattedValue);
            Assert.Single(effects.RestartedDevices);
            Assert.Contains("VEN_1002", effects.RestartedDevices[0]);
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task CoreServices_HandleDrsDriftBatchPnputilAndGenericAmdBuildRegex()
    {
        var classifier = new SafetyClassifier();
        var cls = classifier.Classify("DEV", "HKR", "", "CustomPath", @"C:\Windows\DriverStore\B499999\config.dat");
        Assert.Equal(SafetyTier.Blocked, cls.Tier);

        var reg = CreateSeededHybridLaptopRegistry();
        var drs = new FakeNvApiDrsService
        {
            Settings =
            [
                new DrsSettingEntry
                {
                    SettingId = 0x1057EB71, SettingName = "Power management mode",
                    ProfileName = "Base Profile", ValueType = "DWORD", Value = "0x00000005"
                }
            ]
        };
        var snapSvc = new LiveSnapshotService(registry: reg, drsService: drs);
        var baseline = snapSvc.CaptureCurrentSystem("OEM");

        drs.Settings =
        [
            new DrsSettingEntry
            {
                SettingId = 0x1057EB71, SettingName = "Power management mode",
                ProfileName = "Base Profile", ValueType = "DWORD", Value = "0x00000001"
            }
        ];
        var diff = snapSvc.CompareBaselineToCurrentLive(baseline, GpuVendor.Nvidia);
        Assert.Single(diff.ChangedNvidiaDrsSettings);
        Assert.Contains(diff.Warnings, w => w.Contains("NVAPI DRS drift"));

        Assert.Equal(GpuVendor.Intel, PciHardwareId.Parse(@"PCI\VEN_8086&DEV_A7A0&SUBSYS_17581025").Vendor);

        var proc = new ScriptedProcessRunner((exe, args) =>
        {
            if (exe.Equals("pnputil.exe", StringComparison.OrdinalIgnoreCase) && args.Contains("/enum-drivers"))
                return new ProcessResult(0, "", "");
            return new ProcessResult(1, "", "");
        });
        var extMgr = new ExtensionInfManager(new HardwareDetector(reg), proc);
        var exts = new List<ExtensionInfInfo>
        {
            new() { InfPath = @"C:\nonexistent\a.inf", FileName = "a.inf", Category = ExtensionCategory.Display, Vendor = GpuVendor.Amd },
            new() { InfPath = @"C:\nonexistent\b.inf", FileName = "b.inf", Category = ExtensionCategory.Audio, Vendor = GpuVendor.Amd }
        };
        var checks = await extMgr.RunPreFlightChecksAsync(exts);
        Assert.Equal(2, checks.Count);
        Assert.Equal(1, proc.Invocations.Count(i => i.FileName == "pnputil.exe" && i.Args.Contains("/enum-drivers")));
    }

    [Fact]
    public void MultiStringWhitespaceAroundSeparatorDoesNotTriggerFalseDrift()
    {
        var reg = CreateSeededHybridLaptopRegistry();
        const string nvClass = HardwareDetector.DisplayClassPath + @"\0000";
        reg.SeedValue(RegistryHiveKind.Hklm, nvClass, "NV_Modes", RegistryValueKindEx.MultiString, "1920x1080=1; | 1366x768=7FF;");

        var pm = new ProfileManager(hardware: new HardwareDetector(reg), registry: reg);
        var profile = new DriverProfile
        {
            Name = "NV_Modes Whitespace Test",
            Gpus =
            [
                new GpuProfileSection
                {
                    Vendor = GpuVendor.Nvidia,
                    HardwareId = @"PCI\VEN_10DE&DEV_25AC&SUBSYS_17581025",
                    LastAppliedDriverVersion = "31.0.15.5176",
                    Tunings =
                    [
                        new TuningDeltaItem
                        {
                            Id = "nvmodes", Vendor = GpuVendor.Nvidia, Kind = DeltaKind.Changed, Tier = SafetyTier.Recommended,
                            Category = TuningCategory.DisplayAndPanel, Scope = "DEV", Root = "HKR", SubKey = "",
                            ValueName = "NV_Modes", ValueKind = RegistryValueKindEx.MultiString,
                            OemValue = "1920x1080=1; |  1366x768=7FF;", // extra leading space after separator
                            IsSelected = true
                        }
                    ]
                }
            ]
        };

        var drift = pm.EvaluateDrift(profile);
        Assert.Equal(1, drift.SyncedCount);
        Assert.Equal(0, drift.DriftedCount);
        Assert.False(drift.NeedsReapply);
    }

    private sealed class ScriptedWatchdogPrompter(bool keepChanges) : IWatchdogPrompter
    {
        public int PromptCount { get; private set; }

        public async Task<(bool Kept, string Message)> ConfirmAsync(WatchdogSession session, ApplyResult applyResult)
        {
            PromptCount++;
            if (keepChanges)
                session.ConfirmKeepChanges();
            else
                await session.RevertNowAsync();
            return await session.Completion;
        }
    }

    [Fact]
    public async Task ExecuteApplyTransaction_ConfirmCommitsDrsAndRevertSkipsFinalization()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "DriverTunerTx_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var reg = CreateSeededHybridLaptopRegistry();
            var effects = new FakeSystemEffects();
            var drs = new FakeNvApiDrsService();
            var workspace = new DriverTunerWorkspace(reg, effects, drsService: drs, dataRootDirectory: tmp);

            var tuning = new TuningDeltaItem
            {
                Id = "fbc", Vendor = GpuVendor.Amd, Kind = DeltaKind.OemOnly, Tier = SafetyTier.Recommended,
                Category = TuningCategory.DisplayAndPanel, Scope = "DEV", Root = "HKR", SubKey = "",
                ValueName = "DisableFBCSupport", ValueKind = RegistryValueKindEx.DWord, OemValue = "0x1", IsSelected = true
            };
            var profile = new DriverProfile
            {
                Name = "Tx Profile",
                SubsystemId = "17581025",
                Gpus = [new GpuProfileSection { Vendor = GpuVendor.Amd, HardwareId = @"PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9", LastAppliedDriverVersion = "old" }],
                NvidiaDrsSettings = [new DrsSettingEntry { SettingId = 0x1057EB71, SettingName = "Power management mode", ProfileName = "Base Profile", ValueType = "DWORD", Value = "0x00000001" }]
            };
            var profPath = workspace.SaveProfile(profile);

            var revertPrompter = new ScriptedWatchdogPrompter(keepChanges: false);
            var revOutcome = await workspace.ExecuteApplyTransactionAsync(
                [tuning], new ApplyOptions(CreateRestorePoint: false, WatchdogSeconds: 5),
                revertPrompter, profile, profPath, applyProfileDrs: true);

            Assert.True(revOutcome.ApplyResult.Success);
            Assert.False(revOutcome.ChangesKept);
            Assert.Equal(1, revertPrompter.PromptCount);
            Assert.Empty(drs.AppliedBatches);
            Assert.Equal("old", profile.Gpus[0].LastAppliedDriverVersion);
            Assert.Null(reg.ReadValue(RegistryHiveKind.Hklm, HardwareDetector.DisplayClassPath + @"\0001", "DisableFBCSupport"));

            var keepPrompter = new ScriptedWatchdogPrompter(keepChanges: true);
            var keepOutcome = await workspace.ExecuteApplyTransactionAsync(
                [tuning], new ApplyOptions(CreateRestorePoint: false, WatchdogSeconds: 5),
                keepPrompter, profile, profPath, applyProfileDrs: true);

            Assert.True(keepOutcome.ApplyResult.Success);
            Assert.True(keepOutcome.ChangesKept);
            Assert.Single(drs.AppliedBatches);
            Assert.Equal("32.0.11038.15002", profile.Gpus[0].LastAppliedDriverVersion);
            Assert.Equal("0x1", reg.ReadValue(RegistryHiveKind.Hklm, HardwareDetector.DisplayClassPath + @"\0001", "DisableFBCSupport")?.FormattedValue);
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void WorkspaceFileStore_WritesAtomicallyAndIgnoresCorruptJsonFiles()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "DriverTunerStore_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var store = new WorkspaceFileStore(tmp);
            var saved = store.SaveJsonAtomic("valid.json", new DriverProfile { Name = "Atomic" });
            File.WriteAllText(Path.Combine(tmp, "corrupt.json"), "{ invalid json");

            Assert.True(File.Exists(saved));
            Assert.Empty(Directory.EnumerateFiles(tmp, "*.tmp"));

            var list = store.ListJson<DriverProfile>("*.json");
            var single = Assert.Single(list);
            Assert.Equal("Atomic", single.Item.Name);
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void RegistryTargetResolver_VendorHelpersAndReverseBackupMatching()
    {
        Assert.Equal("AMD", GpuVendor.Amd.ToDisplayName());
        Assert.Equal("NVIDIA", GpuVendor.Nvidia.ToDisplayName());
        Assert.Equal("Intel", GpuVendor.Intel.ToDisplayName());
        Assert.Equal("Windows", GpuVendor.Unknown.ToDisplayName());
        Assert.Contains("nv", RegistryTargetResolver.GetDriverStorePrefixes(GpuVendor.Nvidia));
        Assert.Contains("iigd", RegistryTargetResolver.GetDriverStorePrefixes(GpuVendor.Intel));

        var gpus = new HardwareDetector(CreateSeededHybridLaptopRegistry()).DetectGpus();
        var entries = new List<BackupEntry>
        {
            new()
            {
                RegistryHive = RegistryHiveKind.Hklm,
                FullSubKeyPath = @"SYSTEM\CurrentControlSet\Services\nvlddmkm\FTS",
                ValueName = "EnableDDC15",
                ExistedBefore = true
            }
        };

        var affected = RegistryTargetResolver.FindAffectedGpus(entries, gpus);
        var nv = Assert.Single(affected);
        Assert.Equal(GpuVendor.Nvidia, nv.Vendor);
    }

    [Fact]
    public void InfPackageCatalog_DeduplicatesExtensionsAcrossDirectories()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "DriverTunerCat_" + Guid.NewGuid().ToString("N")[..8]);
        var dirA = Path.Combine(tmp, "a");
        var dirB = Path.Combine(tmp, "b");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);
        try
        {
            const string extInf = """
                [Version]
                Signature="$Windows NT$"
                Class=Extension
                ExtensionId={07A2A561-D001-4503-B239-EF2FE0379EFB}
                CatalogFile=amduw23e.cat
                DriverVer=12/11/2024, 32.0.11038.15002
                [Manufacturer]
                %ATI% = ATI.Mfg, NTamd64.10.0
                [ATI.Mfg.NTamd64.10.0]
                "%AMD%" = ati2mtag_Rembrandt, PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9
                [Strings]
                ATI="AMD"
                AMD="AMD Radeon(TM) Graphics"
                """;
            File.WriteAllText(Path.Combine(dirA, "amduw23e.inf"), extInf);
            File.WriteAllText(Path.Combine(dirB, "amduw23e.inf"), extInf);

            var found = InfPackageCatalog.DiscoverExtensionsBySubsystem(tmp, "17581025", 26300);
            Assert.Single(found);
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void PciHardwareId_ScoresSpecificityAndRejectsDifferentSubsystem()
    {
        var live = PciHardwareId.Parse(@"PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9");
        var exact = PciHardwareId.Parse(@"PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9");
        var sameSubsys = PciHardwareId.Parse(@"PCI\VEN_1002&DEV_1681&SUBSYS_17581025");
        var genericDev = PciHardwareId.Parse(@"PCI\VEN_1002&DEV_1681");
        var otherSubsys = PciHardwareId.Parse(@"PCI\VEN_1002&DEV_1681&SUBSYS_99991043");

        Assert.Equal(100, live.ScoreCandidateMatch(exact));
        Assert.Equal(80, live.ScoreCandidateMatch(sameSubsys));
        Assert.Equal(40, live.ScoreCandidateMatch(genericDev));
        Assert.Equal(0, live.ScoreCandidateMatch(otherSubsys));
        Assert.True(sameSubsys.MatchesLiveDevice(live));
        Assert.False(otherSubsys.MatchesLiveDevice(live));
    }

    [Fact]
    public async Task ExtensionInfManager_ConflictCheckRequiresExactFileNameToken()
    {
        var reg = CreateSeededHybridLaptopRegistry();
        var proc = new ScriptedProcessRunner((exe, args) =>
        {
            if (exe.Equals("pnputil.exe", StringComparison.OrdinalIgnoreCase) && args.Contains("/enum-drivers"))
                return new ProcessResult(0, "Published Name: oem12.inf\nOriginal Name: myext.inf\n", "");
            return new ProcessResult(1, "", "");
        });

        var extMgr = new ExtensionInfManager(new HardwareDetector(reg), proc);
        var ext = new ExtensionInfInfo
        {
            InfPath = @"C:\nonexistent\ext.inf",
            FileName = "ext.inf",
            Category = ExtensionCategory.Display,
            Vendor = GpuVendor.Amd,
            MatchedHardwareIds = [@"PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9"]
        };

        var check = await extMgr.RunPreFlightCheckAsync(ext);
        Assert.False(check.HasExtensionIdConflict);
        Assert.True(check.HardwareIdMatchesLiveSystem);
    }

    [Fact]
    public async Task SafeTuningApplier_PartialWriteFailureOnlyRevertsWrittenKeys()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "DriverTunerPart_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var reg = CreateSeededHybridLaptopRegistry();
            const string amdClass = HardwareDetector.DisplayClassPath + @"\0001";
            var effects = new FakeSystemEffects();
            var backupSvc = new RegistryBackupService(tmp, reg);
            var applier = new SafeTuningApplier(backupService: backupSvc, registry: reg, effects: effects);
            var gpus = new HardwareDetector(reg).DetectGpus();

            reg.FailOnWriteValueName = "DisableFBCSupport";
            var items = new List<TuningDeltaItem>
            {
                new()
                {
                    Id = "k1", Vendor = GpuVendor.Amd, Kind = DeltaKind.Changed, Tier = SafetyTier.Recommended,
                    Category = TuningCategory.DisplayAndPanel, Scope = "DEV", Root = "HKR", SubKey = "",
                    ValueName = "AllowRSOverlay", ValueKind = RegistryValueKindEx.String, OemValue = "true", IsSelected = true
                },
                new()
                {
                    Id = "k2", Vendor = GpuVendor.Amd, Kind = DeltaKind.OemOnly, Tier = SafetyTier.Recommended,
                    Category = TuningCategory.DisplayAndPanel, Scope = "DEV", Root = "HKR", SubKey = "",
                    ValueName = "DisableFBCSupport", ValueKind = RegistryValueKindEx.DWord, OemValue = "0x1", IsSelected = true
                },
                new()
                {
                    Id = "k3", Vendor = GpuVendor.Amd, Kind = DeltaKind.Changed, Tier = SafetyTier.Recommended,
                    Category = TuningCategory.PowerAndClocks, Scope = "DEV", Root = "HKR", SubKey = "",
                    ValueName = "GXODisablePFREQCHG", ValueKind = RegistryValueKindEx.DWord, OemValue = "0x0", IsSelected = true
                }
            };

            var (res, _) = await applier.ApplyAsync(items, gpus, dryRun: false, createRestorePoint: false);
            Assert.False(res.Success);
            Assert.True(res.RolledBack);
            Assert.Equal(1, res.AppliedCount);
            Assert.Equal("false", reg.ReadValue(RegistryHiveKind.Hklm, amdClass, "AllowRSOverlay")?.FormattedValue);
            Assert.Equal("0x1", reg.ReadValue(RegistryHiveKind.Hklm, amdClass, "GXODisablePFREQCHG")?.FormattedValue);
            Assert.DoesNotContain(res.Logs, l => l.Contains("GXODisablePFREQCHG") && l.StartsWith("[REVERT-"));
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task SafeTuningApplier_BackupReadDenialFailsClosedWithoutWriting()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "DriverTunerDeny_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var reg = CreateSeededHybridLaptopRegistry();
            const string amdClass = HardwareDetector.DisplayClassPath + @"\0001";
            var applier = new SafeTuningApplier(
                backupService: new RegistryBackupService(tmp, reg), registry: reg, effects: new FakeSystemEffects());
            var gpus = new HardwareDetector(reg).DetectGpus();

            reg.FailOnStrictReadValueName = "AllowRSOverlay";
            var item = new TuningDeltaItem
            {
                Id = "k1", Vendor = GpuVendor.Amd, Kind = DeltaKind.Changed, Tier = SafetyTier.Recommended,
                Category = TuningCategory.DisplayAndPanel, Scope = "DEV", Root = "HKR", SubKey = "",
                ValueName = "AllowRSOverlay", ValueKind = RegistryValueKindEx.String, OemValue = "true", IsSelected = true
            };

            var (res, watchdog) = await applier.ApplyAsync([item], gpus, dryRun: false, createRestorePoint: false);

            Assert.False(res.Success);
            Assert.Null(watchdog);
            Assert.Null(res.Backup);
            Assert.Equal("false", reg.ReadValue(RegistryHiveKind.Hklm, amdClass, "AllowRSOverlay")?.FormattedValue);
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void GpuSelector_PrefersMatchingHardwareIdOnDualSameVendorSystems()
    {
        const string classPath = HardwareDetector.DisplayClassPath;
        var gpus = new List<GpuDeviceInfo>
        {
            new()
            {
                ClassKeyIndex = "0000", ClassRegistryPath = classPath + @"\0000", Description = "AMD iGPU",
                Vendor = GpuVendor.Amd, DriverVersion = "1", MatchingDeviceId = @"PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9"
            },
            new()
            {
                ClassKeyIndex = "0001", ClassRegistryPath = classPath + @"\0001", Description = "AMD dGPU",
                Vendor = GpuVendor.Amd, DriverVersion = "1", MatchingDeviceId = @"PCI\VEN_1002&DEV_73FF&SUBSYS_17581025&REV_C1"
            }
        };

        var picked = GpuSelector.Pick(gpus, GpuVendor.Amd, @"PCI\VEN_1002&DEV_73FF&SUBSYS_17581025&REV_C1");
        Assert.Equal("AMD dGPU", picked!.Description);
        Assert.Equal("AMD iGPU", GpuSelector.Pick(gpus, GpuVendor.Amd)!.Description);
        Assert.Null(GpuSelector.Pick(gpus, GpuVendor.Nvidia));

        var item = new TuningDeltaItem
        {
            Id = "x", Vendor = GpuVendor.Amd, Kind = DeltaKind.OemOnly, Tier = SafetyTier.Recommended,
            Category = TuningCategory.DisplayAndPanel, Scope = "DEV", Root = "HKR", SubKey = "",
            ValueName = "DisableFBCSupport", ValueKind = RegistryValueKindEx.DWord, OemValue = "0x1",
            TargetHardwareId = @"PCI\VEN_1002&DEV_73FF&SUBSYS_17581025&REV_C1"
        };
        var target = RegistryTargetResolver.ResolveLiveTarget(item, gpus);
        Assert.Equal(classPath + @"\0001", target!.FullSubKeyPath);
    }

    [Fact]
    public void EscalationPresets_AgreeWithCuratedClassification()
    {
        var classifier = new SafetyClassifier();
        foreach (var preset in EscalationPresetCatalog.GetKnownSystemTweaksCatalog())
        {
            var cls = classifier.Classify(preset.Scope, preset.Root, preset.SubKey, preset.ValueName, preset.OemValue);
            Assert.True(cls.Tier == SafetyTier.Recommended, $"{preset.ValueName} is not whitelisted ({cls.Tier}).");
            Assert.True(cls.Category == preset.Category, $"{preset.ValueName}: preset {preset.Category} vs whitelist {cls.Category}.");
        }
    }

    [Fact]
    public void DualSameVendorGpus_PreserveSeparateProfileSectionsAndSnapshotDeltas()
    {
        const string igpuHwid = @"PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9";
        const string dgpuHwid = @"PCI\VEN_1002&DEV_73FF&SUBSYS_17581025&REV_C1";
        const string igpuClass = HardwareDetector.DisplayClassPath + @"\0000";
        const string dgpuClass = HardwareDetector.DisplayClassPath + @"\0001";

        var reg = new InMemoryRegistryStore();
        reg.SeedValue(RegistryHiveKind.Hklm, igpuClass, "DriverDesc", RegistryValueKindEx.String, "AMD iGPU");
        reg.SeedValue(RegistryHiveKind.Hklm, igpuClass, "MatchingDeviceId", RegistryValueKindEx.String, igpuHwid);
        reg.SeedValue(RegistryHiveKind.Hklm, igpuClass, "DriverVersion", RegistryValueKindEx.String, "32.0.1");
        reg.SeedValue(RegistryHiveKind.Hklm, igpuClass, "DisableFBCSupport", RegistryValueKindEx.DWord, "0x1");

        reg.SeedValue(RegistryHiveKind.Hklm, dgpuClass, "DriverDesc", RegistryValueKindEx.String, "AMD dGPU");
        reg.SeedValue(RegistryHiveKind.Hklm, dgpuClass, "MatchingDeviceId", RegistryValueKindEx.String, dgpuHwid);
        reg.SeedValue(RegistryHiveKind.Hklm, dgpuClass, "DriverVersion", RegistryValueKindEx.String, "32.0.2");
        reg.SeedValue(RegistryHiveKind.Hklm, dgpuClass, "DisableFBCSupport", RegistryValueKindEx.DWord, "0x0");

        var detector = new HardwareDetector(reg);
        var gpus = detector.DetectGpus();
        var pm = new ProfileManager(hardware: detector, registry: reg);

        var igpuDiff = new DiffResult
        {
            Vendor = GpuVendor.Amd, TargetHardwareId = igpuHwid, OemDriverVersion = "32.0.1",
            Items = [new TuningDeltaItem
            {
                Id = "igpu-fbc", Vendor = GpuVendor.Amd, Kind = DeltaKind.OemOnly, Tier = SafetyTier.Recommended,
                Category = TuningCategory.DisplayAndPanel, Scope = RegistryScopes.Device, Root = RegistryScopes.RootHkr,
                SubKey = "", ValueName = "DisableFBCSupport", ValueKind = RegistryValueKindEx.DWord, OemValue = "0x1", IsSelected = true
            }]
        };
        var dgpuDiff = new DiffResult
        {
            Vendor = GpuVendor.Amd, TargetHardwareId = dgpuHwid, OemDriverVersion = "32.0.2",
            Items = [new TuningDeltaItem
            {
                Id = "dgpu-fbc", Vendor = GpuVendor.Amd, Kind = DeltaKind.OemOnly, Tier = SafetyTier.Recommended,
                Category = TuningCategory.DisplayAndPanel, Scope = RegistryScopes.Device, Root = RegistryScopes.RootHkr,
                SubKey = "", ValueName = "DisableFBCSupport", ValueKind = RegistryValueKindEx.DWord, OemValue = "0x1", IsSelected = true
            }]
        };

        var profile = pm.CreateOrUpdateFromDiff(null, igpuDiff, gpus);
        profile = pm.CreateOrUpdateFromDiff(profile, dgpuDiff, gpus);

        Assert.Equal(2, profile.Gpus.Count);
        // Simulate legacy profile where item.TargetHardwareId was null -> EvaluateDrift hydrates from section.HardwareId
        foreach (var t in profile.Gpus.SelectMany(g => g.Tunings))
            t.TargetHardwareId = null;

        var drift = pm.EvaluateDrift(profile, gpus);
        Assert.Equal(1, drift.SyncedCount);
        Assert.Equal(1, drift.DriftedCount);

        // LiveSnapshotService preserves both AMD GPUs' deltas without overwriting one with the other
        var snapSvc = new LiveSnapshotService(registry: reg, hardware: detector, drsService: new FakeNvApiDrsService());
        var baseline = snapSvc.CaptureCurrentSystem("Dual AMD Baseline");
        reg.WriteValue(RegistryHiveKind.Hklm, igpuClass, "DisableFBCSupport", RegistryValueKindEx.DWord, "0x0");
        reg.WriteValue(RegistryHiveKind.Hklm, dgpuClass, "DisableFBCSupport", RegistryValueKindEx.DWord, "0x1");

        var snapDiff = snapSvc.CompareBaselineToCurrentLive(baseline, GpuVendor.Amd);
        var fbcDeltas = snapDiff.Items.Where(i => i.ValueName == "DisableFBCSupport").ToList();
        Assert.Equal(2, fbcDeltas.Count);
        Assert.Contains(fbcDeltas, d => d.TargetHardwareId == igpuHwid && d.OemValue == "0x1");
        Assert.Contains(fbcDeltas, d => d.TargetHardwareId == dgpuHwid && d.OemValue == "0x0");
    }
}
