using CustomizePlusPlus.Core.Data;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace CustomizePlusPlus.Armatures.Data;

/// <summary>
///     Represents a single bone of an ingame character's skeleton, read-only.
/// </summary>
public unsafe class ModelBone
{
    public enum PoseType
    {
        Local, Model, BindPose, World
    }

    public readonly Armature MasterArmature;

    public readonly int PartialSkeletonIndex;
    public readonly int BoneIndex;

    /// <summary>
    /// Gets the model bone corresponding to this model bone's parent, if it exists.
    /// (It should in all cases but the root of the skeleton)
    /// </summary>
    public ModelBone? ParentBone => _parentPartialIndex >= 0 && _parentBoneIndex >= 0
        ? MasterArmature[_parentPartialIndex, _parentBoneIndex]
        : null;
    private int _parentPartialIndex = -1;
    private int _parentBoneIndex = -1;

    /// <summary>
    /// Gets each model bone for which this model bone corresponds to a direct parent thereof.
    /// A model bone may have zero children.
    /// </summary>
    public IEnumerable<ModelBone> ChildBones => _childPartialIndices.Zip(_childBoneIndices, (x, y) => MasterArmature[x, y]);
    public IEnumerable<ModelBone> GetDescendants()
    {
        var list = ChildBones.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            list.AddRange(list[i].ChildBones.ToList());
        }
        return list;
    }
    private List<int> _childPartialIndices = new();
    private List<int> _childBoneIndices = new();

    /// <summary>
    /// Gets the model bone that forms a mirror image of this model bone, if one exists.
    /// </summary>
    public ModelBone? TwinBone => _twinPartialIndex >= 0 && _twinBoneIndex >= 0
        ? MasterArmature[_twinPartialIndex, _twinBoneIndex]
        : null;
    private int _twinPartialIndex = -1;
    private int _twinBoneIndex = -1;

    /// <summary>
    /// Maps an edit of this bone onto its <see cref="TwinBone"/> (see <see cref="TwinMirror"/>), from the two bones' reference poses.
    /// Null without a twin or reference poses, or when the twin does not sit at this bone's mirror image.
    /// </summary>
    public Matrix4x4? MirrorToTwin
    {
        get
        {
            if (!_mirrorToTwinKnown)
            {
                _mirrorToTwin = _referencePose is { } self && TwinBone?._referencePose is { } twin
                    ? TwinMirror.Between(self.Position, self.Rotation, twin.Position, twin.Rotation)
                    : null;
                _mirrorToTwinKnown = true;
            }

            return _mirrorToTwin;
        }
    }
    private Matrix4x4? _mirrorToTwin;
    private bool _mirrorToTwinKnown;

    /// <summary>
    /// How the editor shows this bone's rotation relative to the body, from its reference pose; <see cref="RotationDisplay.Fallback"/>
    /// without one.
    /// </summary>
    internal RotationDisplay RotationDisplay
        => _rotationDisplay ??= _referencePose is { } self
            ? RotationDisplay.FromReference(self.Rotation, RotationDisplay.SideOf(BoneName, self.Position, TwinBone?._referencePose?.Position))
            : RotationDisplay.Fallback;
    private RotationDisplay? _rotationDisplay;

    /// <summary> The bone's model space transform in its partial skeleton's reference pose, null if the skeleton gave none. </summary>
    private (Vector3 Position, Quaternion Rotation)? _referencePose;

    /// <summary>
    /// The name of the bone within the in-game skeleton. Referred to in some places as its "code name".
    /// </summary>
    public string BoneName;

    public ModelBone(Armature arm, string codeName, int partialIdx, int boneIdx)
    {
        MasterArmature = arm;
        PartialSkeletonIndex = partialIdx;
        BoneIndex = boneIdx;

        BoneName = codeName;
    }

    /// <summary>
    /// Indicate a bone to act as this model bone's "parent".
    /// </summary>
    public void AddParent(int parentPartialIdx, int parentBoneIdx)
    {
        if (_parentPartialIndex != -1 || _parentBoneIndex != -1)
        {
            throw new Exception($"Tried to add redundant parent to model bone -- {this}");
        }

        _parentPartialIndex = parentPartialIdx;
        _parentBoneIndex = parentBoneIdx;
    }

    /// <summary>
    /// Indicate that a bone is one of this model bone's "children".
    /// </summary>
    public void AddChild(int childPartialIdx, int childBoneIdx)
    {
        _childPartialIndices.Add(childPartialIdx);
        _childBoneIndices.Add(childBoneIdx);
    }

    /// <summary>
    /// Indicate a bone that acts as this model bone's mirror image, or "twin".
    /// </summary>
    public void AddTwin(int twinPartialIdx, int twinBoneIdx)
    {
        _twinPartialIndex = twinPartialIdx;
        _twinBoneIndex = twinBoneIdx;
        _mirrorToTwinKnown = false;
        _rotationDisplay = null;
    }

    /// <summary>
    /// Set the bone's model space transform in its partial skeleton's reference pose, used for <see cref="MirrorToTwin"/> and
    /// <see cref="RotationDisplay"/>.
    /// </summary>
    public void SetReferencePose(Vector3 position, Quaternion rotation)
    {
        _referencePose = (position, rotation);
        _mirrorToTwinKnown = false;
        _rotationDisplay = null;
    }

    public override string ToString()
    {
        //string numCopies = _copyIndices.Count > 0 ? $" ({_copyIndices.Count} copies)" : string.Empty;
        return $"{BoneName} ({BoneData.GetBoneDisplayName(BoneName)}) @ <{PartialSkeletonIndex}, {BoneIndex}>";
    }

    /// <summary>
    /// Get the lineage of this model bone, going back to the skeleton's root bone.
    /// </summary>
    public IEnumerable<ModelBone> GetAncestors(bool includeSelf = true) => includeSelf
        ? GetAncestors(new List<ModelBone>() { this })
        : GetAncestors(new List<ModelBone>());

    private IEnumerable<ModelBone> GetAncestors(List<ModelBone> tail)
    {
        tail.Add(this);
        if (ParentBone is ModelBone mb && mb != null)
        {
            return mb.GetAncestors(tail);
        }
        else
        {
            return tail;
        }
    }

    /// <summary>
    /// Gets all model bones with a lineage that contains this one.
    /// </summary>
    public IEnumerable<ModelBone> GetDescendants(bool includeSelf = false) => includeSelf
        ? GetDescendants(this)
        : GetDescendants(null);

    private IEnumerable<ModelBone> GetDescendants(ModelBone? first)
    {
        var output = first != null
            ? new List<ModelBone>() { first }
            : new List<ModelBone>();

        output.AddRange(ChildBones);

        using (var iter = output.GetEnumerator())
        {
            while (iter.MoveNext())
            {
                output.AddRange(iter.Current.ChildBones);
                yield return iter.Current;
            }
        }
    }

    /// <summary>
    /// Given a character base to which this model bone's master armature (presumably) applies,
    /// return the game's transform value for this model's in-game sibling within the given reference frame.
    /// <see cref="Constants.NullTransform"/> when the character's skeleton doesn't have this bone (it changed since the armature was built).
    /// </summary>
    public hkQsTransformf GetGameTransform(CharacterBase* cBase, PoseType refFrame)
    {
        if (cBase == null || cBase->Skeleton == null) return Constants.NullTransform;

        var skelly = cBase->Skeleton;
        if (!IsInRange(PartialSkeletonIndex, skelly->PartialSkeletonCount)) return Constants.NullTransform;

        var targetPose = skelly->PartialSkeletons[PartialSkeletonIndex].GetHavokPose(Constants.TruePoseIndex);
        if (targetPose == null || targetPose->Skeleton == null) return Constants.NullTransform;

        //the pose's own arrays too: indexing them isn't checked
        switch (refFrame)
        {
            case PoseType.Local:
                return IsInRange(BoneIndex, Math.Min(targetPose->Skeleton->Bones.Length, targetPose->LocalPose.Length))
                    ? targetPose->LocalPose[BoneIndex]
                    : Constants.NullTransform;
            case PoseType.Model:
                return IsInRange(BoneIndex, Math.Min(targetPose->Skeleton->Bones.Length, targetPose->ModelPose.Length))
                    ? targetPose->ModelPose[BoneIndex]
                    : Constants.NullTransform;
            default:
                return Constants.NullTransform; //TODO properly implement the other options
        }
    }

    /// <summary> Whether <paramref name="index"/> is one of the <paramref name="count"/> entries of a native array. </summary>
    internal static bool IsInRange(int index, int count)
        => index >= 0 && index < count;
}
