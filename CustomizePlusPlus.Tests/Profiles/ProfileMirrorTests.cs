using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Profiles;
using CustomizePlusPlus.Profiles.Data;
using CustomizePlusPlus.Profiles.Events;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.Templates.Data;
using Penumbra.GameData.Actors;
using Xunit;
using Type = CustomizePlusPlus.Profiles.Events.ProfileChanged.Type;

namespace CustomizePlusPlus.Tests.Profiles;

/// <summary> Customize+'s profile list mirrored into ours: identity per id, our template objects, temporary profiles, events. </summary>
public class ProfileMirrorTests
{
    private static readonly Guid P = new("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Q = new("00000000-0000-0000-0000-0000000000a2");
    private static readonly Guid T1 = new("00000000-0000-0000-0000-0000000000b1");
    private static readonly Guid T2 = new("00000000-0000-0000-0000-0000000000b2");
    private static readonly Guid T3 = new("00000000-0000-0000-0000-0000000000b3");
    private static readonly Guid Missing = new("00000000-0000-0000-0000-0000000000ff");
    private static readonly DateTimeOffset Date = new(2026, 12, 19, 0, 0, 0, TimeSpan.Zero);
    private static readonly CplusActorData Alice = new(1, "Alice Example", 40, 1, 0);
    private static readonly CplusActorData Bob = new(1, "Bob Example", 41, 1, 0);

    private readonly TemplateMirror _templates = new();
    private readonly List<CplusActorData> _converted = [];

    public ProfileMirrorTests()
    {
        foreach (var (id, name) in new[] { (T1, "One"), (T2, "Two"), (T3, "Three") })
            _templates.Apply(new CplusTemplateData(id, name, new Dictionary<string, CplusBoneData>(), false, 0, Date, Date, name, ""));
    }

    private ProfileMirror NewMirror(List<Profile> list)
        => new(list, _templates.Get, actor =>
        {
            _converted.Add(actor);
            return ActorIdentifier.Invalid;
        });

    private static CplusProfileData Data(Guid id, string name, Guid[] templates, Guid[]? disabled = null, CplusActorData[]? characters = null,
        bool enabled = false, int priority = 0, bool temporary = false, string folder = "", IReadOnlyList<CplusTemplateData>? temporaryTemplates = null)
        => new(id, name, templates, (disabled ?? []).ToHashSet(), characters ?? [], enabled, priority, temporary ? 1 : 0, false, temporary, 0,
            Date, Date, temporary ? string.Empty : folder.Length == 0 ? name : $"{folder}/{name}", folder, temporaryTemplates);

    private static Type[] Types(IEnumerable<ProfileChanged.Arguments> events)
        => events.Select(e => e.Type).ToArray();

    [Fact]
    public void ApplyAll_LinksOurTemplateObjects_SkippingIdsWeDoNotHave()
    {
        var list = new List<Profile>();
        var mirror = NewMirror(list);

        var result = mirror.ApplyAll([Data(P, "Mine", [T2, Missing, T1], [T1], [Alice], true, 5, folder: "Me")], null, null);

        var profile = Assert.Single(list);
        Assert.Equal(new[] { Type.Created }, Types(result.Events));
        Assert.True(result.TreeChanged);
        Assert.Equal(new[] { _templates.Get(T2), _templates.Get(T1) }, profile.Templates);
        Assert.Equal(new[] { T1 }, profile.DisabledTemplates);
        Assert.Equal((true, 5, "Me/Mine", 0), (profile.Enabled, profile.Priority, profile.CplusPath, profile.Index));
        Assert.Equal(new[] { Alice }, profile.CplusCharacters);
        Assert.Single(profile.Characters);
        Assert.Same(profile, mirror.Get(P));
    }

    [Fact]
    public void AnIdWeDoNotHave_DoesNotShiftCustomizePlusIndicesOfTheOthers()
    {
        var list = new List<Profile>();
        var mirror = NewMirror(list);

        mirror.ApplyAll([Data(P, "Mine", [T2, Missing, T1])], null, null);

        var profile = list[0];
        Assert.Equal(new[] { T2, Missing, T1 }, profile.LiveTemplateIds);
        Assert.Equal(0, profile.LiveTemplateIndex(0));
        Assert.Equal(2, profile.LiveTemplateIndex(1)); //our second is Customize+'s third: a write to it must not hit the missing one

        //a profile we made ourselves (an import) has no Customize+ list: our indices are its indices
        var loose = new Profile();
        loose.Templates.Add(_templates.Get(T1)!);
        Assert.Equal(new[] { T1 }, loose.LiveTemplateIds);
        Assert.Equal(0, loose.LiveTemplateIndex(0));
    }

    [Fact]
    public void ApplyAll_UpdatesInPlace_AndReportsEachChange()
    {
        var list = new List<Profile>();
        var mirror = NewMirror(list);
        mirror.ApplyAll([Data(P, "Mine", [T1, T2], characters: [Alice])], null, null);
        var profile = list[0];
        var templates = profile.Templates;

        var result = mirror.ApplyAll([Data(P, "Ours", [T1, T2, T3], [T2], [Bob], true, 3)], null, null);

        Assert.Same(profile, Assert.Single(list));
        Assert.Same(templates, profile.Templates);
        Assert.Equal(
            new[] { Type.Renamed, Type.Toggled, Type.PriorityChanged, Type.RemovedCharacter, Type.AddedCharacter, Type.AddedTemplate, Type.DisabledTemplate },
            Types(result.Events));
        Assert.Equal("Mine", result.Events[0].Data);
        Assert.Same(_templates.Get(T3), result.Events[5].Data);
        Assert.Same(_templates.Get(T2), result.Events[6].Data);
        Assert.Equal(new[] { Bob }, profile.CplusCharacters);
        Assert.True(result.TreeChanged);
    }

    [Fact]
    public void Characters_AreConvertedOnce_AndRemovedOnesReportedWithTheIdentifierWeHad()
    {
        var list = new List<Profile>();
        var mirror = NewMirror(list);
        mirror.Apply(Data(P, "Mine", [], characters: [Alice, Bob]));
        mirror.Apply(Data(P, "Mine", [], characters: [Alice, Bob]));
        var result = mirror.Apply(Data(P, "Mine", [], characters: [Bob]));

        Assert.Equal(new[] { Alice, Bob }, _converted); //not again for unchanged or kept characters
        Assert.Equal(new[] { Type.RemovedCharacter }, Types(result.Events));
        Assert.Equal(new[] { Bob }, list[0].CplusCharacters);
        Assert.Single(list[0].Characters);
    }

    [Fact]
    public void EnablingADisabledTemplate_ReportsEnabledTemplate()
    {
        var list = new List<Profile>();
        var mirror = NewMirror(list);
        mirror.Apply(Data(P, "Mine", [T1], [T1]));

        var result = mirror.Apply(Data(P, "Mine", [T1]));

        var enabled = Assert.Single(result.Events);
        Assert.Equal((Type.EnabledTemplate, (object?)_templates.Get(T1)), (enabled.Type, enabled.Data));
        Assert.Empty(list[0].DisabledTemplates);
        Assert.False(result.TreeChanged);
    }

    [Fact]
    public void DiffTemplates_OneMove_IsMovedTemplateFromTo()
    {
        var (one, two, three) = (_templates.Get(T1)!, _templates.Get(T2)!, _templates.Get(T3)!);
        var profile = new Profile { Name = "p" };

        var down = Assert.Single(ProfileMirror.DiffTemplates(profile, [one, two, three], [two, three, one]));
        var up = Assert.Single(ProfileMirror.DiffTemplates(profile, [one, two, three], [three, one, two]));
        var swap = Assert.Single(ProfileMirror.DiffTemplates(profile, [one, two], [two, one]));

        Assert.Equal((Type.MovedTemplate, (object?)(0, 2)), (down.Type, down.Data));
        Assert.Equal((Type.MovedTemplate, (object?)(2, 0)), (up.Type, up.Data));
        Assert.Equal((Type.MovedTemplate, (object?)(0, 1)), (swap.Type, swap.Data));
    }

    [Fact]
    public void DiffTemplates_ReplacedSlot_IsChangedTemplateWithIndexOldNew()
    {
        var (one, two, three) = (_templates.Get(T1)!, _templates.Get(T2)!, _templates.Get(T3)!);
        var profile = new Profile { Name = "p" };

        var changed = Assert.Single(ProfileMirror.DiffTemplates(profile, [one, two], [one, three]));

        Assert.Equal(Type.ChangedTemplate, changed.Type);
        Assert.Equal((1, two, three), ((int, Template, Template))changed.Data!);
    }

    [Fact]
    public void DiffTemplates_OtherLengthChanges_AreRemovedAndAdded()
    {
        var (one, two, three) = (_templates.Get(T1)!, _templates.Get(T2)!, _templates.Get(T3)!);
        var profile = new Profile { Name = "p" };

        var events = ProfileMirror.DiffTemplates(profile, [one, two], [three]);

        Assert.Equal(new[] { Type.RemovedTemplate, Type.RemovedTemplate, Type.AddedTemplate }, Types(events));
        Assert.Equal(new object?[] { one, two, three }, events.Select(e => e.Data).ToArray());
        Assert.Empty(ProfileMirror.DiffTemplates(profile, [one, two], [one, two]));
    }

    [Fact]
    public void TemporaryProfile_HoldsItsOwnReadOnlyTemplateCopies_KeptPerId()
    {
        var list = new List<Profile>();
        var mirror = NewMirror(list);
        var temporaryTemplate = new CplusTemplateData(Missing, "Synced", new Dictionary<string, CplusBoneData>(), false, 0, Date, Date, "", "");

        var added = mirror.Apply(Data(Q, "Sync", [Missing], temporary: true, temporaryTemplates: [temporaryTemplate]));
        var profile = list[0];
        var copy = Assert.Single(profile.Templates);
        var firstName = copy.Name;
        var renamed = mirror.Apply(Data(Q, "Sync", [Missing], temporary: true, temporaryTemplates: [temporaryTemplate with { Name = "Synced 2" }]));
        var removed = mirror.Remove(Q);

        Assert.Equal(new[] { Type.TemporaryProfileAdded }, Types(added.Events));
        Assert.False(added.TreeChanged); //temporary profiles are not in the tree
        Assert.True(profile.IsTemporary);
        Assert.Equal("Synced", firstName);
        Assert.Null(_templates.Get(Missing)); //not in the template list
        Assert.False(_templates.Contains(copy));
        Assert.Same(copy, Assert.Single(profile.Templates));
        Assert.Equal("Synced 2", copy.Name);
        Assert.Empty(renamed.Events);
        Assert.Equal(new[] { Type.TemporaryProfileDeleted }, Types(removed.Events));
        Assert.False(removed.TreeChanged);
        Assert.Empty(list);
    }

    [Fact]
    public void ApplyAll_RemovedProfile_IsDeleted_AndAReloadReportsOnlyReloadedAll()
    {
        var list = new List<Profile>();
        var mirror = NewMirror(list);
        mirror.ApplyAll([Data(P, "Mine", []), Data(Q, "Yours", [])], null, null);
        var mine = list[0];

        var result = mirror.ApplyAll([Data(Q, "Yours", [])], null, null);
        var reload = mirror.ApplyAll([Data(Q, "Yours", []), Data(P, "Mine", [])], null, null, reload: true);

        Assert.Equal((Type.Deleted, mine), (Assert.Single(result.Events).Type, result.Events[0].Profile));
        Assert.Equal(new[] { Type.ReloadedAll }, Types(reload.Events));
        Assert.Equal(new[] { Q, P }, list.Select(p => p.UniqueId));
        Assert.Equal(new[] { 0, 1 }, list.Select(p => p.Index));
        Assert.NotSame(mine, list[1]); //gone means gone: a profile coming back is a new object
    }

    [Fact]
    public void Defaults_FollowTheIds_AndReportTheProfileTheyReplaced()
    {
        var list = new List<Profile>();
        var mirror = NewMirror(list);
        mirror.ApplyAll([Data(P, "Mine", []), Data(Q, "Yours", [])], null, null);
        var (mine, yours) = (mirror.Get(P), mirror.Get(Q));

        var set = mirror.ApplyDefaults(P, Q);
        var change = mirror.ApplyDefaults(Q, Q);
        var same = mirror.ApplyDefaults(Q, Q);
        var gone = mirror.ApplyAll([Data(P, "Mine", [])], Q, Q);

        Assert.Equal(new[] { Type.ChangedDefaultProfile, Type.ChangedDefaultLocalPlayerProfile }, Types(set));
        Assert.Equal((Type.ChangedDefaultProfile, yours, (object?)mine), (change[0].Type, change[0].Profile, change[0].Data));
        Assert.Empty(same);
        Assert.Equal(new[] { Type.Deleted, Type.ChangedDefaultProfile, Type.ChangedDefaultLocalPlayerProfile }, Types(gone.Events));
        Assert.Null(mirror.DefaultProfile);
        Assert.Null(mirror.DefaultLocalPlayerProfile);
    }

    [Fact]
    public void ATemplateArrivingLate_NamesTheProfilesWaitingForIt_UntilTheyAreReadAgain()
    {
        var list = new List<Profile>();
        var mirror = NewMirror(list);
        var mine = Data(P, "Mine", [T1, Missing]);
        mirror.ApplyAll([mine, Data(Q, "Yours", [T1])], null, null);

        //Customize+'s profile names it, our list didn't have it
        Assert.Equal(new[] { P }, ProfileMirror.WaitingFor(list, Missing));
        Assert.Empty(ProfileMirror.WaitingFor(list, T1)); //shown already

        _templates.Apply(new CplusTemplateData(Missing, "Late", new Dictionary<string, CplusBoneData>(), false, 0, Date, Date, "Late", ""));

        //what the refresh of a waiting profile does: it resolves the template now
        mirror.Apply(mine);
        Assert.Equal(new[] { T1, Missing }, mirror.Get(P)!.Templates.Select(t => t.UniqueId));
        Assert.Empty(ProfileMirror.WaitingFor(list, Missing));
    }
}
