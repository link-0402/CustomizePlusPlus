using System.Buffers.Binary;
using System.Numerics;

namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary> The LOD 0 meshes of a model with what the bone influence glow needs. </summary>
/// <param name="BoneNames"> The model's bone name list, which <see cref="InfluenceMesh.Bones"/> indexes. </param>
internal sealed record InfluenceModel(string[] BoneNames, InfluenceMesh[] Meshes);

/// <summary> One skinned mesh: positions, bone influences, triangles and submeshes. </summary>
internal sealed class InfluenceMesh
{
    public required Vector3[] Positions { get; init; }

    /// <summary> Per-vertex bind-space normals, null when the mesh has no supported normal element. </summary>
    public Vector3[]? Normals { get; init; }

    /// <summary> True for non-opaque overlay, occlusion, glass, tattoo, or face alpha-card meshes skipped by the glow. </summary>
    public bool ExcludeFromGlow { get; init; }

    /// <summary> 4 or 8 influences per vertex. </summary>
    public required int InfluenceCount { get; init; }

    /// <summary> Per vertex <see cref="InfluenceCount"/> indices into the model's bone names, -1 when the bone table has no entry. </summary>
    public required short[] Bones { get; init; }

    /// <summary> Per vertex <see cref="InfluenceCount"/> weights out of 255. </summary>
    public required byte[] Weights { get; init; }

    /// <summary> Triangle list, indices into <see cref="Positions"/>. </summary>
    public required ushort[] Indices { get; init; }

    /// <summary> Ranges of <see cref="Indices"/>; a mesh without submeshes gets one covering all of it. </summary>
    public required InfluenceSubmesh[] Submeshes { get; init; }

    /// <summary>
    /// Per submesh, how the bones share its vertices, for placing the overlay's bone dots
    /// (<see cref="BoneWeightCentreMath.SubmeshSums(InfluenceMesh)"/>). Empty when not worked out, which leaves the dots on the joints.
    /// </summary>
    public BonePairSum[][] SubmeshBonePairs { get; init; } = [];
}

/// <param name="Start"> First index in <see cref="InfluenceMesh.Indices"/>. </param>
internal readonly record struct InfluenceSubmesh(int Start, int Count, uint AttributeMask);

/// <summary> One vertex declaration element, as stored in the .mdl. </summary>
internal readonly record struct VertexElementInfo(byte Stream, byte Offset, byte Type, byte Usage);

/// <summary> Where a mesh lives in the LOD's buffers. Stream offsets are bytes from the LOD's vertex data, the start index counts indices from the LOD's index data. </summary>
internal readonly record struct MeshLayout(int VertexCount, int StartIndex, int IndexCount, uint Offset0, uint Offset1, uint Offset2,
    byte Stride0, byte Stride1, byte Stride2)
{
    public uint Offset(int stream)
        => stream switch { 0 => Offset0, 1 => Offset1, _ => Offset2 };

    public byte Stride(int stream)
        => stream switch { 0 => Stride0, 1 => Stride1, _ => Stride2 };
}

/// <summary> A submesh as stored in the .mdl: the index offset counts from the LOD's index data. </summary>
internal readonly record struct SubmeshInfo(uint IndexOffset, uint IndexCount, uint AttributeMask);

/// <summary> Reads meshes out of .mdl vertex and index buffers. Works on spans only so it can be tested with synthetic data. </summary>
internal static class InfluenceMeshDecoder
{
    private const byte UsagePosition = 0;
    private const byte UsageBlendWeights = 1;
    private const byte UsageBlendIndices = 2;
    private const byte UsageNormal = 3;

    private const byte TypeSingle3 = 2;
    private const byte TypeSingle4 = 3;
    private const byte TypeUByte4 = 5;
    private const byte TypeNByte4 = 8;
    private const byte TypeHalf4 = 14;
    private const byte TypeUShort4 = 17;

    /// <summary>
    /// Decodes one mesh. Returns null for meshes the glow cannot use: no vertices, no position, or no bone weights and indices
    /// (unskinned). Throws <see cref="InvalidDataException"/> when the buffers are too short for the layout.
    /// </summary>
    /// <param name="lodVertexData"> The LOD's vertex data, from its start to the end of the file. </param>
    /// <param name="lodIndexData"> The LOD's index data, from its start to the end of the file. </param>
    /// <param name="boneTable"> The mesh's bone table: blend index to model bone index. Empty for an unskinned mesh. </param>
    /// <param name="modelBoneCount"> Length of the model's bone name list. </param>
    public static InfluenceMesh? Decode(ReadOnlySpan<byte> lodVertexData, ReadOnlySpan<byte> lodIndexData, in MeshLayout layout,
        ReadOnlySpan<VertexElementInfo> elements, ReadOnlySpan<ushort> boneTable, int modelBoneCount, ReadOnlySpan<SubmeshInfo> submeshes,
        bool excludeFromGlow = false)
    {
        if (layout.VertexCount <= 0 || boneTable.IsEmpty)
            return null;

        VertexElementInfo? position = null, normal = null, weights = null, indices = null;
        foreach (var element in elements)
        {
            if (element.Stream > 2)
                continue;

            switch (element.Usage)
            {
                case UsagePosition: position ??= element; break;
                case UsageNormal: normal ??= element; break;
                case UsageBlendWeights: weights ??= element; break;
                case UsageBlendIndices: indices ??= element; break;
            }
        }

        if (position is not { } pos || weights is not { } wgt || indices is not { } idx)
            return null;

        if (pos.Type is not (TypeSingle3 or TypeSingle4 or TypeHalf4))
            return null;

        var weightCount = InfluenceWidth(wgt.Type);
        var indexCount = InfluenceWidth(idx.Type);
        if (weightCount == 0 || indexCount == 0)
            return null;

        var influences = Math.Max(weightCount, indexCount);
        var vertexCount = layout.VertexCount;
        var positions = new Vector3[vertexCount];
        var hasNormal = normal is { } nrm && nrm.Type is TypeSingle3 or TypeSingle4 or TypeHalf4;
        var normals = hasNormal ? new Vector3[vertexCount] : null;
        var bones = new short[vertexCount * influences];
        var weightBytes = new byte[vertexCount * influences];

        for (var v = 0; v < vertexCount; ++v)
        {
            positions[v] = ReadPosition(ElementBytes(lodVertexData, layout, pos, v, PositionSize(pos.Type)), pos.Type);
            if (normals != null)
            {
                var raw = ReadPosition(ElementBytes(lodVertexData, layout, normal!.Value, v, PositionSize(normal.Value.Type)), normal.Value.Type);
                var lenSq = raw.LengthSquared();
                normals[v] = lenSq > 1e-12f && float.IsFinite(lenSq) ? raw / MathF.Sqrt(lenSq) : Vector3.Zero;
            }

            var weightSpan = ElementBytes(lodVertexData, layout, wgt, v, weightCount);
            var indexSpan = ElementBytes(lodVertexData, layout, idx, v, indexCount);
            for (var i = 0; i < influences; ++i)
            {
                var weight = i < weightCount ? weightSpan[i] : (byte)0;
                var boneIndex = i < indexCount ? indexSpan[i] : 0;
                weightBytes[v * influences + i] = weight;
                bones[v * influences + i] = boneIndex < boneTable.Length && boneTable[boneIndex] < modelBoneCount
                    ? (short)boneTable[boneIndex]
                    : (short)-1;
            }
        }

        var indexStart = (long)layout.StartIndex * 2;
        var indexBytes = (long)layout.IndexCount * 2;
        if (layout.StartIndex < 0 || layout.IndexCount < 0 || indexStart + indexBytes > lodIndexData.Length)
            throw new InvalidDataException("Mesh index range is outside the file.");

        var triangleIndices = new ushort[layout.IndexCount];
        for (var i = 0; i < triangleIndices.Length; ++i)
            triangleIndices[i] = BinaryPrimitives.ReadUInt16LittleEndian(lodIndexData.Slice((int)(indexStart + i * 2), 2));

        var influenceSubmeshes = ConvertSubmeshes(submeshes, layout);
        BonePairSum[][] bonePairs;
        try
        {
            bonePairs = BoneWeightCentreMath.SubmeshSums(positions, influences, bones, weightBytes, triangleIndices, influenceSubmeshes,
                modelBoneCount);
        }
        catch
        {
            //the dots then stay on the joints, the glow still gets the mesh
            bonePairs = [];
        }

        return new InfluenceMesh
        {
            Positions = positions,
            Normals = normals,
            ExcludeFromGlow = excludeFromGlow,
            InfluenceCount = influences,
            Bones = bones,
            Weights = weightBytes,
            Indices = triangleIndices,
            Submeshes = influenceSubmeshes,
            SubmeshBonePairs = bonePairs,
        };
    }

    private static InfluenceSubmesh[] ConvertSubmeshes(ReadOnlySpan<SubmeshInfo> submeshes, in MeshLayout layout)
    {
        if (submeshes.IsEmpty)
            return [new InfluenceSubmesh(0, layout.IndexCount, 0)];

        var result = new List<InfluenceSubmesh>(submeshes.Length);
        foreach (var submesh in submeshes)
        {
            //submesh offsets count from the LOD's index data, the mesh's indices from its own start index
            var start = (long)submesh.IndexOffset - layout.StartIndex;
            var end = Math.Min(start + submesh.IndexCount, layout.IndexCount);
            start = Math.Max(start, 0);
            if (end > start)
                result.Add(new InfluenceSubmesh((int)start, (int)(end - start), submesh.AttributeMask));
        }

        return result.ToArray();
    }

    /// <summary> Bytes per vertex for a blend element: 4 for UByte4/NByte4, 8 for UShort4 (read as 8 bytes). 0 when unsupported. </summary>
    private static int InfluenceWidth(byte type)
        => type switch
        {
            TypeUByte4 or TypeNByte4 => 4,
            TypeUShort4 => 8,
            _ => 0,
        };

    private static int PositionSize(byte type)
        => type switch
        {
            TypeSingle3 => 12,
            TypeSingle4 => 16,
            _ => 8,
        };

    private static ReadOnlySpan<byte> ElementBytes(ReadOnlySpan<byte> lodVertexData, in MeshLayout layout, VertexElementInfo element,
        int vertex, int size)
    {
        var start = (long)layout.Offset(element.Stream) + (long)vertex * layout.Stride(element.Stream) + element.Offset;
        if (start + size > lodVertexData.Length)
            throw new InvalidDataException("Vertex data is outside the file.");

        return lodVertexData.Slice((int)start, size);
    }

    private static Vector3 ReadPosition(ReadOnlySpan<byte> bytes, byte type)
    {
        if (type == TypeHalf4)
        {
            return new Vector3(
                (float)BinaryPrimitives.ReadHalfLittleEndian(bytes),
                (float)BinaryPrimitives.ReadHalfLittleEndian(bytes[2..]),
                (float)BinaryPrimitives.ReadHalfLittleEndian(bytes[4..]));
        }

        return new Vector3(
            BinaryPrimitives.ReadSingleLittleEndian(bytes),
            BinaryPrimitives.ReadSingleLittleEndian(bytes[4..]),
            BinaryPrimitives.ReadSingleLittleEndian(bytes[8..]));
    }
}
