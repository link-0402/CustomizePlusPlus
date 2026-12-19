using System.Numerics;
using CustomizePlusPlus.Bridge;
using Xunit;
using M = CustomizePlusPlus.Bridge.CplusMembers;

namespace CustomizePlusPlus.Tests.Bridge;

/// <summary> The copy into DTOs, over a hand-made binding on plain stand-in objects (no Customize+ needed). </summary>
public class CplusReaderTests
{
    private static readonly CplusReader Reader = new(MakeBinding());

    [Fact]
    public void ReadTemplate_CopiesFieldsBonesAndTheFolderFromTheTreeNode()
    {
        var bone = new FakeBone { Translation = new Vector3(0.1f, 0, 0), Scaling = new Vector3(1.2f, 1, 1), PropagateScale = true };
        var template = new FakeTemplate
        {
            Name  = "Body",
            Bones = { ["j_mune_l"] = bone },
            Node  = new FakeNode("Shapes/Upper/Body", new FakeNode("Shapes/Upper", new FakeNode(string.Empty, null, true))),
            Path  = new FakePath("stale/Body", "stale"),
        };

        var data = Reader.ReadTemplate(template);

        Assert.Equal(template.UniqueId, data.UniqueId);
        Assert.Equal("Body", data.Name);
        Assert.Equal(2, data.Source);
        Assert.True(data.IsWriteProtected);
        Assert.Equal(new CplusBoneData(new Vector3(0.1f, 0, 0), Vector3.Zero, new Vector3(1.2f, 1, 1), Vector3.One, false, false, true, false),
            Assert.Single(data.Bones).Value);
        Assert.Equal("Shapes/Upper/Body", data.FullPath);
        Assert.Equal("Shapes/Upper", data.FolderPath);
    }

    [Fact]
    public void TheStampsBoneCount_CountsTheBonesReadBonesReads_NotTheNullEntries()
    {
        var template = new FakeTemplate { Bones = { ["j_mune_l"] = new FakeBone(), ["j_asi_a_l"] = null!,["j_kosi"] = new FakeBone() } };

        Assert.Equal(Reader.ReadBones(template).Count, CplusReader.BoneCount(template.Bones));
        Assert.Equal(2, CplusReader.BoneCount(template.Bones));
        Assert.Equal(0, CplusReader.BoneCount(null));
    }

    [Fact]
    public void ReadTemplate_AtTheRoot_HasNoFolder()
    {
        var template = new FakeTemplate { Node = new FakeNode("Body", new FakeNode(string.Empty, null, true)) };

        Assert.Equal(string.Empty, Reader.ReadTemplate(template).FolderPath);
    }

    [Fact]
    public void ReadProfile_Temporary_WithoutTreeNode_KeepsOrderDisabledCharactersSavedPathAndCopiesItsTemplates()
    {
        var first  = new FakeTemplate { Name = "Sync", Bones = { ["j_kosi"] = new FakeBone { Scaling = new Vector3(0.9f) } } };
        var second = new FakeTemplate();
        var profile = new FakeProfile
        {
            Name       = "Mine",
            Templates  = { second, first },
            Disabled   = { first.UniqueId },
            Characters = { new FakeActor(1, "Some Name", 40, 1, 0), new FakeActor(5, string.Empty, 12, 2, 1003) },
            Path       = new FakePath("Group/Mine", "Group"),
            IsTemporary = true,
        };

        var data = Reader.ReadProfile(profile);

        Assert.Equal(new[] { second.UniqueId, first.UniqueId }, data.Templates);
        Assert.Equal(new[] { first.UniqueId }, data.DisabledTemplates);
        Assert.Equal(new[] { new CplusActorData(1, "Some Name", 40, 1, 0), new CplusActorData(5, string.Empty, 12, 2, 1003) }, data.Characters);
        Assert.Equal(("Group/Mine", "Group"), (data.FullPath, data.FolderPath));
        Assert.Equal(("Mine", true, 7, 1, true), (data.Name, data.Enabled, data.Priority, data.ProfileType, data.IsTemporary));
        Assert.Equal(new[] { second.UniqueId, first.UniqueId }, data.TemporaryTemplates!.Select(t => t.UniqueId));
        Assert.Equal("Sync", data.TemporaryTemplates![1].Name);
        Assert.Equal(new Vector3(0.9f), data.TemporaryTemplates[1].Bones["j_kosi"].Scaling);
    }

    [Fact]
    public void ReadProfiles_AndDefaults()
    {
        var profile = new FakeProfile();
        var manager = new FakeProfileManager { Profiles = { profile, new FakeProfile() }, Default = profile };

        var profiles = Reader.ReadProfiles(manager);

        Assert.Equal(2, profiles.Count);
        Assert.All(profiles, p => Assert.Null(p.TemporaryTemplates)); //normal profiles reference templates by id only
        Assert.Equal(profile.UniqueId, Reader.ReadDefaultProfileId(manager));
        Assert.Null(Reader.ReadDefaultLocalPlayerProfileId(manager));
    }

    private static CplusBinding MakeBinding()
    {
        var members = new Dictionary<string, CplusBoundMember>();
        void Get<T>(CplusMember member, Func<T, object?> read)
            => members[member.Key] = new CplusBoundMember { Getter = o => read((T)o!) };

        Get<FakeProfileManager>(M.PmProfiles, m => m.Profiles);
        Get<FakeProfileManager>(M.PmDefaultProfile, m => m.Default);
        Get<FakeProfileManager>(M.PmDefaultLocalPlayerProfile, _ => null);

        Get<FakeTemplate>(M.TemplateUniqueId, t => t.UniqueId);
        Get<FakeTemplate>(M.TemplateName, t => t.Name);
        Get<FakeTemplate>(M.TemplateBones, t => t.Bones);
        Get<FakeTemplate>(M.TemplateIsWriteProtected, _ => true);
        Get<FakeTemplate>(M.TemplateSource, _ => FakeSource.PoseImport);
        Get<FakeTemplate>(M.TemplateCreationDate, _ => DateTimeOffset.UnixEpoch);
        Get<FakeTemplate>(M.TemplateModifiedDate, _ => DateTimeOffset.UnixEpoch);
        Get<FakeTemplate>(M.TemplatePath, t => t.Path);
        Get<FakeTemplate>(M.TemplateNode, t => t.Node);

        Get<FakeProfile>(M.ProfileUniqueId, p => p.UniqueId);
        Get<FakeProfile>(M.ProfileName, p => p.Name);
        Get<FakeProfile>(M.ProfileTemplates, p => p.Templates);
        Get<FakeProfile>(M.ProfileDisabledTemplates, p => p.Disabled);
        Get<FakeProfile>(M.ProfileCharacters, p => p.Characters);
        Get<FakeProfile>(M.ProfileEnabled, _ => true);
        Get<FakeProfile>(M.ProfilePriority, _ => 7);
        Get<FakeProfile>(M.ProfileProfileType, _ => FakeSource.ClipboardImport);
        Get<FakeProfile>(M.ProfileIsWriteProtected, _ => false);
        Get<FakeProfile>(M.ProfileIsTemporary, p => p.IsTemporary);
        Get<FakeProfile>(M.ProfileSource, _ => FakeSource.User);
        Get<FakeProfile>(M.ProfileCreationDate, _ => DateTimeOffset.UnixEpoch);
        Get<FakeProfile>(M.ProfileModifiedDate, _ => DateTimeOffset.UnixEpoch);
        Get<FakeProfile>(M.ProfilePath, p => p.Path);
        Get<FakeProfile>(M.ProfileNode, _ => null);

        Get<FakeBone>(M.BoneTranslation, b => b.Translation);
        Get<FakeBone>(M.BoneRotation, b => b.Rotation);
        Get<FakeBone>(M.BoneScaling, b => b.Scaling);
        Get<FakeBone>(M.BoneChildScaling, b => b.ChildScaling);
        Get<FakeBone>(M.BonePropagateTranslation, b => b.PropagateTranslation);
        Get<FakeBone>(M.BonePropagateRotation, b => b.PropagateRotation);
        Get<FakeBone>(M.BonePropagateScale, b => b.PropagateScale);
        Get<FakeBone>(M.BoneChildScalingIndependent, b => b.ChildScalingIndependent);

        Get<FakePath>(M.DataPathCurrentPath, p => p.CurrentPath);
        Get<FakePath>(M.DataPathFolder, p => p.Folder);
        Get<FakeNode>(M.NodeFullPath, n => n.FullPath);
        Get<FakeNode>(M.NodeParent, n => n.Parent);
        Get<FakeNode>(M.NodeIsRoot, n => n.IsRoot);

        Get<FakeActor>(M.ActorType, a => (byte)a.Type);
        Get<FakeActor>(M.ActorKind, a => (byte)a.Kind);
        Get<FakeActor>(M.ActorIndex, a => new FakeIndex(a.Value));
        Get<FakeActor>(M.ActorDataId, a => new FakeIndex(a.DataId));
        Get<FakeActor>(M.ActorPlayerName, a => new FakeName(a.Name));
        Get<FakeIndex>(M.ObjectIndexValue, i => (ushort)i.Value);
        Get<FakeIndex>(M.NpcIdValue, i => i.Value);
        members[M.ByteStringToString.Key] = new CplusBoundMember { Invoker = (o, _) => o!.ToString() };

        return new CplusBinding(members);
    }

    private enum FakeSource
    {
        User,
        ClipboardImport,
        PoseImport,
    }

    private sealed class FakeBone
    {
        public Vector3 Translation { get; init; }
        public Vector3 Rotation { get; init; }
        public Vector3 Scaling { get; init; } = Vector3.One;
        public Vector3 ChildScaling { get; init; } = Vector3.One;
        public bool PropagateTranslation { get; init; }
        public bool PropagateRotation { get; init; }
        public bool PropagateScale { get; init; }
        public bool ChildScalingIndependent { get; init; }
    }

    private sealed class FakeTemplate
    {
        public Guid UniqueId { get; } = Guid.NewGuid();
        public string Name { get; init; } = "Template";
        public Dictionary<string, FakeBone> Bones { get; } = [];
        public FakeNode? Node { get; init; }
        public FakePath? Path { get; init; }
    }

    private sealed class FakeProfile
    {
        public Guid UniqueId { get; } = Guid.NewGuid();
        public string Name { get; init; } = "Profile";
        public List<FakeTemplate> Templates { get; } = [];
        public HashSet<Guid> Disabled { get; } = [];
        public List<FakeActor> Characters { get; } = [];
        public FakePath? Path { get; init; }
        public bool IsTemporary { get; init; }
    }

    private sealed class FakeProfileManager
    {
        public List<FakeProfile> Profiles { get; } = [];
        public FakeProfile? Default { get; init; }
    }

    private sealed record FakeNode(string FullPath, FakeNode? Parent, bool IsRoot = false);

    private sealed record FakePath(string CurrentPath, string Folder);

    private sealed record FakeActor(int Type, string Name, ushort Value, int Kind, uint DataId);

    private sealed record FakeIndex(uint Value);

    private sealed record FakeName(string Text)
    {
        public override string ToString()
            => Text;
    }
}
