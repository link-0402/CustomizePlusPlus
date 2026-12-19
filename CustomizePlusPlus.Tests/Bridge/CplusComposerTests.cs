using System.Numerics;
using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Profiles.Data;
using CustomizePlusPlus.Templates.Data;
using Xunit;
using BoneFamily = CustomizePlusPlus.Core.Data.BoneData.BoneFamily;

namespace CustomizePlusPlus.Tests.Bridge;

/// <summary> Customize++'s split, merge and bone removal as sequences of Customize+ writes. </summary>
public class CplusComposerTests
{
    private const string Brow = "j_f_mayu_l";   //Face
    private const string Breast = "j_mune_l";   //Chest
    private const string Leg = "j_asi_a_l";     //Legs

    private static readonly CplusActorData Alice = new(1, "Alice Example", 40, 1, 0);

    /// <summary> Records every write as text; creates hand out ids 1, 2, 3... </summary>
    private sealed class FakeWrites : ICplusWrites
    {
        public readonly List<string> Calls = [];
        public readonly Dictionary<Guid, IReadOnlyDictionary<string, BoneTransform>> Bones = [];
        public string? FailOn;
        private int _next;

        private Guid? New(string call, IReadOnlyDictionary<string, BoneTransform>? bones = null)
        {
            if (Record(call) is false)
                return null;

            var id = new Guid(++_next, 0, 0, new byte[8]);
            if (bones != null)
                Bones[id] = bones;
            return id;
        }

        private bool Record(string call)
        {
            Calls.Add(call);
            return FailOn == null || !call.StartsWith(FailOn, StringComparison.Ordinal);
        }

        public static string Id(Guid id)
            => id.ToString()[..8].TrimStart('0') is { Length: > 0 } s ? s : "0";

        private static string Keys(IReadOnlyDictionary<string, BoneTransform>? bones)
            => bones == null ? "-" : string.Join("+", bones.Keys.Order());

        public Guid? CreateTemplate(string name, IReadOnlyDictionary<string, BoneTransform>? bones, bool handlePath)
            => New($"CreateTemplate {name} [{Keys(bones)}] {handlePath}", bones);
        public Guid? CloneTemplate(Guid source, string name, bool handlePath) => New($"CloneTemplate {Id(source)} {name}");
        public bool RenameTemplate(Guid template, string name) => Record($"RenameTemplate {Id(template)} {name}");
        public bool DeleteTemplate(Guid template) => Record($"DeleteTemplate {Id(template)}");
        public bool SetTemplateWriteProtection(Guid template, bool value) => Record($"SetTemplateWriteProtection {Id(template)} {value}");
        public bool SetTemplateBones(Guid template, IReadOnlyDictionary<string, BoneTransform> bones)
            => Record($"SetTemplateBones {Id(template)} [{Keys(bones)}]");
        public bool SetTemplateSource(Guid template, DataSource source) => Record($"SetTemplateSource {Id(template)} {source}");
        public bool MoveInTree(bool isProfile, Guid item, int levelsUp, string newPath) => Record($"MoveInTree {Id(item)} {levelsUp} {newPath}");
        public Guid? CreateProfile(string name, bool handlePath) => New($"CreateProfile {name} {handlePath}");
        public Guid? CloneProfile(Guid source, string name, bool handlePath) => New($"CloneProfile {Id(source)} {name}");
        public bool RenameProfile(Guid profile, string name) => Record($"RenameProfile {Id(profile)} {name}");
        public bool DeleteProfile(Guid profile) => Record($"DeleteProfile {Id(profile)}");
        public bool SetProfileEnabled(Guid profile, bool value, bool force) => Record($"SetProfileEnabled {Id(profile)} {value}");
        public bool SetProfilePriority(Guid profile, int value) => Record($"SetProfilePriority {Id(profile)} {value}");
        public bool SetProfileWriteProtection(Guid profile, bool value) => Record($"SetProfileWriteProtection {Id(profile)} {value}");
        public bool AddProfileCharacter(Guid profile, CplusActorData actor) => Record($"AddProfileCharacter {Id(profile)} {actor.PlayerName}");
        public bool DeleteProfileCharacter(Guid profile, CplusActorData actor) => Record($"DeleteProfileCharacter {Id(profile)} {actor.PlayerName}");
        public bool AddProfileTemplate(Guid profile, Guid template) => Record($"AddProfileTemplate {Id(profile)} {Id(template)}");
        public bool ChangeProfileTemplate(Guid profile, int index, Guid expected, Guid template) => Record($"ChangeProfileTemplate {Id(profile)} {index}={Id(expected)} {Id(template)}");
        public bool DeleteProfileTemplate(Guid profile, int index, Guid expected) => Record($"DeleteProfileTemplate {Id(profile)} {index}={Id(expected)}");
        public bool MoveProfileTemplate(Guid profile, int fromIndex, Guid expected, int toIndex) => Record($"MoveProfileTemplate {Id(profile)} {fromIndex}={Id(expected)} {toIndex}");
        public bool ToggleProfileTemplate(Guid profile, int index, Guid expected) => Record($"ToggleProfileTemplate {Id(profile)} {index}={Id(expected)}");
        public bool EnableProfileTemplate(Guid profile, Guid template) => Record($"EnableProfileTemplate {Id(profile)} {Id(template)}");
        public bool DisableProfileTemplate(Guid profile, Guid template) => Record($"DisableProfileTemplate {Id(profile)} {Id(template)}");
        public bool SetDefaultProfile(Guid? profile) => Record($"SetDefaultProfile {profile}");
        public bool SetDefaultLocalPlayerProfile(Guid? profile) => Record($"SetDefaultLocalPlayerProfile {profile}");
        public bool SetProfileSource(Guid profile, DataSource source) => Record($"SetProfileSource {Id(profile)} {source}");
    }

    private static Template Make(string id, string name, params string[] bones)
    {
        var template = new Template { UniqueId = Guid.Parse($"{id.PadLeft(8, '0')}-0000-0000-0000-000000000000"), Name = name };
        foreach (var bone in bones)
            template.Bones[bone] = new BoneTransform { Scaling = new Vector3(1.2f, 1, 1) };
        return template;
    }

    private static Profile MakeProfile(string id, params Template[] templates)
    {
        var profile = new Profile { UniqueId = Guid.Parse($"{id.PadLeft(8, '0')}-0000-0000-0000-000000000000"), Name = "Source" };
        profile.Templates.AddRange(templates);
        return profile;
    }

    [Fact]
    public void SplitOff_CreatesTheNewTemplateFirst_ThenWritesTheSourceWithoutTheBones()
    {
        var writes = new FakeWrites();
        var body = Make("a0", "Body", Brow, Breast, Leg);

        var created = CplusComposer.SplitOff(writes, body, [Breast, "not_there"], "Parts/Chest");

        Assert.Equal(new[] { $"CreateTemplate Parts/Chest [{Breast}] True", $"SetTemplateBones a0 [{Leg}+{Brow}]" }, writes.Calls);
        Assert.Equal("1", FakeWrites.Id(created));
        Assert.Equal(3, body.Bones.Count); //our copy changes only when Customize+'s event comes back
    }

    [Fact]
    public void SplitOff_WhenTheCreateIsRefused_LeavesTheSourceAlone()
    {
        var writes = new FakeWrites { FailOn = "CreateTemplate" };

        Assert.Throws<InvalidOperationException>(() => CplusComposer.SplitOff(writes, Make("a0", "Body", Breast), [Breast], "Chest"));
        Assert.Single(writes.Calls);
    }

    [Fact]
    public void SplitOff_NoneOfTheBones_Throws_WithoutWrites()
    {
        var writes = new FakeWrites();

        Assert.Throws<InvalidOperationException>(() => CplusComposer.SplitOff(writes, Make("a0", "Body", Breast), [Leg], "Legs"));
        Assert.Empty(writes.Calls);
    }

    [Fact]
    public void Merge_IsOneCreateWithTheMergedBones()
    {
        var writes = new FakeWrites();

        CplusComposer.Merge(writes, [Make("a0", "One", Breast), Make("b0", "Two", Breast, Leg)], "Folder/Both");

        Assert.Equal(new[] { $"CreateTemplate Folder/Both [{Leg}+{Breast}] True" }, writes.Calls);
    }

    [Fact]
    public void RemoveBones_IsOneSaveOfTheRest()
    {
        var writes = new FakeWrites();

        Assert.True(CplusComposer.RemoveBones(writes, Make("a0", "Body", Brow, Breast, Leg), [Brow, Leg]));
        Assert.Equal(new[] { $"SetTemplateBones a0 [{Breast}]" }, writes.Calls);
    }

    [Fact]
    public void SplitByBoneFamilies_NoBonesOfThoseFamilies_ReturnsNull_WithoutWrites()
    {
        var writes = new FakeWrites();

        Assert.Null(CplusComposer.SplitByBoneFamilies(writes, MakeProfile("f0", Make("a0", "Body", Breast)), [],
            new HashSet<BoneFamily> { BoneFamily.Legs }, "New", false));
        Assert.Empty(writes.Calls);
    }

    [Fact]
    public void SplitByBoneFamilies_Copy_BuildsADisabledProfileLikeTheSource()
    {
        var writes = new FakeWrites();
        var body = Make("a0", "Body", Breast, Leg);
        var face = Make("b0", "Face", Brow);
        var source = MakeProfile("f0", body, face);
        source.Priority = 4;
        source.CplusCharacters = [Alice];
        source.DisabledTemplates.Add(body.UniqueId);

        var created = CplusComposer.SplitByBoneFamilies(writes, source, [source],
            new HashSet<BoneFamily> { BoneFamily.Legs, BoneFamily.Face }, "Split/New", false);

        Assert.Equal(new[]
        {
            $"CreateTemplate Body (Legs) [{Leg}] False",
            $"CreateTemplate Face (Face) [{Brow}] False",
            "CreateProfile Split/New True",
            "AddProfileCharacter 3 Alice Example",
            "SetProfilePriority 3 4",
            "AddProfileTemplate 3 1",
            "DisableProfileTemplate 3 1",
            "AddProfileTemplate 3 2",
        }, writes.Calls);
        Assert.Equal("3", FakeWrites.Id(created!.Value));
    }

    [Fact]
    public void SplitByBoneFamilies_Move_RemovesSwapsOrEditsEachSourceTemplate_TrackingIndices()
    {
        var writes = new FakeWrites();
        var face = Make("a0", "Face", Brow);              //all bones go: dropped from the profile
        var body = Make("b0", "Body", Breast, Brow);      //shared with another profile: swapped for a rest copy
        var legs = Make("c0", "Legs", Leg, Brow);         //only here: loses the bones itself
        var source = MakeProfile("f0", face, body, legs);
        source.DisabledTemplates.Add(face.UniqueId);
        source.DisabledTemplates.Add(body.UniqueId);
        var other = MakeProfile("e0", body);

        CplusComposer.SplitByBoneFamilies(writes, source, [source, other], new HashSet<BoneFamily> { BoneFamily.Face }, "New", true);

        Assert.Equal(new[]
        {
            $"CreateTemplate Face (Face) [{Brow}] False",
            $"CreateTemplate Body (Face) [{Brow}] False",
            $"CreateTemplate Legs (Face) [{Brow}] False",
            "CreateProfile New True",
            "AddProfileTemplate 4 1",
            "DisableProfileTemplate 4 1",
            "AddProfileTemplate 4 2",
            "DisableProfileTemplate 4 2",
            "AddProfileTemplate 4 3",
            $"CreateTemplate Body (rest) [{Breast}] False", //every new template before the source changes
            "EnableProfileTemplate f0 a0",                  //while Customize+ still finds it, so no stale disabled id stays
            "DeleteProfileTemplate f0 0=a0",
            "EnableProfileTemplate f0 b0",
            "ChangeProfileTemplate f0 0=b0 5",              //index 0 now: Face went first
            "DisableProfileTemplate f0 5",
            $"SetTemplateBones c0 [{Leg}]",
        }, writes.Calls);
    }

    [Fact]
    public void SplitByBoneFamilies_Move_UsesCustomizePlusIndices_WhenItHoldsATemplateWeDoNot()
    {
        var writes = new FakeWrites();
        var face = Make("a0", "Face", Brow);
        var source = MakeProfile("f0", face);
        source.CplusTemplateIds = [Guid.Parse("000000ff-0000-0000-0000-000000000000"), face.UniqueId];
        source.CplusTemplateIndices = [1];

        CplusComposer.SplitByBoneFamilies(writes, source, [source], new HashSet<BoneFamily> { BoneFamily.Face }, "New", true);

        Assert.Equal("DeleteProfileTemplate f0 1=a0", writes.Calls[^1]);
    }

    [Fact]
    public void SplitByBoneFamilies_WriteProtectedSourceTemplate_GetsAWriteProtectedRest()
    {
        var writes = new FakeWrites();
        var body = Make("a0", "Body", Breast, Leg);
        body.IsWriteProtected = true;
        var source = MakeProfile("f0", body);

        CplusComposer.SplitByBoneFamilies(writes, source, [source], new HashSet<BoneFamily> { BoneFamily.Legs }, "New", true);

        Assert.Equal(new[] { $"CreateTemplate Body (rest) [{Breast}] False", "SetTemplateWriteProtection 3 True", "ChangeProfileTemplate f0 0=a0 3" },
            writes.Calls.Skip(3));
    }

    [Fact]
    public void SplitByBoneFamilies_ARefusedStep_Throws()
    {
        var writes = new FakeWrites { FailOn = "AddProfileTemplate" };
        var source = MakeProfile("f0", Make("a0", "Body", Breast, Leg));

        var error = Assert.Throws<InvalidOperationException>(() =>
            CplusComposer.SplitByBoneFamilies(writes, source, [source], new HashSet<BoneFamily> { BoneFamily.Legs }, "New", true));

        Assert.Contains("add a template to the new profile", error.Message);
        Assert.DoesNotContain(writes.Calls, c => c.Contains("f0")); //the source was not touched
    }
}
