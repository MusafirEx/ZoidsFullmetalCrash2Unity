# Changelog

## 0.1.0-preview.16

- Collect texture-only FPK providers by Assets folder and exact filename; resolve unambiguous names with existing imported texture sub-assets, artifact dependencies and explicit permission. No copied textures or extracted directories.
- Optional bounded type-1 endpoint ANM converter; require explicit HAnim-order confirmation, a unique matching model stem, one-to-one 36-byte end-to-start offsets and unambiguous HAnim transform paths. Preserve endpoint times, position/rotation, unit conversion and loop choice; unsupported animations remain diagnostic-only.
- Add original synthetic integration and malformed-input tests. Unity execution remains pending; manually reimport affected archives.

## 0.1.0-preview.15

- Read-only sibling voting for unresolved GX layouts in the same clump: at least two exact matching rigid single-bone interpretations with no conflict, identical descriptor/primitive signature and validated skin. Label contextual decisions; expose explicit selector/no-selector preferences for independently valid otherwise unresolved candidates. Strict mode remains available; no asset-specific overrides.
- Add configurable invalid-normal recovery (recalculate from validated existing triangles) and bounded triangle-count discrepancy recovery (positive fully parsed count, repeated-position strip degenerates, declared excess at most 5%). The exact interpretation takes priority; no missing triangle is invented. Report the repairs and distinguish recovered imports.
- Invert the validated single-split Skin footer remap instead of requiring used-bone array order. Check actual selector slots and full used-bone coverage; leave conflicting or unmapped data static.
- Add independent synthetic tests for the new recovery modes, sibling evidence, preference and remapping. Arithmetic and structural checks were performed; Unity compilation, Edit Mode tests and actual FPK visual correctness remain pending. Importer revision unchanged; manually reimport affected archives.


## 0.1.0-preview.14

- Add default-on Keep valid DFF entries in All Supported Entries mode for multi-DFF archives. Skip only data/format decoding failures before Unity objects are staged, retain stable entry-based IDs and label partial results explicitly in Inspector, embedded report and batch diagnostics. Single/selected DFF, all-failed, texture, staging and global budget errors remain strict.
- Extend generic GX checks with exact attribute and winding-preserving vertex-permutation equivalence; validate a declared raw-strip triangle count only with repeated-position strip degenerates and exact per-split/total BinMesh counts. Preserve previously valid nondegenerate interpretations. Unresolved ambiguities remain errors.
- Validate a constrained RenderWare split-skin footer after a rigid native matrix table (single-bone, or single-split multi-bone with matching palette remap and complete consistent selectors), checking both endian candidates, counts, ranges, and used-bone coverage. Unknown/mismatched footers remain static; no guessed weights or remapping.
- Add per-attribute failure context, GX candidate comparisons, strip-budget and split-footer counts, and aggregate ANM endpoint-link candidate checks. No AnimationClip generation.
- Add original synthetic fixtures for partial import, exact/invalid footer, strip budgets, vertex permutation and endpoint links. Independent arithmetic and structural checks passed; Unity compilation, Edit Mode tests, visual correctness and real-archive reimport are pending. Importer revision unchanged; reimport the affected files manually.


## 0.1.0-preview.13

- Add recursive Batch FPK Diagnostics: separate last main-asset/import status from manifest and optional DFF/TXD/ANM checks, including per-geometry issue counts, source offsets, cancellation and bounded Console/report output. No source files, extracted payloads or generated assets are written by the scanner.
- When both GX corner layouts validate, compare exact BinMesh split/total corner counts and validated multi-bone matrix-selector Skin palette evidence. Keep unresolved/conflicting interpretations as errors; preserve existing single-valid and equivalent-geometry behavior.
- Report full archive path, payload index/name, geometry index and non-finite coordinate byte offset. Add synthetic ambiguous-stream, unique-evidence and bounded-audit tests. Independent fixture arithmetic checked; Unity compilation, Edit Mode tests and real-archive reimport remain unverified. Importer revision unchanged; manually reimport affected FPKs.

## 0.1.0-preview.12

- Extend the generic GameCube texture decoder with direct non-paletted RGB565 and RGB5A3, 4×4 tiles, alpha preservation and full mip byte-budget validation. Existing indexed texture paths remain supported; output remains base mip and opaque Lit shading.
- Add aggregate, read-only ANM candidate record/link diagnostics for exact version 0x100 type-1 36-byte records. Check times, quaternion norms, finite translations and cycle topology for index/offset interpretations; no bone mapping, keyframe export or clip generation.
- Add independent synthetic texture and link-graph fixtures. Independent arithmetic checks passed; Unity compilation, Edit Mode tests and actual FPK reimport remain unverified. Reimport affected assets manually; importer revision unchanged.

## 0.1.0-preview.11

- Reorganize the FPK Inspector into Model, Rig, Animation and Materials tabs, preserving global permission, import mode, Apply/Revert and project presets.
- Add searchable bounded imported asset and joint inventories, actual static/skinned renderer counts and read-only ANM metadata inspection. No ANM clip generation, root-motion Avatar support or external material remapping yet.
- Add uniform model scale, default 1. Scale vertices, frame translations and inverse bind translations together so existing skin validation remains consistent. Source archive bytes and sub-asset identifiers are unchanged.
- Add synthetic import scale checks for normal and mirrored rigs. Unity compilation and Edit Mode tests remain pending; importer revision is unchanged to avoid forcing all FPKs to reimport.

## 0.1.0-preview.10

- Default new FPK importers to All Supported Entries; Manifest Only and Selected Entries remain available. Preserve existing serialized settings and explicit permission gating.
- Add a project-local Preset creation shortcut to remember confirmed permission and selected import options. Register it via Unity's Set as Default, and scope or remove it using Preset Manager.
- No shader, texture, mesh, skin decoder or FPK container logic changes. Unity compilation and preset workflow still require verification.

## 0.1.0-preview.9

- Retain the extra GX matrix selector per source position when the corner format is unambiguous. Decode an exact matrix-table-only one-influence Skin payload using validated selectors and the declared used-bone palette; preserve UV/normal seams without guessing weights.
- Require complete source-position and palette coverage, consistent selectors, valid inverse binds and the existing unique HAnim/rest-space checks. Invalid or incomplete input remains static. Explicit stored arrays remain the primary path.
- Bump the FPK ScriptedImporter version to refresh imported artifacts without writing extracted folders.
- Add original synthetic fixtures for palette order, valid/invalid selectors and renderer/bindpose checks. Independent synthetic selector checks and static source checks passed; Unity compilation and Edit Mode tests remain unverified.

## 0.1.0-preview.8

- An uploaded import report confirmed the prior skin failures were bounded reads of shorter native Skin payloads, before HAnim inverse-bind validation.
- Preserve the standard skin decoder first. For genuinely short payloads, test only complete outer plugin bounds, a referenced explicit prefix, or index-only rigid data when the header declares one influence. Reject invalid, missing or ambiguous data; retain strict bind validation.
- Report actual/expected byte budgets and alternative-layout success counts. Emit bounded per-atomic fallback reasons to Unity Console so the ImportReport need not be manually copied. FPK remains the source container and defaults remain unchanged.
- Original synthetic fixtures added for each alternate layout and invalid/truncated payload fallback. Independent byte arithmetic checks passed; preview.8 compilation and actual Unity import remain unverified.

## 0.1.0-preview.7

- Preview.6 verified in the connected Unity project: FPK imported as a GameObject and generated shared material, mesh and texture sub-assets without reported Console errors.
- Optional experimental native GameCube Skin/HAnim decoder: rigid and up-to-four quantized influences, inverse bind matrices, exact HAnim node mapping, and original source-position indices across vertex seams.
- Validate used inverse binds against known rest coordinate spaces before creating SkinnedMeshRenderer; ambiguous/unsupported data remains static with bounded per-atomic diagnostics. Off by default, source archives unchanged, importer version bumped. No ANM animation import yet.
- Original synthetic rig fixtures and integration tests added; independent byte-layout checks passed, Unity compilation, runtime rendering and Edit Mode tests for this release are pending.

## 0.1.0-preview.6

- Verified prior preview.5 produced a static imported model, meshes and textures without a reported Console error in the connected Unity project; visual accuracy and skinning were not verified.
- Register an FPK ScriptedImporter: manifest-only by default, optional Selected Entries or All Supported Entries for authorized local contents. The source archive is unchanged; imported objects are sub-assets under the FPK, not separate Assets folders.
- Reuse identical supported material properties across geometries; distinct colors or texture identities stay separate. Preserve frame hierarchy and use stable import identifiers. Multi-dictionary matching rejects ambiguity.
- Standalone DFF/TXD export now uses organized subfolders; no new duplicate folder for FPK imports. Existing outputs remain untouched.
- Synthetic importer integration tests added; no Unity C# compilation or tests performed for preview.6 yet. Skin weights, HAnim binding and animation remain unimplemented.

## 0.1.0-preview.5

- Experimental general GameCube RenderWare static mesh importer with separate corner indices, material slots and frame hierarchy.
- C4/C8 tiled palette texture decode (RGB565/RGB5A3); base mip and alpha pixels.
- Manual import window for authorized standalone DFF/TXD or explicitly selected local FPK entries, with unique output folder and rollback on failure.
- Synthetic triangle and swatch fixtures. Unity compilation/tests and source-specific model rendering remain unverified; skinning/animation are not implemented.

## 0.1.0-preview.4

- Preview.3 verified in Unity on real user-supplied DFF, ANM and TXD chunk streams.
- Adds bounded GameCube native geometry descriptor, display-list range, skin header, texture header and ANM/HAnim metadata checks.
- Reports geometry counts and totals even when verbose metadata is capped, and identifies UserData plugin 0x11F.
- No actual mesh, texture or animation generation. New header checks require validation in Unity.

## 0.1.0-preview.3

- Verified preview.2 FPK reader and PRS decoder in Unity on a real user-supplied FPK containing DFF, ANM and TXD; all three output lengths and root headers matched.
- Added read-only RenderWare root/child chunk diagnostics, metadata and native-data/skin/HAnim plugin identification.
- Added a separate copy validation report button and console logs for bounded RenderWare reports.
- No mesh, animation or texture reconstruction is implemented. New C# tests and chunk walker still require Unity validation.

## 0.1.0-preview.2

- Big-endian FPK manifest reader for validated 48-byte and candidate 32-byte entry layouts.
- FPK Archive Inspector and archive manifests in folder reports.
- Size-bounded Eighting PRS decoding for in-memory entry validation; malformed inputs are rejected.
- Added synthetic Edit Mode fixtures; real payload decoding and Unity compilation remain unverified.

## 0.1.0-preview.1

- Initial UPM metadata and Editor-only assemblies.
- Read-only FPK/TMO/SSM inspection tool, header/endianness diagnostics, known-signature hints, folder scan and report export.
- Synthetic Edit Mode test cases.
- Actual model, texture and animation decoding is not implemented yet.
