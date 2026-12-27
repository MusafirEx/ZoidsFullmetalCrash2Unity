# ZoidsFullmetalCrash2Unity

An independent Unity Editor UPM project for researching binary formats in locally supplied files. No proprietary game assets are included or downloaded.

**Version 0.1.0-preview.16 — shared texture-only FPK references and opt-in validated endpoint ANM clips.**

## Install

Unity 2022.3 LTS or later (target; preview.8 partial skin binding was reported in Unity; preview.9 compilation and Edit Mode tests still need verification).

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

## Batch FPK diagnostics

1. Select one or more FPKs or folders in the Project window (for example, `Assets/chr`).
2. Open **Tools → Zoids Full Metal Crash → Batch FPK Diagnostics**, or the matching Assets context menu.
3. Leave **Validate DFF / TXD / ANM payloads (read-only)** enabled to check supported non-empty entries, including geometry-by-geometry layout validation. Disable it for a faster manifest/import-status inventory.
4. Click **Scan current selection**. Copy or save the report, or inspect the `[ZFC Batch]` Console messages.

The report distinguishes model-present, partial-model-present, manifest-only, permission not confirmed, invalid selection, no non-empty supported entries, texture-only, import failure and unknown model-absent states. It reports current importer settings separately from the last generated main asset and its previous report. A TextAsset is not necessarily a decoder failure. Recursive scanning covers up to 512 FPKs (first 120 archive summaries in Console), with cancelable progress, 4,096 payload attempts and a 512 MiB cumulative input budget; each payload is limited to 64 MiB. Skipped entries and capped output are identified.

DFF auditing lists declared/checked geometries, failures with geometry and payload offsets, skin-layout fallbacks, GX ambiguities resolved by evidence, validated strip triangle budgets and split-skin footers. TXD checks supported header format, palette and mip-byte budgets without creating pixels. ANM checks metadata only. This does not prove complete clump, rig, renderer, pixel or animation correctness. The source container and importer settings remain unchanged; no extracted files or generated model/texture assets are written by the scanner.

When two GX corner interpretations independently produce the declared triangles, preview.13 compares their per-split raw corner counts and total against BinMesh. An exact, fully covered, non-conflicting multi-bone matrix-selector Skin palette can corroborate the extra selector. Conflicting or insufficient evidence retains the ambiguity error rather than guessing. Import failures now include the archive path, entry index/name and geometry context when available. Reimport selected affected files manually to apply the decoder change; the importer revision is intentionally unchanged.

### Preview.16: shared FPK textures and endpoint animation (experimental)

For locally supplied assets you have permission to use:

1. Import texture-only source FPKs using All Supported Entries and confirm permission. Do not extract them.
2. Select the model FPK. In **Materials**, set **External Texture Folder** to the source folder (for example `Assets/arms`), and **Exact FPK filename** to the intended archive filename without extension (for example `0000`); leave blank only if all variants should be searched. Click **Collect Texture Sources** and Apply. Only manifest-validated nonempty TXD-bearing archives without DFF are accepted. The list contains explicit source GUIDs; re-collect when sources change.
3. Materials first resolve local dictionaries, then a unique matching external texture name. Duplicate names are never resolved arbitrarily; change the source selection if ambiguous. External textures are referenced from source-archive sub-assets via artifact dependencies, not duplicated. Permission is not granted automatically. Only already imported texture sub-assets can be referenced.

**Animation**: inspect the nonempty ANM entries and verify the HAnim node order independently. Enable **Confirm endpoint HAnim order** only if the source first-record sequence is known to correspond to HAnim indices, and optionally **Loop endpoint clips**. Apply. A unique model/ANM path-stem pair (optional platform suffix `_gc`) must pass exact type-1/version-0x100 and 36-byte record budget checks, start/end-only timestamps, near-unit quaternions, finite positions and one-to-one end-to-start byte-offset links. A unique HAnim table and unique transform bindings are required. The resulting clip is embedded in the source FPK, uses two endpoint keys per transform component, original duration, normalized quaternion signs, and the model's unit scale/X reflection; no scale curves, missing tracks, or intermediate keys are manufactured. The rest-pose match count is a diagnostic, not evidence of track order. Unverified or unsupported ANM stays metadata-only, without preventing a valid model import. Enable experimental skinning separately when the geometry requires it. Review poses and loop behavior in Unity before reuse. A clip does not install an Animator Controller or root-motion configuration.

Synthetic tests cover texture reference identity, unchanged archives, endpoint pairing, invalid links/times, confirmation gate, scale/reflection and loop setting. Unity compilation, integration tests and actual model/clip appearance still require local verification. The importer revision remains unchanged; reimport affected FPKs manually.

### Preview.15 recovery and GX settings

The FPK Model tab adds these settings. They apply to authorized local data only and do not rewrite or extract the FPK.

- **GX Ambiguity Mode**: defaults to **Consistent Sibling Evidence**. On the first pass, record only independently decoded geometries with exact BinMesh counts, matching declared triangle counts, no repair, a validated single-bone rigid skin and a matching descriptor/primitive signature. On the second pass, an otherwise unresolved rigid geometry can use at least two same-clump votes with no conflicting vote, both corner layouts fully validated, exact BinMesh counts and all-zero matrix selectors. The result is explicitly labeled contextual, not independently verified. **Strict** disables contextual inference. **Prefer Selector** / **Prefer No Selector** are explicit user choices only when both alternatives validate and neither contradicts stronger BinMesh/Skin evidence; manually chosen ambiguous multi-bone source mappings remain static unless unambiguous. No folder, game model, entry name or geometry index is hardcoded.
- **Recover Invalid Normals**: defaults on for the FPK importer. A non-finite normal alone does not discard a fully decoded geometry. All its normals are recalculated from the existing positions and triangle indices; invalid position, UV or truncated attribute data still fail. Recalculation may differ from original shading.
- **Recover Triangle Counts**: defaults on for the FPK importer. A completely bounded display list with repeated-position strip degenerates, positive valid triangle count and a declared excess of at most 5% may retain its decoded triangles as a recovery, not an exact verification. Nothing is synthesized to fill the count. Previously exact count/normal interpretations have priority. Disable to reject the discrepancy. Explicit preferences cannot override competing recovered layouts.
- A validated single-split multi-bone footer now uses its explicit bone-to-slot remap (including a different order or mapped sparse slots), not the assumed stored used-bone order. Unmapped slots, incomplete coverage, duplicate mappings, multi-split palettes or conflicting selectors remain rejected.

The batch report includes contextual choices, invalid-normal recoveries, count recoveries and split-skin footer matches. Last import reports explicitly distinguish recovered results and partial model results. New importer options are defaults for newly initialized settings; inspect existing presets and reimport the appropriate FPKs manually. An unresolved ambiguity still produces a diagnostic and may be examined by choosing an explicit preference and reviewing results. Generic decoder API calls remain strict unless recovery options are passed; original synthetic fixtures exercise the alternatives. Unity compilation and real archive testing are not available in the development environment.

### Preview.14 recovery rules (historical)

- **Keep valid DFF entries** (default on, in All Supported Entries mode) isolates data/format errors while decoding individual DFFs in a multi-model archive. Complete entries retain their original entry-index-based group and sub-asset identifiers. Failed entries are listed in the embedded ImportReport, with a warning and a distinct partial-model status. A DFF with a failed geometry is skipped as a whole; no incomplete individual model is staged. All-failed DFF selections remain an error, as do single/explicitly selected DFF failures, TXD failures, staging errors and archive safety-budget violations. Turn the option off for strict all-or-nothing behavior. Source bytes stay unchanged.
- When two GX layouts differ only in the order of expanded vertices, a unique exact attribute bijection and equal oriented triangle multisets per material can establish equivalent geometry. Reversed winding, duplicate ambiguous vertex keys, mismatched attributes, non-equivalent source positions for skinning and oversize candidate comparisons are not guessed. Preview.13 BinMesh and matrix-palette evidence still applies.
- Allow declared triangle totals that exactly count repeated-position **strip** degenerates, only when all split and total BinMesh corner counts agree and valid nondegenerate triangles remain. Preserve the original nondegenerate interpretation when it already validates. Report the count of omitted degenerate strip triangles. Other triangle mismatches remain errors.
- For an exact matrix table followed by a candidate RenderWare split-skin footer, validate the three counts, byte budget, endian interpretation, geometry mesh count, bone-run bounds, used-bone coverage and remap constraints. A rigid single-bone table is eligible; a rigid multi-bone table additionally requires a single split, a remap matching the existing palette order and complete consistent GX matrix selectors. This is a constrained candidate, not blanket support for split remapping; unsupported footers remain static. The generic metadata structure is documented by [librw's Skin implementation](https://github.com/aap/librw/blob/master/src/skin.cpp) and [Skin declarations](https://github.com/aap/librw/blob/master/src/rwplugins.h). No third-party source code or game assets are bundled.
- Diagnostics now include attribute kind, index, stride and element offset for non-finite input, both GX candidate summaries, and candidate split-footer counts. ANM endpoint-only streams receive aggregate end-to-start index/offset link checks; no track or bone mapping is assumed, and no AnimationClip is generated.

The importer revision remains unchanged. Update the package and manually reimport affected FPKs (verify Keep valid DFF entries if an existing preset supplies different settings). Existing authorization remains unchanged. Synthetic test fixtures and independent arithmetic/structure checks are provided; Unity compilation and real-archive results require validation.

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

The walker reads little-endian chunk headers, verifies root and parent bounds, counts known chunks and leaves unknown/plugin payloads opaque. Geometry flags/counts and selected structural words are diagnostic only, not decoded meshes. Reports are bounded; the tree preview may truncate while aggregate counts cover validated chunks. This diagnostic walker does not decode native platform asset data; the experimental FPK ScriptedImporter and standalone import window do. Preview.4 adds read-only checks for GameCube geometry section descriptors and display-list bounds, skin counts, texture native header and tiled mip byte budget, and ANM/HAnim header metadata. Parsed metadata is not proof of full mesh/pixel/keyframe decoding. An unsupported native layout produces a bounded diagnostic instead of aborting the chunk walk. See Unity Console `[ZFC RW]` messages after validation.

## FPK as a Unity asset container

For original or otherwise authorized local assets. Select an `.fpk` file directly in Unity's Project window. The FPK ScriptedImporter exposes these Inspector settings:

1. **Import Mode** defaults to **All Supported Entries** for new FPK imports. Choose **Selected Entries** for one explicitly selected DFF and/or TXD (automatic only if a single non-empty candidate exists), or **Manifest Only** for a read-only manifest. An explicit permission confirmation is still required before contents are decoded.
2. Confirm permission to import/use these assets. In **Model**, set **Scale Factor** (default 1) and **Mirror X** (default on). **Share Identical Materials** in Materials defaults on. **Experimental Skinning** defaults off, preserving the previous static workflow.
3. Press **Apply**. Expand the FPK asset using the Project window foldout. Models (main GameObject when present), Mesh, Material, Texture2D, and an import-report TextAsset are registered under the same source asset path. A texture-only or manifest-only import uses the report as its main asset. The archive bytes are not modified; Unity stores imported objects in its normal Library artifact cache and importer settings in the FPK's `.meta` file. No separate `RW_*` folder or extracted source files are created.

The material-sharing key is the supported rendered color (RGBA), resolved texture identity, and unresolved texture name when applicable. A single Lit shader is used for the current render pipeline. Materials with distinct supported properties are not merged. Original material effects and blending are still outside this decoder. Stable object identifiers are used for sub-assets on unchanged source and settings; externally edited embedded materials are not persistent overrides. Reimporting with changed parameters or material sharing can change subasset references. Create external editable variants only when deliberately needed.

Multiple dictionaries prefer an exact model/dictionary path stem match; otherwise a unique texture name may be used. Ambiguous names are reported rather than picked arbitrarily. All-mode imports are bounded to 128 entries, 128 MiB unpacked input, 16M pixels, 2M output vertices and additional hierarchy/material budgets. Unsupported or malformed selected contents produce an import report without partial assets. ANM defaults to diagnostic-only; optional endpoint import is described below. Other formats remain diagnostic-only.

The old manual import window is now **standalone DFF/TXD only**: it organizes optional exported assets into Meshes/Materials/Textures subfolders and uses the same material sharing and optional strict skinning rule. Previously generated `RW_*` folders remain unchanged; do not delete them until all scene/prefab references have been migrated. Existing serialized FPK importer settings are preserved; new unconfirmed FPKs remain manifest-only until permission is confirmed. No game assets are bundled.

## FPK Inspector tabs (preview.11)

The Inspector retains the global import mode, permission confirmation, Apply/Revert and project Preset workflow. The tabs are:
- **Model:** Scale Factor, Mirror X, DFF selection in Selected Entries mode, and searchable mesh/vertex/renderer inventory.
- **Rig:** Experimental Skinning, actual imported static/skinned renderer counts, referenced joint paths and a searchable joint list. Generic Avatar and root-motion controls are not yet implemented.
- **Animation:** searchable non-empty ANM entries; Inspect validates the selected archive payload and shows the existing read-only RenderWare animation metadata (header/keyframe byte budget). Copy ANM Metadata copies the report. An explicit HAnim-order confirmation enables the bounded endpoint-only converter described below.
- **Materials:** Share Identical Materials, TXD selection in Selected Entries mode, searchable generated material/texture inventory. Shared texture-only FPK sources can be collected by folder and exact filename filter.

The inventories show the last applied artifact, not unsaved Inspector settings. A refresh action and copyable import report are available across all tabs. Inventory lists display up to 80 matching rows with search to narrow results. Imported sub-assets remain under the FPK; no extra meshes, textures, clips or material files are created by looking at the Inspector.

Scale Factor is a finite positive uniform source-unit conversion (0.000001 through 1000000). It scales position vectors and the translation columns of frame and inverse bind matrices together before native skin validation; normals, rotations, local scales, weights and UVs remain unchanged. Default 1 bypasses conversion. It does not change the independent standalone DFF/TXD importer. Existing FPK settings are retained and the importer revision is unchanged to avoid a project-wide automatic reimport. Apply or explicitly reimport to refresh an existing artifact.

## Direct 16-bit textures and ANM metadata audit (preview.12)

The native texture reader now supports direct GX format 4 (RGB565) and 5 (RGB5A3) with 4×4 tiles, big-endian 16-bit words, no palette and 32 bytes per tile. The full mip byte budget is checked; the importer still creates only the base mip as RGBA32 and uses opaque Lit materials. Alpha is retained in pixels. C4/C8 remain supported without change. Reimport the affected FPK explicitly; the importer revision is unchanged to avoid reimporting the whole project.

For version 0x100 / type 1 ANM with an exact 36-byte record budget, Inspect reports aggregate candidate time-first record consistency: timestamp counts, near-unit quaternion count, finite translations and previous-link graph validation as record indices or byte offsets. If links form a permutation, cycle counts and time-order diagnostics are reported. Cycles are only candidate tracks, not verified DFF/HAnim bone bindings. The scan is bounded to 250000 records and does not output keyframe values, create an AnimationClip or play animation. A locally supplied metadata report showed 78 records and 39 HAnim joints (two records per joint if every joint is represented), but the actual link structure and order are still unverified. Independent synthetic fixtures cover direct texture tiles, alpha, mip bounds and both link representations.

## Project default import settings (preview.10)

For a project containing files you are authorized to use, configure one FPK with **All Supported Entries**, confirm permission, and select optional settings (e.g. Experimental Skinning). Apply the settings. Click **Create Project Default Preset...**, save a project-local `.preset` asset and choose **Set as Default** in its Inspector. Unity applies the preset to newly imported matching FPK files. Use Edit > Project Settings > Preset Manager to scope or remove the preset. Existing FPKs keep their serialized .meta settings; apply the preset explicitly to existing assets if needed. A fresh package installation does not assume permission to import third-party files. The preset is settings only, not an extracted or duplicate asset folder.

## Experimental GameCube RenderWare decoder

For original or otherwise authorized local assets. The same decoder is used by both import workflows.
- The importer parses native float position, normal, UV/UV2 and color attributes with separate 8- or 16-bit indices, GX triangle lists/strips/fans and BinMesh material slots. It tries optional one-byte corner selectors and rejects unresolved ambiguous layouts or unsupported triangle-count mismatches. Frame hierarchy and representable local TRS are preserved. Unsupported platforms, attribute layouts and malformed bounds fail explicitly.
- Texture support: GameCube C4/C8 with RGB565 or RGB5A3 palettes, plus non-paletted RGB565 and RGB5A3 with 16-bit depth and palette type -1. Tiled edge cropping, base mip decoded to RGBA32. Material texture names match case-insensitively. Alpha is preserved in texture pixels, but materials use opaque Lit shading; original blending, filtering, mipmaps and material effects are not reproduced.
- **Experimental Skinning (optional):** decodes the bounded GameCube native Skin layout with one rigid influence or up to four 1/128-quantized influences, inverse bind matrices and HAnim frame ID-to-node-index mapping. Source-position indices are retained across UV/normal seams so split Unity vertices inherit the same original weight. A skinned renderer is created only if a unique complete HAnim hierarchy and used inverse-bind matrices agree with the imported atomic, model-root or HAnim-root rest coordinate space (including optional X reflection). Unsupported or ambiguous Skin/HAnim layouts remain static, with a reason in the report. No missing bindposes or weights are invented. The experimental renderer uses four-bone quality and Update When Offscreen to avoid relying on unverified animation bounds. Original material effects, general ANM decoding and animated bounds are not implemented. See preview.16 for endpoint-only curves. Only synthetic inputs were created for this release; no proprietary assets are supplied.
- Synthetic unit triangle and colored swatch tests cover corner index widths, optional selectors, handedness, texture palette alpha, C4 edge cropping and invalid chunk rejection. Preview.6 adds synthetic FPK importer integration tests for actual same-path sub-assets, optional material deduplication, unchanged archive bytes, stable local identifiers on reimport and no output folder. Preview.7 additionally adds original synthetic two-bone fixtures for rigid and blended weights, HAnim index ordering, UV seams, invalid weight fallback, mirrored/clump-relative bindposes, baked vertex displacement, and FPK sub-asset rig integration. These Unity integration tests and compilation remain pending.

## Short native Skin payloads (preview.8)

If the standard native skin payload is too short, the importer tests narrowly constrained experimental alternatives: a complete standard payload bounded by the outer Skin plugin rather than a short inner Struct; explicit influence arrays covering a referenced position prefix with no missing rendered vertices; and one-influence index-only data when maxWeights is exactly 1. The standard decoder remains the first choice. Candidate sizes, zero padding, indices, quantized weights, matrix bounds and used inverse binds must be valid. Ambiguous candidates, missing weights for referenced positions and mismatched bind transforms remain static. These alternatives are structural hypotheses tested on original synthetic fixtures, not a confirmed description of every source-specific file. The ImportReport and Console now include actual inner/outer byte counts, expected standard bytes, declared/referenced position counts, bone counts, max influences and alternative-layout successes. No source assets or missing weights are reconstructed.

## Matrix-table-only rigid palettes (preview.9)

Some native GameCube geometries declare several used bones but only one influence per position. Their Skin payload may contain only the used-bone palette, inverse bind matrices and a 12-byte zero trailer. A unique GX corner layout can carry an extra position-matrix row selector; the decoder checks that every source position consistently uses a selector divisible by three and that every used-bone palette slot is covered. The slot refers to the stored used-bone table, not a global bone index. Only a complete validated mapping can produce a rigid weight of 1.0 per position. Shared source positions at UV and normal seams retain their existing weights. The explicit stored-array decoder remains first; ambiguous, conflicting, missing or out-of-range selectors retain the static fallback. The same strict HAnim and rest-space inverse-bind checks still apply. This experimental interpretation is supported by aggregate metadata observations in a local sample, not yet verified by Unity rendering. Synthetic tests include reversed palette order, seam conflicts, invalid selectors, missing selectors, incomplete palette coverage, mirrored rest transforms and baked vertex displacement. No sample asset data is included.

## Using experimental skinning

Select an authorized FPK already configured for DFF import, enable **Experimental Skinning**, then Apply. Expand the FPK and inspect the main imported GameObject and ImportReport. A validated atomic uses a SkinnedMeshRenderer; unsupported or mismatched atomics retain a MeshFilter/MeshRenderer. The console reports the counts. Existing FPK settings and original archive bytes remain unchanged by the package update; the importer version is bumped to rebuild artifacts. Before enabling skinning, be aware that changing renderer types or source-space placement may affect overrides on existing instances. No AnimationClip is generated by skinning alone.

## Observations from Unity Project inventory

- A folder under `fpack/yoko/image/vszoids` contains 30 comparatively small FPK files; these could be versus-screen image packages.
- `chr` contains 108 FPK, 49 TMO and 22 SSM files. Repeated numbered FPK names plus `arms00.fpk` suggest distinct variants/components. TMO may contain motion data. SSM is unidentified.
- A user-supplied probe report covered 250 of 363 FPKs in the image directory. All 250 headers matched a 16-byte big-endian main header and 48-byte first entry, with declared archive size equal to file size; all reported first entries were compressed TXD files.
- Only the first entry of each archive was present in that diagnostic report. Full tables and payloads from that image-folder report remain untested; later character archive manifests identified DFF/ANM/TXD. The BFU arms archive listed 67 DFF and 67 matching ANM entries.

## Development roadmap

- Run the manifest reader on character directories to identify the actual internal formats.
- Validate parsers using synthetic fixtures and authorized inputs.
- Expand the general importer after validating layout variants using synthetic or otherwise authorized files. Additional native skin layouts and general animation remain future work.
- Keep importers Editor-only and do not bundle proprietary assets.

## Format references

- https://github.com/Parik27/DragonFF/blob/master/gtaLib/native_gc.py (public description/implementation of GameCube native layout; no assets or source copied into this package)
- https://formats.kaitai.io/renderware_binary_stream/ (chunk IDs)
- https://github.com/dolphin-emu/dolphin/blob/master/Source/Core/VideoCommon/TextureDecoder_Common.cpp (generic GX color/tile format reference)
- https://github.com/aap/librw/blob/master/src/hanim.cpp (public HAnim stream reference; audit only, independently implemented)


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
