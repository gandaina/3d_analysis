# Ferrari 288 GTO — texture extraction pass

Source: `Ferrari_288GTO.pak_hrd`

This package gathers all currently decoded Ferrari PNG candidates and the raw decoded payload/header for every block whose metadata type field is 4, 7, or 10.

- Decoded PNG previews: 30
- Candidate metadata blocks (type 4/7/10): 37
- Some candidates have implausible dimensions in the current header interpretation. Those are preserved as raw blocks for further analysis, not silently discarded.
- Type-to-format mappings (type 4 -> DXT1 and type 7 -> DXT5) are working hypotheses for the displayed candidates, not yet a full specification.
- Type 10 remains unresolved.
- The decoded payloads may include mip levels, padding, tiled surface storage, or other subresources; this pass preserves the full payload.

Files:
- `Ferrari_288GTO_all_decoded_candidates.jpg`: visual contact sheet.
- `texture_candidate_inventory.csv`: offsets, metadata fields and matching PNG names.
- `raw_candidates/`: full decompressed bytes and 51-byte headers for all type 4/7/10 blocks.
