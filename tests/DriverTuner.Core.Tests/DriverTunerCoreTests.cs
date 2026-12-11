using System.Text;
using DriverTuner.Core.Applier;
using DriverTuner.Core.DiffEngine;
using DriverTuner.Core.ExtensionInf;
using DriverTuner.Core.InfParser;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;
using DriverTuner.Core.Profiles;
using DriverTuner.Core.Safety;
using Xunit;

namespace DriverTuner.Core.Tests;

public sealed class DriverTunerCoreTests
{
    [Fact]
    public void InfDocument_PicksHighestMatchingOsTargetAndExpandsStrings()
    {
        const string sampleInf = """
            [Version]
            Signature="$Windows NT$"
            Class=Display
            DriverVer=03/01/2026, 32.0.15.6214

            [Manufacturer]
            %NV% = NVIDIA_Devices, NTamd64.10.0...17134, NTamd64.10.0...26200

            [NVIDIA_Devices.NTamd64.10.0...17134]
            %DEV1% = SectionOld, PCI\VEN_10DE&DEV_25AC&SUBSYS_17581025

            [NVIDIA_Devices.NTamd64.10.0...26200]
            %DEV1% = SectionNew, PCI\VEN_10DE&DEV_25AC&SUBSYS_17581025

            [SectionNew]
            AddReg = AddReg_Main

            [AddReg_Main]
            HKR,,VarBusLinkWidth,%REG_DWORD%,0 ; keep PCIe width locked
            HKR,,MonitorCapabilityList,%REG_MULTI_SZ%,"ACR,2A1,71;"
            HKR,,MonitorCapabilityList,%REG_SZ_APPEND%,"ACR,0126,70;"

            [Strings]
            NV = "NVIDIA"
            DEV1 = "NVIDIA GeForce RTX 3050 6GB Laptop GPU"
            REG_DWORD = 0x00010001
            REG_MULTI_SZ = 0x00010000
            REG_SZ_APPEND = 0x00010008
            """;

        var doc = InfDocument.ParseText(sampleInf);
        var matchWin11 = doc.FindBestMatchForHardwareId(@"PCI\VEN_10DE&DEV_25AC&SUBSYS_17581025", windowsBuildNumber: 26200);
        var matchWin10 = doc.FindBestMatchForHardwareId(@"PCI\VEN_10DE&DEV_25AC&SUBSYS_17581025", windowsBuildNumber: 19045);

        Assert.NotNull(matchWin11);
        Assert.Equal("SectionNew", matchWin11!.InstallSectionName);
        Assert.NotNull(matchWin10);
        Assert.Equal("SectionOld", matchWin10!.InstallSectionName);

        var (entries, _, _) = doc.ExtractInstallRegistry("SectionNew");
        Assert.Equal("0x0", entries["DEV|HKR||VarBusLinkWidth"].NormalizedValue);
        Assert.Equal("ACR,2A1,71; | ACR,0126,70;", entries["DEV|HKR||MonitorCapabilityList"].NormalizedValue);
    }

    [Theory]
    [InlineData("DEV", "HKR", "", "DriverVersion", "32.0.11038.15002")]
    [InlineData("DEV", "HKR", "", "UserModeDriverName", @"%13%\B410510\amdxx64.dll")]
    [InlineData("DEV", "HKR", "", "VulkanDriverName", @"%13%\B410510\amd-vulkan64.json")]
    [InlineData("DEV", "HKCR", @"CLSID\{5FD65104}\InProcServer32", "", @"%13%\amdh265enc64.dll")]
    [InlineData("DEV", "HKR", @"CopyToVmOverwrite", "AMDOpenGL", @"B410510\atio6axx.dll")]
    [InlineData("DEV", "HKR", "", "CommitHash", "210629fd3351cb1f")]
    public void SafetyClassifier_StrictlyBlocksProtectedDriverKeys(
        string scope, string root, string subkey, string name, string val)
    {
        var classifier = new SafetyClassifier();
        var result = classifier.Classify(scope, root, subkey, name, val);

        Assert.Equal(SafetyTier.Blocked, result.Tier);
        Assert.Equal(TuningCategory.BlockedSystem, result.Category);
        Assert.False(string.IsNullOrWhiteSpace(result.BlockReason));
    }

    [Theory]
    [InlineData("DEV", "HKR", "", "GXODisablePFREQCHG", "0x1", TuningCategory.PowerAndClocks, false)]
    [InlineData("DEV", "HKR", "", "DisableFBCSupport", "0x1", TuningCategory.DisplayAndPanel, false)]
    [InlineData("DEV", "HKR", "", "BDE8A7E97EEFDAEFFD36", "75,52,08,8D", TuningCategory.DisplayAndPanel, false)]
    [InlineData("SVC:nvlddmkm", "HKR", "FTS", "EnableDDC15", "0x0", TuningCategory.ServiceTweaks, true)]
    [InlineData("SYS", "HKLM", @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", "0x5", TuningCategory.SystemTweaks, true)]
    public void SafetyClassifier_ClassifiesCuratedWhitelistAsRecommended(
        string scope, string root, string subkey, string name, string val,
        TuningCategory expectedCategory, bool expectedReboot)
    {
        var classifier = new SafetyClassifier();
        var result = classifier.Classify(scope, root, subkey, name, val);

        Assert.Equal(SafetyTier.Recommended, result.Tier);
        Assert.Equal(expectedCategory, result.Category);
        Assert.Equal(expectedReboot, result.RequiresReboot);
    }

    [Fact]
    public void SafetyClassifier_RoutesUnknownKeysToAdvancedOptIn()
    {
        var classifier = new SafetyClassifier();
        var result = classifier.Classify("DEV", "HKR", "", "SomeUnknownOemExperimentFlag", "0x1");

        Assert.Equal(SafetyTier.Advanced, result.Tier);
    }

    [Fact]
    public void DiffEngine_NormalizesNvidiaParametersSubkeyAndAmdExtensionInf()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "DriverTunerTest_" + Guid.NewGuid().ToString("N")[..8]);
        var oemDir = Path.Combine(tmp, "oem");
        var retDir = Path.Combine(tmp, "ret");
        Directory.CreateDirectory(oemDir);
        Directory.CreateDirectory(retDir);

        try
        {
            File.WriteAllText(Path.Combine(oemDir, "nv_oem.inf"), """
                [Version]
                Signature="$Windows NT$"
                Class=Display
                DriverVer=03/01/2024, 31.0.15.5176
                [Manufacturer]
                %NV% = NV_Dev, NTamd64.10.0...17134
                [NV_Dev.NTamd64.10.0...17134]
                %GPU% = Sec1, PCI\VEN_10DE&DEV_25AC&SUBSYS_17581025
                [Sec1]
                AddReg = BaseReg
                [Sec1.Services]
                AddService = nvlddmkm, 0x2, Svc1
                [BaseReg]
                HKR,,VarBusLinkWidth,0x00010001,0
                HKR,,UserModeDriverName,0x00010000,"%13%\nvldumdx.dll"
                [Svc1]
                AddReg = SvcReg
                [SvcReg]
                HKR,"FTS",EnableDDC15,0x00010001,0
                HKR,"FTS",EnableGR999,0x00010001,1
                [Strings]
                NV="NVIDIA"
                GPU="RTX 3050"
                """);

            File.WriteAllText(Path.Combine(retDir, "nv_ret.inf"), """
                [Version]
                Signature="$Windows NT$"
                Class=Display
                DriverVer=03/01/2026, 32.0.15.6214
                [Manufacturer]
                %NV% = NV_Dev, NTamd64.10.0...26200
                [NV_Dev.NTamd64.10.0...26200]
                %GPU% = Sec2, PCI\VEN_10DE&DEV_25AC&SUBSYS_17581025
                [Sec2]
                AddReg = BaseReg
                [Sec2.Services]
                AddService = nvlddmkm, 0x2, Svc2
                [BaseReg]
                HKR,,VarBusLinkWidth,0x00010001,0
                HKR,,UserModeDriverName,0x00010000,"%13%\nvldumdx_new.dll"
                [Svc2]
                AddReg = SvcReg
                [SvcReg]
                HKR,"Parameters\FTS",EnableDDC15,0x00010001,1
                [Strings]
                NV="NVIDIA"
                GPU="RTX 3050"
                """);

            var engine = new DriverDiffEngine();
            var diff = engine.ComparePackages(GpuVendor.Nvidia, @"PCI\VEN_10DE&DEV_25AC&SUBSYS_17581025", oemDir, retDir, 26200);

            var ddc15 = diff.Items.SingleOrDefault(i => i.ValueName == "EnableDDC15");
            Assert.NotNull(ddc15);
            Assert.Equal(DeltaKind.Changed, ddc15!.Kind);
            Assert.Equal(SafetyTier.Recommended, ddc15.Tier);
            Assert.Equal("0x0", ddc15.OemValue);
            Assert.Equal("0x1", ddc15.RetailValue);
            Assert.Equal("FTS", ddc15.SubKey);

            // VarBusLinkWidth is identical (0 == 0), so should NOT appear in delta
            Assert.DoesNotContain(diff.Items, i => i.ValueName == "VarBusLinkWidth");

            // EnableGR999 is unclassified OEM-only -> Advanced (unchecked by default)
            var gr999 = diff.Items.SingleOrDefault(i => i.ValueName == "EnableGR999");
            Assert.NotNull(gr999);
            Assert.Equal(SafetyTier.Advanced, gr999!.Tier);
            Assert.False(gr999.IsSelected);

            // UserModeDriverName changed -> strictly Blocked
            var umd = diff.Items.SingleOrDefault(i => i.ValueName == "UserModeDriverName");
            Assert.NotNull(umd);
            Assert.Equal(SafetyTier.Blocked, umd!.Tier);
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task SafeTuningApplier_DryRun_EnforcesBlocklistEvenIfForcedSelected()
    {
        var applier = new SafeTuningApplier();
        var fakeGpus = new List<GpuDeviceInfo>
        {
            new()
            {
                ClassKeyIndex = "0001",
                ClassRegistryPath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\0001",
                Description = "AMD Radeon(TM) Graphics",
                Vendor = GpuVendor.Amd,
                DriverVersion = "32.0.15000.0",
                MatchingDeviceId = @"PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9",
                ActiveServiceName = "amduw23g-206089-9b4af6e9"
            }
        };

        var items = new List<TuningDeltaItem>
        {
            new()
            {
                Id = "bad",
                Vendor = GpuVendor.Amd,
                Kind = DeltaKind.Changed,
                Tier = SafetyTier.Recommended, // Deliberately forged tier
                Category = TuningCategory.DisplayAndPanel,
                Scope = "DEV",
                Root = "HKR",
                SubKey = "",
                ValueName = "UserModeDriverName",
                ValueKind = RegistryValueKindEx.MultiString,
                OemValue = @"%13%\B410510\amdxx64.dll",
                IsSelected = true
            },
            new()
            {
                Id = "good",
                Vendor = GpuVendor.Amd,
                Kind = DeltaKind.OemOnly,
                Tier = SafetyTier.Recommended,
                Category = TuningCategory.PowerAndClocks,
                Scope = "DEV",
                Root = "HKR",
                SubKey = "",
                ValueName = "GXODisablePFREQCHG",
                ValueKind = RegistryValueKindEx.DWord,
                OemValue = "0x1",
                IsSelected = true
            }
        };

        var (res, watchdog) = await applier.ApplyAsync(items, fakeGpus, dryRun: true);
        Assert.True(res.Success);
        Assert.True(res.WasDryRun);
        Assert.Null(watchdog);
        Assert.Equal(1, res.AppliedCount);
        Assert.Equal(1, res.SkippedBlockedCount);
    }

    [Fact]
    public void DiscoverOemExtensions_ParsesUtf16LeExtensionInfCleanly()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "DriverTunerUtf16_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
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
                "%AMD1681%" = ati2mtag_Rembrandt, PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9

                [Strings]
                ATI = "AMD"
                AMD1681 = "AMD Radeon(TM) Graphics"
                """;

            File.WriteAllText(Path.Combine(tmp, "amduw23e.inf"), extInf, Encoding.Unicode);

            var extMgr = new ExtensionInfManager();
            var found = extMgr.DiscoverOemExtensions(tmp, "17581025", windowsBuildNumber: 26300);

            var ext = Assert.Single(found);
            Assert.Equal(ExtensionCategory.Display, ext.Category);
            Assert.Equal("{07A2A561-D001-4503-B239-EF2FE0379EFB}", ext.ExtensionId);
            Assert.Contains(@"PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9", ext.MatchedHardwareIds);
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void RegistryTargetResolver_HandlesNvidiaParametersSubkeyAndAmdVersionedService()
    {
        var liveGpus = new List<GpuDeviceInfo>
        {
            new()
            {
                ClassKeyIndex = "0000",
                ClassRegistryPath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\0000",
                Description = "NVIDIA RTX 3050",
                Vendor = GpuVendor.Nvidia,
                DriverVersion = "32.0.16.2147",
                MatchingDeviceId = @"PCI\VEN_10DE&DEV_25AC&SUBSYS_17581025",
                ActiveServiceName = "nvlddmkm",
                UsesParametersSubkey = true
            },
            new()
            {
                ClassKeyIndex = "0001",
                ClassRegistryPath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\0001",
                Description = "AMD Radeon(TM) Graphics",
                Vendor = GpuVendor.Amd,
                DriverVersion = "32.0.21045.29003",
                MatchingDeviceId = @"PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9",
                ActiveServiceName = "amduw23g-206089-9b4af6e9"
            }
        };

        var nvSvcItem = new TuningDeltaItem
        {
            Id = "nv-ddc15",
            Vendor = GpuVendor.Nvidia,
            Kind = DeltaKind.Changed,
            Tier = SafetyTier.Recommended,
            Category = TuningCategory.ServiceTweaks,
            Scope = "SVC:nvlddmkm",
            Root = "HKR",
            SubKey = "FTS",
            ValueName = "EnableDDC15",
            ValueKind = RegistryValueKindEx.DWord,
            OemValue = "0x0"
        };

        var amdSvcItem = new TuningDeltaItem
        {
            Id = "amd-svc",
            Vendor = GpuVendor.Amd,
            Kind = DeltaKind.OemOnly,
            Tier = SafetyTier.Advanced,
            Category = TuningCategory.ServiceTweaks,
            Scope = "SVC:amduw23g",
            Root = "HKR",
            SubKey = "Parameters",
            ValueName = "DmaRemappingCompatible",
            ValueKind = RegistryValueKindEx.DWord,
            OemValue = "0x3"
        };

        var nvTarget = RegistryTargetResolver.ResolveLiveTarget(nvSvcItem, liveGpus);
        var amdTarget = RegistryTargetResolver.ResolveLiveTarget(amdSvcItem, liveGpus);

        Assert.NotNull(nvTarget);
        Assert.Equal(@"SYSTEM\CurrentControlSet\Services\nvlddmkm\Parameters\FTS", nvTarget!.FullSubKeyPath);
        Assert.NotNull(amdTarget);
        Assert.Equal(@"SYSTEM\CurrentControlSet\Services\amduw23g-206089-9b4af6e9\Parameters", amdTarget!.FullSubKeyPath);
    }

    [Fact]
    public void RegistryCodec_FormatsRegFileTypesAccurately()
    {
        Assert.Equal("dword:0000003c", RegistryCodec.FormatRegFileValue(RegistryValueKindEx.DWord, "0x3c"));
        Assert.Equal("hex:75,52,08,8d", RegistryCodec.FormatRegFileValue(RegistryValueKindEx.Binary, "75,52,08,8D"));
        Assert.Equal("\"false\"", RegistryCodec.FormatRegFileValue(RegistryValueKindEx.String, "false"));
    }

    [Fact]
    public void ProfileManager_RecordSuccessfulApplyUpdatesDriverVersion()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "DriverTunerProf_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var pm = new ProfileManager(profilesDirectory: tmp);
            var profile = new DriverProfile
            {
                Name = "Test",
                SubsystemId = "17581025",
                Gpus =
                [
                    new GpuProfileSection
                    {
                        Vendor = GpuVendor.Nvidia,
                        HardwareId = @"PCI\VEN_10DE&DEV_25AC&SUBSYS_17581025",
                        OemDriverVersion = "31.0.15.5176",
                        LastAppliedDriverVersion = "31.0.15.5176"
                    }
                ]
            };

            var newLive = new List<GpuDeviceInfo>
            {
                new()
                {
                    ClassKeyIndex = "0000",
                    ClassRegistryPath = "unused",
                    Description = "RTX 3050",
                    Vendor = GpuVendor.Nvidia,
                    DriverVersion = "32.0.16.2147",
                    MatchingDeviceId = @"PCI\VEN_10DE&DEV_25AC&SUBSYS_17581025"
                }
            };

            var savedPath = pm.RecordSuccessfulApply(profile, newLive);
            var reloaded = pm.LoadProfile(savedPath);

            Assert.NotNull(reloaded);
            Assert.Equal("32.0.16.2147", reloaded!.Gpus[0].LastAppliedDriverVersion);
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void LiveSnapshotService_DiffDetectsMissingAndChangedRuntimeKeys()
    {
        var baseline = new LiveRegistrySnapshot
        {
            Label = "Pure OEM",
            Entries =
            [
                new LiveRegistryValueRecord
                {
                    Vendor = GpuVendor.Nvidia, Scope = "DEV", Root = "HKR", SubKey = "",
                    ValueName = "EnableDynamicPstate", ValueKind = RegistryValueKindEx.DWord, FormattedValue = "0x0"
                },
                new LiveRegistryValueRecord
                {
                    Vendor = GpuVendor.Nvidia, Scope = "DEV", Root = "HKR", SubKey = "",
                    ValueName = "DriverVersion", ValueKind = RegistryValueKindEx.String, FormattedValue = "31.0.15.5176"
                },
                new LiveRegistryValueRecord
                {
                    Vendor = GpuVendor.Nvidia, Scope = "SVC:nvlddmkm", Root = "HKR", SubKey = "FTS",
                    ValueName = "EnableDDC15", ValueKind = RegistryValueKindEx.DWord, FormattedValue = "0x0"
                }
            ]
        };

        var current = new LiveRegistrySnapshot
        {
            Label = "Retail 621.47",
            Entries =
            [
                new LiveRegistryValueRecord
                {
                    Vendor = GpuVendor.Nvidia, Scope = "DEV", Root = "HKR", SubKey = "",
                    ValueName = "DriverVersion", ValueKind = RegistryValueKindEx.String, FormattedValue = "32.0.16.2147"
                },
                new LiveRegistryValueRecord
                {
                    Vendor = GpuVendor.Nvidia, Scope = "SVC:nvlddmkm", Root = "HKR", SubKey = "FTS",
                    ValueName = "EnableDDC15", ValueKind = RegistryValueKindEx.DWord, FormattedValue = "0x1"
                }
            ]
        };

        var svc = new LiveSnapshotService();
        var diff = svc.CompareBaselineToCurrentLive(baseline, GpuVendor.Nvidia, currentOverride: current);

        Assert.Equal(2, diff.RecommendedCount);
        Assert.Equal(1, diff.BlockedCount);
        Assert.Contains(diff.Items, i => i.ValueName == "EnableDynamicPstate" && i.Kind == DeltaKind.OemOnly && i.Tier == SafetyTier.Recommended);
        Assert.Contains(diff.Items, i => i.ValueName == "EnableDDC15" && i.Kind == DeltaKind.Changed && i.Tier == SafetyTier.Recommended);
        Assert.Contains(diff.Items, i => i.ValueName == "DriverVersion" && i.Tier == SafetyTier.Blocked);
    }

    [Fact]
    public void SafetyClassifier_EscalationPacksAreOptInAndWatchdogDummyIsSafe()
    {
        var classifier = new SafetyClassifier();
        var catalog = EscalationPresetCatalog.GetKnownSystemTweaksCatalog();

        Assert.True(catalog.Count >= 10);
        Assert.All(catalog, item => Assert.False(item.IsSelected));
        Assert.Contains(catalog, i => i.ValueName == "OverlayTestMode");
        Assert.Contains(catalog, i => i.ValueName == "DalEnablePSR");
        Assert.Contains(catalog, i => i.ValueName == "StutterMode");
        Assert.Contains(catalog, i => i.ValueName == "EnableDynamicPstate");
        Assert.Contains(catalog, i => i.ValueName == "PerfLevelSrc");

        var dummy = EscalationPresetCatalog.CreateSafeWatchdogTestItem(GpuVendor.Amd);
        Assert.False(classifier.IsStrictlyBlocked(dummy));
        Assert.False(dummy.RequiresReboot);
    }
}
