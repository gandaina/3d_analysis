//! Neutral scene model (port of common\Scene.cs, the parts the FM1 viewer uses).

use std::rc::Rc;

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum AlphaMode {
    Opaque,
    #[allow(dead_code)] // FM1 has no cut-outs; kept for the renderer's rules
    Cutout,
    Blend,
    #[allow(dead_code)]
    Additive,
}

/// RGBA8 pixels, top row first.
pub struct SceneTexture {
    pub name: String,
    pub width: usize,
    pub height: usize,
    pub rgba: Vec<u8>,
}

pub struct SceneMaterial {
    #[allow(dead_code)] // usemtl / glTF material names (phase 2)
    pub name: String,
    pub base_color: [f32; 4],
    pub texture: Option<Rc<SceneTexture>>,
    pub alpha: AlphaMode,
    pub alpha_cutoff: f32,
    pub metallic: f32,
    pub roughness: f32,
    #[allow(dead_code)] // shown in the Textures tab / exports (phase 2)
    pub note: String,
}

pub struct SceneMesh {
    pub name: String,
    pub positions: Vec<[f32; 3]>,
    pub normals: Vec<[f32; 3]>,
    pub uvs: Vec<[f32; 2]>,
    pub indices: Vec<u32>,
    pub material: Rc<SceneMaterial>,
}

impl SceneMesh {
    pub fn triangles(&self) -> usize {
        self.indices.len() / 3
    }
}

pub struct ScenePart {
    pub name: String,
    /// Unique in the scene; the tree ticks are kept by this key across LOD changes.
    pub key: String,
    pub meshes: Vec<SceneMesh>,
}

pub struct Scene {
    #[allow(dead_code)]
    pub lod: i32,
    pub parts: Vec<ScenePart>,
}
