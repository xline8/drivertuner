using System.Windows.Data;
using System.Windows.Threading;
using DriverTuner.App.Infrastructure;
using DriverTuner.App.ViewModels;
using DriverTuner.Core.Applier;
using DriverTuner.Core.Hardware;
using DriverTuner.Core.Models;
using DriverTuner.Core.Safety;
using DriverTuner.Core.Workflow;
using Xunit;

namespace DriverTuner.Core.Tests;

public sealed class PresentationViewModelTests
{
    private sealed class StubInteractionSeam : IAppInteractionSeam
    {
        public bool NavigatedToHistory { get; private set; }
        public bool NavigatedToBuildProfile { get; private set; }
        public string? LastOpenedFolder { get; private set; }

        public Task<bool> ConfirmAsync(string title, string message, string primaryButtonText, string cancelButtonText = "Cancel") =>
            Task.FromResult(true);

        public Task<bool> ConfirmApplyAsync(string title, string message, string primaryButtonText, object bindingSource) =>
            Task.FromResult(true);

        public Task ShowNoticeAsync(string title, string message, string closeButtonText = "Close") =>
            Task.CompletedTask;

        public string? BrowseFolder(string title) => null;
        public string? BrowseFile(string title, string filter, string? initialDirectory = null) => null;
        public void OpenFolder(string path) => LastOpenedFolder = path;
        public void NavigateToBuildProfile() => NavigatedToBuildProfile = true;
        public void NavigateToHistory() => NavigatedToHistory = true;

        public Task<(bool Kept, string Message)> ConfirmAsync(WatchdogSession session, ApplyResult applyResult) =>
            Task.FromResult((true, "Kept"));
    }

    private static TuningDeltaItem MakeTuning(string id, string valueName, string oemValue, GpuVendor vendor = GpuVendor.Amd) => new()
    {
        Id = id,
        Vendor = vendor,
        Kind = DeltaKind.OemOnly,
        Tier = SafetyTier.Recommended,
        Category = TuningCategory.DisplayAndPanel,
        Scope = "DEV",
        Root = "HKR",
        SubKey = string.Empty,
        ValueName = valueName,
        ValueKind = RegistryValueKindEx.DWord,
        OemValue = oemValue,
        RetailValue = "not set",
        IsSelected = true
    };

    [Fact]
    public void OemPatchGroup_DefaultsToZeroSelectedOptIn_AndComputesStatusBadges()
    {
        var items = new[]
        {
            MakeTuning("k1", "DalEnablePSR", "0x0"),
            MakeTuning("k2", "DisableFBCSupport", "0x1"),
            MakeTuning("k3", "GXODisablePFREQCHG", "0x1")
        };
        var statuses = new Dictionary<string, DriftStatus>(StringComparer.OrdinalIgnoreCase)
        {
            ["k1"] = DriftStatus.Synced,
            ["k2"] = DriftStatus.Missing,
            ["k3"] = DriftStatus.Drifted
        };

        int selectionNotifications = 0;
        var group = new OemPatchGroup("AMD Radeon Graphics", items, statuses, () => selectionNotifications++);

        // Opt-in manual default: 0 checked initially even though saved profile Item.IsSelected is true
        Assert.Equal(0, group.SelectedCount);
        Assert.All(group.Items, r => Assert.False(r.IsSelected));
        Assert.All(items, i => Assert.True(i.IsSelected));

        // Status counters & per-GPU badge
        Assert.Equal(1, group.ActiveCount);
        Assert.Equal(1, group.MissingCount);
        Assert.Equal(1, group.ChangedCount);
        Assert.Equal(2, group.PendingCount);
        Assert.True(group.HasPending);
        Assert.Equal("Needs attention", group.GpuStatusBadgeText);

        // SelectPendingOnly checks Missing + Changed
        group.SelectPendingOnly();
        Assert.Equal(2, group.SelectedCount);
        Assert.Equal(1, selectionNotifications);
        Assert.False(group.Items[0].IsSelected);
        Assert.True(group.Items[1].IsSelected);
        Assert.True(group.Items[2].IsSelected);

        // Toggle expand command
        Assert.False(group.IsExpanded);
        group.ToggleExpandCommand.Execute(null);
        Assert.True(group.IsExpanded);
    }

    [Fact]
    public void BackupHistoryEntry_FormatsIncludedSettingsDisclosureTruthfully()
    {
        var manifest = new BackupManifest
        {
            Description = "Apply OEM profile",
            RestorePointCreated = true,
            Entries =
            [
                new BackupEntry
                {
                    RegistryHive = RegistryHiveKind.Hklm,
                    FullSubKeyPath = @"SYSTEM\CurrentControlSet\Control\Class\0001",
                    ValueName = "EnableUlps",
                    ExistedBefore = true,
                    PreviousKind = RegistryValueKindEx.DWord,
                    PreviousValue = "0x1",
                    AppliedKind = RegistryValueKindEx.DWord,
                    AppliedValue = "0x0"
                },
                new BackupEntry
                {
                    RegistryHive = RegistryHiveKind.Hklm,
                    FullSubKeyPath = @"SOFTWARE\Microsoft\Windows\Dwm",
                    ValueName = "OverlayTestMode",
                    ExistedBefore = false,
                    AppliedKind = RegistryValueKindEx.DWord,
                    AppliedValue = "0x5"
                }
            ]
        };

        var entry = new BackupHistoryEntry(manifest, @"C:\Backups");

        Assert.Equal("Included settings (2)", entry.IncludedSettingsHeader);
        Assert.Contains("2 saved settings", entry.SummarySubtitle);
        Assert.Contains("Restore point created", entry.SummarySubtitle);
        Assert.Equal(2, entry.Entries.Count);
        Assert.Contains("Restores 0x1", entry.Entries[0].RestoreSummary);
        Assert.Contains("Removes key", entry.Entries[1].RestoreSummary);
        Assert.False(entry.IsExpanded);
        entry.ToggleExpandCommand.Execute(null);
        Assert.True(entry.IsExpanded);
    }

    [Fact]
    public async Task MainViewModel_HomeStatusFilterExpandAllAndOptionalGroups_WorkEndToEnd()
    {
        var tmpRoot = Path.Combine(Path.GetTempPath(), "DriverTunerVmTest_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var reg = new InMemoryRegistryStore();
            reg.SeedValue(RegistryHiveKind.Hklm, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", RegistryValueKindEx.String, "26300");
            const string amdClass = HardwareDetector.DisplayClassPath + @"\0001";
            reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "DriverDesc", RegistryValueKindEx.String, "AMD Radeon Graphics");
            reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "MatchingDeviceId", RegistryValueKindEx.String, @"PCI\VEN_1002&DEV_1681&SUBSYS_17581025");
            reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "DriverVersion", RegistryValueKindEx.String, "32.0.11038.15002");
            reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "GXODisablePFREQCHG", RegistryValueKindEx.DWord, "0x1");

            var workspace = new DriverTunerWorkspace(
                registry: reg,
                systemEffects: new FakeSystemEffects(),
                processRunner: new ScriptedProcessRunner((_, _) => new DriverTuner.Core.Infrastructure.ProcessResult(0, string.Empty, string.Empty)),
                drsService: new FakeNvApiDrsService(),
                dataRootDirectory: tmpRoot);

            var profile = new DriverProfile
            {
                Name = "Test OEM Profile",
                SubsystemId = "17581025",
                Gpus =
                [
                    new GpuProfileSection
                    {
                        Vendor = GpuVendor.Amd,
                        HardwareId = @"PCI\VEN_1002&DEV_1681&SUBSYS_17581025",
                        LastAppliedDriverVersion = "32.0.11038.15002",
                        Tunings =
                        [
                            MakeTuning("1", "GXODisablePFREQCHG", "0x1"),
                            MakeTuning("2", "DisableFBCSupport", "0x1")
                        ]
                    }
                ]
            };
            workspace.SaveProfile(profile);

            var seam = new StubInteractionSeam();
            var vm = new MainViewModel(seam, action => action(), workspace);

            // Optional overrides grouped cleanly
            Assert.True(vm.OptionalOverrideGroups.Count >= 3);
            Assert.Equal(0, vm.SelectedOptionalOverrideCount);
            Assert.False(vm.CanApplyOptionalOverrides);
            vm.OptionalOverrideGroups[0].Items[0].IsSelected = true;
            Assert.Equal(1, vm.SelectedOptionalOverrideCount);
            Assert.True(vm.CanApplyOptionalOverrides);

            await vm.InitializeAsync();

            Assert.True(vm.HasActiveProfile);
            Assert.Single(vm.ActivePatchGroups);
            Assert.Equal("1 of 2 settings match", vm.ProfileMatchCounterText);
            Assert.Equal(0, vm.SelectedActivePatchCount);
            Assert.Equal("0 settings selected", vm.SelectedCountText);
            Assert.Equal("All (2)", vm.AllFilterLabel);
            Assert.Equal("Active (1)", vm.ActiveFilterLabel);
            Assert.Equal("Missing (1)", vm.MissingFilterLabel);
            Assert.Equal("Changed (0)", vm.ChangedFilterLabel);

            // Expand / Collapse all
            vm.ExpandAllGroupsCommand.Execute(null);
            Assert.All(vm.ActivePatchGroups, g => Assert.True(g.IsExpanded));
            vm.CollapseAllGroupsCommand.Execute(null);
            Assert.All(vm.ActivePatchGroups, g => Assert.False(g.IsExpanded));

            // Status filter to Missing shows only 1 item
            vm.HomeStatusFilter = HomePatchStatusFilter.Missing;
            var view = CollectionViewSource.GetDefaultView(vm.ActivePatchGroups[0].Items);
            Assert.Single(view.Cast<OemPatchRow>());

            // View History navigation button
            vm.OpenHistoryCommand.Execute(null);
            Assert.True(seam.NavigatedToHistory);
        }
        finally
        {
            if (Directory.Exists(tmpRoot))
                Directory.Delete(tmpRoot, recursive: true);
        }
    }

    private static void RunOnStaDispatcher(Func<Action<Action>, Task> testBody)
    {
        Exception? testError = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            var frame = new DispatcherFrame();

            async void Run()
            {
                try
                {
                    await testBody(action => dispatcher.Invoke(action));
                }
                catch (Exception ex)
                {
                    testError = ex;
                }
                finally
                {
                    frame.Continue = false;
                }
            }

            Run();
            Dispatcher.PushFrame(frame);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (testError is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(testError).Throw();
    }

    [Fact]
    public void DiffWorkspaceViewModel_ExposesStepHeadersCanRunAndAutoSwitchesNonEmptyTier() =>
        RunOnStaDispatcher(RunDiffWorkspaceViewModelAssertionsAsync);

    private static async Task RunDiffWorkspaceViewModelAssertionsAsync(Action<Action> uiDispatch)
    {
        var tmpRoot = Path.Combine(Path.GetTempPath(), "DriverTunerDiffVmTest_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var reg = new InMemoryRegistryStore();
            reg.SeedValue(RegistryHiveKind.Hklm, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", RegistryValueKindEx.String, "26300");
            const string amdClass = HardwareDetector.DisplayClassPath + @"\0001";
            reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "DriverDesc", RegistryValueKindEx.String, "AMD Radeon Graphics");
            reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "MatchingDeviceId", RegistryValueKindEx.String, @"PCI\VEN_1002&DEV_1681&SUBSYS_17581025");
            reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "DriverVersion", RegistryValueKindEx.String, "32.0.11038.15002");
            reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "UnknownOemCustomKey", RegistryValueKindEx.DWord, "0x1");

            var workspace = new DriverTunerWorkspace(
                registry: reg,
                systemEffects: new FakeSystemEffects(),
                processRunner: new ScriptedProcessRunner((_, _) => new DriverTuner.Core.Infrastructure.ProcessResult(0, string.Empty, string.Empty)),
                drsService: new FakeNvApiDrsService(),
                dataRootDirectory: tmpRoot);

            var (_, snapshotPath) = workspace.CaptureLiveSnapshot("Baseline");

            // Remove the custom key from live registry so snapshot diff yields an Advanced (unclassified) item only
            reg.DeleteValue(RegistryHiveKind.Hklm, amdClass, "UnknownOemCustomKey");

            var seam = new StubInteractionSeam();
            var vm = new MainViewModel(seam, uiDispatch, workspace);

            // Non-empty step 2 tab headers before compare
            Assert.False(string.IsNullOrWhiteSpace(vm.Diff.RecommendedTabHeader));
            Assert.False(string.IsNullOrWhiteSpace(vm.Diff.AdvancedTabHeader));
            Assert.False(string.IsNullOrWhiteSpace(vm.Diff.BlockedTabHeader));

            // CanRunDiff reacts to both paths
            vm.Diff.OemSourcePath = string.Empty;
            vm.Diff.RetailSourcePath = string.Empty;
            Assert.False(vm.Diff.CanRunDiff);
            vm.Diff.OemSourcePath = @"C:\OEM";
            Assert.False(vm.Diff.CanRunDiff);
            vm.Diff.RetailSourcePath = @"C:\Retail\driver.exe";
            Assert.True(vm.Diff.CanRunDiff);
            Assert.False(vm.Diff.HasCompletedDiff);
            Assert.False(vm.Diff.CanSaveOrApplyDiff);

            // Running snapshot diff populates AdvancedItems and auto-switches tier when RecommendedItems is empty
            var ok = await vm.Diff.RunLiveSnapshotDiffAsync(snapshotPath);
            Assert.True(ok);
            Assert.True(vm.Diff.HasCompletedDiff);
            Assert.True(vm.Diff.HasDiffResults);
            Assert.True(vm.Diff.CanSaveOrApplyDiff);
            Assert.Empty(vm.Diff.RecommendedItems);
            Assert.NotEmpty(vm.Diff.AdvancedItems);
            Assert.Equal(SafetyTier.Advanced, vm.Diff.SelectedDiffTier);
            Assert.Contains("UnknownOemCustomKey", vm.Diff.SelectedItemInspectorText);
            Assert.Contains("unclassified", vm.Diff.DiffSummary, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tmpRoot))
                Directory.Delete(tmpRoot, recursive: true);
        }
    }

    [Fact]
    public void SnapshotsToolsViewModel_ListsValidSnapshotsIgnoresStrayJsonAndCompares() =>
        RunOnStaDispatcher(RunSnapshotsToolsViewModelAssertionsAsync);

    private static async Task RunSnapshotsToolsViewModelAssertionsAsync(Action<Action> uiDispatch)
    {
        var tmpRoot = Path.Combine(Path.GetTempPath(), "DriverTunerToolsVmTest_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var reg = new InMemoryRegistryStore();
            reg.SeedValue(RegistryHiveKind.Hklm, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", RegistryValueKindEx.String, "26300");
            const string amdClass = HardwareDetector.DisplayClassPath + @"\0001";
            reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "DriverDesc", RegistryValueKindEx.String, "AMD Radeon Graphics");
            reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "MatchingDeviceId", RegistryValueKindEx.String, @"PCI\VEN_1002&DEV_1681&SUBSYS_17581025");
            reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "DriverVersion", RegistryValueKindEx.String, "32.0.11038.15002");
            reg.SeedValue(RegistryHiveKind.Hklm, amdClass, "DisableFBCSupport", RegistryValueKindEx.DWord, "0x1");

            var workspace = new DriverTunerWorkspace(
                registry: reg,
                systemEffects: new FakeSystemEffects(),
                processRunner: new ScriptedProcessRunner((_, _) => new DriverTuner.Core.Infrastructure.ProcessResult(0, string.Empty, string.Empty)),
                drsService: new FakeNvApiDrsService(),
                dataRootDirectory: tmpRoot);

            workspace.CaptureLiveSnapshot("Factory Baseline");
            // Stray non-snapshot JSON in the snapshots folder must be ignored by ListSnapshots()
            File.WriteAllText(Path.Combine(workspace.SnapshotsDirectory, "not-a-snapshot.json"), "{}");

            reg.DeleteValue(RegistryHiveKind.Hklm, amdClass, "DisableFBCSupport");

            var vm = new MainViewModel(new StubInteractionSeam(), uiDispatch, workspace);
            await vm.InitializeAsync();

            var snap = Assert.Single(vm.Tools.SavedSnapshots);
            Assert.StartsWith("Factory Baseline (", snap.DisplayName);
            Assert.True(vm.Tools.CanCompareSelectedSnapshot);

            await vm.Tools.CompareSelectedSnapshotAsync();

            Assert.True(vm.Tools.HasLastSnapshotDiffSummary);
            Assert.Contains("Factory Baseline", vm.Tools.LastSnapshotDiffSummary);
            Assert.Contains("1 included", vm.Tools.LastSnapshotDiffSummary);
        }
        finally
        {
            if (Directory.Exists(tmpRoot))
                Directory.Delete(tmpRoot, recursive: true);
        }
    }
}
