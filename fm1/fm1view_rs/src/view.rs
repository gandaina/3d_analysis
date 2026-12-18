//! Scene -> GPU (port of common\Rendering\SceneGpu.cs): one GpuMesh per scene mesh, one GpuTexture per
//! distinct texture, and the draw list for the ticked parts/meshes.

use crate::gpu::{DrawItem, GpuMesh, GpuTexture, GpuVertex, Renderer, WinResult};
use crate::scene::Scene;
use std::collections::HashMap;
use std::rc::Rc;

pub struct SceneGpu {
    pub meshes: Vec<GpuMesh>,
    pub textures: Vec<GpuTexture>,
    /// per mesh: (part index, mesh index in the part, texture index)
    slots: Vec<(usize, usize, Option<usize>)>,
}

impl SceneGpu {
    pub fn new(r: &Renderer, scene: &Scene) -> WinResult<SceneGpu> {
        let mut g = SceneGpu { meshes: Vec::new(), textures: Vec::new(), slots: Vec::new() };
        let mut tex_index: HashMap<*const crate::scene::SceneTexture, usize> = HashMap::new();
        for (pi, part) in scene.parts.iter().enumerate() {
            for (mi, m) in part.meshes.iter().enumerate() {
                let verts: Vec<GpuVertex> = (0..m.positions.len())
                    .map(|i| GpuVertex { p: m.positions[i], n: m.normals[i], uv: m.uvs[i], c: [1.0; 4] })
                    .collect();
                g.meshes.push(r.create_mesh(&verts, &m.indices, false)?);
                let tex = match &m.material.texture {
                    Some(t) => {
                        let key = Rc::as_ptr(t);
                        Some(match tex_index.get(&key) {
                            Some(&i) => i,
                            None => {
                                g.textures.push(r.create_texture(&t.rgba, t.width as u32, t.height as u32)?);
                                tex_index.insert(key, g.textures.len() - 1);
                                g.textures.len() - 1
                            }
                        })
                    }
                    None => None,
                };
                g.slots.push((pi, mi, tex));
            }
        }
        Ok(g)
    }

    /// Draw items of the visible meshes, and the box around them (floor and framing).
    /// `visible(part, mesh)`; `selected(part, mesh)` highlights.
    pub fn items(
        &self,
        scene: &Scene,
        visible: &dyn Fn(usize, usize) -> bool,
        selected: &dyn Fn(usize, usize) -> bool,
    ) -> (Vec<DrawItem>, [f32; 3], [f32; 3]) {
        let (mut min, mut max) = ([f32::INFINITY; 3], [f32::NEG_INFINITY; 3]);
        let mut items = Vec::new();
        for (k, &(pi, mi, tex)) in self.slots.iter().enumerate() {
            if !visible(pi, mi) {
                continue;
            }
            let mat = &scene.parts[pi].meshes[mi].material;
            let gm = &self.meshes[k];
            if gm.index_count > 0 {
                for a in 0..3 {
                    min[a] = min[a].min(gm.min[a]);
                    max[a] = max[a].max(gm.max[a]);
                }
            }
            items.push(DrawItem {
                mesh: k,
                color: mat.base_color,
                texture: tex,
                mode: mat.alpha,
                alpha_cutoff: mat.alpha_cutoff,
                metallic: mat.metallic,
                roughness: mat.roughness,
                texture_over_color: false,
                selected: selected(pi, mi),
            });
        }
        (items, min, max)
    }
}
