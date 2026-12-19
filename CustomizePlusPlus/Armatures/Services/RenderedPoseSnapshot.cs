using System.Threading;
using CustomizePlusPlus.Core.Data;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace CustomizePlusPlus.Armatures.Services;

/// <summary>
/// Captures the watched character's Havok model-space poses in the render hook, after Customize+ applied its bone edits,
/// so the UI overlay can read the rendered pose instead of the pre-edit pose visible during ImGui draw.
/// </summary>
public sealed unsafe class RenderedPoseSnapshot
{
    private readonly object _lock = new();
    private nint _targetCharacterBase;
    private nint _capturedCharacterBase;
    private hkQsTransformf[][] _partials = [];
    private int[] _boneCounts = [];
    private int _capturedPartialCount;

    /// <summary> Whether a character is watched; nothing is captured while none is. </summary>
    public bool HasTarget
        => Volatile.Read(ref _targetCharacterBase) != 0;

    /// <summary> Whether <paramref name="candidate"/> is the watched <paramref name="target"/>; never while none is watched. </summary>
    internal static bool IsTarget(nint candidate, nint target)
        => candidate != 0 && candidate == target;

    /// <summary> Sets the character draw object whose pose should be captured during the render hook. </summary>
    public void SetTarget(nint characterBase)
    {
        var previous = Volatile.Read(ref _targetCharacterBase);
        if (previous == characterBase)
            return;

        Volatile.Write(ref _targetCharacterBase, characterBase);
        lock (_lock)
            _capturedCharacterBase = 0;
    }

    /// <summary> Captures the live model-space poses when <paramref name="cBase"/> is the watched target. </summary>
    public void CaptureIfTarget(CharacterBase* cBase)
    {
        if (!IsTarget((nint)cBase, Volatile.Read(ref _targetCharacterBase)) || cBase->Skeleton == null)
            return;

        var skeleton = cBase->Skeleton;
        var partialCount = Math.Max(0, (int)skeleton->PartialSkeletonCount);

        lock (_lock)
        {
            if ((nint)cBase != Volatile.Read(ref _targetCharacterBase))
                return;

            if (_partials.Length < partialCount)
            {
                Array.Resize(ref _partials, partialCount);
                Array.Resize(ref _boneCounts, partialCount);
            }

            for (var p = 0; p < partialCount; ++p)
            {
                var pose = skeleton->PartialSkeletons[p].GetHavokPose(Constants.TruePoseIndex);
                if (pose == null)
                {
                    _boneCounts[p] = 0;
                    continue;
                }

                var modelPose = pose->ModelPose;
                var boneCount = Math.Max(0, modelPose.Length);
                if (_partials[p] == null || _partials[p].Length < boneCount)
                    _partials[p] = new hkQsTransformf[boneCount];

                for (var b = 0; b < boneCount; ++b)
                    _partials[p][b] = modelPose[b];

                _boneCounts[p] = boneCount;
            }

            _capturedPartialCount = partialCount;
            _capturedCharacterBase = (nint)cBase;
        }
    }

    /// <summary> Copies the last captured poses for <paramref name="characterBase"/> into caller-owned buffers. </summary>
    public bool CopyFramePoses(nint characterBase, ref hkQsTransformf[][] destination, ref int[] counts, out int partialCount)
    {
        lock (_lock)
        {
            if (characterBase == 0 || _capturedCharacterBase != characterBase)
            {
                partialCount = 0;
                return false;
            }

            partialCount = _capturedPartialCount;
            if (destination.Length < partialCount)
                Array.Resize(ref destination, partialCount);
            if (counts.Length < partialCount)
                Array.Resize(ref counts, partialCount);

            for (var p = 0; p < partialCount; ++p)
            {
                var count = _boneCounts[p];
                counts[p] = count;
                if (count <= 0)
                    continue;

                if (destination[p] == null || destination[p].Length < count)
                    destination[p] = new hkQsTransformf[count];

                Array.Copy(_partials[p], destination[p], count);
            }

            return true;
        }
    }
}
