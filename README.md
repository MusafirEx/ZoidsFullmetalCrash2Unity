# ZoidsFullmetalCrash2Unity

An independent Unity Editor UPM project for researching binary formats in locally supplied files. No proprietary game assets are included or downloaded.

**Version 0.1.0-preview.5 — experimental generic GameCube RenderWare static mesh and paletted texture importer.**

## Install

Unity 2022.3 LTS or later (target; preview.5 compilation still needs verification).

Window → Package Manager → + → Add package from git URL:

```
https://github.com/MusafirEx/ZoidsFullmetalCrash2Unity.git#main
```

## Inspect local files

1. Select an individual file or a folder in the Unity Project window.
2. Open Tools → Zoids Full Metal Crash → Format Inspector (or right-click the selection → Zoids Full Metal Crash → Inspect selected files or folder).
3. Click Inspect current selection. The default filter includes `.fpk`, `.tmo`, and `.ssm` (case-insensitive). Turn on Include other file extensions if needed.
4. Copy/save the full report, or read the first 40 file reports in the Unity Console using the MCP bridge.

The scanner is read-only and does not modify or import the source files. It reports file size, bounded hex header, 32-bit words in both byte orders and signature hints in up to 1 MiB per file, with a limit of 250 files per selection. Hits are not proof of a format; a missing hit does not rule out a format. The folder scanner does not decode compressed data, but it now reads FPK manifests (up to 100 entries per archive in the report).

## FPK archive inspector

Select one .fpk file, then Tools → Zoids Full Metal Crash → FPK Archive Inspector.
It lists filenames, offsets, packed and unpacked sizes, and compression flags.
Copy complete manifest obtains all entries; the on-screen preview is limited to 100.
Select an entry index and click Validate entry and inspect RenderWare to attempt decoding, report the output byte count, and inspect supported DFF, ANM or TXD chunk metadata. Use Copy validation / RenderWare report to copy the latest validation result, not the archive manifest. No files are created. The limit is
64 MiB per payload; malformed ranges and back-references are rejected.

The reader validates big-endian 16-byte main headers, 48-byte entry records (observed)
and a candidate 32-byte record layout; ambiguous or unsupported layouts are rejected.
The first header word is retained as an unknown/checksum candidate, not verified.
PRS is based on public descriptions of Eighting archives. Preview.2 successfully decoded three real user-supplied FPK payloads with exact output sizes and matching RenderWare root headers. Other inputs remain unverified.

## RenderWare diagnostics

The walker reads little-endian chunk headers, verifies root and parent bounds, counts known chunks and leaves unknown/plugin payloads opaque. Geometry flags/counts and selected structural words are diagnostic only, not decoded meshes. Reports are bounded; the tree preview may truncate while aggregate counts cover validated chunks. This diagnostic walker does not decode native platform asset data; the separate experimental import window does. Preview.4 adds read-only checks for GameCube geometry section descriptors and display-list bounds, skin counts, texture native header and tiled mip byte budget, and ANM/HAnim header metadata. Parsed metadata is not proof of full mesh/pixel/keyframe decoding. An unsupported native layout produces a bounded diagnostic instead of aborting the chunk walk. See Unity Console `[ZFC RW]` messages after validation.

## Experimental GameCube RenderWare importer

For original or otherwise authorized local assets. Open Tools → Zoids Full Metal Crash → RenderWare GameCube Import (Preview).

- Choose standalone DFF and/or TXD via Browse, or select a local FPK in the Project window and press **Use selected FPK archive**. Choose one DFF and one TXD entry (either may be omitted). Archive data is decoded in memory and no intermediate files are written.
- Confirm that you have permission to import/use the assets. Choose Mirror X to change handedness (enabled by default; turn it off if the input uses the desired orientation).
- Click **Import to new Assets folder**. A unique `Assets/RW_<name>` folder holds static Mesh, Material, Texture2D and prefab assets as applicable. Nothing overwrites existing project assets; parse failures occur before output creation, and failed imports remove the newly created output folder.
- The importer parses native float position, normal, UV/UV2 and color attributes with separate 8- or 16-bit indices, GX triangle lists/strips/fans and BinMesh material slots. It tries optional one-byte corner selectors and rejects ambiguous layouts or mismatched triangle counts. Frame hierarchy and representable local TRS are preserved. Unsupported platforms, attribute layouts and malformed bounds fail explicitly.
- Texture support: GameCube C4/C8 with RGB565 or RGB5A3 palettes, tiled edge cropping, base mip decoded to RGBA32. Material texture names match case-insensitively. Alpha is preserved in texture pixels, but materials use opaque Lit shading; original blending, filtering, mipmaps and material effects are not reproduced.
- **Static geometry only.** Native skin weights, skeletal binding, HAnim and ANM playback are not implemented. Skinned geometry may have an incorrect static pose; a warning is logged. The importer deliberately does not guess missing or unsupported data. No proprietary assets are supplied. No game-specific mesh or texture has been recreated or validated by this release.
- Synthetic unit triangle and colored swatch tests cover corner index widths, optional selectors, handedness, texture palette alpha, C4 edge cropping and invalid chunk rejection. Unity compilation and Edit Mode execution remain pending.

## Observations from Unity Project inventory

- A folder under `fpack/yoko/image/vszoids` contains 30 comparatively small FPK files; these could be versus-screen image packages.
- `chr` contains 108 FPK, 49 TMO and 22 SSM files. Repeated numbered FPK names plus `arms00.fpk` suggest distinct variants/components. TMO may contain motion data. SSM is unidentified.
- A user-supplied probe report covered 250 of 363 FPKs in the image directory. All 250 headers matched a 16-byte big-endian main header and 48-byte first entry, with declared archive size equal to file size; all reported first entries were compressed TXD files.
- Only the first entry of each archive was present in that diagnostic report. Full tables and payloads from that image-folder report remain untested; later character archive manifests identified DFF/ANM/TXD. The BFU arms archive listed 67 DFF and 67 matching ANM entries.

## Development roadmap

- Run the manifest reader on character directories to identify the actual internal formats.
- Validate parsers using synthetic fixtures and authorized inputs.
- Expand the general importer after validating layout variants using synthetic or otherwise authorized files. Skeleton weights and animation remain future work.
- Keep importers Editor-only and do not bundle proprietary assets.

## Format references

- https://github.com/Parik27/DragonFF/blob/master/gtaLib/native_gc.py (public description/implementation of GameCube native layout; no assets or source copied into this package)
- https://formats.kaitai.io/renderware_binary_stream/ (chunk IDs)


- https://github.com/aap/rwtools/blob/master/include/renderware.h (RenderWare IDs)
- https://pkg.go.dev/github.com/go-theft-auto/renderware (geometry flags)
- https://fileanatomy.com/rws/ (stream headers and version stamp)
- https://ryubara.github.io/coney/research/formats/renderware/ (nested chunk layouts)
- https://github.com/Traceytrace/Zoids-FMC (game-specific archive workflow)
- https://github.com/NicholasMoser/GNTool/blob/main/docs/tools.md (GameCube FPK support)
- https://github.com/seandngu/fpk-toolset (FPK structure description)
- https://github.com/dvilelaf/battlestadium-don/blob/main/docs/knowledge/03-data-formats.md (related-game PRS variant)

## Tests

Synthetic Edit Mode tests are in `Tests/Editor`. To expose package tests, add `"com.musafirex.zoidsfullmetalcrash2unity"` to the consuming project's manifest `testables` array and use Unity Test Framework. Tests are supplied but have not been executed in Unity.

This project is unofficial and intended for interoperability with files the user is authorized to use.
