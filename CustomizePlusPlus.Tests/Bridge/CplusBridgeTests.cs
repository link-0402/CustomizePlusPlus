using System.Numerics;
using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Events;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.Templates.Data;
using CustomizePlusPlus.Templates.Events;
using Xunit;

namespace CustomizePlusPlus.Tests.Bridge;

/// <summary> The bridge and the template mirror while Customize+ isn't there: empty lists, every write refused, nothing thrown. </summary>
public class CplusBridgeTests
{
    private static readonly Luna.MainLogger Log = new("CustomizePlusPlus.Tests");

    private static CplusBridge NotLoaded()
        => CplusBridge.ForLocator(new CplusLocator(() => [], null, () => false), action => action(), null);

    [Fact]
    public void WithoutCustomizePlus_TheBridgeIsNotLoaded_AndSaysWhy()
    {
        var bridge = NotLoaded();

        Assert.Equal(CplusBridgeState.NotLoaded, bridge.State);
        Assert.False(bridge.IsReady);
        Assert.StartsWith("Customize+ is still loading", bridge.FailureReason);
        Assert.Null(bridge.Version);
        Assert.Empty(bridge.MissingMembers);
    }

    [Fact]
    public void WithoutCustomizePlus_ReadsAreEmpty()
    {
        var bridge = NotLoaded();

        //gone, not failed: empty lists and found-nothing, which empty the mirrors
        Assert.Empty(bridge.ReadTemplates()!);
        Assert.Empty(bridge.ReadProfiles()!);
        Assert.Empty(bridge.ReadTemplateStamps()!);
        Assert.Empty(bridge.ReadProfileStamps()!);
        Assert.True(bridge.TryReadTemplate(Guid.NewGuid(), out var template));
        Assert.Null(template);
        Assert.True(bridge.TryReadProfile(Guid.NewGuid(), out var profile));
        Assert.Null(profile);
        Assert.True(bridge.TryReadDefaults(out var defaults));
        Assert.Equal((null, null), defaults);
    }

    [Fact]
    public void WithoutCustomizePlus_EveryWriteFails()
    {
        ICplusWrites writes = NotLoaded();
        var id = Guid.NewGuid();
        var bones = new Dictionary<string, BoneTransform> { ["j_mune_l"] = new() { Scaling = new Vector3(1.2f, 1, 1) } };
        var actor = new CplusActorData(1, "Alice Example", 40, 1, 0);

        Assert.Null(writes.CreateTemplate("T", bones, true));
        Assert.Null(writes.CloneTemplate(id, "T", true));
        Assert.Null(writes.CreateProfile("P", true));
        Assert.Null(writes.CloneProfile(id, "P", true));
        Assert.All(new[]
        {
            writes.RenameTemplate(id, "T"), writes.DeleteTemplate(id), writes.SetTemplateWriteProtection(id, true),
            writes.SetTemplateBones(id, bones), writes.SetTemplateSource(id, DataSource.User), writes.MoveInTree(false, id, 0, "A/T"),
            writes.MoveInTree(true, id, 1, "B"), writes.RenameProfile(id, "P"), writes.DeleteProfile(id), writes.SetProfileEnabled(id, true, false),
            writes.SetProfilePriority(id, 1), writes.SetProfileWriteProtection(id, true), writes.AddProfileCharacter(id, actor),
            writes.DeleteProfileCharacter(id, actor), writes.AddProfileTemplate(id, id), writes.ChangeProfileTemplate(id, 0, id, id),
            writes.DeleteProfileTemplate(id, 0, id), writes.MoveProfileTemplate(id, 0, id, 1), writes.ToggleProfileTemplate(id, 0, id),
            writes.EnableProfileTemplate(id, id), writes.DisableProfileTemplate(id, id), writes.SetDefaultProfile(id),
            writes.SetDefaultProfile(null), writes.SetDefaultLocalPlayerProfile(null), writes.SetProfileSource(id, DataSource.User),
        }, Assert.False);
    }

    [Fact]
    public void Relocate_FindingTheSame_RaisesNoStateChanged()
    {
        var bridge = NotLoaded();
        var raised = 0;
        bridge.StateChanged += () => ++raised;

        bridge.Relocate(); //the 2 s retry, or a plugin load that wasn't Customize+'s
        bridge.Relocate();

        Assert.Equal(0, raised);
        Assert.Equal(CplusBridgeState.NotLoaded, bridge.State);
    }

    [Fact]
    public void Relocate_AfterDispose_DoesNothing()
    {
        var bridge = NotLoaded();
        var raised = 0;
        bridge.StateChanged += () => ++raised;

        bridge.Dispose();
        bridge.Relocate();

        Assert.Equal(0, raised);
    }

    [Fact]
    public void TemplateManager_WithoutCustomizePlus_IsEmptyAndRefusesChanges()
    {
        var changed = new TemplateChanged(Log);
        var events = new List<TemplateChanged.Type>();
        changed.Subscribe((in TemplateChanged.Arguments a) => events.Add(a.Type), TemplateChanged.Priority.TemplateCombo);
        var manager = new TemplateManager(NotLoaded(), Log, changed, new ReloadEvent(Log));
        events.Clear(); //the empty load at start
        var loose = new Template { Name = "Loose" };
        loose.Bones["j_mune_l"] = new BoneTransform { Scaling = new Vector3(1.2f, 1, 1) };

        Assert.Empty(manager.Templates);
        Assert.Null(manager.Create("New", true));
        Assert.Null(manager.Clone(loose, "Copy", true)); //a template Customize+ doesn't have is created from its bones, which fails too
        Assert.Null(manager.Merge([loose], "Merged"));
        Assert.Throws<InvalidOperationException>(() => manager.SplitOff(loose, ["j_mune_l"], "Split"));
        manager.Rename(loose, "Renamed");
        manager.SetWriteProtection(loose, true);
        manager.Delete(loose);

        Assert.Equal("Loose", loose.Name);
        Assert.False(loose.IsWriteProtected);
        Assert.Single(loose.Bones); //the failed split left the source alone
        Assert.Empty(events);
    }

    [Fact]
    public void TemplateManager_ChangesALooseTemplateInMemory_AsTheEditorNeeds()
    {
        var changed = new TemplateChanged(Log);
        var events = new List<(TemplateChanged.Type, object?)>();
        changed.Subscribe((in TemplateChanged.Arguments a) => events.Add((a.Type, a.Data)), TemplateChanged.Priority.TemplateCombo);
        var manager = new TemplateManager(NotLoaded(), Log, changed, new ReloadEvent(Log));
        events.Clear();
        var editorCopy = new Template { Name = "Template editor temporary template" };

        Assert.True(manager.ModifyBoneTransform(editorCopy, "j_mune_l", new BoneTransform { Scaling = new Vector3(1.2f, 1, 1) }));
        Assert.True(manager.ModifyBoneTransform(editorCopy, "j_mune_l", new BoneTransform()));
        Assert.False(manager.ModifyBoneTransform(editorCopy, "j_mune_l", new BoneTransform()));

        Assert.Empty(editorCopy.Bones);
        Assert.Equal(new (TemplateChanged.Type, object?)[] { (TemplateChanged.Type.NewBone, "j_mune_l"), (TemplateChanged.Type.DeletedBone, "j_mune_l") },
            events);
    }

    [Fact]
    public void TemplateManager_DoesNotReloadOnARelocationThatChangedNothing()
    {
        var bridge = NotLoaded();
        var changed = new TemplateChanged(Log);
        var events = new List<TemplateChanged.Type>();
        changed.Subscribe((in TemplateChanged.Arguments a) => events.Add(a.Type), TemplateChanged.Priority.TemplateCombo);
        using var manager = new TemplateManager(bridge, Log, changed, new ReloadEvent(Log));
        events.Clear();

        bridge.Relocate();

        Assert.Empty(events);
        Assert.Empty(manager.Templates);
    }

    [Fact]
    public void IsNewBinding_OnlyForAnotherState_Version_OrCustomizePlusInstance()
    {
        var instance = new object();
        var version = new Version(2, 2, 1, 3);

        Assert.False(CplusBridge.IsNewBinding(CplusBridgeState.Loading, null, null, CplusBridgeState.Loading, null, null));
        Assert.False(CplusBridge.IsNewBinding(CplusBridgeState.Ready, version, instance, CplusBridgeState.Ready, new Version(2, 2, 1, 3), instance));
        Assert.True(CplusBridge.IsNewBinding(CplusBridgeState.Loading, null, null, CplusBridgeState.Ready, version, instance));
        Assert.True(CplusBridge.IsNewBinding(CplusBridgeState.Ready, version, instance, CplusBridgeState.Ready, version, new object())); //reloaded
        Assert.True(CplusBridge.IsNewBinding(CplusBridgeState.Ready, version, instance, CplusBridgeState.Ready, new Version(2, 2, 1, 4), instance));
    }

    [Fact]
    public void TryRun_TellsAFailedReadFromAnEmptyOne()
    {
        Assert.True(CplusBridge.TryRun(() => new List<int>(), out var empty, out var none));
        Assert.Empty(empty!);
        Assert.Null(none);

        Assert.False(CplusBridge.TryRun<List<int>>(() => throw new InvalidOperationException("collection was modified"), out var failed, out var error));
        Assert.Null(failed);
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void SlotHolds_OnlyTheExpectedTemplateAtThatIndex()
    {
        Guid[] live = [new("00000000-0000-0000-0000-0000000000b1"), new("00000000-0000-0000-0000-0000000000b2")];
        Guid IdAt(int i) => live[i];

        Assert.True(CplusBridge.SlotHolds(live.Length, 1, live[1], IdAt));
        Assert.False(CplusBridge.SlotHolds(live.Length, 0, live[1], IdAt)); //the list changed under our UI
        Assert.False(CplusBridge.SlotHolds(live.Length, 2, live[1], IdAt));
        Assert.False(CplusBridge.SlotHolds(live.Length, -1, live[1], IdAt));
    }

    [Fact]
    public void Stamps_RefreshOnlyChangedItems_OrTheWholeListWhenItsIdsDiffer()
    {
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        var date = new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero);
        CplusStamp[] ours = [new(a, date, 0, 3), new(b, date, 0, 1)];

        var same = CplusStamps.Compare(ours, ours);
        Assert.False(same.WholeList);
        Assert.Empty(same.Items);
        Assert.Equal(new[] { a }, CplusStamps.Compare([new(a, date, 0, 2), new(b, date, 0, 1)], ours).Items); //bones pruned
        Assert.Equal(new[] { b }, CplusStamps.Compare([new(a, date, 0, 3), new(b, date, 1, 1)], ours).Items); //source set
        Assert.Equal(new[] { a }, CplusStamps.Compare([new(a, date.AddSeconds(1), 0, 3), new(b, date, 0, 1)], ours).Items); //saved
        Assert.True(CplusStamps.Compare([new(b, date, 0, 1), new(a, date, 0, 3)], ours).WholeList);
        Assert.True(CplusStamps.Compare([new(a, date, 0, 3)], ours).WholeList);
    }

    [Fact]
    public void SplitOff_ATemplateCustomizePlusDoesNotHave_IsRefusedBeforeAnyWrite()
    {
        var manager = new TemplateManager(NotLoaded(), Log, new TemplateChanged(Log), new ReloadEvent(Log));
        var loose = new Template { Name = "Loose" };
        loose.Bones["j_mune_l"] = new BoneTransform { Scaling = new Vector3(1.2f, 1, 1) };

        var error = Assert.Throws<InvalidOperationException>(() => manager.SplitOff(loose, ["j_mune_l"], "Split"));

        Assert.Contains("does not have this template", error.Message);
    }

    [InstalledCplusFact]
    public void WhileCustomizePlusIsLoadedButNotRunning_TheBridgeIsLoading()
    {
        var context = InstalledCplusFixture.NewContext();
        try
        {
            var bridge = CplusBridge.ForLocator(new CplusLocator(() => [context], null), action => action(), null);

            Assert.Equal(CplusBridgeState.Loading, bridge.State);
            Assert.Contains("not running", bridge.FailureReason);
        }
        finally
        {
            context.Unload();
        }
    }

    [InstalledCplusFact]
    public void WhenCustomizePlusRunsWithoutItsServices_TheBridgeIsLoadingNotReady()
    {
        var context = InstalledCplusFixture.NewContext();
        try
        {
            using var provider = InstalledCplusFixture.Start(context, out _); //only a TemplateChanged is registered
            var bridge = CplusBridge.ForLocator(new CplusLocator(() => [context], null), action => action(), null);

            Assert.Equal(CplusBridgeState.Loading, bridge.State);
            Assert.False(bridge.IsReady);
        }
        finally
        {
            context.Unload();
        }
    }

    [InstalledCplusFact]
    public void AFailedBind_KeepsNoReferenceIntoCustomizePlusBetweenRetries()
    {
        var context = InstalledCplusFixture.NewContext();
        try
        {
            using var provider = InstalledCplusFixture.Start(context, out _);
            var locator = new CplusLocator(() => [context], null);
            var bridge = CplusBridge.ForLocator(locator, action => action(), null);

            Assert.Equal(CplusBridgeState.Loading, bridge.State);
            Assert.Null(locator.Context);
            Assert.Null(locator.Assembly);
            Assert.Null(locator.Provider);
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void ARelocation_KeepsTheBinding_OnlyForTheSameLiveInstanceAndVersion()
    {
        var version = new Version(2, 2, 1, 3);
        var instance = new object();

        Assert.True(CplusBridge.KeepsBinding(CplusBridgeState.Ready, version, instance, new Version(2, 2, 1, 3), instance));
        //reloaded or updated: a new instance; disposed: its provider has no services any more
        Assert.False(CplusBridge.KeepsBinding(CplusBridgeState.Ready, version, instance, version, new object()));
        Assert.False(CplusBridge.KeepsBinding(CplusBridgeState.Ready, version, instance, version, null));
        Assert.False(CplusBridge.KeepsBinding(CplusBridgeState.Ready, version, instance, new Version(2, 2, 1, 4), instance));
        Assert.False(CplusBridge.KeepsBinding(CplusBridgeState.Loading, null, null, version, instance));
        Assert.False(CplusBridge.KeepsBinding(CplusBridgeState.Ready, version, null, version, null));
    }

    [Fact]
    public void SettingsFollowUps_GoOnAfterAFailedStep_ButStopOnceCustomizePlusIsDisposed()
    {
        var bridge = NotLoaded();
        var ran = new List<string>();

        var failing = new CplusBridge.FollowUps("set");
        bridge.FollowUp(failing, "one", () => throw new InvalidOperationException("one"));
        bridge.FollowUp(failing, "two", () => ran.Add("two"));
        Assert.True(failing.Failed);
        Assert.False(failing.Gone);

        var gone = new CplusBridge.FollowUps("set");
        bridge.FollowUp(gone, "save", () => throw new ObjectDisposedException("configuration"));
        bridge.FollowUp(gone, "reload", () => ran.Add("reload"));
        Assert.True(gone.Failed);
        Assert.True(gone.Gone);

        Assert.Equal(new[] { "two" }, ran);
    }

    [Fact]
    public void WithoutCustomizePlus_SettingsAreItsDefaults_AndEveryChangeFails()
    {
        var bridge = NotLoaded();
        ICplusSettings settings = bridge;
        using var mirrored = new CplusSettings(bridge, Log);

        Assert.Null(settings.ReadSettings());
        Assert.False(mirrored.IsLive);
        Assert.Same(CplusSettingsData.Defaults, mirrored.Current);
        Assert.True(mirrored[CplusSetting.PluginEnabled]);
        Assert.False(mirrored[CplusSetting.DebuggingModeEnabled]);
        Assert.False(mirrored.Set(CplusSetting.PluginEnabled, false));
        Assert.False(mirrored.SetDeleteModifier(Luna.DoubleModifier.NoKey));
        Assert.False(mirrored.DeletePcpData());
        Assert.True(mirrored[CplusSetting.PluginEnabled]);
    }

    [Fact]
    public void EverySetting_HasAMemberInTheBoundTable_AndItsDefault()
    {
        foreach (var setting in Enum.GetValues<CplusSetting>())
        {
            var (section, property) = CplusSettingMembers.Of(setting);
            Assert.Contains(property, CplusMembers.All);
            Assert.True(property.Writable, $"{setting}: not writable");
            Assert.Equal("System.Boolean", property.ValueType);
            if (section != null)
                Assert.Contains(section, CplusMembers.All);
            Assert.True(CplusSettingsData.Defaults.Values.ContainsKey(setting), $"{setting}: no default");
        }

        //the follow-ups of Customize+'s settings tab
        Assert.Equal(5, Enum.GetValues<CplusSetting>().Count(CplusSettingMembers.IsApplicationRule));
        Assert.Equal(CplusMembers.UbDisableCutsceneUiHide, CplusSettingMembers.UiHideFlag(CplusSetting.HideWindowInCutscene));
        Assert.Equal(CplusMembers.UbDisableUserUiHide, CplusSettingMembers.UiHideFlag(CplusSetting.HideWindowWhenUiHidden));
        Assert.Equal(CplusMembers.UbDisableGposeUiHide, CplusSettingMembers.UiHideFlag(CplusSetting.HideWindowInGPose));
        Assert.Equal(3, Enum.GetValues<CplusSetting>().Count(s => CplusSettingMembers.UiHideFlag(s) != null));
    }
}
