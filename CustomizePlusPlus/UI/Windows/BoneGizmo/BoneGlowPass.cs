using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary> One vertex of the glow: a CPU-skinned position and normal in character model space and its raw glow weight. </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GlowVertex(Vector3 position, Vector3 normal, float weight)
{
    public Vector3 Position = position;

    /// <summary> Skinned vertex normal in character model space. </summary>
    public Vector3 Normal = normal;

    /// <summary> Share of the vertex's weight that goes to the glowing bones, 0 to 1. </summary>
    public float Weight = weight;
}

/// <summary> Why <see cref="BoneGlowPass.Render"/> drew nothing. </summary>
/// <param name="Lasting"> True when the same game state will keep failing, such as a depth texture that cannot be read. </param>
internal readonly record struct GlowFailure(string Reason, bool Lasting);

/// <summary> Everything <see cref="BoneGlowPass.Render"/> needs besides the geometry. </summary>
internal unsafe struct GlowFrame
{
    /// <summary> Character model space to clip space, row vectors. </summary>
    public Matrix4x4 ToClip;

    /// <summary> Character model space to view space, row vectors. </summary>
    public Matrix4x4 ToView;

    /// <summary> Glow colour with straight alpha; alpha is the strength. </summary>
    public Vector4 Color;

    /// <summary> Size of the target in pixels, the size of the screen area it is drawn over. </summary>
    public int Width;

    public int Height;

    /// <summary> The game's depth buffer. Only read during the call; no reference is kept. </summary>
    public ID3D11Texture2D* DepthTexture;

    /// <summary> The part of the depth texture the game rendered to, from its top left corner, in texels. </summary>
    public int DepthUsedWidth;

    public int DepthUsedHeight;

    /// <summary> View distance = <see cref="DepthA"/> / (depth - <see cref="DepthB"/>), see <see cref="BoneInfluenceMath.DepthLinearisation"/>. </summary>
    public float DepthA;

    public float DepthB;
}

/// <summary>
/// Draws the bone influence glow with Direct3D 11: the skinned triangles go into an own RGBA target, and the pixel shader only keeps a
/// pixel where the triangles lie on the game's depth buffer, with a soft per-pixel weight gradient. The target is straight alpha and
/// meant to be drawn over the screen as one image. Every piece of device state it changes is put back before <see cref="Render"/> returns.
/// </summary>
/// <remarks> Only uses TerraFX and the BCL so tests can run it on a WARP device. </remarks>
internal sealed unsafe class BoneGlowPass : IDisposable
{
    /// <summary> Scene and glow closer than this (metres) count as the same surface. </summary>
    public const float DepthToleranceInner = 0.0025f;

    /// <summary> Scene and glow further apart than this (metres) are different surfaces; the glow fades out in between. </summary>
    public const float DepthToleranceOuter = 0.009f;

    /// <summary> Added to both tolerances per metre of view distance, as depth precision drops with distance. </summary>
    public const float DepthTolerancePerMetre = 0.002f;

    /// <summary> Upper bound on the per-pixel depth slope added to the tolerance on grazing silhouettes (metres). </summary>
    public const float DepthToleranceMaxSlope = 0.015f;

    private const string ShaderResourceName = "CustomizePlusPlus.UI.Windows.BoneGizmo.Shaders.BoneGlow.hlsl";
    private const int MinimumBufferCount = 256;
    private const int ViewportSlots = D3D11.D3D11_VIEWPORT_AND_SCISSORRECT_OBJECT_COUNT_PER_PIPELINE;
    private const int RenderTargetSlots = D3D11.D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT;

    private ID3D11Device* _device;
    private ID3D11DeviceContext* _context;

    private ID3D11VertexShader* _vertexShader;
    private ID3D11PixelShader* _pixelShader;
    private ID3D11InputLayout* _inputLayout;
    private ID3D11Buffer* _constants;
    private ID3D11SamplerState* _sampler;
    private ID3D11BlendState* _blendState;
    private ID3D11RasterizerState* _rasterizerState;
    private ID3D11DepthStencilState* _depthStateReversed;
    private ID3D11DepthStencilState* _depthStateStandard;

    private ID3D11Buffer* _vertexBuffer;
    private int _vertexCapacity;
    private ID3D11Buffer* _indexBuffer;
    private int _indexCapacity;

    private ID3D11Texture2D* _target;
    private ID3D11RenderTargetView* _targetView;
    private ID3D11ShaderResourceView* _targetResource;
    private ID3D11Texture2D* _depthTarget;
    private ID3D11DepthStencilView* _depthView;
    private int _targetWidth;
    private int _targetHeight;

    public BoneGlowPass(ID3D11Device* device)
    {
        ArgumentNullException.ThrowIfNull(device);
        device->AddRef();
        _device = device;
        ID3D11DeviceContext* context;
        device->GetImmediateContext(&context);
        _context = context;
    }

    /// <summary> The format of the depth texture in the last call that got as far as reading it. </summary>
    public DXGI_FORMAT DepthFormat { get; private set; }

    /// <summary> Makes a pass on the device behind Dalamud's device handle; null while there is none. </summary>
    /// <param name="deviceHandle"> An IUnknown pointer that should hold an ID3D11Device. </param>
    public static BoneGlowPass? FromDeviceHandle(nint deviceHandle)
    {
        if (deviceHandle == 0)
            return null;

        ID3D11Device* device;
        Marshal.ThrowExceptionForHR(((IUnknown*)deviceHandle)->QueryInterface(__uuidof<ID3D11Device>(), (void**)&device));
        try
        {
            return new BoneGlowPass(device);
        }
        finally
        {
            device->Release();
        }
    }

    /// <summary>
    /// Draws the triangles into the target and returns the target's ID3D11ShaderResourceView, or 0 with <paramref name="failure"/> set
    /// when it could not draw (unusable depth texture, no geometry). The view stays valid until the next call or <see cref="Dispose"/>.
    /// Every other problem throws.
    /// </summary>
    /// <param name="indices"> A triangle list, indices into <paramref name="vertices"/>. </param>
    public nint Render(in GlowFrame frame, ReadOnlySpan<GlowVertex> vertices, ReadOnlySpan<uint> indices, out GlowFailure? failure)
    {
        ObjectDisposedException.ThrowIf(_device == null, this);
        if (vertices.IsEmpty || indices.Length < 3)
        {
            failure = new GlowFailure("nothing to draw", false);
            return 0;
        }

        if (frame.Width <= 0 || frame.Height <= 0 || frame.DepthTexture == null || frame.DepthUsedWidth <= 0 || frame.DepthUsedHeight <= 0)
        {
            failure = new GlowFailure("no target size or no depth texture", false);
            return 0;
        }

        D3D11_TEXTURE2D_DESC depthDesc;
        frame.DepthTexture->GetDesc(&depthDesc);
        DepthFormat = depthDesc.Format;
        var resourceFormat = DepthResourceFormat(depthDesc.Format);
        if (resourceFormat == DXGI_FORMAT.DXGI_FORMAT_UNKNOWN || depthDesc.SampleDesc.Count > 1 || depthDesc.ArraySize != 1
            || (depthDesc.BindFlags & (uint)D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE) == 0)
        {
            failure = new GlowFailure($"the depth texture cannot be read (format {depthDesc.Format}, {depthDesc.SampleDesc.Count} samples, "
                + $"{depthDesc.ArraySize} slices, bind flags 0x{depthDesc.BindFlags:X})", true);
            return 0;
        }

        CreateSharedResources();
        EnsureTarget(frame.Width, frame.Height);
        EnsureBuffer(ref _vertexBuffer, ref _vertexCapacity, vertices.Length, sizeof(GlowVertex), D3D11_BIND_FLAG.D3D11_BIND_VERTEX_BUFFER);
        EnsureBuffer(ref _indexBuffer, ref _indexCapacity, indices.Length, sizeof(uint), D3D11_BIND_FLAG.D3D11_BIND_INDEX_BUFFER);
        Upload(_vertexBuffer, vertices);
        Upload(_indexBuffer, indices);
        var constants = new Constants
        {
            ToClip = frame.ToClip,
            ToView = frame.ToView,
            Color = frame.Color,
            DepthParams = new Vector4(frame.DepthA, frame.DepthB,
                Math.Min(1f, (float)frame.DepthUsedWidth / depthDesc.Width), Math.Min(1f, (float)frame.DepthUsedHeight / depthDesc.Height)),
            Tolerance = new Vector4(DepthToleranceInner, DepthToleranceOuter, DepthTolerancePerMetre, DepthToleranceMaxSlope),
            Sizes = new Vector4(1f / frame.Width, 1f / frame.Height, 1f / depthDesc.Width, 1f / depthDesc.Height),
        };
        Upload(_constants, new ReadOnlySpan<Constants>(in constants));

        var depthViewDesc = new D3D11_SHADER_RESOURCE_VIEW_DESC
        {
            Format = resourceFormat,
            ViewDimension = D3D_SRV_DIMENSION.D3D11_SRV_DIMENSION_TEXTURE2D,
            Texture2D = new D3D11_TEX2D_SRV { MostDetailedMip = 0, MipLevels = 1 },
        };
        ID3D11ShaderResourceView* depthView;
        var result = _device->CreateShaderResourceView((ID3D11Resource*)frame.DepthTexture, &depthViewDesc, &depthView);
        if (FAILED(result))
        {
            failure = new GlowFailure($"no shader view of the depth texture (format {depthDesc.Format}, error 0x{result.Value:X8})", true);
            return 0;
        }

        try
        {
            Draw(depthView, indices.Length, frame.DepthA > 0);
        }
        finally
        {
            depthView->Release();
        }

        failure = null;
        return (nint)_targetResource;
    }

    public void Dispose()
    {
        Release(ref _depthView);
        Release(ref _depthTarget);
        Release(ref _targetResource);
        Release(ref _targetView);
        Release(ref _target);
        Release(ref _indexBuffer);
        Release(ref _vertexBuffer);
        DisposeSharedResources();
        Release(ref _context);
        Release(ref _device);
        _vertexCapacity = _indexCapacity = _targetWidth = _targetHeight = 0;
    }

    /// <summary> The view format that reads the depth of a typeless depth texture; unknown for anything else. </summary>
    private static DXGI_FORMAT DepthResourceFormat(DXGI_FORMAT format)
        => format switch
        {
            DXGI_FORMAT.DXGI_FORMAT_R24G8_TYPELESS => DXGI_FORMAT.DXGI_FORMAT_R24_UNORM_X8_TYPELESS,
            DXGI_FORMAT.DXGI_FORMAT_R32_TYPELESS => DXGI_FORMAT.DXGI_FORMAT_R32_FLOAT,
            DXGI_FORMAT.DXGI_FORMAT_R32G8X24_TYPELESS => DXGI_FORMAT.DXGI_FORMAT_R32_FLOAT_X8X24_TYPELESS,
            DXGI_FORMAT.DXGI_FORMAT_R16_TYPELESS => DXGI_FORMAT.DXGI_FORMAT_R16_UNORM,
            _ => DXGI_FORMAT.DXGI_FORMAT_UNKNOWN,
        };

    private void Draw(ID3D11ShaderResourceView* depthView, int indexCount, bool reversedZ)
    {
        var context = _context;
        SavedState saved;
        Capture(context, &saved);
        try
        {
            //the game's depth may still be bound as the depth target, so swap the targets before the depth is bound for reading
            var targetView = _targetView;
            context->OMSetRenderTargets(1, &targetView, _depthView);
            context->OMSetBlendState(_blendState, null, D3D11.D3D11_DEFAULT_SAMPLE_MASK);
            context->OMSetDepthStencilState(reversedZ ? _depthStateReversed : _depthStateStandard, 0);

            var clear = Vector4.Zero;
            context->ClearRenderTargetView(targetView, (float*)&clear);
            context->ClearDepthStencilView(_depthView, (uint)D3D11_CLEAR_FLAG.D3D11_CLEAR_DEPTH, reversedZ ? 0f : 1f, 0);

            var viewport = new D3D11_VIEWPORT
            {
                TopLeftX = 0,
                TopLeftY = 0,
                Width = _targetWidth,
                Height = _targetHeight,
                MinDepth = 0,
                MaxDepth = 1,
            };
            context->RSSetViewports(1, &viewport);
            context->RSSetState(_rasterizerState);

            var vertexBuffer = _vertexBuffer;
            var stride = (uint)sizeof(GlowVertex);
            var offset = 0u;
            context->IASetInputLayout(_inputLayout);
            context->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY.D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
            context->IASetVertexBuffers(0, 1, &vertexBuffer, &stride, &offset);
            context->IASetIndexBuffer(_indexBuffer, DXGI_FORMAT.DXGI_FORMAT_R32_UINT, 0);

            var constants = _constants;
            var sampler = _sampler;
            context->VSSetShader(_vertexShader, null, 0);
            context->VSSetConstantBuffers(0, 1, &constants);
            context->GSSetShader(null, null, 0);
            context->HSSetShader(null, null, 0);
            context->DSSetShader(null, null, 0);
            context->PSSetShader(_pixelShader, null, 0);
            context->PSSetConstantBuffers(0, 1, &constants);
            context->PSSetShaderResources(0, 1, &depthView);
            context->PSSetSamplers(0, 1, &sampler);

            context->DrawIndexed((uint)indexCount, 0, 0);
        }
        finally
        {
            Restore(context, &saved);
        }
    }

    private void CreateSharedResources()
    {
        //the last one made, so a failure part way through starts over on the next try
        if (_depthStateStandard != null)
            return;

        DisposeSharedResources();
        using var vertexCode = new Blob(Compile("VsMain", "vs_5_0"));
        using var pixelCode = new Blob(Compile("PsMain", "ps_5_0"));
        fixed (ID3D11VertexShader** vertexShader = &_vertexShader)
            Marshal.ThrowExceptionForHR(_device->CreateVertexShader(vertexCode.Pointer, vertexCode.Size, null, vertexShader));
        fixed (ID3D11PixelShader** pixelShader = &_pixelShader)
            Marshal.ThrowExceptionForHR(_device->CreatePixelShader(pixelCode.Pointer, pixelCode.Size, null, pixelShader));

        var position = "POSITION"u8;
        var normal = "NORMAL"u8;
        var weight = "WEIGHT"u8;
        fixed (byte* positionName = position)
        fixed (byte* normalName = normal)
        fixed (byte* weightName = weight)
        {
            var elements = stackalloc D3D11_INPUT_ELEMENT_DESC[3];
            elements[0] = new D3D11_INPUT_ELEMENT_DESC
            {
                SemanticName = (sbyte*)positionName,
                Format = DXGI_FORMAT.DXGI_FORMAT_R32G32B32_FLOAT,
                AlignedByteOffset = 0,
                InputSlotClass = D3D11_INPUT_CLASSIFICATION.D3D11_INPUT_PER_VERTEX_DATA,
            };
            elements[1] = new D3D11_INPUT_ELEMENT_DESC
            {
                SemanticName = (sbyte*)normalName,
                Format = DXGI_FORMAT.DXGI_FORMAT_R32G32B32_FLOAT,
                AlignedByteOffset = 12,
                InputSlotClass = D3D11_INPUT_CLASSIFICATION.D3D11_INPUT_PER_VERTEX_DATA,
            };
            elements[2] = new D3D11_INPUT_ELEMENT_DESC
            {
                SemanticName = (sbyte*)weightName,
                Format = DXGI_FORMAT.DXGI_FORMAT_R32_FLOAT,
                AlignedByteOffset = 24,
                InputSlotClass = D3D11_INPUT_CLASSIFICATION.D3D11_INPUT_PER_VERTEX_DATA,
            };
            fixed (ID3D11InputLayout** inputLayout = &_inputLayout)
                Marshal.ThrowExceptionForHR(_device->CreateInputLayout(elements, 3, vertexCode.Pointer, vertexCode.Size, inputLayout));
        }

        var constantsDesc = new D3D11_BUFFER_DESC
        {
            ByteWidth = (uint)sizeof(Constants),
            Usage = D3D11_USAGE.D3D11_USAGE_DYNAMIC,
            BindFlags = (uint)D3D11_BIND_FLAG.D3D11_BIND_CONSTANT_BUFFER,
            CPUAccessFlags = (uint)D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_WRITE,
        };
        fixed (ID3D11Buffer** constants = &_constants)
            Marshal.ThrowExceptionForHR(_device->CreateBuffer(&constantsDesc, null, constants));

        var samplerDesc = new D3D11_SAMPLER_DESC
        {
            Filter = D3D11_FILTER.D3D11_FILTER_MIN_MAG_MIP_POINT,
            AddressU = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
            AddressV = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
            AddressW = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
            MaxAnisotropy = 1,
            ComparisonFunc = D3D11_COMPARISON_FUNC.D3D11_COMPARISON_NEVER,
            MinLOD = 0,
            MaxLOD = D3D11.D3D11_FLOAT32_MAX,
        };
        fixed (ID3D11SamplerState** sampler = &_sampler)
            Marshal.ThrowExceptionForHR(_device->CreateSamplerState(&samplerDesc, sampler));

        //the pass's own Z-buffer keeps only the front-most passing surface; overwrite without double-blending overlapping layers
        var blendDesc = new D3D11_BLEND_DESC();
        blendDesc.RenderTarget[0] = new D3D11_RENDER_TARGET_BLEND_DESC
        {
            BlendEnable = false,
            RenderTargetWriteMask = (byte)D3D11_COLOR_WRITE_ENABLE.D3D11_COLOR_WRITE_ENABLE_ALL,
        };
        fixed (ID3D11BlendState** blendState = &_blendState)
            Marshal.ThrowExceptionForHR(_device->CreateBlendState(&blendDesc, blendState));

        //real body and gear models wind outward triangles counter-clockwise; cull back faces so inside shells never paint over the skin
        var rasterizerDesc = new D3D11_RASTERIZER_DESC
        {
            FillMode = D3D11_FILL_MODE.D3D11_FILL_SOLID,
            CullMode = D3D11_CULL_MODE.D3D11_CULL_BACK,
            FrontCounterClockwise = true,
            DepthClipEnable = true,
        };
        fixed (ID3D11RasterizerState** rasterizerState = &_rasterizerState)
            Marshal.ThrowExceptionForHR(_device->CreateRasterizerState(&rasterizerDesc, rasterizerState));

        var stencilOp = new D3D11_DEPTH_STENCILOP_DESC
        {
            StencilFailOp = D3D11_STENCIL_OP.D3D11_STENCIL_OP_KEEP,
            StencilDepthFailOp = D3D11_STENCIL_OP.D3D11_STENCIL_OP_KEEP,
            StencilPassOp = D3D11_STENCIL_OP.D3D11_STENCIL_OP_KEEP,
            StencilFunc = D3D11_COMPARISON_FUNC.D3D11_COMPARISON_ALWAYS,
        };
        var depthStencilDesc = new D3D11_DEPTH_STENCIL_DESC
        {
            DepthEnable = true,
            DepthWriteMask = D3D11_DEPTH_WRITE_MASK.D3D11_DEPTH_WRITE_MASK_ALL,
            DepthFunc = D3D11_COMPARISON_FUNC.D3D11_COMPARISON_GREATER_EQUAL,
            StencilEnable = false,
            StencilReadMask = 0xFF,
            StencilWriteMask = 0xFF,
            FrontFace = stencilOp,
            BackFace = stencilOp,
        };
        fixed (ID3D11DepthStencilState** depthStateReversed = &_depthStateReversed)
            Marshal.ThrowExceptionForHR(_device->CreateDepthStencilState(&depthStencilDesc, depthStateReversed));

        depthStencilDesc.DepthFunc = D3D11_COMPARISON_FUNC.D3D11_COMPARISON_LESS_EQUAL;
        fixed (ID3D11DepthStencilState** depthStateStandard = &_depthStateStandard)
            Marshal.ThrowExceptionForHR(_device->CreateDepthStencilState(&depthStencilDesc, depthStateStandard));
    }

    private void DisposeSharedResources()
    {
        Release(ref _depthStateStandard);
        Release(ref _depthStateReversed);
        Release(ref _rasterizerState);
        Release(ref _blendState);
        Release(ref _sampler);
        Release(ref _constants);
        Release(ref _inputLayout);
        Release(ref _pixelShader);
        Release(ref _vertexShader);
    }

    /// <summary> Compiles one entry point of the embedded shader source; throws with the compiler's message when it fails. </summary>
    private static ID3DBlob* Compile(string entryPoint, string target)
    {
        byte[] source;
        using (var stream = typeof(BoneGlowPass).Assembly.GetManifestResourceStream(ShaderResourceName)
                   ?? throw new InvalidOperationException($"Embedded shader {ShaderResourceName} is missing."))
        using (var memory = new MemoryStream())
        {
            stream.CopyTo(memory);
            source = memory.ToArray();
        }

        var entryBytes = Encoding.ASCII.GetBytes(entryPoint + '\0');
        var targetBytes = Encoding.ASCII.GetBytes(target + '\0');
        var nameBytes = "BoneGlow.hlsl\0"u8;
        ID3DBlob* code = null;
        ID3DBlob* errors = null;
        HRESULT result;
        fixed (byte* sourcePointer = source)
        fixed (byte* entryPointer = entryBytes)
        fixed (byte* targetPointer = targetBytes)
        fixed (byte* namePointer = nameBytes)
        {
            result = DirectX.D3DCompile(sourcePointer, (nuint)source.Length, (sbyte*)namePointer, null, null, (sbyte*)entryPointer,
                (sbyte*)targetPointer, (uint)(D3DCOMPILE.D3DCOMPILE_ENABLE_STRICTNESS | D3DCOMPILE.D3DCOMPILE_OPTIMIZATION_LEVEL3), 0, &code,
                &errors);
        }

        var message = errors != null ? Marshal.PtrToStringAnsi((nint)errors->GetBufferPointer(), (int)errors->GetBufferSize()).TrimEnd('\0') : null;
        Release(ref errors);
        if (FAILED(result) || code == null)
        {
            Release(ref code);
            throw new InvalidOperationException($"Compiling the bone glow shader {entryPoint} failed (0x{result.Value:X8}): {message}");
        }

        return code;
    }

    private void EnsureTarget(int width, int height)
    {
        if (_target != null && _depthView != null && _targetWidth == width && _targetHeight == height)
            return;

        Release(ref _depthView);
        Release(ref _depthTarget);
        Release(ref _targetResource);
        Release(ref _targetView);
        Release(ref _target);
        _targetWidth = _targetHeight = 0;

        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM,
            SampleDesc = new DXGI_SAMPLE_DESC(1, 0),
            Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT,
            BindFlags = (uint)(D3D11_BIND_FLAG.D3D11_BIND_RENDER_TARGET | D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE),
        };
        fixed (ID3D11Texture2D** target = &_target)
            Marshal.ThrowExceptionForHR(_device->CreateTexture2D(&desc, null, target));
        fixed (ID3D11RenderTargetView** targetView = &_targetView)
            Marshal.ThrowExceptionForHR(_device->CreateRenderTargetView((ID3D11Resource*)_target, null, targetView));
        fixed (ID3D11ShaderResourceView** targetResource = &_targetResource)
            Marshal.ThrowExceptionForHR(_device->CreateShaderResourceView((ID3D11Resource*)_target, null, targetResource));

        var depthDesc = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = DXGI_FORMAT.DXGI_FORMAT_D32_FLOAT,
            SampleDesc = new DXGI_SAMPLE_DESC(1, 0),
            Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT,
            BindFlags = (uint)D3D11_BIND_FLAG.D3D11_BIND_DEPTH_STENCIL,
        };
        fixed (ID3D11Texture2D** depthTarget = &_depthTarget)
            Marshal.ThrowExceptionForHR(_device->CreateTexture2D(&depthDesc, null, depthTarget));
        fixed (ID3D11DepthStencilView** depthView = &_depthView)
            Marshal.ThrowExceptionForHR(_device->CreateDepthStencilView((ID3D11Resource*)_depthTarget, null, depthView));

        _targetWidth = width;
        _targetHeight = height;
    }

    /// <summary> Makes the dynamic buffer hold at least <paramref name="count"/> elements, growing it by at least double. </summary>
    private void EnsureBuffer(ref ID3D11Buffer* buffer, ref int capacity, int count, int elementSize, D3D11_BIND_FLAG bind)
    {
        if (buffer != null && capacity >= count)
            return;

        var newCapacity = (int)Math.Min(int.MaxValue / elementSize, Math.Max(Math.Max(count, MinimumBufferCount), capacity * 2L));
        Release(ref buffer);
        capacity = 0;
        var desc = new D3D11_BUFFER_DESC
        {
            ByteWidth = (uint)(newCapacity * elementSize),
            Usage = D3D11_USAGE.D3D11_USAGE_DYNAMIC,
            BindFlags = (uint)bind,
            CPUAccessFlags = (uint)D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_WRITE,
        };
        ID3D11Buffer* created;
        Marshal.ThrowExceptionForHR(_device->CreateBuffer(&desc, null, &created));
        buffer = created;
        capacity = newCapacity;
    }

    private void Upload<T>(ID3D11Buffer* buffer, ReadOnlySpan<T> data) where T : unmanaged
    {
        D3D11_MAPPED_SUBRESOURCE mapped;
        Marshal.ThrowExceptionForHR(_context->Map((ID3D11Resource*)buffer, 0, D3D11_MAP.D3D11_MAP_WRITE_DISCARD, 0, &mapped));
        data.CopyTo(new Span<T>(mapped.pData, data.Length));
        _context->Unmap((ID3D11Resource*)buffer, 0);
    }

    /// <summary> Takes the state <see cref="Draw"/> changes; every pointer it stores holds a reference that <see cref="Restore"/> gives back. </summary>
    private static void Capture(ID3D11DeviceContext* context, SavedState* saved)
    {
        *saved = default;
        context->IAGetInputLayout(&saved->InputLayout);
        context->IAGetPrimitiveTopology(&saved->Topology);
        context->IAGetVertexBuffers(0, 1, &saved->VertexBuffer, &saved->VertexStride, &saved->VertexOffset);
        context->IAGetIndexBuffer(&saved->IndexBuffer, &saved->IndexFormat, &saved->IndexOffset);

        context->VSGetShader(&saved->VertexShader, null, null);
        context->VSGetConstantBuffers(0, 1, &saved->VertexConstants);
        context->GSGetShader(&saved->GeometryShader, null, null);
        context->HSGetShader(&saved->HullShader, null, null);
        context->DSGetShader(&saved->DomainShader, null, null);
        context->PSGetShader(&saved->PixelShader, null, null);
        context->PSGetConstantBuffers(0, 1, &saved->PixelConstants);
        context->PSGetShaderResources(0, 1, &saved->PixelResource);
        context->PSGetSamplers(0, 1, &saved->PixelSampler);

        context->RSGetState(&saved->RasterizerState);
        //a null array asks for the number bound
        var viewportCount = 0u;
        context->RSGetViewports(&viewportCount, null);
        saved->ViewportCount = Math.Min(viewportCount, ViewportSlots);
        context->RSGetViewports(&saved->ViewportCount, (D3D11_VIEWPORT*)&saved->Viewports);
        var scissorCount = 0u;
        context->RSGetScissorRects(&scissorCount, null);
        saved->ScissorCount = Math.Min(scissorCount, ViewportSlots);
        context->RSGetScissorRects(&saved->ScissorCount, (RECT*)&saved->Scissors);

        context->OMGetRenderTargets(RenderTargetSlots, (ID3D11RenderTargetView**)&saved->RenderTargets, &saved->DepthStencilView);
        context->OMGetBlendState(&saved->BlendState, (float*)&saved->BlendFactor, &saved->SampleMask);
        context->OMGetDepthStencilState(&saved->DepthStencilState, &saved->StencilRef);
    }

    private static void Restore(ID3D11DeviceContext* context, SavedState* saved)
    {
        //unbind the game's depth from reading before it can go back as the depth target
        ID3D11ShaderResourceView* noResource = null;
        context->PSSetShaderResources(0, 1, &noResource);
        var renderTargets = (ID3D11RenderTargetView**)&saved->RenderTargets;
        context->OMSetRenderTargets(RenderTargetSlots, renderTargets, saved->DepthStencilView);
        context->OMSetBlendState(saved->BlendState, (float*)&saved->BlendFactor, saved->SampleMask);
        context->OMSetDepthStencilState(saved->DepthStencilState, saved->StencilRef);

        context->RSSetState(saved->RasterizerState);
        context->RSSetViewports(saved->ViewportCount, (D3D11_VIEWPORT*)&saved->Viewports);
        context->RSSetScissorRects(saved->ScissorCount, (RECT*)&saved->Scissors);

        context->IASetInputLayout(saved->InputLayout);
        context->IASetPrimitiveTopology(saved->Topology);
        context->IASetVertexBuffers(0, 1, &saved->VertexBuffer, &saved->VertexStride, &saved->VertexOffset);
        context->IASetIndexBuffer(saved->IndexBuffer, saved->IndexFormat, saved->IndexOffset);

        context->VSSetShader(saved->VertexShader, null, 0);
        context->VSSetConstantBuffers(0, 1, &saved->VertexConstants);
        context->GSSetShader(saved->GeometryShader, null, 0);
        context->HSSetShader(saved->HullShader, null, 0);
        context->DSSetShader(saved->DomainShader, null, 0);
        context->PSSetShader(saved->PixelShader, null, 0);
        context->PSSetConstantBuffers(0, 1, &saved->PixelConstants);
        context->PSSetShaderResources(0, 1, &saved->PixelResource);
        context->PSSetSamplers(0, 1, &saved->PixelSampler);

        Release(ref saved->InputLayout);
        Release(ref saved->VertexBuffer);
        Release(ref saved->IndexBuffer);
        Release(ref saved->VertexShader);
        Release(ref saved->VertexConstants);
        Release(ref saved->GeometryShader);
        Release(ref saved->HullShader);
        Release(ref saved->DomainShader);
        Release(ref saved->PixelShader);
        Release(ref saved->PixelConstants);
        Release(ref saved->PixelResource);
        Release(ref saved->PixelSampler);
        Release(ref saved->RasterizerState);
        for (var i = 0; i < RenderTargetSlots; ++i)
            Release(ref renderTargets[i]);
        Release(ref saved->DepthStencilView);
        Release(ref saved->BlendState);
        Release(ref saved->DepthStencilState);
    }

    private static void Release<T>(ref T* pointer) where T : unmanaged, IUnknown.Interface
    {
        if (pointer == null)
            return;

        pointer->Release();
        pointer = null;
    }

    /// <summary> Same layout as the shader's GlowConstants. </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Constants
    {
        public Matrix4x4 ToClip;
        public Matrix4x4 ToView;
        public Vector4 Color;
        public Vector4 DepthParams;
        public Vector4 Tolerance;
        public Vector4 Sizes;
    }

    private struct SavedState
    {
        public ID3D11InputLayout* InputLayout;
        public D3D_PRIMITIVE_TOPOLOGY Topology;
        public ID3D11Buffer* VertexBuffer;
        public uint VertexStride;
        public uint VertexOffset;
        public ID3D11Buffer* IndexBuffer;
        public DXGI_FORMAT IndexFormat;
        public uint IndexOffset;

        public ID3D11VertexShader* VertexShader;
        public ID3D11Buffer* VertexConstants;
        public ID3D11GeometryShader* GeometryShader;
        public ID3D11HullShader* HullShader;
        public ID3D11DomainShader* DomainShader;
        public ID3D11PixelShader* PixelShader;
        public ID3D11Buffer* PixelConstants;
        public ID3D11ShaderResourceView* PixelResource;
        public ID3D11SamplerState* PixelSampler;

        public ID3D11RasterizerState* RasterizerState;
        public uint ViewportCount;
        public ViewportArray Viewports;
        public uint ScissorCount;
        public ScissorArray Scissors;

        public PointerArray RenderTargets;
        public ID3D11DepthStencilView* DepthStencilView;
        public ID3D11BlendState* BlendState;
        public Vector4 BlendFactor;
        public uint SampleMask;
        public ID3D11DepthStencilState* DepthStencilState;
        public uint StencilRef;
    }

    [InlineArray(ViewportSlots)]
    private struct ViewportArray
    {
        private D3D11_VIEWPORT _element;
    }

    [InlineArray(ViewportSlots)]
    private struct ScissorArray
    {
        private RECT _element;
    }

    [InlineArray(RenderTargetSlots)]
    private struct PointerArray
    {
        private nint _element;
    }

    /// <summary> Releases a compiled shader blob at the end of a scope. </summary>
    private readonly struct Blob(ID3DBlob* blob) : IDisposable
    {
        public void* Pointer
            => blob->GetBufferPointer();

        public nuint Size
            => blob->GetBufferSize();

        public void Dispose()
            => blob->Release();
    }
}
