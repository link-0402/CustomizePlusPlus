using CustomizePlusPlus.UI.Windows.BoneGizmo;
using System.Numerics;
using System.Runtime.InteropServices;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using Xunit;

namespace CustomizePlusPlus.Tests.UI;

/// <summary> Runs the bone glow pass on a WARP device and reads its target back. </summary>
public sealed unsafe class BoneGlowPassTests : IDisposable
{
    private const int Size = 64;
    private const float Near = 0.1f;

    //alpha 0.8 * facing surfaceAlpha 0.32 = 0.256 (65 out of 255)
    private const byte ExpectedAlpha = 65;
    private const int ByteTolerance = 4;

    private static readonly Vector4 Color = new(0.2f, 0.6f, 1f, 0.8f);

    //reversed Z with an infinite far plane, 90 degrees field of view, as the game draws
    private static readonly Matrix4x4 Projection = new() { M11 = 1, M22 = 1, M33 = 0, M34 = -1, M43 = Near };

    private readonly ID3D11Device* _device;
    private readonly ID3D11DeviceContext* _context;
    private readonly BoneGlowPass _pass;

    public BoneGlowPassTests()
    {
        ID3D11Device* device;
        ID3D11DeviceContext* context;
        D3D_FEATURE_LEVEL level;
        var result = DirectX.D3D11CreateDevice(null, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_WARP, HMODULE.NULL, 0, null, 0, D3D11.D3D11_SDK_VERSION,
            &device, &level, &context);
        Assert.True(result.Value >= 0, $"No WARP device in this test host (0x{result.Value:X8}).");
        _device = device;
        _context = context;
        _pass = new BoneGlowPass(device);
    }

    public void Dispose()
    {
        _pass.Dispose();
        _context->Release();
        _device->Release();
    }

    [Fact]
    public void Render_GlowsOnlyWhereTheSceneIsTheGlowingSurface()
    {
        //columns: the quad's own surface at 2 m, then something in front at 1 m, then nothing
        var depth = CreateFloatDepth(Size, Size, (x, _) => x < 24 ? DepthAt(2) : x < 40 ? DepthAt(1) : 0);
        try
        {
            var (vertices, indices) = Quad(-1, -1, 1, 1, 2, 1);
            var image = RenderAndRead(Frame(depth), vertices, indices);

            AssertAlpha(image, 20, 32, ExpectedAlpha);
            var pixel = image.Pixel(20, 32);
            //form shading at n=(0,0,1) multiplies rgb by 0.925: (0.2, 0.6, 1.0) * 0.925 * 255 ≈ (47, 142, 236)
            Assert.InRange(pixel[0], 47 - ByteTolerance, 47 + ByteTolerance);
            Assert.InRange(pixel[1], 142 - ByteTolerance, 142 + ByteTolerance);
            Assert.InRange(pixel[2], 236 - ByteTolerance, 236 + ByteTolerance);
            //behind an occluder, over the background and outside the quad
            AssertAlpha(image, 32, 32, 0);
            AssertAlpha(image, 44, 32, 0);
            AssertAlpha(image, 8, 32, 0);
        }
        finally
        {
            depth->Release();
        }
    }

    [Fact]
    public void Render_FollowsTheVertexWeight()
    {
        var depth = CreateFloatDepth(Size, Size, (_, _) => DepthAt(2));
        try
        {
            var (vertices, indices) = Quad(-1, -1, 1, 1, 2, 0);
            AssertAlpha(RenderAndRead(Frame(depth), vertices, indices), 32, 32, 0);

            (vertices, indices) = Quad(-1, -1, 1, 1, 2, 0.5f);
            AssertAlpha(RenderAndRead(Frame(depth), vertices, indices), 32, 32, 33);
        }
        finally
        {
            depth->Release();
        }
    }

    [Theory]
    [InlineData(1.995f, ExpectedAlpha)]
    [InlineData(2.005f, ExpectedAlpha)]
    [InlineData(1.98f, 0)]
    [InlineData(2.02f, 0)]
    public void Render_ToleratesOnlyAFewCentimetresBetweenSceneAndGlow(float sceneDistance, byte alpha)
    {
        //at 2 m the tight tolerance holds inside 6.5 mm and fades out by 13 mm
        var depth = CreateFloatDepth(Size, Size, (_, _) => DepthAt(sceneDistance));
        try
        {
            var (vertices, indices) = Quad(-1, -1, 1, 1, 2, 1);
            AssertAlpha(RenderAndRead(Frame(depth), vertices, indices), 32, 32, alpha);
        }
        finally
        {
            depth->Release();
        }
    }

    [Fact]
    public void Render_ReadsADepthStencilBufferStillBoundForWriting()
    {
        var desc = TextureDesc(Size, Size, DXGI_FORMAT.DXGI_FORMAT_R24G8_TYPELESS,
            D3D11_BIND_FLAG.D3D11_BIND_DEPTH_STENCIL | D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE);
        ID3D11Texture2D* depth;
        Check(_device->CreateTexture2D(&desc, null, &depth));
        var viewDesc = new D3D11_DEPTH_STENCIL_VIEW_DESC
        {
            Format = DXGI_FORMAT.DXGI_FORMAT_D24_UNORM_S8_UINT,
            ViewDimension = D3D11_DSV_DIMENSION.D3D11_DSV_DIMENSION_TEXTURE2D,
        };
        ID3D11DepthStencilView* depthView;
        Check(_device->CreateDepthStencilView((ID3D11Resource*)depth, &viewDesc, &depthView));
        try
        {
            //as in the game, which may still have its depth bound when the UI draws
            _context->OMSetRenderTargets(0, null, depthView);
            var (vertices, indices) = Quad(-1, -1, 1, 1, 2, 1);

            _context->ClearDepthStencilView(depthView, (uint)D3D11_CLEAR_FLAG.D3D11_CLEAR_DEPTH, DepthAt(2), 0);
            AssertAlpha(RenderAndRead(Frame(depth), vertices, indices), 32, 32, ExpectedAlpha);

            _context->ClearDepthStencilView(depthView, (uint)D3D11_CLEAR_FLAG.D3D11_CLEAR_DEPTH, DepthAt(1), 0);
            AssertAlpha(RenderAndRead(Frame(depth), vertices, indices), 32, 32, 0);
        }
        finally
        {
            _context->OMSetRenderTargets(0, null, null);
            depthView->Release();
            depth->Release();
        }
    }

    [Fact]
    public void Render_OnlyReadsTheRenderedPartOfALargerDepthBuffer()
    {
        //the game renders to the top left 64x64 of a 128x128 allocation; the rest holds something else
        var depth = CreateFloatDepth(128, 128, (x, y) => x < Size && y < Size ? DepthAt(2) : DepthAt(1));
        try
        {
            var (vertices, indices) = Quad(-3, -3, 3, 3, 2, 1);
            var image = RenderAndRead(Frame(depth), vertices, indices);

            //the last rendered texel's neighbours are outside the used part, so the edges show whether the taps stay inside
            AssertAlpha(image, 32, 32, ExpectedFacingAlpha(32, 32));
            AssertAlpha(image, 63, 63, ExpectedFacingAlpha(63, 63));
            AssertAlpha(image, 63, 0, ExpectedFacingAlpha(63, 0));
            AssertAlpha(image, 0, 63, ExpectedFacingAlpha(0, 63));
            AssertAlpha(image, 0, 0, ExpectedFacingAlpha(0, 0));
        }
        finally
        {
            depth->Release();
        }
    }

    [Fact]
    public void Render_MapsTheScreenOntoTheUsedPartOfTheDepth()
    {
        //only the top left 32x32 is rendered, at half the screen's resolution: its left half is the quad's surface, its right half is
        //1 m in front; everything outside would show the quad if the screen were read 1:1
        var depth = CreateFloatDepth(Size, Size, (x, y) => x >= 32 || y >= 32 ? DepthAt(2) : x < 16 ? DepthAt(2) : DepthAt(1));
        try
        {
            var (vertices, indices) = Quad(-3, -3, 3, 3, 2, 1);
            var image = RenderAndRead(Frame(depth, usedWidth: 32, usedHeight: 32), vertices, indices);

            AssertAlpha(image, 20, 10, ExpectedFacingAlpha(20, 10));
            AssertAlpha(image, 20, 50, ExpectedFacingAlpha(20, 50));
            AssertAlpha(image, 48, 10, 0);
            AssertAlpha(image, 48, 50, 0);
        }
        finally
        {
            depth->Release();
        }
    }

    [Fact]
    public void Render_BlendsTheEdgeOfALowerResolutionDepth()
    {
        //depth at half the screen's resolution: texels 0-15 are the quad's surface, 16-31 something in front, so the edge falls between
        //screen pixels 31 and 32 and is interpolated across them
        var depth = CreateFloatDepth(32, 32, (x, _) => x < 16 ? DepthAt(2) : DepthAt(1));
        try
        {
            var (vertices, indices) = Quad(-3, -3, 3, 3, 2, 1);
            var image = RenderAndRead(Frame(depth, usedWidth: 32, usedHeight: 32), vertices, indices);

            AssertAlpha(image, 30, 16, ExpectedAlpha);
            AssertAlpha(image, 31, 16, 49);
            AssertAlpha(image, 32, 16, 16);
            AssertAlpha(image, 33, 16, 0);
        }
        finally
        {
            depth->Release();
        }
    }

    [Fact]
    public void Render_ReadsExactlyItsOwnTexelAtTheSameResolution()
    {
        var depth = CreateFloatDepth(Size, Size, (x, _) => x < 32 ? DepthAt(2) : DepthAt(1));
        try
        {
            var (vertices, indices) = Quad(-3, -3, 3, 3, 2, 1);
            var image = RenderAndRead(Frame(depth), vertices, indices);

            var expected = ExpectedFacingAlpha(31, 16);
            Assert.InRange(image.Alpha(31, 16), expected - 1, expected + 1);
            Assert.Equal(0, image.Alpha(32, 16));
        }
        finally
        {
            depth->Release();
        }
    }

    [Fact]
    public void Render_RecreatesTheTargetWhenTheSizeChanges()
    {
        var square = CreateFloatDepth(Size, Size, (_, _) => DepthAt(2));
        var wide = CreateFloatDepth(96, 48, (_, _) => DepthAt(2));
        try
        {
            var (vertices, indices) = Quad(-1, -1, 1, 1, 2, 1);

            var image = RenderAndRead(Frame(square), vertices, indices);
            Assert.Equal((Size, Size), (image.Width, image.Height));
            AssertAlpha(image, 32, 32, ExpectedAlpha);
            AssertAlpha(image, 8, 32, 0);

            //the quad covers x 24 to 72 and y 12 to 36 of 96x48
            image = RenderAndRead(Frame(wide, 96, 48, 96, 48), vertices, indices);
            Assert.Equal((96, 48), (image.Width, image.Height));
            AssertAlpha(image, 48, 24, ExpectedAlpha);
            AssertAlpha(image, 70, 34, ExpectedAlpha);
            AssertAlpha(image, 10, 24, 0);
            AssertAlpha(image, 48, 4, 0);

            image = RenderAndRead(Frame(square), vertices, indices);
            Assert.Equal((Size, Size), (image.Width, image.Height));
            AssertAlpha(image, 32, 32, ExpectedAlpha);
            AssertAlpha(image, 8, 32, 0);
        }
        finally
        {
            wide->Release();
            square->Release();
        }
    }

    [Fact]
    public void Render_RefusesADepthBufferItCannotRead()
    {
        var desc = TextureDesc(Size, Size, DXGI_FORMAT.DXGI_FORMAT_D24_UNORM_S8_UINT, D3D11_BIND_FLAG.D3D11_BIND_DEPTH_STENCIL);
        ID3D11Texture2D* depth;
        Check(_device->CreateTexture2D(&desc, null, &depth));
        try
        {
            var (vertices, indices) = Quad(-1, -1, 1, 1, 2, 1);

            var view = _pass.Render(Frame(depth), vertices, indices, out var failure);

            Assert.Equal(0, view);
            Assert.True(failure is { Lasting: true }, failure?.Reason);
        }
        finally
        {
            depth->Release();
        }
    }

    [Fact]
    public void Render_PutsBackTheDeviceState()
    {
        var depth = CreateFloatDepth(Size, Size, (_, _) => DepthAt(2));
        using var state = new BoundState(_device, _context);
        try
        {
            var (vertices, indices) = Quad(-1, -1, 1, 1, 2, 1);
            var counts = state.ReferenceCounts();

            Assert.NotEqual(0, _pass.Render(Frame(depth), vertices, indices, out _));

            state.AssertStillBound();
            //a reference the pass took with a Get call and did not give back, or gave back twice, shows here
            Assert.Equal(counts, state.ReferenceCounts());
        }
        finally
        {
            depth->Release();
        }
    }

    [Fact]
    public void Dispose_GivesBackEveryDeviceReference()
    {
        var depth = CreateFloatDepth(Size, Size, (_, _) => DepthAt(2));
        try
        {
            var before = ReferenceCount((IUnknown*)_device);
            var pass = new BoneGlowPass(_device);
            var (vertices, indices) = Quad(-1, -1, 1, 1, 2, 1);
            Assert.NotEqual(0, pass.Render(Frame(depth), vertices, indices, out _));
            Assert.NotEqual(0, pass.Render(Frame(depth, 32, 32, Size, Size), vertices, indices, out _));

            pass.Dispose();

            Assert.Equal(before, ReferenceCount((IUnknown*)_device));
        }
        finally
        {
            depth->Release();
        }
    }

    [Fact]
    public void Render_GrowsItsBuffersForMoreGeometry()
    {
        var depth = CreateFloatDepth(Size, Size, (_, _) => DepthAt(2));
        try
        {
            var (vertices, indices) = Quad(-1, -1, -0.5f, 1, 2, 1);
            var image = RenderAndRead(Frame(depth), vertices, indices);
            AssertAlpha(image, 20, 32, ExpectedAlpha);
            AssertAlpha(image, 40, 32, 0);

            //40 x 40 small quads on the right: 6,400 vertices and 9,600 indices, far past the first call's buffers
            var gridVertices = new List<GlowVertex>();
            var gridIndices = new List<uint>();
            const int cells = 40;
            for (var row = 0; row < cells; ++row)
            {
                for (var column = 0; column < cells; ++column)
                {
                    float x0 = 0.2f + 0.8f * column / cells, x1 = 0.2f + 0.8f * (column + 1) / cells;
                    float y0 = -1 + 2f * row / cells, y1 = -1 + 2f * (row + 1) / cells;
                    var (cellVertices, cellIndices) = Quad(x0, y0, x1, y1, 2, 1);
                    var baseVertex = (uint)gridVertices.Count;
                    gridVertices.AddRange(cellVertices);
                    gridIndices.AddRange(cellIndices.Select(i => i + baseVertex));
                }
            }

            image = RenderAndRead(Frame(depth), gridVertices.ToArray(), gridIndices.ToArray());
            AssertAlpha(image, 40, 32, ExpectedAlpha);
            AssertAlpha(image, 46, 20, ExpectedAlpha);
            AssertAlpha(image, 20, 32, 0);
        }
        finally
        {
            depth->Release();
        }
    }

    [Fact]
    public void Render_CullsBackFacingTriangles()
    {
        var depth = CreateFloatDepth(Size, Size, (_, _) => DepthAt(2));
        try
        {
            var (vertices, _) = Quad(-1, -1, 1, 1, 2, 1);
            uint[] clockwise = [0, 2, 1, 0, 3, 2];

            var image = RenderAndRead(Frame(depth), vertices, clockwise);

            AssertAlpha(image, 32, 32, 0);
        }
        finally
        {
            depth->Release();
        }
    }

    [Fact]
    public void Render_FrontSurfaceOccludesDeeperLayerWithHigherWeight()
    {
        var depth = CreateFloatDepth(Size, Size, (_, _) => DepthAt(2));
        try
        {
            var (frontVerts, frontIdx) = Quad(-1, -1, 1, 1, 2.000f, 0.25f);
            var (backVerts, backIdx) = Quad(-1, -1, 1, 1, 2.003f, 1.0f);
            GlowVertex[] vertices = [.. frontVerts, .. backVerts];
            uint[] indices = [.. frontIdx, .. backIdx.Select(i => i + 4u)];

            var image = RenderAndRead(Frame(depth), vertices, indices);

            //front quad weight 0.25 -> smoothstep(0.25) = 0.15625 -> alpha ≈ 10; deeper quad would be 65
            AssertAlpha(image, 32, 32, 10);
        }
        finally
        {
            depth->Release();
        }
    }

    [Fact]
    public void Render_ShadesGrazingAnglesBrighterAndStrongerThanFacingSurfaces()
    {
        var depth = CreateFloatDepth(Size, Size, (_, _) => DepthAt(2));
        try
        {
            var (facingVerts, facingIdx) = Quad(-1, -1, 1, 1, 2, 1, Vector3.UnitZ);
            var facing = RenderAndRead(Frame(depth), facingVerts, facingIdx);

            var tiltedNormal = Vector3.Normalize(new Vector3(0.95f, 0, 0.31f));
            var (tiltedVerts, tiltedIdx) = Quad(-1, -1, 1, 1, 2, 1, tiltedNormal);
            var tilted = RenderAndRead(Frame(depth), tiltedVerts, tiltedIdx);

            var facingPx = facing.Pixel(32, 32);
            var tiltedPx = tilted.Pixel(32, 32);
            Assert.True(tiltedPx[3] > facingPx[3], $"Expected tilted alpha {tiltedPx[3]} > facing alpha {facingPx[3]}.");
            Assert.True(tiltedPx[0] > facingPx[0], $"Expected tilted R {tiltedPx[0]} > facing R {facingPx[0]}.");
            Assert.True(tiltedPx[1] > facingPx[1], $"Expected tilted G {tiltedPx[1]} > facing G {facingPx[1]}.");
        }
        finally
        {
            depth->Release();
        }
    }

    [Fact]
    public void Render_RejectsFloatingShellInCloseUp()
    {
        var depth = CreateFloatDepth(Size, Size, (_, _) => DepthAt(0.5f));
        try
        {
            var (shellVerts, shellIdx) = Quad(-1, -1, 1, 1, 0.488f, 1);
            AssertAlpha(RenderAndRead(Frame(depth), shellVerts, shellIdx), 32, 32, 0);

            var (surfaceVerts, surfaceIdx) = Quad(-1, -1, 1, 1, 0.499f, 1);
            AssertAlpha(RenderAndRead(Frame(depth), surfaceVerts, surfaceIdx), 32, 32, ExpectedAlpha);
        }
        finally
        {
            depth->Release();
        }
    }

    /// <summary> Expected alpha for a camera-facing quad (normal +Z) at pixel (x, y) under Fresnel surface shading. </summary>
    private static byte ExpectedFacingAlpha(int x, int y, int width = Size, int height = Size, float distance = 2f)
    {
        var ndcX = (x + 0.5f) / width * 2f - 1f;
        var ndcY = 1f - (y + 0.5f) / height * 2f;
        var viewPos = new Vector3(ndcX * distance / Projection.M11, ndcY * distance / Projection.M22, -distance);
        var ndv = Math.Clamp(Vector3.Dot(Vector3.UnitZ, Vector3.Normalize(-viewPos)), 0f, 1f);
        var fresnel = (1f - ndv) * (1f - ndv);
        var surfaceAlpha = 0.32f + (0.92f - 0.32f) * fresnel;
        return (byte)MathF.Round(Color.W * surfaceAlpha * 255f);
    }

    /// <summary> The reversed-Z depth of a point this far in front of the camera. </summary>
    private static float DepthAt(float distance)
        => Near / distance;

    private static GlowFrame Frame(ID3D11Texture2D* depth, int width = Size, int height = Size, int usedWidth = Size, int usedHeight = Size)
    {
        Assert.True(BoneInfluenceMath.DepthLinearisation(Projection, out var a, out var b));
        return new GlowFrame
        {
            ToClip = Projection,
            ToView = Matrix4x4.Identity,
            Color = Color,
            Width = width,
            Height = height,
            DepthTexture = depth,
            DepthUsedWidth = usedWidth,
            DepthUsedHeight = usedHeight,
            DepthA = a,
            DepthB = b,
        };
    }

    /// <summary> A camera-facing quad <paramref name="distance"/> metres in front of the camera (the model space is the view space). </summary>
    private static (GlowVertex[] Vertices, uint[] Indices) Quad(float x0, float y0, float x1, float y1, float distance, float weight,
        Vector3? normal = null)
    {
        var n = normal ?? Vector3.UnitZ;
        return ([
                new GlowVertex(new Vector3(x0, y0, -distance), n, weight),
                new GlowVertex(new Vector3(x1, y0, -distance), n, weight),
                new GlowVertex(new Vector3(x1, y1, -distance), n, weight),
                new GlowVertex(new Vector3(x0, y1, -distance), n, weight),
            ],
            [0, 1, 2, 0, 2, 3]);
    }

    private ID3D11Texture2D* CreateFloatDepth(int width, int height, Func<int, int, float> depth)
    {
        var values = new float[width * height];
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
                values[y * width + x] = depth(x, y);
        }

        var desc = TextureDesc(width, height, DXGI_FORMAT.DXGI_FORMAT_R32_TYPELESS, D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE);
        ID3D11Texture2D* texture;
        fixed (float* data = values)
        {
            var initial = new D3D11_SUBRESOURCE_DATA { pSysMem = data, SysMemPitch = (uint)(width * sizeof(float)) };
            Check(_device->CreateTexture2D(&desc, &initial, &texture));
        }

        return texture;
    }

    private static D3D11_TEXTURE2D_DESC TextureDesc(int width, int height, DXGI_FORMAT format, D3D11_BIND_FLAG bind)
        => new()
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = format,
            SampleDesc = new DXGI_SAMPLE_DESC(1, 0),
            Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT,
            BindFlags = (uint)bind,
        };

    /// <summary> Renders and copies the target back at its own size. </summary>
    private Readback RenderAndRead(in GlowFrame frame, GlowVertex[] vertices, uint[] indices)
    {
        var view = _pass.Render(frame, vertices, indices, out var failure);
        Assert.True(view != 0, failure?.Reason);

        ID3D11Resource* target;
        ((ID3D11ShaderResourceView*)view)->GetResource(&target);
        D3D11_TEXTURE2D_DESC desc;
        ((ID3D11Texture2D*)target)->GetDesc(&desc);
        var width = (int)desc.Width;
        var height = (int)desc.Height;
        desc.Usage = D3D11_USAGE.D3D11_USAGE_STAGING;
        desc.BindFlags = 0;
        desc.CPUAccessFlags = (uint)D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_READ;
        ID3D11Texture2D* staging;
        Check(_device->CreateTexture2D(&desc, null, &staging));
        try
        {
            _context->CopyResource((ID3D11Resource*)staging, target);
            D3D11_MAPPED_SUBRESOURCE mapped;
            Check(_context->Map((ID3D11Resource*)staging, 0, D3D11_MAP.D3D11_MAP_READ, 0, &mapped));
            var pixels = new byte[width * height * 4];
            for (var y = 0; y < height; ++y)
                new ReadOnlySpan<byte>((byte*)mapped.pData + y * mapped.RowPitch, width * 4).CopyTo(pixels.AsSpan(y * width * 4));

            _context->Unmap((ID3D11Resource*)staging, 0);
            return new Readback(pixels, width, height);
        }
        finally
        {
            staging->Release();
            target->Release();
        }
    }

    private static void AssertAlpha(Readback image, int x, int y, byte alpha)
    {
        var actual = image.Alpha(x, y);
        Assert.True(Math.Abs(actual - alpha) <= ByteTolerance, $"Alpha at ({x}, {y}) is {actual}, expected {alpha}.");
    }

    /// <summary> The object's public reference count, read by taking a reference and giving it back. </summary>
    private static uint ReferenceCount(IUnknown* unknown)
    {
        unknown->AddRef();
        return unknown->Release();
    }

    private static void Check(HRESULT result)
        => Marshal.ThrowExceptionForHR(result);

    /// <summary> The target read back: RGBA bytes row by row. </summary>
    private sealed record Readback(byte[] Pixels, int Width, int Height)
    {
        public byte Alpha(int x, int y)
            => Pixels[(y * Width + x) * 4 + 3];

        public ReadOnlySpan<byte> Pixel(int x, int y)
            => Pixels.AsSpan((y * Width + x) * 4, 4);
    }

    /// <summary> Recognisable state bound before the pass runs, checked afterwards. </summary>
    private sealed class BoundState : IDisposable
    {
        private const string Source = """
            cbuffer Data : register(b0) { float4 Value; };
            struct GsVertex { float4 Position : SV_Position; };
            float4 VsMain(float4 position : POSITION) : SV_Position { return position + Value; }
            [maxvertexcount(3)]
            void GsMain(triangle GsVertex input[3], inout TriangleStream<GsVertex> output)
            {
                for (int i = 0; i < 3; ++i)
                    output.Append(input[i]);
            }
            float4 PsMain() : SV_Target { return Value; }
            """;

        private readonly ID3D11DeviceContext* _context;
        private readonly List<nint> _owned = new();

        private readonly ID3D11VertexShader* _vertexShader;
        private readonly ID3D11GeometryShader* _geometryShader;
        private readonly ID3D11PixelShader* _pixelShader;
        private readonly ID3D11InputLayout* _inputLayout;
        private readonly ID3D11Buffer* _constants;
        private readonly ID3D11Buffer* _vertexBuffer;
        private readonly ID3D11Buffer* _indexBuffer;
        private readonly ID3D11ShaderResourceView* _resource;
        private readonly ID3D11SamplerState* _sampler;
        private readonly ID3D11RasterizerState* _rasterizerState;
        private readonly ID3D11RenderTargetView* _renderTarget0;
        private readonly ID3D11RenderTargetView* _renderTarget1;
        private readonly ID3D11DepthStencilView* _depthStencil;
        private readonly ID3D11BlendState* _blendState;
        private readonly ID3D11DepthStencilState* _depthStencilState;
        private readonly D3D11_VIEWPORT[] _viewports =
        [
            new() { TopLeftX = 1, TopLeftY = 2, Width = 10, Height = 12, MinDepth = 0, MaxDepth = 1 },
            new() { TopLeftX = 3, TopLeftY = 4, Width = 5, Height = 6, MinDepth = 0.25f, MaxDepth = 0.75f },
        ];

        private readonly RECT _scissor = new() { left = 1, top = 2, right = 9, bottom = 11 };
        private readonly Vector4 _blendFactor = new(0.1f, 0.2f, 0.3f, 0.4f);

        public BoundState(ID3D11Device* device, ID3D11DeviceContext* context)
        {
            _context = context;
            var vertexCode = Compile("VsMain", "vs_5_0");
            var geometryCode = Compile("GsMain", "gs_5_0");
            var pixelCode = Compile("PsMain", "ps_5_0");
            try
            {
                ID3D11VertexShader* vertexShader;
                Check(device->CreateVertexShader(vertexCode->GetBufferPointer(), vertexCode->GetBufferSize(), null, &vertexShader));
                _vertexShader = Own(vertexShader);
                ID3D11GeometryShader* geometryShader;
                Check(device->CreateGeometryShader(geometryCode->GetBufferPointer(), geometryCode->GetBufferSize(), null, &geometryShader));
                _geometryShader = Own(geometryShader);
                ID3D11PixelShader* pixelShader;
                Check(device->CreatePixelShader(pixelCode->GetBufferPointer(), pixelCode->GetBufferSize(), null, &pixelShader));
                _pixelShader = Own(pixelShader);

                fixed (byte* name = "POSITION"u8)
                {
                    var element = new D3D11_INPUT_ELEMENT_DESC
                    {
                        SemanticName = (sbyte*)name,
                        Format = DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_FLOAT,
                        InputSlotClass = D3D11_INPUT_CLASSIFICATION.D3D11_INPUT_PER_VERTEX_DATA,
                    };
                    ID3D11InputLayout* inputLayout;
                    Check(device->CreateInputLayout(&element, 1, vertexCode->GetBufferPointer(), vertexCode->GetBufferSize(), &inputLayout));
                    _inputLayout = Own(inputLayout);
                }
            }
            finally
            {
                vertexCode->Release();
                geometryCode->Release();
                pixelCode->Release();
            }

            _constants = Own(CreateBuffer(device, 16, D3D11_BIND_FLAG.D3D11_BIND_CONSTANT_BUFFER));
            _vertexBuffer = Own(CreateBuffer(device, 64, D3D11_BIND_FLAG.D3D11_BIND_VERTEX_BUFFER));
            _indexBuffer = Own(CreateBuffer(device, 64, D3D11_BIND_FLAG.D3D11_BIND_INDEX_BUFFER));

            var textureDesc = TextureDesc(4, 4, DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM, D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE);
            ID3D11Texture2D* texture;
            Check(device->CreateTexture2D(&textureDesc, null, &texture));
            Own(texture);
            ID3D11ShaderResourceView* resource;
            Check(device->CreateShaderResourceView((ID3D11Resource*)texture, null, &resource));
            _resource = Own(resource);

            var samplerDesc = new D3D11_SAMPLER_DESC
            {
                Filter = D3D11_FILTER.D3D11_FILTER_MIN_MAG_MIP_LINEAR,
                AddressU = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_WRAP,
                AddressV = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_WRAP,
                AddressW = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_WRAP,
                MaxAnisotropy = 1,
                ComparisonFunc = D3D11_COMPARISON_FUNC.D3D11_COMPARISON_NEVER,
                MaxLOD = D3D11.D3D11_FLOAT32_MAX,
            };
            ID3D11SamplerState* sampler;
            Check(device->CreateSamplerState(&samplerDesc, &sampler));
            _sampler = Own(sampler);

            var rasterizerDesc = new D3D11_RASTERIZER_DESC
            {
                FillMode = D3D11_FILL_MODE.D3D11_FILL_WIREFRAME,
                CullMode = D3D11_CULL_MODE.D3D11_CULL_FRONT,
                DepthClipEnable = true,
                ScissorEnable = true,
            };
            ID3D11RasterizerState* rasterizerState;
            Check(device->CreateRasterizerState(&rasterizerDesc, &rasterizerState));
            _rasterizerState = Own(rasterizerState);

            _renderTarget0 = CreateRenderTarget(device);
            _renderTarget1 = CreateRenderTarget(device);

            var depthDesc = TextureDesc(16, 16, DXGI_FORMAT.DXGI_FORMAT_D24_UNORM_S8_UINT, D3D11_BIND_FLAG.D3D11_BIND_DEPTH_STENCIL);
            ID3D11Texture2D* depthTexture;
            Check(device->CreateTexture2D(&depthDesc, null, &depthTexture));
            Own(depthTexture);
            ID3D11DepthStencilView* depthStencil;
            Check(device->CreateDepthStencilView((ID3D11Resource*)depthTexture, null, &depthStencil));
            _depthStencil = Own(depthStencil);

            var blendDesc = new D3D11_BLEND_DESC();
            blendDesc.RenderTarget[0] = new D3D11_RENDER_TARGET_BLEND_DESC
            {
                BlendEnable = true,
                SrcBlend = D3D11_BLEND.D3D11_BLEND_SRC_ALPHA,
                DestBlend = D3D11_BLEND.D3D11_BLEND_INV_SRC_ALPHA,
                BlendOp = D3D11_BLEND_OP.D3D11_BLEND_OP_ADD,
                SrcBlendAlpha = D3D11_BLEND.D3D11_BLEND_ONE,
                DestBlendAlpha = D3D11_BLEND.D3D11_BLEND_ZERO,
                BlendOpAlpha = D3D11_BLEND_OP.D3D11_BLEND_OP_ADD,
                RenderTargetWriteMask = (byte)D3D11_COLOR_WRITE_ENABLE.D3D11_COLOR_WRITE_ENABLE_RED,
            };
            ID3D11BlendState* blendState;
            Check(device->CreateBlendState(&blendDesc, &blendState));
            _blendState = Own(blendState);

            var stencilOp = new D3D11_DEPTH_STENCILOP_DESC
            {
                StencilFailOp = D3D11_STENCIL_OP.D3D11_STENCIL_OP_KEEP,
                StencilDepthFailOp = D3D11_STENCIL_OP.D3D11_STENCIL_OP_KEEP,
                StencilPassOp = D3D11_STENCIL_OP.D3D11_STENCIL_OP_INCR,
                StencilFunc = D3D11_COMPARISON_FUNC.D3D11_COMPARISON_EQUAL,
            };
            var depthStencilDesc = new D3D11_DEPTH_STENCIL_DESC
            {
                DepthEnable = true,
                DepthWriteMask = D3D11_DEPTH_WRITE_MASK.D3D11_DEPTH_WRITE_MASK_ALL,
                DepthFunc = D3D11_COMPARISON_FUNC.D3D11_COMPARISON_GREATER,
                StencilEnable = true,
                StencilReadMask = 0xFF,
                StencilWriteMask = 0xFF,
                FrontFace = stencilOp,
                BackFace = stencilOp,
            };
            ID3D11DepthStencilState* depthStencilState;
            Check(device->CreateDepthStencilState(&depthStencilDesc, &depthStencilState));
            _depthStencilState = Own(depthStencilState);

            Bind();
        }

        /// <summary> The public reference count of every object made here, in the order they were made. </summary>
        public uint[] ReferenceCounts()
            => _owned.Select(pointer => ReferenceCount((IUnknown*)pointer)).ToArray();

        public void AssertStillBound()
        {
            ID3D11InputLayout* inputLayout;
            _context->IAGetInputLayout(&inputLayout);
            AssertBound(_inputLayout, inputLayout);

            D3D_PRIMITIVE_TOPOLOGY topology;
            _context->IAGetPrimitiveTopology(&topology);
            Assert.Equal(D3D_PRIMITIVE_TOPOLOGY.D3D11_PRIMITIVE_TOPOLOGY_LINESTRIP, topology);

            ID3D11Buffer* vertexBuffer;
            uint stride, offset;
            _context->IAGetVertexBuffers(0, 1, &vertexBuffer, &stride, &offset);
            AssertBound(_vertexBuffer, vertexBuffer);
            Assert.Equal((16u, 4u), (stride, offset));

            ID3D11Buffer* indexBuffer;
            DXGI_FORMAT indexFormat;
            uint indexOffset;
            _context->IAGetIndexBuffer(&indexBuffer, &indexFormat, &indexOffset);
            AssertBound(_indexBuffer, indexBuffer);
            Assert.Equal((DXGI_FORMAT.DXGI_FORMAT_R16_UINT, 2u), (indexFormat, indexOffset));

            ID3D11VertexShader* vertexShader;
            _context->VSGetShader(&vertexShader, null, null);
            AssertBound(_vertexShader, vertexShader);
            ID3D11Buffer* vertexConstants;
            _context->VSGetConstantBuffers(0, 1, &vertexConstants);
            AssertBound(_constants, vertexConstants);

            ID3D11GeometryShader* geometryShader;
            _context->GSGetShader(&geometryShader, null, null);
            AssertBound(_geometryShader, geometryShader);

            ID3D11PixelShader* pixelShader;
            _context->PSGetShader(&pixelShader, null, null);
            AssertBound(_pixelShader, pixelShader);
            ID3D11Buffer* pixelConstants;
            _context->PSGetConstantBuffers(0, 1, &pixelConstants);
            AssertBound(_constants, pixelConstants);
            ID3D11ShaderResourceView* resource;
            _context->PSGetShaderResources(0, 1, &resource);
            AssertBound(_resource, resource);
            ID3D11SamplerState* sampler;
            _context->PSGetSamplers(0, 1, &sampler);
            AssertBound(_sampler, sampler);

            ID3D11RasterizerState* rasterizerState;
            _context->RSGetState(&rasterizerState);
            AssertBound(_rasterizerState, rasterizerState);

            var viewportCount = 0u;
            _context->RSGetViewports(&viewportCount, null);
            Assert.Equal((uint)_viewports.Length, viewportCount);
            var viewports = new D3D11_VIEWPORT[viewportCount];
            fixed (D3D11_VIEWPORT* pointer = viewports)
                _context->RSGetViewports(&viewportCount, pointer);
            for (var i = 0; i < viewports.Length; ++i)
            {
                Assert.Equal((_viewports[i].TopLeftX, _viewports[i].TopLeftY, _viewports[i].Width, _viewports[i].Height),
                    (viewports[i].TopLeftX, viewports[i].TopLeftY, viewports[i].Width, viewports[i].Height));
                Assert.Equal((_viewports[i].MinDepth, _viewports[i].MaxDepth), (viewports[i].MinDepth, viewports[i].MaxDepth));
            }

            var scissorCount = 0u;
            _context->RSGetScissorRects(&scissorCount, null);
            Assert.Equal(1u, scissorCount);
            RECT scissor;
            _context->RSGetScissorRects(&scissorCount, &scissor);
            Assert.Equal((_scissor.left, _scissor.top, _scissor.right, _scissor.bottom), (scissor.left, scissor.top, scissor.right, scissor.bottom));

            var renderTargets = stackalloc ID3D11RenderTargetView*[3];
            ID3D11DepthStencilView* depthStencil;
            _context->OMGetRenderTargets(3, renderTargets, &depthStencil);
            AssertBound(_renderTarget0, renderTargets[0]);
            AssertBound(_renderTarget1, renderTargets[1]);
            AssertBound<ID3D11RenderTargetView>(null, renderTargets[2]);
            AssertBound(_depthStencil, depthStencil);

            ID3D11BlendState* blendState;
            Vector4 blendFactor;
            uint sampleMask;
            _context->OMGetBlendState(&blendState, (float*)&blendFactor, &sampleMask);
            AssertBound(_blendState, blendState);
            Assert.Equal(_blendFactor, blendFactor);
            Assert.Equal(0x0F0Fu, sampleMask);

            ID3D11DepthStencilState* depthStencilState;
            uint stencilRef;
            _context->OMGetDepthStencilState(&depthStencilState, &stencilRef);
            AssertBound(_depthStencilState, depthStencilState);
            Assert.Equal(7u, stencilRef);
        }

        public void Dispose()
        {
            _context->ClearState();
            foreach (var pointer in _owned)
                ((IUnknown*)pointer)->Release();
        }

        private void Bind()
        {
            var vertexBuffer = _vertexBuffer;
            var stride = 16u;
            var offset = 4u;
            var constants = _constants;
            var resource = _resource;
            var sampler = _sampler;
            var renderTargets = stackalloc ID3D11RenderTargetView*[] { _renderTarget0, _renderTarget1 };
            var blendFactor = _blendFactor;
            var scissor = _scissor;

            _context->IASetInputLayout(_inputLayout);
            _context->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY.D3D11_PRIMITIVE_TOPOLOGY_LINESTRIP);
            _context->IASetVertexBuffers(0, 1, &vertexBuffer, &stride, &offset);
            _context->IASetIndexBuffer(_indexBuffer, DXGI_FORMAT.DXGI_FORMAT_R16_UINT, 2);
            _context->VSSetShader(_vertexShader, null, 0);
            _context->VSSetConstantBuffers(0, 1, &constants);
            _context->GSSetShader(_geometryShader, null, 0);
            _context->PSSetShader(_pixelShader, null, 0);
            _context->PSSetConstantBuffers(0, 1, &constants);
            _context->PSSetShaderResources(0, 1, &resource);
            _context->PSSetSamplers(0, 1, &sampler);
            _context->RSSetState(_rasterizerState);
            fixed (D3D11_VIEWPORT* viewports = _viewports)
                _context->RSSetViewports((uint)_viewports.Length, viewports);
            _context->RSSetScissorRects(1, &scissor);
            _context->OMSetRenderTargets(2, renderTargets, _depthStencil);
            _context->OMSetBlendState(_blendState, (float*)&blendFactor, 0x0F0F);
            _context->OMSetDepthStencilState(_depthStencilState, 7);
        }

        private ID3D11RenderTargetView* CreateRenderTarget(ID3D11Device* device)
        {
            var desc = TextureDesc(16, 16, DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM, D3D11_BIND_FLAG.D3D11_BIND_RENDER_TARGET);
            ID3D11Texture2D* texture;
            Check(device->CreateTexture2D(&desc, null, &texture));
            Own(texture);
            ID3D11RenderTargetView* view;
            Check(device->CreateRenderTargetView((ID3D11Resource*)texture, null, &view));
            return Own(view);
        }

        private T* Own<T>(T* pointer) where T : unmanaged
        {
            _owned.Add((nint)pointer);
            return pointer;
        }

        /// <summary> Compares a pointer a Get call returned, then gives back the reference the call added. </summary>
        private static void AssertBound<T>(T* expected, T* actual) where T : unmanaged
        {
            if (actual != null)
                ((IUnknown*)actual)->Release();

            Assert.True(expected == actual, $"Expected {typeof(T).Name} 0x{(nint)expected:X}, got 0x{(nint)actual:X}.");
        }

        private static ID3D11Buffer* CreateBuffer(ID3D11Device* device, int size, D3D11_BIND_FLAG bind)
        {
            var desc = new D3D11_BUFFER_DESC { ByteWidth = (uint)size, Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT, BindFlags = (uint)bind };
            ID3D11Buffer* buffer;
            Check(device->CreateBuffer(&desc, null, &buffer));
            return buffer;
        }

        private static ID3DBlob* Compile(string entryPoint, string target)
        {
            var source = System.Text.Encoding.ASCII.GetBytes(Source);
            var entryBytes = System.Text.Encoding.ASCII.GetBytes(entryPoint + '\0');
            var targetBytes = System.Text.Encoding.ASCII.GetBytes(target + '\0');
            ID3DBlob* code = null;
            ID3DBlob* errors = null;
            HRESULT result;
            fixed (byte* sourcePointer = source)
            fixed (byte* entryPointer = entryBytes)
            fixed (byte* targetPointer = targetBytes)
            {
                result = DirectX.D3DCompile(sourcePointer, (nuint)source.Length, null, null, null, (sbyte*)entryPointer, (sbyte*)targetPointer, 0, 0,
                    &code, &errors);
            }

            var message = errors != null ? Marshal.PtrToStringAnsi((nint)errors->GetBufferPointer()) : null;
            if (errors != null)
                errors->Release();

            Assert.True(result.Value >= 0, message);
            return code;
        }
    }
}
