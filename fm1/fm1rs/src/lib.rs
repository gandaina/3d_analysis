//! fm1rs library: FM1 (original Xbox) archives, textures and car models, used by the fm1rs CLI
//! (src/main.rs) and by the viewer (..\fm1view_rs).

pub mod cab;
pub mod census;
pub mod hashhunt;
pub mod le;
pub mod model;
pub mod obj;
pub mod xbeptr;
pub mod xpr;

use cab::CabError;
use std::path::{Path, PathBuf};

/// The .cab and .ca2 files of a folder, sorted by name (case-insensitive).
pub fn archives(folder: &Path) -> Result<Vec<PathBuf>, CabError> {
    let mut files: Vec<PathBuf> = std::fs::read_dir(folder)
        .map_err(|e| CabError(e.to_string()))?
        .filter_map(|e| e.ok().map(|e| e.path()))
        .filter(|p| {
            let x = p.extension().map(|x| x.to_string_lossy().to_lowercase());
            matches!(x.as_deref(), Some("cab") | Some("ca2"))
        })
        .collect();
    files.sort_by_key(|p| p.to_string_lossy().to_lowercase());
    Ok(files)
}
