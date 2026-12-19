using Penumbra.GameData.Enums;
using Penumbra.GameData.Files;

namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary> Turns .mdl, .mtrl and .pbd files into what the bone influence glow uses, and the path rules around them. </summary>
internal static class BoneInfluenceFiles
{
    public const string DeformerGamePath = "chara/xls/boneDeformer/human.pbd";

    //ShaderFlags.EnableTransparency (0x10)
    private const uint EnableTransparencyFlag = 0x10u;

    //guards against a malformed race tree that loops
    private const int MaxChainLength = 32;

    /// <summary> Shader package and flags read from a .mtrl file. </summary>
    public readonly record struct MaterialInfo(string ShaderPackage, uint ShaderFlags);

    /// <summary>
    /// True for internal helper body models that never draw as visible skin: seam connectors (<c>b0002</c>) and the low-poly
    /// whole-body hull (<c>b0003</c>).
    /// </summary>
    public static bool ShouldSkipModelForGlow(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return false;

        var name = path.AsSpan(path.LastIndexOfAny(['/', '\\']) + 1);
        if (name.Length < 11 || name[0] is not ('c' or 'C'))
            return false;

        for (var i = 1; i < 5; ++i)
        {
            if (!char.IsAsciiDigit(name[i]))
                return false;
        }

        var rest = name[5..];
        return rest.StartsWith("b0002_", StringComparison.OrdinalIgnoreCase)
            || rest.StartsWith("b0003_", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary> True when the model is a character face, by path or by its materials. </summary>
    public static bool IsFaceModel(string? modelPath, IReadOnlyList<MaterialInfo?>? materials)
    {
        if (!string.IsNullOrEmpty(modelPath)
            && (modelPath.EndsWith("_fac.mdl", StringComparison.OrdinalIgnoreCase)
                || modelPath.Contains("/obj/face/", StringComparison.OrdinalIgnoreCase)
                || modelPath.Contains(@"\obj\face\", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (materials != null)
        {
            foreach (var material in materials)
            {
                if (material is not { } info)
                    continue;

                var shader = ShaderPackageName(info.ShaderPackage);
                if (shader.Equals("iris.shpk", StringComparison.OrdinalIgnoreCase)
                    || shader.Equals("characterocclusion.shpk", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// True when a mesh should be left out of the glow (and point pick): occlusion domes, tattoos, glass, transparent materials,
    /// and face alpha-card meshes (brows and lashes).
    /// </summary>
    public static bool ShouldExcludeMeshFromGlow(MaterialInfo? material, string? mdlMaterialName, bool isFaceModel)
    {
        if (material is { } info)
        {
            var shader = ShaderPackageName(info.ShaderPackage);
            if (shader.Equals("characterocclusion.shpk", StringComparison.OrdinalIgnoreCase)
                || shader.Equals("charactertattoo.shpk", StringComparison.OrdinalIgnoreCase)
                || shader.Equals("characterglass.shpk", StringComparison.OrdinalIgnoreCase)
                || shader.Equals("charactertransparency.shpk", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (isFaceModel && shader.Equals("hair.shpk", StringComparison.OrdinalIgnoreCase))
                return true;

            if ((info.ShaderFlags & EnableTransparencyFlag) != 0)
                return true;

            return false;
        }

        return isFaceModel
            && !string.IsNullOrEmpty(mdlMaterialName)
            && (mdlMaterialName.Contains("_etc_b", StringComparison.OrdinalIgnoreCase)
                || mdlMaterialName.Contains("_etc_c", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary> Reads the shader package and flags from a .mtrl file, or null if it cannot be parsed. </summary>
    public static MaterialInfo? ParseMaterial(byte[] data)
    {
        try
        {
            var mtrl = new MtrlFile(data);
            return new MaterialInfo(mtrl.ShaderPackage.Name ?? string.Empty, mtrl.ShaderPackage.Flags);
        }
        catch
        {
            return null;
        }
    }

    /// <summary> Reads the skinned LOD 0 meshes of a model. Throws on malformed files. </summary>
    public static InfluenceModel ParseModel(byte[] data, IReadOnlyList<MaterialInfo?>? materials = null, string? modelPath = null)
    {
        var mdl = new MdlFile(data);
        var meshes = new List<InfluenceMesh>();
        if (!mdl.Valid || mdl.LodCount == 0)
            return new InfluenceModel(mdl.Bones, []);

        var isFaceModel = IsFaceModel(modelPath, materials);

        //the file header's offsets, the LOD struct's copies are wrong in some files
        var buffers = mdl.RemainingData;
        if (mdl.VertexOffset[0] > buffers.Length || mdl.IndexOffset[0] > buffers.Length)
            throw new InvalidDataException("LOD 0 buffers are outside the file.");

        var vertexData = buffers.AsSpan((int)mdl.VertexOffset[0]);
        var indexData = buffers.AsSpan((int)mdl.IndexOffset[0]);
        var lod = mdl.Lods[0];
        var meshEnd = Math.Min(lod.MeshIndex + lod.MeshCount, Math.Min(mdl.Meshes.Length, mdl.VertexDeclarations.Length));
        for (var m = (int)lod.MeshIndex; m < meshEnd; ++m)
        {
            var mesh = mdl.Meshes[m];
            var elements = mdl.VertexDeclarations[m].VertexElements
                .TakeWhile(e => e.Stream != 0xFF)
                .Select(e => new VertexElementInfo(e.Stream, e.Offset, e.Type, e.Usage))
                .ToArray();

            //255 and 0xFFFF mark a mesh without bones, both are past the end of the table list then
            var boneTable = ReadOnlySpan<ushort>.Empty;
            if (mesh.BoneTableIndex < mdl.BoneTables.Length)
            {
                var table = mdl.BoneTables[mesh.BoneTableIndex];
                boneTable = table.BoneIndex.AsSpan(0, (int)Math.Min(table.BoneCount, (uint)table.BoneIndex.Length));
            }

            var submeshStart = Math.Min((int)mesh.SubMeshIndex, mdl.SubMeshes.Length);
            var submeshCount = Math.Min((int)mesh.SubMeshCount, mdl.SubMeshes.Length - submeshStart);
            var submeshes = mdl.SubMeshes.AsSpan(submeshStart, submeshCount).ToArray()
                .Select(s => new SubmeshInfo(s.IndexOffset, s.IndexCount, s.AttributeIndexMask))
                .ToArray();

            var layout = new MeshLayout(mesh.VertexCount, (int)mesh.StartIndex, (int)mesh.IndexCount,
                mesh.VertexBufferOffset(0), mesh.VertexBufferOffset(1), mesh.VertexBufferOffset(2),
                mesh.VertexBufferStride(0), mesh.VertexBufferStride(1), mesh.VertexBufferStride(2));

            var matIndex = mesh.MaterialIndex;
            var matInfo = materials != null && matIndex < materials.Count ? materials[matIndex] : null;
            var mdlMatName = matIndex < mdl.Materials.Length ? mdl.Materials[matIndex] : null;
            var excludeFromGlow = ShouldExcludeMeshFromGlow(matInfo, mdlMatName, isFaceModel);

            var decoded = InfluenceMeshDecoder.Decode(vertexData, indexData, layout, elements, boneTable, mdl.Bones.Length, submeshes,
                excludeFromGlow);
            if (decoded != null)
                meshes.Add(decoded);
        }

        return new InfluenceModel(mdl.Bones, meshes.ToArray());
    }

    private static ReadOnlySpan<char> ShaderPackageName(string? shaderPackage)
    {
        if (string.IsNullOrEmpty(shaderPackage))
            return ReadOnlySpan<char>.Empty;

        return shaderPackage.AsSpan(shaderPackage.LastIndexOfAny(['/', '\\']) + 1);
    }

    /// <summary>
    /// The racial deformer matrices (row-vector) that reshape a model made for <paramref name="modelRace"/> onto a
    /// <paramref name="skeletonRace"/> skeleton. Null when no deformer applies or the pbd has no chain for the pair.
    /// </summary>
    public static Dictionary<string, Matrix4x4>? RacialDeformer(PbdFile pbd, ushort skeletonRace, ushort modelRace)
    {
        if (skeletonRace == 0 || modelRace == 0 || skeletonRace == modelRace)
            return null;

        try
        {
            //walk up from the skeleton race to the model race; the indexer throws for races the file does not know,
            //GetParent at the root when the model race is not an ancestor
            var chain = new List<IReadOnlyDictionary<string, Matrix4x4>>();
            var deformer = pbd[(GenderRace)skeletonRace];
            while (deformer.GenderRace != (GenderRace)modelRace)
            {
                if (chain.Count >= MaxChainLength)
                    return null;

                //TransformMatrix is column-vector, its Matrix4x4 conversion transposes it to row-vector
                chain.Add(deformer.RacialDeformer.DeformMatrices.ToDictionary(kvp => kvp.Key, kvp => (Matrix4x4)kvp.Value));
                deformer = pbd.GetParent(deformer);
            }

            //each entry moves its parent race's shape onto its own, so the oldest race's entry applies first
            chain.Reverse();
            var composed = BoneInfluenceMath.ComposeDeformerChain(chain);
            return composed.Count > 0 ? composed : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary> The race code of a game path's file name (c0201e6013_top.mdl gives 201), 0 if it has none. </summary>
    public static ushort RaceFromGamePath(string gamePath)
    {
        var name = gamePath.AsSpan(gamePath.LastIndexOfAny(['/', '\\']) + 1);
        if (name.Length < 5 || name[0] != 'c' || !ushort.TryParse(name[1..5], out var race))
            return 0;

        return race;
    }

    /// <summary> Removes the |...| prefix Penumbra puts in front of the paths it loads. </summary>
    public static string StripPenumbraPrefix(string path)
    {
        if (path.Length == 0 || path[0] != '|')
            return path;

        var end = path.IndexOf('|', 1);
        return end > 0 ? path[(end + 1)..] : path;
    }

    /// <summary> Lookup key for comparing a loaded path with the paths Penumbra reports. </summary>
    public static string PathKey(string path)
        => path.Replace('\\', '/').ToLowerInvariant();
}
