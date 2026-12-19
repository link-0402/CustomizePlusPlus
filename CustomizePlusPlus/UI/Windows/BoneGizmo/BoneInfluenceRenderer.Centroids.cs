using CustomizePlusPlus.Armatures.Data;
using CustomizePlusPlus.Core.Extensions;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary> Where the mesh weighted to each bone sits on the preview character, so the overlay can put the bone dots there. </summary>
public sealed unsafe partial class BoneInfluenceRenderer
{
    //per worn model, dropped with the model when it is no longer worn
    private readonly ConditionalWeakTable<ModelEntry, ModelWeights> _modelWeights = new();

    private readonly HashSet<string> _centreBones = new();
    private readonly Dictionary<string, (bool InSkeleton, bool Read, Matrix4x4 InverseBind, Matrix4x4 Pose)> _centrePoses = new();
    private readonly HashSet<string> _unposedCentres = new();
    private readonly Dictionary<string, (Vector3 WeightedPosition, float Weight)> _centreSums = new();
    private readonly Dictionary<string, Vector3> _weightCentres = new();

    //the skeleton's children by bone name, rebuilt when the armature or the skeleton changes, and each bone's hidden descendants,
    //dropped also when the shown bones change
    private Armature? _hierarchyArmature;
    private int _hierarchyBoneCount = -1;
    private int _hierarchySkeletonVersion = -1;
    private readonly Dictionary<string, List<string>> _centreChildren = new();
    private readonly Dictionary<string, IReadOnlyList<string>> _centreDescendants = new();
    private readonly HashSet<string> _descendantsShownBones = new();
    private Func<string, bool>? _isDescendantShown;
    private readonly HashSet<string> _fallbackBones = new();
    private Func<string, IEnumerable<string>>? _centreChildNames;
    private Func<string, IReadOnlyList<string>>? _centreDescendantsOf;

    /// <summary>
    /// Keeps the worn models loaded, with Highlight Influence on or off, and works out where the mesh weighted to each of
    /// <paramref name="boneNames"/> sits this frame, skinned like the glow. A bone with too little weight of its own, like a parent
    /// whose mesh is weighted to its children, takes the weight of the descendants it reaches without passing through another of
    /// <paramref name="boneNames"/>, so it never lands on a shown child's dot. Read the results with <see cref="TryGetWeightCentre"/>.
    /// </summary>
    public void UpdateWeightCentres(Armature armature, CharacterBase* cBase, ushort objectIndex, IEnumerable<string> boneNames)
    {
        _weightCentres.Clear();
        _centreBones.Clear();
        _centrePoses.Clear();
        _centreSums.Clear();
        _unposedCentres.Clear();
        _fallbackBones.Clear();
        if (cBase == null || cBase->Skeleton == null)
            return;

        var (isHuman, skeletonRace) = UpdateModelCache(cBase, objectIndex);

        //every dot moves at once when the last worn model is in, instead of jumping as each one finishes; failed loads don't wait
        foreach (var entry in _frameModels)
        {
            if (entry.Model == null && entry.Load != null)
                return;
        }

        foreach (var name in boneNames)
            _centreBones.Add(name);

        if (_centreBones.Count == 0)
            return;

        //the descendants a bone borrows from depend on which bones have their own dots, so a filter or selection change drops them
        if (!_descendantsShownBones.SetEquals(_centreBones))
        {
            _descendantsShownBones.Clear();
            _descendantsShownBones.UnionWith(_centreBones);
            _centreDescendants.Clear();
        }

        AddCentreSums(_centreBones, isHuman, skeletonRace);

        //only the bones short of weight get the weight of the hidden bones below them summed too
        foreach (var name in _centreBones)
        {
            if (_unposedCentres.Contains(name) || _centreSums.GetValueOrDefault(name).Weight >= BoneWeightCentreMath.MinimumWeight)
                continue;

            UpdateCentreHierarchy(armature);
            foreach (var descendant in CentreDescendants(name))
                _fallbackBones.Add(descendant);
        }

        if (_fallbackBones.Count > 0)
            AddCentreSums(_fallbackBones, isHuman, skeletonRace);

        _centreDescendantsOf ??= CentreDescendants;
        foreach (var name in _centreBones)
        {
            if (BoneWeightCentreMath.TryCentreWithDescendants(name, _centreSums, _unposedCentres, _centreDescendantsOf, out var centre))
                _weightCentres[name] = centre;
        }
    }

    /// <summary> Adds every worn model's part of the centre of each of <paramref name="bones"/> to <see cref="_centreSums"/>. </summary>
    private void AddCentreSums(HashSet<string> bones, bool isHuman, ushort skeletonRace)
    {
        foreach (var entry in _frameModels)
        {
            if (entry.Model is not { } model)
                continue;

            if (isHuman)
                UpdateModelDeformer(entry, skeletonRace);

            var weights = VisibleWeights(entry, model);
            foreach (var (bone, start, count) in weights.Groups)
            {
                var name = model.BoneNames[bone];
                if (!bones.Contains(name) || _unposedCentres.Contains(name))
                    continue;

                //the centre is skinned over every bone the vertices are weighted to, not just this one
                var pairs = weights.Pairs.AsSpan(start, count);
                var posed = true;
                foreach (var pair in pairs)
                {
                    if (pair.Partner >= 0 && pair.Partner < weights.Joints.Length)
                        posed &= UpdateCentreJoint(entry, weights, pair.Partner);
                }

                //a partner the skeleton has but whose pose can't be read this frame: the dot goes back to the joint for the frame
                if (!posed)
                {
                    _unposedCentres.Add(name);
                    continue;
                }

                ref var sum = ref CollectionsMarshal.GetValueRefOrAddDefault(_centreSums, name, out _);
                BoneWeightCentreMath.AddBone(pairs, weights.Joints, ref sum.WeightedPosition, ref sum.Weight);
            }
        }
    }

    /// <summary>
    /// Children by bone name over every partial skeleton: all bones of a name count, so the face partial's root brings the face's
    /// bones along under the body's head bone, the same rule the glow's target bones follow.
    /// </summary>
    private void UpdateCentreHierarchy(Armature armature)
    {
        if (_hierarchyArmature == armature && _hierarchyBoneCount == armature.TotalBoneCount && _hierarchySkeletonVersion == _skeletonVersion)
            return;

        _hierarchyArmature = armature;
        _hierarchyBoneCount = armature.TotalBoneCount;
        _hierarchySkeletonVersion = _skeletonVersion;
        _centreChildren.Clear();
        _centreDescendants.Clear();
        foreach (var bone in armature.GetAllBones())
        {
            if (!_centreChildren.TryGetValue(bone.BoneName, out var children))
                _centreChildren[bone.BoneName] = children = new List<string>();

            foreach (var child in bone.ChildBones)
                children.Add(child.BoneName);
        }
    }

    /// <summary>
    /// The descendants the bone reaches without passing through a bone with its own dot, worked out once per skeleton and set of
    /// shown bones. The same list decides which bones get summed and which go into the centre.
    /// </summary>
    private IReadOnlyList<string> CentreDescendants(string bone)
    {
        if (_centreDescendants.TryGetValue(bone, out var descendants))
            return descendants;

        _centreChildNames ??= name => _centreChildren.TryGetValue(name, out var children) ? children : [];
        _isDescendantShown ??= _descendantsShownBones.Contains;
        descendants = BoneWeightCentreMath.Descendants(bone, _centreChildNames, _isDescendantShown);
        _centreDescendants[bone] = descendants;
        return descendants;
    }

    /// <summary> The centre of the mesh weighted to the bone from the last <see cref="UpdateWeightCentres"/>, in character model space. </summary>
    public bool TryGetWeightCentre(string boneName, out Vector3 centre)
        => _weightCentres.TryGetValue(boneName, out centre);

    /// <summary>
    /// The same model upkeep <see cref="Draw"/> starts with: follows the character, grabs this frame's skeleton and worn models
    /// and resolves the game paths and the deformer file. Running it again in the same frame finds nothing changed.
    /// </summary>
    private (bool IsHuman, ushort SkeletonRace) UpdateModelCache(CharacterBase* cBase, ushort objectIndex)
    {
        if ((nint)cBase != _characterBase || objectIndex != _objectIndex)
        {
            Clear();
            _characterBase = (nint)cBase;
            _objectIndex = objectIndex;
        }

        _poseSnapshot.SetTarget((nint)cBase);
        ++_frame;
        var isHuman = cBase->GetModelType() == CharacterBase.ModelType.Human;
        var skeletonRace = isHuman ? ((Human*)cBase)->RaceSexId : (ushort)0;

        UpdateSkeleton(cBase);
        var modelSetChanged = CaptureModels(cBase);
        if (isHuman)
        {
            if (modelSetChanged)
                UpdateGamePaths();

            UpdateDeformerFile(modelSetChanged);
        }

        return (isHuman, skeletonRace);
    }

    /// <summary>
    /// Fills the model's joint for one bone once per frame, the same joint the glow skins with; identity for a bone the skeleton
    /// does not have, as <see cref="BoneInfluenceMath.Skin"/> treats it. False when the skeleton has the bone but its pose can't be
    /// read this frame.
    /// </summary>
    private bool UpdateCentreJoint(ModelEntry entry, ModelWeights weights, int boneIndex)
    {
        if (weights.JointFrames[boneIndex] == _frame)
            return weights.JointPosed[boneIndex];

        weights.JointFrames[boneIndex] = _frame;
        var name = entry.Model!.BoneNames[boneIndex];
        ref var pose = ref CollectionsMarshal.GetValueRefOrAddDefault(_centrePoses, name, out var exists);
        if (!exists)
        {
            pose.InSkeleton = _skeletonBones.TryGetValue(name, out var skeletonBone);
            pose.Read = pose.InSkeleton && TryReadModelPose(skeletonBone, out pose.Pose);
            pose.InverseBind = pose.InSkeleton ? skeletonBone.InverseBind : Matrix4x4.Identity;
        }

        weights.JointPosed[boneIndex] = !pose.InSkeleton || pose.Read;
        if (!pose.Read)
        {
            weights.Joints[boneIndex] = Matrix4x4.Identity;
            return weights.JointPosed[boneIndex];
        }

        var deformer = entry.Deformers != null ? entry.Deformers[boneIndex] : Matrix4x4.Identity;
        weights.Joints[boneIndex] = BoneInfluenceMath.Joint(deformer, pose.InverseBind, pose.Pose);
        return true;
    }

    /// <summary> The model's pair sums over the submeshes drawn with its enabled attributes, summed again when they change. </summary>
    private ModelWeights VisibleWeights(ModelEntry entry, InfluenceModel model)
    {
        var weights = _modelWeights.GetValue(entry, _ => new ModelWeights());
        if (weights.Model == model && weights.AttributeMask == entry.AttributeMask)
            return weights;

        weights.Model = model;
        weights.AttributeMask = entry.AttributeMask;
        if (weights.Joints.Length != model.BoneNames.Length)
        {
            weights.Joints = new Matrix4x4[model.BoneNames.Length];
            weights.JointFrames = new int[model.BoneNames.Length];
            weights.JointPosed = new bool[model.BoneNames.Length];
        }

        weights.Pairs = BoneWeightCentreMath.VisibleSums(model.Meshes, entry.AttributeMask);
        BoneWeightCentreMath.BoneGroups(weights.Pairs, model.BoneNames.Length, weights.Groups);
        return weights;
    }

    /// <summary> This frame's model space pose of a skeleton bone. </summary>
    private bool TryReadModelPose(in SkeletonBone bone, out Matrix4x4 pose)
        => TryGetPose(bone, out pose);

    private sealed class ModelWeights
    {
        public InfluenceModel? Model { get; set; }
        public uint AttributeMask { get; set; }

        /// <summary> The visible pair sums, sorted by bone, then partner. </summary>
        public BonePairSum[] Pairs { get; set; } = [];

        /// <summary> Where each bone's pairs are in <see cref="Pairs"/>. </summary>
        public List<(short Bone, int Start, int Count)> Groups { get; } = new();

        /// <summary> Per model bone, only the partners of shown bones are filled each frame. </summary>
        public Matrix4x4[] Joints { get; set; } = [];

        /// <summary> Per model bone, the frame its joint was last filled. </summary>
        public int[] JointFrames { get; set; } = [];

        /// <summary> Per model bone, false when that frame's pose of a bone the skeleton has couldn't be read. </summary>
        public bool[] JointPosed { get; set; } = [];
    }
}
