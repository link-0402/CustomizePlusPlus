using CustomizePlusPlus.Armatures.Data;
using CustomizePlusPlus.Armatures.Services;
using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Extensions;
using CustomizePlusPlus.Interop.Ipc;
using CustomizePlusPlus.Templates;
using Dalamud.Interface;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using Penumbra.GameData.Files;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using CameraManager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager;
using D3D11Texture2D = TerraFX.Interop.DirectX.ID3D11Texture2D;
using KernelDevice = FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Device;
using RenderTargetManager = FFXIVClientStructs.FFXIV.Client.Graphics.Render.RenderTargetManager;

namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary>
/// Glows the part of the preview character that a bone moves: the worn models are posed on the CPU, every vertex gets its weight to
/// the bone, and <see cref="BoneGlowPass"/> draws that copy on the GPU, keeping only the pixels where it lies on the game's depth buffer.
/// The glow so stays on the mesh the game actually shows, never through clothing or other things in front, with a soft per-pixel
/// weight gradient. The result is one full-screen image in the overlay's draw list.
/// </summary>
/// <remarks> Everything that reads the game runs in <see cref="Draw"/> on the framework thread; background tasks only read and parse files. </remarks>
public sealed unsafe partial class BoneInfluenceRenderer : IDisposable
{
    private const int MaxSlots = 64;

    //below this many glowing vertices a frame, starting threads costs more than skinning on one
    private const int ParallelSkinningThreshold = 16384;
    private const int SkinRangeSize = 4096;

    private readonly PluginConfiguration _configuration;
    private readonly TemplateEditorManager _editorManager;
    private readonly PenumbraIpcHandler _penumbra;
    private readonly IDataManager _gameData;
    private readonly IUiBuilder _uiBuilder;
    private readonly RenderedPoseSnapshot _poseSnapshot;
    private readonly Logger _logger;

    private readonly Dictionary<string, ModelEntry> _models = new();
    private readonly List<ModelEntry> _frameModels = new();
    private readonly HashSet<string> _loggedFailures = new();
    private readonly SlotKey[] _slotKeys = new SlotKey[MaxSlots];
    private readonly ModelEntry?[] _slotEntries = new ModelEntry?[MaxSlots];
    private int _frame;

    private nint _characterBase;
    private ushort _objectIndex;

    private readonly List<(nint Skeleton, int BoneCount)> _skeletonSignature = new();
    private readonly Dictionary<string, SkeletonBone> _skeletonBones = new();
    private hkaPose*[] _framePoses = [];
    private hkQsTransformf[][] _capturedPoses = [];
    private int[] _capturedBoneCounts = [];
    private int _capturedPartialCount;
    private bool _hasCapturedPoses;
    private int _skeletonVersion;

    private Armature? _boneMapArmature;
    private int _boneMapBoneCount = -1;
    private int _boneMapSkeletonVersion = -1;
    private readonly Dictionary<string, List<ModelBone>> _armatureBones = new();

    private TargetKey? _targetKey;
    private HashSet<string> _targets = new();
    private int _targetVersion;

    private string? _deformerPath;
    private Task<PbdFile>? _deformerLoad;
    private PbdFile? _deformerFile;
    private int _deformerVersion;

    private int[] _compactScratch = [];
    private readonly HashSet<int> _usedScratch = new();

    //this frame's skinned glow over all worn models, reused between frames
    private GlowVertex[] _glowVertices = [];
    private bool[] _glowVertexValid = [];
    private uint[] _glowIndices = [];

    //each mesh's first slot in the vertex array, and the pieces the skinning is split into
    private readonly List<MeshSlot> _meshSlots = new();
    private readonly List<SkinRange> _skinRanges = new();
    private readonly Action<int> _skinRange;

    private BoneGlowPass? _glowPass;
    private bool _glowPassFailed;
    private bool _loggedFirstGlow;
    private bool _disposed;

    public BoneInfluenceRenderer(
        PluginConfiguration configuration,
        TemplateEditorManager editorManager,
        PenumbraIpcHandler penumbra,
        IDataManager gameData,
        IUiBuilder uiBuilder,
        RenderedPoseSnapshot poseSnapshot,
        Logger logger)
    {
        _configuration = configuration;
        _editorManager = editorManager;
        _penumbra = penumbra;
        _gameData = gameData;
        _uiBuilder = uiBuilder;
        _poseSnapshot = poseSnapshot;
        _logger = logger;
        _skinRange = SkinRangeAt;
    }

    public void Dispose()
    {
        _disposed = true;
        _glowPass?.Dispose();
        _glowPass = null;
    }

    /// <summary> Drops every cache, for when the editor closes or the character changes. Keeps the GPU pass, but lets it try again after a failure. </summary>
    public void Clear()
    {
        _glowPassFailed = false;
        _hasCapturedPoses = false;
        _capturedPartialCount = 0;
        _poseSnapshot.SetTarget(0);
        ClearPick();
        if (_characterBase == 0 && _models.Count == 0)
            return;

        _characterBase = 0;
        _models.Clear();
        _frameModels.Clear();
        Array.Clear(_slotKeys);
        Array.Clear(_slotEntries);
        _skeletonSignature.Clear();
        _skeletonBones.Clear();
        _framePoses = [];
        _boneMapArmature = null;
        _armatureBones.Clear();
        _targetKey = null;
        _targets = new HashSet<string>();
        _deformerPath = null;
        _deformerLoad = null;
        _deformerFile = null;
        ++_skeletonVersion;
        ++_targetVersion;
        ++_deformerVersion;
    }

    /// <summary> Keeps the worn models loaded and draws the glow of <paramref name="boneName"/>, if any. </summary>
    /// <param name="toView"> Character model space to view space. </param>
    /// <param name="toClip"> Character model space to clip space. </param>
    public void Draw(Armature armature, CharacterBase* cBase, ushort objectIndex, string? boneName, in Matrix4x4 toView, in Matrix4x4 toClip,
        Vector2 origin, Vector2 size)
    {
        if (_disposed || !_configuration.EditorConfiguration.HighlightBoneInfluence || cBase == null || cBase->Skeleton == null)
            return;

        var (isHuman, skeletonRace) = UpdateModelCache(cBase, objectIndex);
        if (boneName == null || !UpdateTargets(armature, boneName) || _targets.Count == 0)
            return;

        _glowFactors = null;
        DrawGlowingModels(isHuman, skeletonRace, toView, toClip, origin, size);
    }

    /// <summary>
    /// Skins and draws the glow of the worn models for the bones picked before: <see cref="_targets"/>, or the point gizmo's shares
    /// in <see cref="_glowFactors"/> when set.
    /// </summary>
    private void DrawGlowingModels(bool isHuman, ushort skeletonRace, in Matrix4x4 toView, in Matrix4x4 toClip, Vector2 origin, Vector2 size)
    {
        var vertexTotal = 0;
        var indexTotal = 0;
        foreach (var entry in _frameModels)
        {
            if (entry.Model == null || IsModelSkippedForGlow(entry))
                continue;

            if (isHuman)
                UpdateModelDeformer(entry, skeletonRace);

            UpdateGlow(entry);
            foreach (var mesh in entry.ActiveMeshes)
            {
                vertexTotal += mesh.Vertices.Count;
                indexTotal += mesh.Triangles.Count;
            }
        }

        //a pass that threw or refused for good stays off until the next Clear, so it cannot spam the log or skin for nothing every frame
        if (indexTotal == 0 || _glowPassFailed)
            return;

        var (vertexCount, indexCount) = BuildGeometry(vertexTotal, indexTotal);
        if (indexCount > 0)
            DrawGlow(toView, toClip, origin, size, vertexCount, indexCount);
    }

    private static bool IsModelSkippedForGlow(ModelEntry entry)
        => BoneInfluenceFiles.ShouldSkipModelForGlow(entry.GamePath) || BoneInfluenceFiles.ShouldSkipModelForGlow(entry.Path);

    /// <summary> Rebuilds the bind poses when a partial skeleton changes and grabs this frame's poses. </summary>
    private void UpdateSkeleton(CharacterBase* cBase)
    {
        _hasCapturedPoses = _poseSnapshot.CopyFramePoses((nint)cBase, ref _capturedPoses, ref _capturedBoneCounts, out _capturedPartialCount);
        var skeleton = cBase->Skeleton;
        var partialCount = Math.Max(0, (int)skeleton->PartialSkeletonCount);
        if (_framePoses.Length != partialCount)
            _framePoses = new hkaPose*[partialCount];

        var changed = _skeletonSignature.Count != partialCount;
        for (var i = 0; i < partialCount; ++i)
        {
            var partial = skeleton->PartialSkeletons[i];
            var pose = partial.GetHavokPose(Constants.TruePoseIndex);
            _framePoses[i] = pose;

            var havokSkeleton = pose != null ? pose->Skeleton : null;
            var signature = ((nint)havokSkeleton, havokSkeleton != null ? havokSkeleton->Bones.Length : 0);
            if (i < _skeletonSignature.Count && _skeletonSignature[i] == signature)
                continue;

            changed = true;
            if (i < _skeletonSignature.Count)
                _skeletonSignature[i] = signature;
            else
                _skeletonSignature.Add(signature);
        }

        if (!changed)
            return;

        _skeletonSignature.RemoveRange(partialCount, _skeletonSignature.Count - partialCount);
        _skeletonBones.Clear();
        for (var i = 0; i < partialCount; ++i)
        {
            var pose = _framePoses[i];
            if (pose == null || pose->Skeleton == null)
                continue;

            var havokSkeleton = pose->Skeleton;
            var boneCount = Math.Min(havokSkeleton->Bones.Length, Math.Min(havokSkeleton->ReferencePose.Length, havokSkeleton->ParentIndices.Length));
            var local = new Matrix4x4[boneCount];
            var parents = new short[boneCount];
            for (var b = 0; b < boneCount; ++b)
            {
                var reference = havokSkeleton->ReferencePose[b];
                local[b] = BoneInfluenceMath.TransformMatrix(reference.Translation.ToVector3(), reference.Rotation.ToQuaternion(),
                    reference.Scale.ToVector3());
                parents[b] = havokSkeleton->ParentIndices[b];
            }

            var bind = BoneInfluenceMath.ModelSpace(local, parents);
            for (var b = 0; b < boneCount; ++b)
            {
                //bones are merged by name, the first partial skeleton wins
                var name = havokSkeleton->Bones[b].Name.String;
                if (name == null || _skeletonBones.ContainsKey(name))
                    continue;

                if (!Matrix4x4.Invert(bind[b], out var inverseBind))
                    inverseBind = Matrix4x4.Identity;

                _skeletonBones[name] = new SkeletonBone(i, b, inverseBind);
            }
        }

        ++_skeletonVersion;
    }

    /// <summary> Finds the worn models, starts loading new ones and drops the ones no longer worn. True when the set changed. </summary>
    private bool CaptureModels(CharacterBase* cBase)
    {
        _frameModels.Clear();
        var changed = false;
        var slotCount = Math.Clamp(cBase->SlotCount, 0, MaxSlots);
        for (var slot = 0; slot < MaxSlots; ++slot)
        {
            var model = slot < slotCount && cBase->Models != null ? cBase->Models[slot] : null;
            var handle = model != null ? model->ModelResourceHandle : null;
            if (handle == null)
            {
                changed |= _slotKeys[slot].Handle != 0;
                _slotKeys[slot] = default;
                _slotEntries[slot] = null;
                continue;
            }

            //a redraw can reuse a handle's address for another file, so the file name and loaded materials are part of the key
            var fileName = handle->FileName.AsSpan();
            var hash = new HashCode();
            hash.AddBytes(fileName);

            var matCount = model->Materials != null ? Math.Min((int)model->MaterialCount, CharacterBase.MaterialsPerSlot) : 0;
            var materialHashBuilder = new HashCode();
            materialHashBuilder.Add(matCount);
            for (var m = 0; m < matCount; ++m)
            {
                var mat = model->Materials[m];
                var matHandle = mat != null ? mat->MaterialResourceHandle : null;
                materialHashBuilder.Add((nint)mat);
                materialHashBuilder.Add((nint)matHandle);
            }

            var materialHash = materialHashBuilder.ToHashCode();
            var key = new SlotKey((nint)handle, fileName.Length, hash.ToHashCode(), materialHash);

            var entry = _slotEntries[slot];
            if (_slotKeys[slot] != key || entry == null)
            {
                var materialPaths = new string?[matCount];
                for (var m = 0; m < matCount; ++m)
                {
                    var mat = model->Materials[m];
                    var matHandle = mat != null ? mat->MaterialResourceHandle : null;
                    if (matHandle == null)
                        continue;

                    var matFile = matHandle->FileName.AsSpan();
                    if (!matFile.IsEmpty)
                        materialPaths[m] = BoneInfluenceFiles.StripPenumbraPrefix(Encoding.UTF8.GetString(matFile));
                }

                changed = true;
                _slotKeys[slot] = key;
                entry = GetOrLoadModel(handle, fileName, materialPaths, materialHash);
                _slotEntries[slot] = entry;
            }

            entry.AttributeMask = model->EnabledAttributeIndexMask;
            if (entry.SeenFrame != _frame)
            {
                entry.SeenFrame = _frame;
                PollLoad(entry);
                _frameModels.Add(entry);
            }
        }

        if (changed)
        {
            foreach (var key in _models.Where(m => m.Value.SeenFrame != _frame).Select(m => m.Key).ToList())
                _models.Remove(key);
        }

        return changed;
    }

    private ModelEntry GetOrLoadModel(ModelResourceHandle* handle, ReadOnlySpan<byte> fileName, string?[] materialPaths, int materialHash)
    {
        var path = BoneInfluenceFiles.StripPenumbraPrefix(Encoding.UTF8.GetString(fileName));
        var key = BoneInfluenceFiles.PathKey(path);
        if (_models.TryGetValue(key, out var entry) && entry.Handle == (nint)handle && entry.MaterialHash == materialHash)
            return entry;

        entry = new ModelEntry(path, key, (nint)handle, materialHash)
        {
            Load = Task.Run(() =>
            {
                var parsedMaterials = new BoneInfluenceFiles.MaterialInfo?[materialPaths.Length];
                for (var i = 0; i < materialPaths.Length; ++i)
                {
                    var matPath = materialPaths[i];
                    if (string.IsNullOrEmpty(matPath))
                        continue;

                    try
                    {
                        parsedMaterials[i] = BoneInfluenceFiles.ParseMaterial(ReadFile(matPath));
                    }
                    catch
                    {
                        //missing or unreadable .mtrl falls back to name heuristics
                    }
                }

                return BoneInfluenceFiles.ParseModel(ReadFile(path), parsedMaterials, path);
            }),
        };
        _models[key] = entry;
        return entry;
    }

    private void PollLoad(ModelEntry entry)
    {
        if (entry.Model != null || entry.Load == null || !entry.Load.IsCompleted)
            return;

        if (entry.Load.IsCompletedSuccessfully)
        {
            entry.Model = entry.Load.Result;
            entry.MeshGlows = new MeshGlow[entry.Model.Meshes.Length];
            entry.Joints = new Matrix4x4[entry.Model.BoneNames.Length];
            entry.NormalJoints = new Matrix4x4[entry.Model.BoneNames.Length];
            entry.TargetFactors = new float[entry.Model.BoneNames.Length];
        }
        else
        {
            LogFailureOnce(entry.Path, entry.Load.Exception?.InnerException ?? entry.Load.Exception);
        }

        entry.Load = null;
    }

    /// <summary>
    /// Asks Penumbra once which game path each worn model was requested for, so redirected and swapped files get the race of the
    /// path the game asked for. Without an answer a model keeps its loaded path.
    /// </summary>
    private void UpdateGamePaths()
    {
        var gamePaths = new Dictionary<string, string>();
        var paths = _penumbra.GetGameObjectResourcePaths(_objectIndex);
        if (paths != null)
        {
            foreach (var (actualPath, requested) in paths)
            {
                var pick = requested.FirstOrDefault(p => BoneInfluenceFiles.RaceFromGamePath(p) != 0) ?? requested.FirstOrDefault();
                if (pick != null)
                    gamePaths[BoneInfluenceFiles.PathKey(BoneInfluenceFiles.StripPenumbraPrefix(actualPath))] = pick;
            }
        }

        foreach (var entry in _frameModels)
            entry.GamePath = gamePaths.GetValueOrDefault(entry.Key);
    }

    /// <summary> Resolves human.pbd through the character's collection when the worn models change and loads it if it is a different file. </summary>
    private void UpdateDeformerFile(bool modelSetChanged)
    {
        if (_deformerPath == null || modelSetChanged)
        {
            var resolved = _penumbra.ResolveGameObjectPath(BoneInfluenceFiles.DeformerGamePath, _objectIndex);
            var path = BoneInfluenceFiles.StripPenumbraPrefix(string.IsNullOrEmpty(resolved) ? BoneInfluenceFiles.DeformerGamePath : resolved);
            if (path != _deformerPath)
            {
                _deformerPath = path;
                _deformerFile = null;
                _deformerLoad = Task.Run(() => new PbdFile(ReadFile(path)));
                ++_deformerVersion;
            }
        }

        if (_deformerLoad is not { IsCompleted: true } load)
            return;

        if (load.IsCompletedSuccessfully)
            _deformerFile = load.Result;
        else
            LogFailureOnce(_deformerPath!, load.Exception?.InnerException ?? load.Exception);

        _deformerLoad = null;
        ++_deformerVersion;
    }

    /// <summary> Keeps the model's racial deformer matrices in step with the skeleton race, the model race and the pbd. </summary>
    private void UpdateModelDeformer(ModelEntry entry, ushort skeletonRace)
    {
        var modelRace = BoneInfluenceFiles.RaceFromGamePath(entry.GamePath ?? entry.Path);
        var key = (skeletonRace, modelRace, _deformerVersion);
        if (entry.DeformerKey == key)
            return;

        entry.DeformerKey = key;
        var matrices = _deformerFile != null ? BoneInfluenceFiles.RacialDeformer(_deformerFile, skeletonRace, modelRace) : null;
        if (matrices == null)
        {
            entry.Deformers = null;
            return;
        }

        var names = entry.Model!.BoneNames;
        entry.Deformers = new Matrix4x4[names.Length];
        for (var i = 0; i < names.Length; ++i)
            entry.Deformers[i] = matrices.TryGetValue(names[i], out var matrix) ? matrix : Matrix4x4.Identity;
    }

    /// <summary> Works out the bones that glow; false if the bone is not on the character. </summary>
    private bool UpdateTargets(Armature armature, string boneName)
    {
        if (_boneMapArmature != armature || _boneMapBoneCount != armature.TotalBoneCount || _boneMapSkeletonVersion != _skeletonVersion)
        {
            _boneMapArmature = armature;
            _boneMapBoneCount = armature.TotalBoneCount;
            _boneMapSkeletonVersion = _skeletonVersion;
            _armatureBones.Clear();
            foreach (var bone in armature.GetAllBones())
            {
                if (!_armatureBones.TryGetValue(bone.BoneName, out var list))
                    _armatureBones[bone.BoneName] = list = new List<ModelBone>(1);
                list.Add(bone);
            }

            _targetKey = null;
        }

        if (!_armatureBones.TryGetValue(boneName, out var bones))
            return false;

        string? twinName = null;
        foreach (var bone in bones)
        {
            twinName = bone.TwinBone?.BoneName;
            if (twinName != null)
                break;
        }

        var editor = _configuration.EditorConfiguration;
        var key = new TargetKey(boneName, twinName, editor.BoneMirroringEnabled, editor.ShowLiveBones, Propagates(boneName),
            twinName != null && Propagates(twinName), _boneMapSkeletonVersion);
        if (_targetKey == key)
            return true;

        _targetKey = key;
        var isMainRoot = armature.PartialSkeletonCount > 0 && armature.GetBoneCountOfPartial(0) > 0 && armature[0, 0].BoneName == boneName;
        _targets = BoneInfluenceMath.TargetBones(boneName, twinName, editor.BoneMirroringEnabled, editor.ShowLiveBones, isMainRoot,
            Propagates, ChildNames);
        ++_targetVersion;
        return true;
    }

    private bool Propagates(string boneName)
        => _editorManager.CurrentlyEditedTemplate?.Bones.TryGetValue(boneName, out var transform) == true
            && (transform.PropagateTranslation || transform.PropagateRotation || transform.PropagateScale);

    /// <summary> Children of every bone of that name, so a partial skeleton's root brings the partial's bones along. </summary>
    private IEnumerable<string> ChildNames(string boneName)
    {
        if (!_armatureBones.TryGetValue(boneName, out var bones))
            yield break;

        foreach (var bone in bones)
        {
            foreach (var child in bone.ChildBones)
                yield return child.BoneName;
        }
    }

    /// <summary>
    /// Picks the glowing triangles and their weights again when the bones, the skeleton or the model's enabled attributes changed.
    /// Reuses the model's buffers.
    /// </summary>
    private void UpdateGlow(ModelEntry entry)
    {
        var factors = _glowFactors;
        var key = new GlowKey(factors != null, factors != null ? _glowFactorsVersion : _targetVersion, _skeletonVersion, entry.AttributeMask);
        if (entry.GlowKey == key)
            return;

        entry.GlowKey = key;
        var model = entry.Model!;
        for (var i = 0; i < entry.TargetFactors.Length; ++i)
        {
            var name = model.BoneNames[i];
            entry.TargetFactors[i] = factors != null ? factors.GetValueOrDefault(name) : _targets.Contains(name) ? 1 : 0;
        }

        _usedScratch.Clear();
        entry.ActiveMeshes.Clear();
        for (var m = 0; m < model.Meshes.Length; ++m)
        {
            var mesh = model.Meshes[m];
            if (mesh.ExcludeFromGlow)
                continue;

            var glow = entry.MeshGlows[m] ??= new MeshGlow(mesh);
            var vertexCount = mesh.Positions.Length;
            if (_compactScratch.Length < vertexCount)
                _compactScratch = new int[vertexCount];

            for (var s = 0; s < mesh.Submeshes.Length; ++s)
                glow.SubmeshVisible[s] = BoneInfluenceMath.IsSubmeshVisible(mesh.Submeshes[s].AttributeMask, entry.AttributeMask);

            BoneInfluenceMath.GlowWeights(mesh, entry.TargetFactors, glow.Glow);
            BoneInfluenceMath.SelectTriangles(mesh, glow.Glow, glow.SubmeshVisible, _compactScratch, glow.Vertices, glow.Triangles);
            if (glow.Triangles.Count == 0)
                continue;

            foreach (var vertex in CollectionsMarshal.AsSpan(glow.Vertices))
            {
                for (var w = vertex * mesh.InfluenceCount; w < (vertex + 1) * mesh.InfluenceCount; ++w)
                {
                    if (mesh.Weights[w] != 0 && mesh.Bones[w] >= 0)
                        _usedScratch.Add(mesh.Bones[w]);
                }
            }

            entry.ActiveMeshes.Add(glow);
        }

        entry.UsedBones.Clear();
        foreach (var bone in _usedScratch)
            entry.UsedBones.Add((bone, _skeletonBones.TryGetValue(model.BoneNames[bone], out var skeletonBone) ? skeletonBone : null));
    }

    /// <summary>
    /// Skins the glowing vertices of every worn model into one vertex array in character model space and joins their triangles into one
    /// index array. Triangles with a corner that could not be skinned to a finite position are left out, so no NaN reaches the GPU.
    /// Above <see cref="ParallelSkinningThreshold"/> vertices the skinning runs on several threads.
    /// </summary>
    private (int VertexCount, int IndexCount) BuildGeometry(int vertexTotal, int indexTotal)
    {
        if (_glowVertices.Length < vertexTotal)
        {
            _glowVertices = new GlowVertex[Math.Max(vertexTotal, _glowVertices.Length * 2)];
            _glowVertexValid = new bool[_glowVertices.Length];
        }

        if (_glowIndices.Length < indexTotal)
            _glowIndices = new uint[Math.Max(indexTotal, _glowIndices.Length * 2)];

        //everything that reads the game happens here, before the skinning, which only reads the parsed models and the joints
        _meshSlots.Clear();
        _skinRanges.Clear();
        var vertexCount = 0;
        foreach (var entry in _frameModels)
        {
            if (entry.Model == null || entry.ActiveMeshes.Count == 0 || IsModelSkippedForGlow(entry))
                continue;

            UpdateJoints(entry);
            foreach (var mesh in entry.ActiveMeshes)
            {
                var count = mesh.Vertices.Count;
                for (var start = 0; start < count; start += SkinRangeSize)
                    _skinRanges.Add(new SkinRange(_meshSlots.Count, start, Math.Min(start + SkinRangeSize, count)));

                _meshSlots.Add(new MeshSlot(entry, mesh, vertexCount));
                vertexCount += count;
            }
        }

        if (vertexCount > ParallelSkinningThreshold)
        {
            Parallel.For(0, _skinRanges.Count, _skinRange);
        }
        else
        {
            for (var i = 0; i < _skinRanges.Count; ++i)
                SkinRangeAt(i);
        }

        var indexCount = 0;
        foreach (var slot in _meshSlots)
        {
            var baseVertex = slot.BaseVertex;
            var triangles = CollectionsMarshal.AsSpan(slot.Mesh.Triangles);
            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                int a = baseVertex + triangles[t], b = baseVertex + triangles[t + 1], c = baseVertex + triangles[t + 2];
                if (!_glowVertexValid[a] || !_glowVertexValid[b] || !_glowVertexValid[c])
                    continue;

                _glowIndices[indexCount++] = (uint)a;
                _glowIndices[indexCount++] = (uint)b;
                _glowIndices[indexCount++] = (uint)c;
            }
        }

        return (vertexCount, indexCount);
    }

    /// <summary>
    /// Skins one range of a mesh's glowing vertices into their own slots of the vertex arrays. May run on any thread: it only reads the
    /// parsed mesh and the joints filled before, and writes slots no other range writes.
    /// </summary>
    private void SkinRangeAt(int rangeIndex)
    {
        var range = _skinRanges[rangeIndex];
        var slot = _meshSlots[range.Slot];
        var mesh = slot.Mesh;
        var joints = slot.Entry.Joints;
        var normalJoints = slot.Entry.NormalJoints;
        for (var i = range.Start; i < range.End; ++i)
        {
            var vertex = mesh.Vertices[i];
            var valid = BoneInfluenceMath.Skin(mesh.Mesh, vertex, joints, normalJoints, out var position, out var normal)
                && float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z);
            _glowVertexValid[slot.BaseVertex + i] = valid;
            _glowVertices[slot.BaseVertex + i] = valid ? new GlowVertex(position, normal, mesh.Glow[vertex]) : default;
        }
    }

    private void UpdateJoints(ModelEntry entry)
    {
        foreach (var (boneIndex, skeletonBone) in entry.UsedBones)
        {
            //a bone the skeleton does not have stays where the model puts it
            if (skeletonBone is not { } bone || !TryGetPose(bone, out var pose))
            {
                entry.Joints[boneIndex] = Matrix4x4.Identity;
                entry.NormalJoints[boneIndex] = Matrix4x4.Identity;
                continue;
            }

            var deformer = entry.Deformers != null ? entry.Deformers[boneIndex] : Matrix4x4.Identity;
            var joint = BoneInfluenceMath.Joint(deformer, bone.InverseBind, pose);
            entry.Joints[boneIndex] = joint;
            entry.NormalJoints[boneIndex] = BoneInfluenceMath.NormalJoint(joint);
        }
    }

    private bool TryGetPose(in SkeletonBone bone, out Matrix4x4 pose)
    {
        pose = default;
        if (bone.Partial >= _framePoses.Length)
            return false;

        var havokPose = _framePoses[bone.Partial];
        if (havokPose == null || bone.Bone >= havokPose->ModelPose.Length)
            return false;

        var transform = _hasCapturedPoses
            && bone.Partial < _capturedPartialCount
            && _capturedBoneCounts[bone.Partial] == havokPose->ModelPose.Length
            && bone.Bone < _capturedBoneCounts[bone.Partial]
                ? _capturedPoses[bone.Partial][bone.Bone]
                : havokPose->ModelPose[bone.Bone];
        pose = BoneInfluenceMath.TransformMatrix(transform.Translation.ToVector3(), transform.Rotation.ToQuaternion(),
            transform.Scale.ToVector3());
        return true;
    }

    /// <summary>
    /// Has the pass draw this frame's glow against the game's depth and puts the result over the screen. Any failure leaves this frame
    /// without glow and is logged once per reason; after an exception or a lasting refusal the pass is not tried again until
    /// <see cref="Clear"/>.
    /// </summary>
    private void DrawGlow(in Matrix4x4 toView, in Matrix4x4 toClip, Vector2 origin, Vector2 size, int vertexCount, int indexCount)
    {
        var width = (int)MathF.Round(size.X);
        var height = (int)MathF.Round(size.Y);
        //the game rebuilds its render targets while it changes resolution, and the depth could be stale or gone
        if (width <= 0 || height <= 0 || !TryGetGameDepth(out var depth) || !TryGetProjection(out var projection))
            return;

        if (!BoneInfluenceMath.DepthLinearisation(projection, out var depthA, out var depthB))
        {
            LogGlowProblemOnce($"the camera projection cannot turn depth back into distance (M33 {projection.M33}, M34 {projection.M34}, M43 {projection.M43})");
            return;
        }

        var frame = new GlowFrame
        {
            ToClip = toClip,
            ToView = toView,
            Color = BoneInfluenceMath.PulseColor(_configuration.EditorConfiguration.BoneInfluenceColor, Environment.TickCount64 / 1000.0),
            Width = width,
            Height = height,
            DepthTexture = (D3D11Texture2D*)depth->D3D11Texture2D,
            DepthUsedWidth = (int)depth->ActualWidth,
            DepthUsedHeight = (int)depth->ActualHeight,
            DepthA = depthA,
            DepthB = depthB,
        };

        nint view;
        GlowFailure? failure;
        try
        {
            _glowPass ??= BoneGlowPass.FromDeviceHandle(_uiBuilder.DeviceHandle);
            //no device yet, try again next frame
            if (_glowPass == null)
                return;

            view = _glowPass.Render(frame, _glowVertices.AsSpan(0, vertexCount), _glowIndices.AsSpan(0, indexCount), out failure);
        }
        catch (Exception ex)
        {
            _glowPassFailed = true;
            if (_loggedFailures.Add($"pass: {ex.Message}"))
                _logger.Warning($"Bone influence glow is off until the editor or the character changes, the GPU pass failed: {ex}");
            return;
        }

        if (view == 0)
        {
            //a depth texture that cannot be read stays that way, so stop skinning for it until the next Clear
            if (failure is { Lasting: true })
                _glowPassFailed = true;

            LogGlowProblemOnce(failure?.Reason ?? "unknown reason");
            return;
        }

        if (!_loggedFirstGlow)
        {
            _loggedFirstGlow = true;
            _logger.Debug($"Bone influence glow drawn against the game's depth: format {_glowPass.DepthFormat} (game {depth->TextureFormat}), "
                + $"allocated {depth->AllocatedWidth}x{depth->AllocatedHeight}, rendered {depth->ActualWidth}x{depth->ActualHeight}, "
                + $"target {width}x{height}, distance = {depthA} / (depth - {depthB}).");
        }

        Im.Window.DrawList.Image(new ImTextureId(view), origin, origin + size, Vector2.Zero, Vector2.One);
    }

    private static bool TryGetGameDepth(out FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Texture* depth)
    {
        depth = null;
        var device = KernelDevice.Instance();
        if (device == null || device->RequestResolutionChange != 0)
            return false;

        var manager = RenderTargetManager.Instance();
        if (manager == null || manager->DepthStencil == null)
            return false;

        depth = manager->DepthStencil;
        return depth->D3D11Texture2D != null && depth->ActualWidth > 0 && depth->ActualHeight > 0;
    }

    /// <summary> The projection of the camera the overlay draws with, read the same way. </summary>
    private static bool TryGetProjection(out Matrix4x4 projection)
    {
        projection = default;
        var cameraManager = CameraManager.Instance();
        if (cameraManager == null)
            return false;

        var camera = cameraManager->GetActiveCamera();
        if (camera == null)
            return false;

        var renderCamera = camera->CameraBase.SceneCamera.RenderCamera;
        if (renderCamera == null)
            return false;

        projection = renderCamera->ProjectionMatrix;
        return true;
    }

    private void LogGlowProblemOnce(string reason)
    {
        if (_loggedFailures.Add($"pass: {reason}"))
            _logger.Warning($"Bone influence glow is not drawn: {reason}");
    }

    private byte[] ReadFile(string path)
    {
        if (Path.IsPathRooted(path))
            return File.ReadAllBytes(path);

        return _gameData.GetFile(path)?.Data ?? throw new FileNotFoundException($"Game file {path} not found.");
    }

    private void LogFailureOnce(string path, Exception? exception)
    {
        if (_loggedFailures.Add(path))
            _logger.Warning($"Bone influence glow could not read {path}: {exception?.Message}");
    }

    private readonly record struct SlotKey(nint Handle, int FileNameLength, int FileNameHash, int MaterialHash);

    private readonly record struct SkeletonBone(int Partial, int Bone, Matrix4x4 InverseBind);

    private readonly record struct TargetKey(string BoneName, string? TwinName, bool MirrorMode, bool ShowLiveBones, bool BonePropagates,
        bool TwinPropagates, int SkeletonVersion);

    /// <param name="Version"> <see cref="_targetVersion"/>, or the caller's version of the point gizmo's shares when <paramref name="Point"/>. </param>
    private readonly record struct GlowKey(bool Point, int Version, int SkeletonVersion, uint AttributeMask);

    private readonly record struct MeshSlot(ModelEntry Entry, MeshGlow Mesh, int BaseVertex);

    /// <summary> Compact vertices <see cref="Start"/> to <see cref="End"/> (exclusive) of the mesh in <see cref="Slot"/>. </summary>
    private readonly record struct SkinRange(int Slot, int Start, int End);

    private sealed class ModelEntry(string path, string key, nint handle, int materialHash)
    {
        public string Path { get; } = path;
        public string Key { get; } = key;
        public nint Handle { get; } = handle;
        public int MaterialHash { get; } = materialHash;

        public Task<InfluenceModel>? Load { get; set; }
        public InfluenceModel? Model { get; set; }
        public int SeenFrame { get; set; }

        /// <summary> The model's enabled attributes this frame, which decide the visible submeshes. </summary>
        public uint AttributeMask { get; set; }

        /// <summary> The game path Penumbra reports the file was requested for, null if it did not say. </summary>
        public string? GamePath { get; set; }

        public (ushort SkeletonRace, ushort ModelRace, int DeformerVersion)? DeformerKey { get; set; }

        /// <summary> Per model bone, null when no racial deformer applies. </summary>
        public Matrix4x4[]? Deformers { get; set; }

        public GlowKey? GlowKey { get; set; }

        /// <summary> Per mesh, kept across target changes so the buffers are reused. </summary>
        public MeshGlow?[] MeshGlows { get; set; } = [];

        public List<MeshGlow> ActiveMeshes { get; } = new();
        public List<(int Index, SkeletonBone? Bone)> UsedBones { get; } = new();

        /// <summary> Per model bone, how much its weight glows: 1 for a target bone, the share for a point gizmo bone, else 0. </summary>
        public float[] TargetFactors { get; set; } = [];

        /// <summary> Per model bone, only the used ones are filled each frame. </summary>
        public Matrix4x4[] Joints { get; set; } = [];

        /// <summary> Per model bone, inverse-transpose linear 3x3 of <see cref="Joints"/> for skinning vertex normals. </summary>
        public Matrix4x4[] NormalJoints { get; set; } = [];
    }

    /// <summary>
    /// The glowing part of one mesh. <see cref="Glow"/> is per mesh vertex, <see cref="Triangles"/> indexes <see cref="Vertices"/>
    /// (the compact vertices).
    /// </summary>
    private sealed class MeshGlow(InfluenceMesh mesh)
    {
        public InfluenceMesh Mesh { get; } = mesh;
        public float[] Glow { get; } = new float[mesh.Positions.Length];
        public bool[] SubmeshVisible { get; } = new bool[mesh.Submeshes.Length];
        public List<int> Vertices { get; } = new();
        public List<int> Triangles { get; } = new();
    }
}
