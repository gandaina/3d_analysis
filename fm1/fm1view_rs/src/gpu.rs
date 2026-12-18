//! The Direct3D 11 renderer: port of common\Rendering\Renderer.cs with the SAME HLSL source and rules
//! (draw order: background, opaque + cut-out, floor, blend (depth read), additive, wireframe; MSAA; WARP fallback).
//! It is a preview look, not the game's shaders.

use crate::camera::{OrbitCamera, M4};
use crate::scene::AlphaMode;
use std::ffi::c_void;
use windows::core::{s, Interface, BOOL, PCSTR};
use windows::Win32::Foundation::HMODULE;
use windows::Win32::Graphics::Direct3D::Fxc::D3DCompile;
use windows::Win32::Graphics::Direct3D::*;
use windows::Win32::Graphics::Direct3D11::*;
use windows::Win32::Graphics::Dxgi::Common::*;

pub type WinResult<T> = windows::core::Result<T>;

/// Vertex sent to the GPU: position, normal, UV (v down), vertex colour (48 bytes).
#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct GpuVertex {
    pub p: [f32; 3],
    pub n: [f32; 3],
    pub uv: [f32; 2],
    pub c: [f32; 4],
}

pub struct GpuMesh {
    vb: ID3D11Buffer,
    ib: ID3D11Buffer,
    pub index_count: u32,
    pub min: [f32; 3],
    pub max: [f32; 3],
    pub has_colors: bool,
}

pub struct GpuTexture {
    pub srv: ID3D11ShaderResourceView,
}

/// One mesh to draw with its material values and whether it is selected in the tree.
pub struct DrawItem {
    pub mesh: usize,
    pub color: [f32; 4],
    pub texture: Option<usize>,
    pub mode: AlphaMode,
    pub alpha_cutoff: f32,
    pub metallic: f32,
    pub roughness: f32,
    pub texture_over_color: bool,
    pub selected: bool,
}

/// Colour (+ MSAA) + depth target. `cap_*` = allocated size; a frame may use a smaller top-left area.
pub struct RenderTarget {
    pub color: ID3D11Texture2D,
    pub srv: ID3D11ShaderResourceView,
    msaa: Option<ID3D11Texture2D>,
    rtv: ID3D11RenderTargetView,
    dsv: ID3D11DepthStencilView,
    pub cap_w: u32,
    pub cap_h: u32,
    pub samples: u32,
}

#[repr(C)]
struct Constants {
    view_proj: M4,
    eye: [f32; 4],
    color: [f32; 4], // base colour (floor: centre x/z, half size x/z)
    mat: [f32; 4],   // x metallic, y roughness, z mode, w flags
    extra: [f32; 4], // x alpha cutoff
}

// modes: 0 opaque, 1 cut-out (clip), 2 blend (premultiplied glass), 3 cut-out by alpha to coverage, 4 additive
// flags: 1 textured, 2 smooth, 4 selected, 8 no reflections, 16 texture alpha ignored, 32 vertex occlusion, 64 texture over colour
const HLSL: &str = r#"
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
"#;

fn compile(entry: PCSTR, target: PCSTR) -> WinResult<Vec<u8>> {
    let mut code = None;
    let mut errors = None;
    let r = unsafe {
        D3DCompile(
            HLSL.as_ptr() as *const c_void,
            HLSL.len(),
            s!("viewer.hlsl"),
            None,
            None,
            entry,
            target,
            0,
            0,
            &mut code,
            Some(&mut errors),
        )
    };
    if let Err(e) = r {
        let msg = errors
            .map(|b| unsafe { String::from_utf8_lossy(std::slice::from_raw_parts(b.GetBufferPointer() as *const u8, b.GetBufferSize())).into_owned() })
            .unwrap_or_default();
        return Err(windows::core::Error::new(e.code(), format!("HLSL: {}", msg)));
    }
    let b = code.unwrap();
    Ok(unsafe { std::slice::from_raw_parts(b.GetBufferPointer() as *const u8, b.GetBufferSize()).to_vec() })
}

pub struct Renderer {
    pub device: ID3D11Device,
    pub context: ID3D11DeviceContext,
    pub software: bool,
    vs: ID3D11VertexShader,
    vs_back: ID3D11VertexShader,
    ps: ID3D11PixelShader,
    ps_wire: ID3D11PixelShader,
    ps_floor: ID3D11PixelShader,
    ps_back: ID3D11PixelShader,
    layout: ID3D11InputLayout,
    constants: ID3D11Buffer,
    solid: ID3D11RasterizerState,
    wire: ID3D11RasterizerState,
    depth: ID3D11DepthStencilState,
    depth_read: ID3D11DepthStencilState,
    no_depth: ID3D11DepthStencilState,
    premultiplied: ID3D11BlendState,
    alpha_to_coverage: ID3D11BlendState,
    sampler: ID3D11SamplerState,
    floor: Option<(GpuMesh, [f32; 4])>,

    /// Wireframe drawn over the shaded model.
    pub wireframe: bool,
    /// Smooth (vertex normals) or flat (face normals) shading.
    pub smooth: bool,
    /// Textures on; off = clay grey, glass half transparent, lamps not drawn.
    pub textured: bool,
    /// MSAA samples asked for: 1 (off), 2, 4 or 8; the GPU's best up to it is used.
    pub antialiasing: u32,
    /// Studio environment reflections.
    pub reflections: bool,
    /// Texture alpha: cut-outs, glass, decals, additive lamps. Off = everything opaque with the texture's colour.
    pub texture_alpha: bool,
    /// Darken by the vertex colours where meshes have them (baked occlusion).
    pub vertex_occlusion: bool,
    /// Floor with a contact shadow under the car.
    pub show_floor: bool,
}

fn bool(b: bool) -> BOOL {
    b.into()
}

impl Renderer {
    pub fn new() -> WinResult<Renderer> {
        let levels = [D3D_FEATURE_LEVEL_11_0, D3D_FEATURE_LEVEL_10_1, D3D_FEATURE_LEVEL_10_0];
        let create = |driver| {
            let (mut dev, mut ctx) = (None, None);
            unsafe {
                D3D11CreateDevice(
                    None,
                    driver,
                    HMODULE::default(),
                    D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                    Some(&levels),
                    D3D11_SDK_VERSION,
                    Some(&mut dev),
                    None,
                    Some(&mut ctx),
                )
            }
            .map(|_| (dev.unwrap(), ctx.unwrap()))
        };
        let (device, context, software) = match create(D3D_DRIVER_TYPE_HARDWARE) {
            Ok((d, c)) => (d, c, false),
            Err(_) => {
                let (d, c) = create(D3D_DRIVER_TYPE_WARP)?;
                (d, c, true)
            }
        };
        unsafe {
            let vs_code = compile(s!("VS"), s!("vs_4_0"))?;
            let mut vs = None;
            device.CreateVertexShader(&vs_code, None, Some(&mut vs))?;
            let mut vs_back = None;
            device.CreateVertexShader(&compile(s!("VSBack"), s!("vs_4_0"))?, None, Some(&mut vs_back))?;
            let pixel = |e: PCSTR| -> WinResult<ID3D11PixelShader> {
                let mut p = None;
                device.CreatePixelShader(&compile(e, s!("ps_4_0"))?, None, Some(&mut p))?;
                Ok(p.unwrap())
            };
            let (ps, ps_wire, ps_floor, ps_back) = (pixel(s!("PS"))?, pixel(s!("PSWire"))?, pixel(s!("PSFloor"))?, pixel(s!("PSBack"))?);
            let el = |name: PCSTR, fmt, off| D3D11_INPUT_ELEMENT_DESC {
                SemanticName: name,
                SemanticIndex: 0,
                Format: fmt,
                InputSlot: 0,
                AlignedByteOffset: off,
                InputSlotClass: D3D11_INPUT_PER_VERTEX_DATA,
                InstanceDataStepRate: 0,
            };
            let elements = [
                el(s!("POSITION"), DXGI_FORMAT_R32G32B32_FLOAT, 0),
                el(s!("NORMAL"), DXGI_FORMAT_R32G32B32_FLOAT, 12),
                el(s!("TEXCOORD"), DXGI_FORMAT_R32G32_FLOAT, 24),
                el(s!("COLOR"), DXGI_FORMAT_R32G32B32A32_FLOAT, 32),
            ];
            let mut layout = None;
            device.CreateInputLayout(&elements, &vs_code, Some(&mut layout))?;
            let mut constants = None;
            let cdesc = D3D11_BUFFER_DESC {
                ByteWidth: std::mem::size_of::<Constants>() as u32,
                Usage: D3D11_USAGE_DEFAULT,
                BindFlags: D3D11_BIND_CONSTANT_BUFFER.0 as u32,
                ..Default::default()
            };
            device.CreateBuffer(&cdesc, None, Some(&mut constants))?;
            let raster = |fill, bias: i32, slope: f32, aa: bool| -> WinResult<ID3D11RasterizerState> {
                let d = D3D11_RASTERIZER_DESC {
                    FillMode: fill,
                    CullMode: D3D11_CULL_NONE,
                    FrontCounterClockwise: bool(false),
                    DepthBias: bias,
                    DepthBiasClamp: 0.0,
                    SlopeScaledDepthBias: slope,
                    DepthClipEnable: bool(true),
                    ScissorEnable: bool(false),
                    MultisampleEnable: bool(!aa),
                    AntialiasedLineEnable: bool(aa),
                };
                let mut r = None;
                device.CreateRasterizerState(&d, Some(&mut r))?;
                Ok(r.unwrap())
            };
            let solid = raster(D3D11_FILL_SOLID, 0, 0.0, false)?;
            let wire = raster(D3D11_FILL_WIREFRAME, -40, -1.5, true)?;
            let ds = |enable: bool, write: bool| -> WinResult<ID3D11DepthStencilState> {
                let op = D3D11_DEPTH_STENCILOP_DESC {
                    StencilFailOp: D3D11_STENCIL_OP_KEEP,
                    StencilDepthFailOp: D3D11_STENCIL_OP_KEEP,
                    StencilPassOp: D3D11_STENCIL_OP_KEEP,
                    StencilFunc: D3D11_COMPARISON_ALWAYS,
                };
                let d = D3D11_DEPTH_STENCIL_DESC {
                    DepthEnable: bool(enable),
                    DepthWriteMask: if write { D3D11_DEPTH_WRITE_MASK_ALL } else { D3D11_DEPTH_WRITE_MASK_ZERO },
                    DepthFunc: D3D11_COMPARISON_LESS_EQUAL,
                    StencilEnable: bool(false),
                    StencilReadMask: 0xFF,
                    StencilWriteMask: 0xFF,
                    FrontFace: op,
                    BackFace: op,
                };
                let mut s = None;
                device.CreateDepthStencilState(&d, Some(&mut s))?;
                Ok(s.unwrap())
            };
            let (depth, depth_read, no_depth) = (ds(true, true)?, ds(true, false)?, ds(false, false)?);
            let blend = |enable: bool, a2c: bool| -> WinResult<ID3D11BlendState> {
                let mut d = D3D11_BLEND_DESC { AlphaToCoverageEnable: bool(a2c), IndependentBlendEnable: bool(false), ..Default::default() };
                d.RenderTarget[0] = D3D11_RENDER_TARGET_BLEND_DESC {
                    BlendEnable: bool(enable),
                    SrcBlend: D3D11_BLEND_ONE,
                    DestBlend: if enable { D3D11_BLEND_INV_SRC_ALPHA } else { D3D11_BLEND_ZERO },
                    BlendOp: D3D11_BLEND_OP_ADD,
                    SrcBlendAlpha: D3D11_BLEND_ONE,
                    DestBlendAlpha: if enable { D3D11_BLEND_INV_SRC_ALPHA } else { D3D11_BLEND_ZERO },
                    BlendOpAlpha: D3D11_BLEND_OP_ADD,
                    RenderTargetWriteMask: D3D11_COLOR_WRITE_ENABLE_ALL.0 as u8,
                };
                let mut b = None;
                device.CreateBlendState(&d, Some(&mut b))?;
                Ok(b.unwrap())
            };
            let (premultiplied, alpha_to_coverage) = (blend(true, false)?, blend(false, true)?);
            let sd = D3D11_SAMPLER_DESC {
                Filter: D3D11_FILTER_ANISOTROPIC,
                AddressU: D3D11_TEXTURE_ADDRESS_WRAP,
                AddressV: D3D11_TEXTURE_ADDRESS_WRAP,
                AddressW: D3D11_TEXTURE_ADDRESS_WRAP,
                MipLODBias: 0.0,
                MaxAnisotropy: 16,
                ComparisonFunc: D3D11_COMPARISON_NEVER,
                BorderColor: [0.0; 4],
                MinLOD: 0.0,
                MaxLOD: f32::MAX,
            };
            let mut sampler = None;
            device.CreateSamplerState(&sd, Some(&mut sampler))?;
            Ok(Renderer {
                device,
                context,
                software,
                vs: vs.unwrap(),
                vs_back: vs_back.unwrap(),
                ps,
                ps_wire,
                ps_floor,
                ps_back,
                layout: layout.unwrap(),
                constants: constants.unwrap(),
                solid,
                wire,
                depth,
                depth_read,
                no_depth,
                premultiplied,
                alpha_to_coverage,
                sampler: sampler.unwrap(),
                floor: None,
                wireframe: false,
                smooth: true,
                textured: true,
                antialiasing: 4,
                reflections: true,
                texture_alpha: true,
                vertex_occlusion: true,
                show_floor: true,
            })
        }
    }

    /// The MSAA count the GPU gives for the current antialiasing setting.
    pub fn supported_samples(&self) -> u32 {
        let mut n = self.antialiasing.clamp(1, 8);
        while n > 1 {
            let ok = |f| unsafe { self.device.CheckMultisampleQualityLevels(f, n) }.map_or(false, |q| q > 0);
            if ok(DXGI_FORMAT_B8G8R8A8_UNORM) && ok(DXGI_FORMAT_D32_FLOAT) {
                return n;
            }
            n /= 2;
        }
        1
    }

    fn texture2d(&self, w: u32, h: u32, fmt: DXGI_FORMAT, bind: u32, samples: u32) -> WinResult<ID3D11Texture2D> {
        let d = D3D11_TEXTURE2D_DESC {
            Width: w,
            Height: h,
            MipLevels: 1,
            ArraySize: 1,
            Format: fmt,
            SampleDesc: DXGI_SAMPLE_DESC { Count: samples, Quality: 0 },
            Usage: D3D11_USAGE_DEFAULT,
            BindFlags: bind,
            CPUAccessFlags: 0,
            MiscFlags: 0,
        };
        let mut t = None;
        unsafe { self.device.CreateTexture2D(&d, None, Some(&mut t))? };
        Ok(t.unwrap())
    }

    /// An off-screen target (window view or --shot), MSAA to the current setting.
    pub fn create_target(&self, w: u32, h: u32) -> WinResult<RenderTarget> {
        let (w, h) = (w.max(1), h.max(1));
        let samples = self.supported_samples();
        let rt = D3D11_BIND_RENDER_TARGET.0 as u32;
        let color = self.texture2d(w, h, DXGI_FORMAT_B8G8R8A8_UNORM, rt | D3D11_BIND_SHADER_RESOURCE.0 as u32, 1)?;
        let msaa = if samples > 1 { Some(self.texture2d(w, h, DXGI_FORMAT_B8G8R8A8_UNORM, rt, samples)?) } else { None };
        let depth = self.texture2d(w, h, DXGI_FORMAT_D32_FLOAT, D3D11_BIND_DEPTH_STENCIL.0 as u32, samples)?;
        unsafe {
            let (mut rtv, mut dsv, mut srv) = (None, None, None);
            let target: ID3D11Resource = msaa.as_ref().unwrap_or(&color).cast()?;
            self.device.CreateRenderTargetView(&target, None, Some(&mut rtv))?;
            self.device.CreateDepthStencilView(&depth, None, Some(&mut dsv))?;
            self.device.CreateShaderResourceView(&color, None, Some(&mut srv))?;
            Ok(RenderTarget { color, srv: srv.unwrap(), msaa, rtv: rtv.unwrap(), dsv: dsv.unwrap(), cap_w: w, cap_h: h, samples })
        }
    }

    pub fn create_mesh(&self, vertices: &[GpuVertex], indices: &[u32], has_colors: bool) -> WinResult<GpuMesh> {
        // D3D11 refuses zero-byte buffers: an empty mesh gets a one-element placeholder and is never drawn.
        let empty = vertices.is_empty() || indices.is_empty();
        let one_v = [GpuVertex::default()];
        let (v, i): (&[GpuVertex], &[u32]) = if empty { (&one_v, &[0]) } else { (vertices, indices) };
        let buffer = |data: *const c_void, bytes: usize, bind: D3D11_BIND_FLAG| -> WinResult<ID3D11Buffer> {
            let d = D3D11_BUFFER_DESC { ByteWidth: bytes as u32, Usage: D3D11_USAGE_DEFAULT, BindFlags: bind.0 as u32, ..Default::default() };
            let init = D3D11_SUBRESOURCE_DATA { pSysMem: data, SysMemPitch: 0, SysMemSlicePitch: 0 };
            let mut b = None;
            unsafe { self.device.CreateBuffer(&d, Some(&init), Some(&mut b))? };
            Ok(b.unwrap())
        };
        let vb = buffer(v.as_ptr() as _, std::mem::size_of_val(v), D3D11_BIND_VERTEX_BUFFER)?;
        let ib = buffer(i.as_ptr() as _, std::mem::size_of_val(i), D3D11_BIND_INDEX_BUFFER)?;
        let (mut min, mut max) = ([0.0f32; 3], [0.0f32; 3]);
        if !vertices.is_empty() {
            min = [f32::MAX; 3];
            max = [f32::MIN; 3];
            for x in vertices {
                for k in 0..3 {
                    min[k] = min[k].min(x.p[k]);
                    max[k] = max[k].max(x.p[k]);
                }
            }
        }
        Ok(GpuMesh { vb, ib, index_count: if empty { 0 } else { indices.len() as u32 }, min, max, has_colors })
    }

    /// RGBA8 pixels (top row first) as a texture with GPU-made mips.
    pub fn create_texture(&self, rgba: &[u8], w: u32, h: u32) -> WinResult<GpuTexture> {
        let d = D3D11_TEXTURE2D_DESC {
            Width: w,
            Height: h,
            MipLevels: 0,
            ArraySize: 1,
            Format: DXGI_FORMAT_R8G8B8A8_UNORM,
            SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
            Usage: D3D11_USAGE_DEFAULT,
            BindFlags: (D3D11_BIND_SHADER_RESOURCE.0 | D3D11_BIND_RENDER_TARGET.0) as u32,
            CPUAccessFlags: 0,
            MiscFlags: D3D11_RESOURCE_MISC_GENERATE_MIPS.0 as u32,
        };
        unsafe {
            let mut t = None;
            self.device.CreateTexture2D(&d, None, Some(&mut t))?;
            let t = t.unwrap();
            self.context.UpdateSubresource(&t, 0, None, rgba.as_ptr() as _, w * 4, 0);
            let mut srv = None;
            self.device.CreateShaderResourceView(&t, None, Some(&mut srv))?;
            let srv = srv.unwrap();
            self.context.GenerateMips(&srv);
            Ok(GpuTexture { srv })
        }
    }

    fn ensure_floor(&mut self, y: f32, centre: [f32; 3], size: [f32; 3]) -> WinResult<()> {
        let r = size[0].max(size[2]).max(0.01) * 6.0;
        let key = [y, centre[0], centre[2], r];
        if self.floor.as_ref().is_some_and(|f| f.1 == key) {
            return Ok(());
        }
        let fy = y - size[1].max(0.01) * 0.002; // just below the tyres, no z-fight
        let v = |x: f32, z: f32| GpuVertex { p: [x, fy, z], n: [0.0, 1.0, 0.0], uv: [0.0; 2], c: [1.0; 4] };
        let (cx, cz) = (centre[0], centre[2]);
        let verts = [v(cx - r, cz - r), v(cx + r, cz - r), v(cx + r, cz + r), v(cx - r, cz + r)];
        self.floor = Some((self.create_mesh(&verts, &[0, 1, 2, 0, 2, 3], false)?, key));
        Ok(())
    }

    /// Draws the items into the top-left w x h of the target. min/max = the box of what is shown (floor).
    #[allow(clippy::too_many_arguments)]
    pub fn render(
        &mut self,
        t: &RenderTarget,
        w: u32,
        h: u32,
        camera: &OrbitCamera,
        meshes: &[GpuMesh],
        textures: &[GpuTexture],
        items: &[DrawItem],
        min: [f32; 3],
        max: [f32; 3],
    ) -> WinResult<()> {
        let (w, h) = (w.clamp(1, t.cap_w), h.clamp(1, t.cap_h));
        // the floor mesh is made before the draw closures borrow self
        let floor_box = if self.show_floor && min[1].is_finite() && min[1] <= max[1] {
            let centre = [(min[0] + max[0]) / 2.0, (min[1] + max[1]) / 2.0, (min[2] + max[2]) / 2.0];
            let size = [max[0] - min[0], max[1] - min[1], max[2] - min[2]];
            self.ensure_floor(min[1], centre, size)?;
            Some((centre, size))
        } else {
            None
        };
        let view_proj = camera.view_proj(w as f32 / h as f32);
        let e = camera.eye();
        let eye = [e[0], e[1], e[2], 1.0];
        let base_flags = (if self.smooth { 2 } else { 0 }) | (if self.reflections { 0 } else { 8 }) | (if self.texture_alpha { 0 } else { 16 });
        let ctx = self.context.clone();
        unsafe {
            ctx.OMSetRenderTargets(Some(&[Some(t.rtv.clone())]), &t.dsv);
            ctx.ClearRenderTargetView(&t.rtv, &[0.0, 0.0, 0.0, 1.0]);
            ctx.ClearDepthStencilView(&t.dsv, D3D11_CLEAR_DEPTH.0 as u32, 1.0, 0);
            ctx.RSSetViewports(Some(&[D3D11_VIEWPORT { TopLeftX: 0.0, TopLeftY: 0.0, Width: w as f32, Height: h as f32, MinDepth: 0.0, MaxDepth: 1.0 }]));
            ctx.RSSetState(&self.solid);
            ctx.PSSetSamplers(0, Some(&[Some(self.sampler.clone())]));
            ctx.VSSetConstantBuffers(0, Some(&[Some(self.constants.clone())]));
            ctx.PSSetConstantBuffers(0, Some(&[Some(self.constants.clone())]));

            // background gradient
            ctx.OMSetDepthStencilState(&self.no_depth, 0);
            ctx.OMSetBlendState(None, None, 0xFFFF_FFFF);
            ctx.IASetInputLayout(None);
            ctx.IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
            ctx.VSSetShader(&self.vs_back, None);
            ctx.PSSetShader(&self.ps_back, None);
            ctx.Draw(3, 0);

            ctx.IASetInputLayout(&self.layout);
            ctx.VSSetShader(&self.vs, None);
        }
        let draw = |mesh: &GpuMesh, tex: Option<&GpuTexture>, shader: &ID3D11PixelShader, color: [f32; 4], mat: [f32; 4], cutoff: f32| unsafe {
            let c = Constants { view_proj, eye, color, mat, extra: [cutoff, 0.0, 0.0, 0.0] };
            ctx.UpdateSubresource(&self.constants, 0, None, &c as *const Constants as _, 0, 0);
            ctx.PSSetShader(shader, None);
            ctx.PSSetShaderResources(0, Some(&[tex.map(|t| t.srv.clone())]));
            let stride = std::mem::size_of::<GpuVertex>() as u32;
            ctx.IASetVertexBuffers(0, 1, Some(&Some(mesh.vb.clone())), Some(&stride), Some(&0));
            ctx.IASetIndexBuffer(&mesh.ib, DXGI_FORMAT_R32_UINT, 0);
            ctx.DrawIndexed(mesh.index_count, 0, 0);
        };
        // the mode an item is drawn with under the current switches
        let mode_of = |it: &DrawItem| {
            if !self.texture_alpha {
                AlphaMode::Opaque
            } else if !self.textured && it.mode == AlphaMode::Cutout {
                AlphaMode::Opaque
            } else {
                it.mode
            }
        };
        let mat_of = |it: &DrawItem| {
            let tex = self.textured && it.texture.is_some();
            let flags = base_flags
                | (if tex { 1 } else { 0 })
                | (if it.selected { 4 } else { 0 })
                | (if self.vertex_occlusion && meshes[it.mesh].has_colors { 32 } else { 0 })
                | (if tex && it.texture_over_color { 64 } else { 0 });
            let mode = match mode_of(it) {
                AlphaMode::Cutout => {
                    if t.samples > 1 {
                        3
                    } else {
                        1
                    }
                }
                AlphaMode::Blend => 2,
                AlphaMode::Additive => 4,
                AlphaMode::Opaque => 0,
            };
            [it.metallic, it.roughness, mode as f32, flags as f32]
        };
        let color_of = |it: &DrawItem| {
            if self.textured {
                return it.color;
            }
            let mut clay = [0.62, 0.64, 0.67, 1.0];
            if mode_of(it) == AlphaMode::Blend {
                clay[3] = it.color[3].min(0.35);
            }
            clay
        };
        let tex_of = |it: &DrawItem| it.texture.map(|i| &textures[i]);
        let live: Vec<&DrawItem> = items.iter().filter(|x| meshes[x.mesh].index_count > 0).collect();

        unsafe { ctx.OMSetDepthStencilState(&self.depth, 0) };
        for it in live.iter().filter(|x| matches!(mode_of(x), AlphaMode::Opaque | AlphaMode::Cutout)) {
            let mat = mat_of(it);
            unsafe { ctx.OMSetBlendState(if mat[2] == 3.0 { Some(&self.alpha_to_coverage) } else { None }, None, 0xFFFF_FFFF) };
            draw(&meshes[it.mesh], tex_of(it), &self.ps, color_of(it), mat, it.alpha_cutoff);
        }
        unsafe { ctx.OMSetBlendState(None, None, 0xFFFF_FFFF) };

        if let Some((centre, size)) = floor_box {
            unsafe {
                ctx.OMSetDepthStencilState(&self.depth_read, 0);
                ctx.OMSetBlendState(&self.premultiplied, None, 0xFFFF_FFFF);
            }
            let floor = &self.floor.as_ref().unwrap().0;
            draw(floor, None, &self.ps_floor, [centre[0], centre[2], size[0] / 2.0, size[2] / 2.0], [0.0; 4], 0.0);
        }

        // glass and decals (depth read only: one layer does not need sorting), then additive lamps
        unsafe {
            ctx.OMSetDepthStencilState(&self.depth_read, 0);
            ctx.OMSetBlendState(&self.premultiplied, None, 0xFFFF_FFFF);
        }
        for it in live.iter().filter(|x| mode_of(x) == AlphaMode::Blend) {
            draw(&meshes[it.mesh], tex_of(it), &self.ps, color_of(it), mat_of(it), it.alpha_cutoff);
        }
        if self.textured {
            for it in live.iter().filter(|x| mode_of(x) == AlphaMode::Additive) {
                draw(&meshes[it.mesh], tex_of(it), &self.ps, color_of(it), mat_of(it), it.alpha_cutoff);
            }
        }
        unsafe { ctx.OMSetBlendState(None, None, 0xFFFF_FFFF) };

        if self.wireframe {
            unsafe {
                ctx.RSSetState(&self.wire);
                ctx.OMSetDepthStencilState(&self.depth_read, 0);
            }
            for it in &live {
                draw(&meshes[it.mesh], None, &self.ps_wire, [1.0; 4], [0.0; 4], 0.0);
            }
            unsafe { ctx.RSSetState(&self.solid) };
        }
        unsafe {
            ctx.OMSetDepthStencilState(&self.depth, 0);
            ctx.PSSetShaderResources(0, Some(&[None]));
            if let Some(m) = &t.msaa {
                ctx.ResolveSubresource(&t.color, 0, m, 0, DXGI_FORMAT_B8G8R8A8_UNORM);
            }
        }
        Ok(())
    }

    /// The rendered top-left w x h as RGBA rows, alpha forced to 255 (for PNG).
    pub fn read_rgba(&self, t: &RenderTarget, w: u32, h: u32) -> WinResult<Vec<u8>> {
        let d = D3D11_TEXTURE2D_DESC {
            Width: t.cap_w,
            Height: t.cap_h,
            MipLevels: 1,
            ArraySize: 1,
            Format: DXGI_FORMAT_B8G8R8A8_UNORM,
            SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
            Usage: D3D11_USAGE_STAGING,
            BindFlags: 0,
            CPUAccessFlags: D3D11_CPU_ACCESS_READ.0 as u32,
            MiscFlags: 0,
        };
        unsafe {
            let mut s = None;
            self.device.CreateTexture2D(&d, None, Some(&mut s))?;
            let s = s.unwrap();
            self.context.CopyResource(&s, &t.color);
            let mut map = D3D11_MAPPED_SUBRESOURCE::default();
            self.context.Map(&s, 0, D3D11_MAP_READ, 0, Some(&mut map))?;
            let mut out = Vec::with_capacity((w * h * 4) as usize);
            for y in 0..h as usize {
                let row = std::slice::from_raw_parts((map.pData as *const u8).add(y * map.RowPitch as usize), w as usize * 4);
                for px in row.chunks(4) {
                    out.extend_from_slice(&[px[2], px[1], px[0], 255]); // BGRA -> RGBA
                }
            }
            self.context.Unmap(&s, 0);
            Ok(out)
        }
    }
}
