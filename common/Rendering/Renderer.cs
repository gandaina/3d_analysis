using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace Analysis3D.Rendering;

/// <summary>Vertex sent to the GPU: position, normal, UV (v down), vertex colour (white when none) (48 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct GpuVertex(Vector3 p, Vector3 n, Vector2 uv, Vector4 color)
{
    public Vector3 Position = p;
    public Vector3 Normal = n;
    public Vector2 Uv = uv;
    public Vector4 Color = color;
}

public sealed class GpuMesh : IDisposable
{
    public ID3D11Buffer Vertices = null!, Indices = null!;
    public int IndexCount;
    public Vector3 Min, Max;
    public bool HasColors;
    public void Dispose() { Vertices.Dispose(); Indices.Dispose(); }
}

public sealed class GpuTexture(ID3D11Texture2D tex, ID3D11ShaderResourceView view) : IDisposable
{
    public ID3D11ShaderResourceView View = view;
    public void Dispose() { View.Dispose(); tex.Dispose(); }
}

/// <summary>One mesh to draw with its material values (from SceneMaterial) and whether it is selected in the tree.</summary>
public readonly record struct DrawItem(GpuMesh Mesh, Vector4 Color, GpuTexture? Texture, AlphaMode Mode, float AlphaCutoff,
    float Metallic, float Roughness, bool TextureOverColor, bool Selected);

/// <summary>A colour + depth target: a window swap chain, or off screen for PNG shots. Multisampled when asked.</summary>
public sealed class RenderTarget : IDisposable
{
    internal IDXGISwapChain1? SwapChain;
    internal ID3D11Texture2D? Color, Msaa, Depth;
    internal ID3D11RenderTargetView? Rtv;
    internal ID3D11DepthStencilView? Dsv;
    public int Width { get; internal set; }
    public int Height { get; internal set; }
    public int Samples { get; internal set; } = 1;
    internal void ReleaseViews() { Rtv?.Dispose(); Dsv?.Dispose(); Msaa?.Dispose(); Depth?.Dispose(); Color?.Dispose(); Rtv = null; Dsv = null; Msaa = null; Depth = null; Color = null; }
    public void Dispose() { ReleaseViews(); SwapChain?.Dispose(); }
}

/// <summary>
/// The one Direct3D 11 renderer of every 3d_analysis viewer (merge of the two old families):
/// - from family B (BLUR / Ferrari CarRenderer): key light + sky/ground ambient, Blinn-Phong highlight, Schlick Fresnel
///   reflection of a procedural studio sky driven by metallic/roughness, filmic tone curve, premultiplied glass that keeps
///   its reflection, cut-outs with alpha to coverage under MSAA, gradient background, floor with a soft contact shadow,
///   wireframe drawn over the shaded model with a depth bias, smooth/flat shading switch, separate render targets;
/// - from family A (Renderer.cs of PGR / TDU / Enthusia / GT): vertex occlusion (vertex colour rgb, softened), additive
///   lamps, the "decal sheet over paint" texture rule, alpha test with a per-material reference, "texture alpha off" =
///   everything opaque with the texture's colour, empty-buffer guard and GPU mips.
/// Right-handed view (System.Numerics matrices), Y up. Falls back to WARP (software) when no hardware device exists.
/// It is a preview look, not any game's shaders.
/// </summary>
public sealed class Renderer : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Constants
    {
        public Matrix4x4 ViewProj;
        public Vector4 Eye;      // xyz camera
        public Vector4 Color;    // base colour (floor: centre x/z, half size x/z)
        public Vector4 Mat;      // x metallic, y roughness, z mode, w flags
        public Vector4 Extra;    // x alpha cutoff
    }

    // modes: 0 opaque, 1 cut-out (clip), 2 blend (premultiplied glass), 3 cut-out by alpha to coverage, 4 additive
    // flags: 1 textured, 2 smooth, 4 selected, 8 no reflections, 16 texture alpha ignored, 32 vertex occlusion, 64 texture over colour
    const string Hlsl = """
        cbuffer C : register(b0) { row_major float4x4 ViewProj; float4 Eye; float4 Color; float4 Mat; float4 Extra; }
        struct VSIn { float3 p : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; float4 c : COLOR0; };
        struct PSIn { float4 p : SV_POSITION; float3 w : TEXCOORD1; float3 n : NORMAL; float2 uv : TEXCOORD0; float4 c : COLOR0; };
        Texture2D Tex : register(t0);
        SamplerState Smp : register(s0);
        static const float3 LightDir = normalize(float3(-0.45, -1.0, -0.35));   // the direction the light travels
        static const float3 KeyColor = float3(2.6, 2.5, 2.35);

        PSIn VS(VSIn i) { PSIn o; o.p = mul(float4(i.p, 1), ViewProj); o.w = i.p; o.n = i.n; o.uv = i.uv; o.c = i.c; return o; }

        float3 Sky(float3 d)
        {
            float3 zenith = float3(0.16, 0.24, 0.40), horizon = float3(0.55, 0.58, 0.62), ground = float3(0.05, 0.05, 0.055);
            float3 c = d.y > 0 ? lerp(horizon, zenith, pow(saturate(d.y), 0.55)) : lerp(horizon * 0.5, ground, saturate(-d.y * 5));
            // two studio soft boxes give the long highlights cars are judged by
            c += 2.2 * exp(-pow((d.y - 0.62) * 9, 2)) * smoothstep(0.95, 0.2, abs(d.x));
            c += 1.0 * exp(-pow((d.y - 0.22) * 14, 2)) * smoothstep(0.9, 0.4, abs(d.z));
            return c;
        }

        float3 Tone(float3 x) { return saturate((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14)); }

        float4 PS(PSIn i) : SV_Target
        {
            int flags = (int)Mat.w;
            int mode = (int)Mat.z;
            float3 V = normalize(Eye.xyz - i.w);
            float3 N = (flags & 2) ? normalize(i.n + 1e-6) : normalize(cross(ddx(i.w), ddy(i.w)));
            if (dot(N, V) < 0) N = -N;                                   // two-sided: the winding is not trusted

            float4 base = Color;
            if (flags & 1)
            {
                float4 t = Tex.Sample(Smp, i.uv);
                if (flags & 16) t.a = 1;
                if (flags & 64) base = float4(lerp(base.rgb, t.rgb, t.a), base.a);   // decal sheet over the paint
                else base *= t;
            }
            if (flags & 32) base.rgb *= lerp(1.0, i.c.rgb, 0.8);         // vertex occlusion, softened
            if (mode == 1) clip(base.a - Extra.x);
            if (mode == 4) return float4(base.rgb * base.a, 0);          // additive: premultiplied state with alpha 0 = add

            float3 albedo = pow(saturate(base.rgb), 2.2);
            float metal = saturate(Mat.x), rough = clamp(Mat.y, 0.04, 1);
            float3 L = -LightDir, H = normalize(L + V);
            float ndl = saturate(dot(N, L)), ndv = saturate(dot(N, V));
            float3 F0 = lerp(0.04, albedo, metal);
            float3 F = F0 + (1 - F0) * pow(1 - ndv, 5) * (1 - rough * 0.85);
            float specPow = exp2(11 * (1 - rough) + 1);
            float3 ambient = lerp(float3(0.10, 0.10, 0.11), float3(0.42, 0.46, 0.52), N.y * 0.5 + 0.5);

            float3 diffuse = albedo * (1 - metal) * (KeyColor * ndl * 0.26 + ambient * 0.75);
            float3 spec = KeyColor * pow(saturate(dot(N, H)), specPow) * (specPow + 8) / 50 * F * ndl;
            float3 env = (flags & 8) ? 0 : Sky(reflect(-V, N)) * F * lerp(1, 0.25, rough);
            if (flags & 8) spec *= 0.35;
            float3 c = diffuse + spec + env;

            if (mode == 2)                                               // glass: premultiplied, the reflection stays
            {
                float a = saturate(base.a + ((flags & 8) ? 0 : dot(F, 0.333)));
                float3 g = pow(Tone(diffuse * base.a + spec + env), 1 / 2.2);
                if (flags & 4) g = lerp(g, float3(1.0, 0.55, 0.1), 0.45);
                return float4(g, a);
            }
            c = pow(Tone(c), 1 / 2.2);
            if (flags & 4) c = lerp(c, float3(1.0, 0.55, 0.1), 0.45);
            // cut-out with MSAA: alpha to coverage, edge sharpened to about one pixel (smooth grilles and meshes)
            if (mode == 3) return float4(c, saturate((base.a - Extra.x) / max(fwidth(base.a), 1e-4) + 0.5));
            return float4(c, 1);
        }

        float4 PSWire(PSIn i) : SV_Target { return float4(0.10, 0.75, 0.95, 1); }

        // floor: Color = centre x/z, half size x/z of the car; soft contact shadow fading into the background
        float4 PSFloor(PSIn i) : SV_Target
        {
            float2 q = (i.w.xz - Color.xy) / max(Color.zw, 0.01);
            float shadow = 1 - smoothstep(0.75, 1.45, length(q));
            float fade = 1 - smoothstep(1.3, 4.5, length(q));
            float3 c = lerp(float3(0.13, 0.135, 0.15), float3(0.012, 0.012, 0.016), shadow * 0.95);
            return float4(c * fade, fade);                               // premultiplied
        }

        struct BgOut { float4 p : SV_POSITION; float y : TEXCOORD0; };
        BgOut VSBack(uint id : SV_VertexID)
        {
            BgOut o; float2 t = float2((id << 1) & 2, id & 2);
            o.p = float4(t * float2(2, -2) + float2(-1, 1), 0, 1); o.y = t.y * 0.5; return o;
        }
        float4 PSBack(BgOut i) : SV_Target
        {
            float3 top = float3(0.23, 0.25, 0.29), bottom = float3(0.075, 0.08, 0.09);
            return float4(lerp(top, bottom, smoothstep(0.0, 0.85, i.y)), 1);
        }
        """;

    public ID3D11Device Device { get; }
    public ID3D11DeviceContext Context { get; }
    public bool Software { get; }
    readonly ID3D11VertexShader vs, vsBack;
    readonly ID3D11PixelShader ps, psWire, psFloor, psBack;
    readonly ID3D11InputLayout layout;
    readonly ID3D11Buffer constants;
    readonly ID3D11RasterizerState solid, wire;
    readonly ID3D11DepthStencilState depth, depthRead, noDepth;
    readonly ID3D11BlendState premultiplied, alphaToCoverage;
    readonly ID3D11SamplerState sampler;
    GpuMesh? floor;
    Vector4 floorKey;

    /// <summary>Wireframe drawn over the shaded model.</summary>
    public bool Wireframe { get; set; }
    /// <summary>Smooth (vertex normals) or flat (face normals) shading.</summary>
    public bool Smooth { get; set; } = true;
    /// <summary>Textures on; off = clay grey, glass half transparent, lamps not drawn.</summary>
    public bool Textured { get; set; } = true;
    /// <summary>MSAA samples asked for: 1 (off), 2, 4 or 8; the GPU's highest supported count up to it is used.</summary>
    public int Antialiasing { get; set; } = 4;
    /// <summary>Studio environment reflections (Fresnel-weighted sky with two soft boxes).</summary>
    public bool Reflections { get; set; } = true;
    /// <summary>Texture alpha: cut-outs, glass, decals, additive lamps. Off = everything opaque with the texture's colour.</summary>
    public bool TextureAlpha { get; set; } = true;
    /// <summary>Darken by the vertex colours where meshes have them (baked occlusion).</summary>
    public bool VertexOcclusion { get; set; } = true;
    /// <summary>Floor with a contact shadow under the car.</summary>
    public bool Floor { get; set; } = true;

    public Renderer()
    {
        FeatureLevel[] levels = [FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0];
        var flags = DeviceCreationFlags.BgraSupport;
        ID3D11Device dev; ID3D11DeviceContext ctx;
        if (D3D11.D3D11CreateDevice(null, DriverType.Hardware, flags, levels, out dev, out ctx).Failure)
        {
            D3D11.D3D11CreateDevice(null, DriverType.Warp, flags, levels, out dev, out ctx).CheckError();
            Software = true;
        }
        Device = dev; Context = ctx;

        var vsCode = Compiler.Compile(Hlsl, "VS", "viewer.hlsl", "vs_4_0");
        vs = Device.CreateVertexShader(vsCode.Span);
        vsBack = Device.CreateVertexShader(Compiler.Compile(Hlsl, "VSBack", "viewer.hlsl", "vs_4_0").Span);
        ps = Device.CreatePixelShader(Compiler.Compile(Hlsl, "PS", "viewer.hlsl", "ps_4_0").Span);
        psWire = Device.CreatePixelShader(Compiler.Compile(Hlsl, "PSWire", "viewer.hlsl", "ps_4_0").Span);
        psFloor = Device.CreatePixelShader(Compiler.Compile(Hlsl, "PSFloor", "viewer.hlsl", "ps_4_0").Span);
        psBack = Device.CreatePixelShader(Compiler.Compile(Hlsl, "PSBack", "viewer.hlsl", "ps_4_0").Span);
        layout = Device.CreateInputLayout(
        [
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
            new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0),
            new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 24, 0),
            new InputElementDescription("COLOR", 0, Format.R32G32B32A32_Float, 32, 0),
        ], vsCode.Span);
        constants = Device.CreateBuffer(new BufferDescription((uint)Marshal.SizeOf<Constants>(), BindFlags.ConstantBuffer));
        solid = Device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid) { DepthClipEnable = true, MultisampleEnable = true });
        wire = Device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Wireframe) { DepthClipEnable = true, DepthBias = -40, SlopeScaledDepthBias = -1.5f, AntialiasedLineEnable = true });
        depth = Device.CreateDepthStencilState(DepthStencilDescription.Default);
        depthRead = Device.CreateDepthStencilState(DepthStencilDescription.DepthRead);
        noDepth = Device.CreateDepthStencilState(DepthStencilDescription.None);
        premultiplied = Device.CreateBlendState(BlendDescription.AlphaBlend);
        var a2c = BlendDescription.Opaque; a2c.AlphaToCoverageEnable = true;
        alphaToCoverage = Device.CreateBlendState(a2c);
        sampler = Device.CreateSamplerState(SamplerDescription.AnisotropicWrap);
    }

    public RenderTarget CreateWindowTarget(IntPtr hwnd, int width, int height)
    {
        using var dxgiDevice = Device.QueryInterface<IDXGIDevice>();
        using var adapter = dxgiDevice.GetAdapter();
        using var factory = adapter.GetParent<IDXGIFactory2>();
        var desc = new SwapChainDescription1((uint)Math.Max(1, width), (uint)Math.Max(1, height), Format.B8G8R8A8_UNorm)
        {
            // flip swap chains are never multisampled: MSAA is resolved into them
            BufferCount = 2, SwapEffect = SwapEffect.FlipDiscard, BufferUsage = Usage.RenderTargetOutput, SampleDescription = new SampleDescription(1, 0),
        };
        var target = new RenderTarget { SwapChain = factory.CreateSwapChainForHwnd(Device, hwnd, desc) };
        factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAltEnter);
        Resize(target, width, height, force: true);
        return target;
    }

    public RenderTarget CreateOffscreenTarget(int width, int height)
    {
        var target = new RenderTarget();
        Resize(target, width, height, force: true);
        return target;
    }

    /// <summary>The MSAA count the GPU gives for the current <see cref="Antialiasing"/>.</summary>
    public int SupportedSamples()
    {
        for (int n = Math.Clamp(Antialiasing, 1, 8); n > 1; n /= 2)
            if (Device.CheckMultisampleQualityLevels(Format.B8G8R8A8_UNorm, (uint)n) > 0 && Device.CheckMultisampleQualityLevels(Format.D32_Float, (uint)n) > 0) return n;
        return 1;
    }

    /// <summary>Size the target (and its MSAA buffers to the current Antialiasing); cheap when nothing changed.</summary>
    public void Resize(RenderTarget t, int width, int height, bool force = false)
    {
        width = Math.Max(1, width); height = Math.Max(1, height);
        int samples = SupportedSamples();
        if (!force && width == t.Width && height == t.Height && samples == t.Samples) return;
        Context.OMSetRenderTargets((ID3D11RenderTargetView)null!, null!);
        Context.Flush();
        t.ReleaseViews();
        if (t.SwapChain != null)
        {
            t.SwapChain.ResizeBuffers(0, (uint)width, (uint)height, Format.Unknown, SwapChainFlags.None).CheckError();
            t.Color = t.SwapChain.GetBuffer<ID3D11Texture2D>(0);
        }
        else
            t.Color = Device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget));
        if (samples > 1)
        {
            t.Msaa = Device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget, ResourceUsage.Default, CpuAccessFlags.None, (uint)samples, 0));
            t.Rtv = Device.CreateRenderTargetView(t.Msaa);
        }
        else t.Rtv = Device.CreateRenderTargetView(t.Color);
        t.Depth = Device.CreateTexture2D(new Texture2DDescription(Format.D32_Float, (uint)width, (uint)height, 1, 1, BindFlags.DepthStencil, ResourceUsage.Default, CpuAccessFlags.None, (uint)samples, 0));
        t.Dsv = Device.CreateDepthStencilView(t.Depth);
        t.Width = width; t.Height = height; t.Samples = samples;
    }

    public GpuMesh CreateMesh(GpuVertex[] vertices, int[] indices, bool hasColors = false)
    {
        // D3D11 refuses zero-byte buffers: an empty mesh gets a one-element placeholder and is never drawn (IndexCount 0).
        bool empty = vertices.Length == 0 || indices.Length == 0;
        return new()
        {
            Vertices = Device.CreateBuffer(empty ? [default(GpuVertex)] : vertices, BindFlags.VertexBuffer),
            Indices = Device.CreateBuffer(empty ? [0] : indices, BindFlags.IndexBuffer),
            IndexCount = empty ? 0 : indices.Length,
            Min = vertices.Length == 0 ? Vector3.Zero : vertices.Select(v => v.Position).Aggregate(Vector3.Min),
            Max = vertices.Length == 0 ? Vector3.Zero : vertices.Select(v => v.Position).Aggregate(Vector3.Max),
            HasColors = hasColors,
        };
    }

    /// <summary>RGBA8 pixels (top row first) as a texture with GPU-made mips (no shimmer on big liveries seen from afar).</summary>
    public GpuTexture CreateTexture(byte[] rgba, int width, int height)
    {
        var desc = new Texture2DDescription(Format.R8G8B8A8_UNorm, (uint)width, (uint)height, 1, 0,
            BindFlags.ShaderResource | BindFlags.RenderTarget, ResourceUsage.Default, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.GenerateMips);
        var tex = Device.CreateTexture2D(desc);
        var handle = GCHandle.Alloc(rgba, GCHandleType.Pinned);
        try { Context.UpdateSubresource(tex, 0, null, handle.AddrOfPinnedObject(), (uint)(width * 4), 0); }
        finally { handle.Free(); }
        var view = Device.CreateShaderResourceView(tex);
        Context.GenerateMips(view);
        return new GpuTexture(tex, view);
    }

    /// <summary>Draw the items: background, opaque and cut-out, floor, glass (depth read), additive lamps, wireframe over them.
    /// <paramref name="min"/>/<paramref name="max"/> = the box of what is shown (floor placement).</summary>
    public void Render(RenderTarget t, OrbitCamera camera, IReadOnlyList<DrawItem> items, Vector3 min, Vector3 max)
    {
        if (t.Rtv == null) return;
        var viewProj = camera.ViewProj(t.Width / (float)Math.Max(1, t.Height));
        Context.OMSetRenderTargets(t.Rtv, t.Dsv);
        Context.ClearRenderTargetView(t.Rtv, new Color4(0, 0, 0, 1));
        Context.ClearDepthStencilView(t.Dsv!, DepthStencilClearFlags.Depth, 1, 0);
        Context.RSSetViewport(new Viewport(t.Width, t.Height));
        Context.RSSetState(solid);
        Context.PSSetSampler(0, sampler);
        Context.VSSetConstantBuffer(0, constants);
        Context.PSSetConstantBuffer(0, constants);

        // background gradient
        Context.OMSetDepthStencilState(noDepth);
        Context.OMSetBlendState(null);
        Context.IASetInputLayout(null!);
        Context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        Context.VSSetShader(vsBack);
        Context.PSSetShader(psBack);
        Context.Draw(3, 0);

        Context.IASetInputLayout(layout);
        Context.VSSetShader(vs);
        var eye = new Vector4(camera.Eye, 1);
        int baseFlags = (Smooth ? 2 : 0) | (Reflections ? 0 : 8) | (TextureAlpha ? 0 : 16);

        void Draw(GpuMesh mesh, GpuTexture? tex, ID3D11PixelShader shader, Vector4 color, Vector4 mat, float cutoff)
        {
            var c = new Constants { ViewProj = viewProj, Eye = eye, Color = color, Mat = mat, Extra = new Vector4(cutoff, 0, 0, 0) };
            Context.UpdateSubresource(in c, constants);
            Context.PSSetShader(shader);
            Context.PSSetShaderResource(0, tex?.View!);
            Context.IASetVertexBuffer(0, mesh.Vertices, (uint)Marshal.SizeOf<GpuVertex>());
            Context.IASetIndexBuffer(mesh.Indices, Format.R32_UInt, 0);
            Context.DrawIndexed((uint)mesh.IndexCount, 0, 0);
        }
        // the mode an item is drawn with under the current switches
        AlphaMode ModeOf(DrawItem it) => !TextureAlpha ? AlphaMode.Opaque
            : !Textured ? (it.Mode == AlphaMode.Cutout ? AlphaMode.Opaque : it.Mode) : it.Mode;
        Vector4 MatOf(DrawItem it)
        {
            bool tex = Textured && it.Texture != null;
            int flags = baseFlags | (tex ? 1 : 0) | (it.Selected ? 4 : 0) | (VertexOcclusion && it.Mesh.HasColors ? 32 : 0) | (tex && it.TextureOverColor ? 64 : 0);
            int mode = ModeOf(it) switch { AlphaMode.Cutout => t.Samples > 1 ? 3 : 1, AlphaMode.Blend => 2, AlphaMode.Additive => 4, _ => 0 };
            return new(it.Metallic, it.Roughness, mode, flags);
        }
        Vector4 ColorOf(DrawItem it)
        {
            if (Textured) return it.Color;
            var clay = new Vector4(0.62f, 0.64f, 0.67f, 1);
            if (ModeOf(it) == AlphaMode.Blend) clay.W = Math.Min(it.Color.W, 0.35f);
            return clay;
        }
        var live = items.Where(x => x.Mesh.IndexCount > 0).ToList();

        Context.OMSetDepthStencilState(depth);
        foreach (var it in live.Where(x => ModeOf(x) is AlphaMode.Opaque or AlphaMode.Cutout))
        {
            var mat = MatOf(it);
            Context.OMSetBlendState(mat.Z == 3 ? alphaToCoverage : null);
            Draw(it.Mesh, it.Texture, ps, ColorOf(it), mat, it.AlphaCutoff);
        }
        Context.OMSetBlendState(null);

        if (Floor && float.IsFinite(min.Y) && min.Y <= max.Y)
        {
            EnsureFloor(min.Y, (min + max) / 2, max - min);
            Context.OMSetDepthStencilState(depthRead);
            Context.OMSetBlendState(premultiplied);
            var size = (max - min) / 2;
            var centre = (min + max) / 2;
            Draw(floor!, null, psFloor, new Vector4(centre.X, centre.Z, size.X, size.Z), Vector4.Zero, 0);
        }

        // glass and decals (depth read only: one layer does not need sorting), then additive lamps
        Context.OMSetDepthStencilState(depthRead);
        Context.OMSetBlendState(premultiplied);
        foreach (var it in live.Where(x => ModeOf(x) == AlphaMode.Blend))
            Draw(it.Mesh, it.Texture, ps, ColorOf(it), MatOf(it), it.AlphaCutoff);
        if (Textured)
            foreach (var it in live.Where(x => ModeOf(x) == AlphaMode.Additive))
                Draw(it.Mesh, it.Texture, ps, ColorOf(it), MatOf(it), it.AlphaCutoff);
        Context.OMSetBlendState(null);

        if (Wireframe)
        {
            Context.RSSetState(wire);
            Context.OMSetDepthStencilState(depthRead);
            foreach (var it in live) Draw(it.Mesh, null, psWire, Vector4.One, Vector4.Zero, 0);
            Context.RSSetState(solid);
        }
        Context.OMSetDepthStencilState(depth);
        if (t.Msaa != null) Context.ResolveSubresource(t.Color!, 0, t.Msaa, 0, Format.B8G8R8A8_UNorm);
    }

    void EnsureFloor(float y, Vector3 centre, Vector3 size)
    {
        float r = Math.Max(Math.Max(size.X, size.Z), 0.01f) * 6;
        var key = new Vector4(y, centre.X, centre.Z, r);
        if (floor != null && floorKey == key) return;
        floorKey = key;
        floor?.Dispose();
        float fy = y - Math.Max(size.Y, 0.01f) * 0.002f;   // just below the tyres, no z-fight
        var n = Vector3.UnitY;
        var w = Vector4.One;
        floor = CreateMesh(
        [
            new(new(centre.X - r, fy, centre.Z - r), n, Vector2.Zero, w), new(new(centre.X + r, fy, centre.Z - r), n, Vector2.Zero, w),
            new(new(centre.X + r, fy, centre.Z + r), n, Vector2.Zero, w), new(new(centre.X - r, fy, centre.Z + r), n, Vector2.Zero, w),
        ], [0, 1, 2, 0, 2, 3]);
    }

    public void Present(RenderTarget t) => t.SwapChain?.Present(1, PresentFlags.None);

    /// <summary>The rendered image as BGRA rows (width x height x 4), alpha forced to 255.</summary>
    public byte[] ReadPixels(RenderTarget t)
    {
        var desc = new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)t.Width, (uint)t.Height, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read);
        using var staging = Device.CreateTexture2D(desc);
        Context.CopyResource(staging, t.Color!);
        var map = Context.Map(staging, 0, MapMode.Read);
        var bytes = new byte[t.Width * t.Height * 4];
        for (int y = 0; y < t.Height; y++)
            Marshal.Copy(map.DataPointer + (nint)(y * map.RowPitch), bytes, y * t.Width * 4, t.Width * 4);
        Context.Unmap(staging, 0);
        for (int i = 3; i < bytes.Length; i += 4) bytes[i] = 255;   // blending leaves the target alpha below 1
        return bytes;
    }

    /// <summary>The rendered image as a 32-bit bitmap.</summary>
    public Bitmap ReadBitmap(RenderTarget t)
    {
        var px = ReadPixels(t);
        var bmp = new Bitmap(t.Width, t.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, t.Width, t.Height), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        for (int y = 0; y < t.Height; y++) Marshal.Copy(px, y * t.Width * 4, data.Scan0 + y * data.Stride, t.Width * 4);
        bmp.UnlockBits(data);
        return bmp;
    }

    public void Dispose()
    {
        floor?.Dispose();
        premultiplied.Dispose(); alphaToCoverage.Dispose(); sampler.Dispose(); depth.Dispose(); depthRead.Dispose(); noDepth.Dispose();
        wire.Dispose(); solid.Dispose(); constants.Dispose(); layout.Dispose();
        ps.Dispose(); psWire.Dispose(); psFloor.Dispose(); psBack.Dispose(); vs.Dispose(); vsBack.Dispose();
        Context.Dispose(); Device.Dispose();
    }
}
