using CustomizePlusPlus.Armatures.Data;
using CustomizePlusPlus.Armatures.Services;
using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Extensions;
using CustomizePlusPlus.Game.Services;
using CustomizePlusPlus.GameData.Extensions;
using CustomizePlusPlus.Profiles;
using CustomizePlusPlus.Profiles.Data;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.Templates.Data;
using Penumbra.GameData.Interop;

#if INCOGNIFY_STRINGS
using System.Numerics;
#endif

namespace CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Debug;

public class StateMonitoringTab : ITab<MainTabType>
{
    private readonly ProfileManager _profileManager;
    private readonly TemplateManager _templateManager;
    private readonly PreviewSkeleton _previewSkeleton;
    private readonly ActorObjectManager _objectManager;
    private readonly GameObjectService _gameObjectService;
    private readonly PluginConfiguration _configuration;
    private readonly CapturePointProbe _captureProbe;

    public StateMonitoringTab(
        ProfileManager profileManager,
        TemplateManager templateManager,
        PreviewSkeleton previewSkeleton,
        ActorObjectManager objectManager,
        GameObjectService gameObjectService,
        PluginConfiguration configuration,
        CapturePointProbe captureProbe)
    {
        _profileManager = profileManager;
        _templateManager = templateManager;
        _previewSkeleton = previewSkeleton;
        _objectManager = objectManager;
        _gameObjectService = gameObjectService;
        _configuration = configuration;
        _captureProbe = captureProbe;
    }

    public ReadOnlySpan<byte> Label
        => "State Monitoring"u8;

    public MainTabType Identifier
        => MainTabType.StateMonitoring;

    public bool IsVisible => _configuration.DebuggingModeEnabled;

    public void DrawContent()
    {
        using (Im.Group())
        {
            var showProfiles = Im.Tree.Header($"Profiles ({_profileManager.Profiles.Count})###profiles_header");

            if (showProfiles)
                DrawProfiles();

            var showTemplates = Im.Tree.Header($"Templates ({_templateManager.Templates.Count})###templates_header");

            if (showTemplates)
                DrawTemplates();

            var showArmatures = Im.Tree.Header($"Preview skeleton ({(_previewSkeleton.Armature != null ? "read" : "none")})###armatures_header");

            if (showArmatures && _previewSkeleton.Armature is { } armature)
                DrawSingleArmature("root", armature);

            if (Im.Tree.Header($"Pose capture point ({_captureProbe.BoneName ?? "off"})###capturepoint_header"))
                DrawCapturePoint();

            var showObjectManager = Im.Tree.Header($"Object manager ({_objectManager.Count})###objectmanager_header");

            if (showObjectManager)
                DrawObjectManager();

            var showProfileManager = Im.Tree.Header($"Profile manager ({_profileManager.Profiles.Count})###profilemanager_header");

            if (showProfileManager)
                DrawProfileManager();
        }
    }

    //the in-game check of the capture point: the render hook reads the selected bone before and after the game's render function
    private void DrawCapturePoint()
    {
        Im.TextWrapped("The pose capture reads after the game's render function. With a bone selected in the bone editor, the render hook also reads it just before, so both can be compared with the working copy."u8);
        if (_captureProbe.BoneName is not { } bone)
        {
            Im.Text("Select a bone in the bone editor to read it."u8);
            return;
        }

        if (_captureProbe.Last is not { } reading)
        {
            Im.Text($"{bone}: no reading yet (the character isn't rendered, or its skeleton lacks the bone).");
            return;
        }

        var working = _captureProbe.WorkingBone(bone) ?? new BoneTransform();
        Im.Text($"Bone: {bone}");
        Im.Text($"Before the render: s {reading.BeforeScale} t {reading.BeforeTranslation}");
        Im.Text($"After the render: s {reading.AfterScale} t {reading.AfterTranslation}");
        Im.Text($"After / before: s {reading.ScaleRatio}, t moved {reading.TranslationDelta}");
        Im.Text($"Working copy (local): s {working.Scaling} t {working.Translation}");
        Im.Text($"The render {(reading.RenderChanged ? "changed" : "did not change")} the bone.");
    }

    private void DrawProfiles()
    {
        foreach (var profile in _profileManager.Profiles.OrderByDescending(x => x.Enabled).ThenByDescending(x => x.Priority))
        {
            DrawSingleProfile("root", profile);
            Im.Line.Spacing();
            Im.Line.Spacing();
        }
    }

    private void DrawTemplates()
    {
        foreach (var template in _templateManager.Templates)
        {
            DrawSingleTemplate($"root", template);
            Im.Line.Spacing();
            Im.Line.Spacing();
        }
    }

    private void DrawObjectManager()
    {
        foreach (var kvPair in _objectManager)
        {
            var show = Im.Tree.Header($"{kvPair.Key} ({kvPair.Value.Objects.Count} objects [{kvPair.Value.Objects.Count(x => x.IsRenderedByGame())} rendered])###object-{kvPair.Key}");

            if (!show)
                continue;

            Im.Text($"ActorIdentifier");
            Im.Text($"PlayerName: {kvPair.Key.PlayerName.ToString()}");
            Im.Text($"HomeWorld: {kvPair.Key.HomeWorld}");
            Im.Text($"Retainer: {kvPair.Key.Retainer}");
            Im.Text($"Kind: {kvPair.Key.Kind}");
            Im.Text($"Data id: {kvPair.Key.DataId}");
            Im.Text($"Index: {kvPair.Key.Index.Index}");
            Im.Text($"Type: {kvPair.Key.Type}");
            Im.Text($"Special: {kvPair.Key.Special.ToString()}");
            Im.Text($"ToName: {kvPair.Key.ToName()}");
            Im.Text($"ToNameWithoutOwnerName: {kvPair.Key.ToNameWithoutOwnerName()}");
            (var actorIdentifier, var specialResult) = _gameObjectService.GetTrueActorForSpecialTypeActor(kvPair.Key);
            Im.Text($"True actor: {actorIdentifier.ToName()} ({specialResult})");

            Im.Line.Spacing();
            Im.Line.Spacing();

            Im.Text($"Objects");
            Im.Text($"Valid: {kvPair.Value.Valid}");
            Im.Text($"Label: {kvPair.Value.Label}");
            Im.Text($"Count: {kvPair.Value.Objects.Count}");
            foreach (var item in kvPair.Value.Objects)
            {
                Im.Text($"[{item.Index}] - {item}, valid: {item.Valid}, rendered: {item.IsRenderedByGame()}");
            }

            Im.Line.Spacing();
            Im.Line.Spacing();
        }
    }

    private void DrawProfileManager()
    {
        int enabled = 0;
        int temporary = 0;
        List<Profile> invalidProfiles = new List<Profile>(_profileManager.Profiles.Count);

        foreach (var profile in _profileManager.Profiles)
        {
            if (profile.Enabled)
                enabled++;

            if (profile.IsTemporary)
                temporary++;

            if (profile.Index >= _profileManager.Profiles.Count || profile.Index < 0 || _profileManager.Profiles[profile.Index] != profile)
                invalidProfiles.Add(profile);
        }

        Im.Text($"Profiles count: {_profileManager.Profiles.Count}");
        Im.Text($"Enabled profiles: {enabled}");
        Im.Text($"Temporary profiles: {temporary}");
        Im.Text($"Invalid profiles: {invalidProfiles.Count}");

        foreach (var profile in invalidProfiles)
        {
            DrawSingleProfile("pm-invalid", profile);
        }
    }

    private void DrawSingleProfile(string prefix, Profile profile)
    {
        string name = profile.Name;
        string characterName = string.Join(',', profile.Characters.Select(x => x.ToNameWithoutOwnerName().Incognify()));

#if INCOGNIFY_STRINGS
        name = name.Incognify();
        //characterName = characterName.Incognify();
#endif

        var show = Im.Tree.Header($"[{profile.Index}] [{(profile.Enabled ? "E" : "D")}] [P:{profile.Priority}] {name} on {characterName} [{profile.ProfileType}] [{profile.UniqueId}]###{prefix}-profile-{profile.UniqueId}");

        if (!show)
            return;

        Im.Text($"ID: {profile.UniqueId}");
        Im.Text($"Index: {profile.Index} (Valid: {profile.Index == _profileManager.Profiles.IndexOf(profile)})");
        Im.Text($"Enabled: {(profile.Enabled ? "Enabled" : "Disabled")}");
        Im.Text($"State : {(profile.IsTemporary ? "Temporary" : "Permanent")}");
        Im.Text($"Source : {profile.Source}");
        var showTemplates = Im.Tree.Header($"Templates###{prefix}-profile-{profile.UniqueId}-templates");

        if (showTemplates)
        {
            foreach (var template in profile.Templates)
            {
                DrawSingleTemplate($"profile-{profile.UniqueId}", template, profile.DisabledTemplates.Contains(template.UniqueId) ? " [Disabled]" : null);
            }
        }
    }

    private void DrawSingleTemplate(string prefix, Template template, string? additionalText = null)
    {
        string name = template.Name;

#if INCOGNIFY_STRINGS
        name = name.Incognify();
#endif

        var show = Im.Tree.Header($"{name} [{template.UniqueId}]{(additionalText != null ? additionalText : string.Empty)}###{prefix}-template-{template.UniqueId}");

        if (!show)
            return;

        Im.Text($"ID: {template.UniqueId}");
        Im.Text($"Source : {template.Source}");

        Im.Text($"Bones:");
        foreach (var kvPair in template.Bones)
        {
#if !INCOGNIFY_STRINGS
            Im.Text($"{kvPair.Key}: p: {kvPair.Value.Translation} | r: {kvPair.Value.Rotation} | s: {kvPair.Value.Scaling} | cs: {kvPair.Value.ChildScaling}{(!kvPair.Value.ChildScalingIndependent ? " (link)" : string.Empty)}");
#else
            Im.Text($"{BoneData.GetBoneDisplayName(kvPair.Key)} ({kvPair.Key}): p: {(kvPair.Value.Translation.IsApproximately(Vector3.Zero) ? "Approx. not changed" : "Changed")} | r: {(kvPair.Value.Rotation.IsApproximately(Vector3.Zero) ? "Approx. not changed" : "Changed")} | s: {(kvPair.Value.Scaling.IsApproximately(Vector3.One) ? "Not changed" : "Changed")} | cs: {(!kvPair.Value.ChildScalingIndependent ? "Link" : (kvPair.Value.ChildScaling.IsApproximately(Vector3.One) ? "Not changed" : "Changed"))}");
#endif
        }
    }

    private void DrawSingleArmature(string prefix, Armature armature)
    {
        var show = Im.Tree.Header($"{armature} [{(armature.IsBuilt ? "Built" : "Not built")}, {(armature.IsVisible ? "Visible" : "Not visible")}]###{prefix}-armature-{armature.GetHashCode()}");

        if (!show)
            return;

        if (armature.IsBuilt)
        {
            Im.Text($"Total bones: {armature.TotalBoneCount}");
            Im.Text($"Partial skeletons: {armature.PartialSkeletonCount}");
            Im.Text($"Root bone: {armature.MainRootBone}");
        }

        Im.Text($"Actor: {armature.ActorIdentifier.IncognitoDebug()}");
        Im.Text($"Last seen: {armature.LastSeen} (UTC)");

        var bonesShow = Im.Tree.Header($"Armature bones###{prefix}-armature-{armature.GetHashCode()}-bones");

        if (!bonesShow)
            return;

        var bones = armature.GetAllBones().ToList();
        Im.Text($"{bones.Count} bones");

        foreach (var bone in bones)
        {
            Im.Text($"{BoneData.GetBoneDisplayName(bone.BoneName)} [{bone.BoneName}] ({bone.PartialSkeletonIndex}-{bone.BoneIndex})");
        }
    }
}
