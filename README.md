# ZoidsFullmetalCrash2Unity

An independent Unity Editor UPM project for researching binary formats in locally supplied files. No proprietary game assets are included or downloaded.

**Version 0.1.0-preview.2 — read-only FPK manifest inspector and PRS validation, not a model importer yet.**

## Install

Unity 2022.3 LTS or later (target; Editor compilation still needs verification).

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
Select an entry index and click Validate entry in memory to attempt decoding and report
the output byte count and a short header preview. No files are created. The limit is
64 MiB per payload; malformed ranges and back-references are rejected.

The reader validates big-endian 16-byte main headers, 48-byte entry records (observed)
and a candidate 32-byte record layout; ambiguous or unsupported layouts are rejected.
The first header word is retained as an unknown/checksum candidate, not verified.
PRS is based on public descriptions of Eighting archives; payload validation on real
Zoids samples is still pending.

## Observations from Unity Project inventory

- A folder under `fpack/yoko/image/vszoids` contains 30 comparatively small FPK files; these could be versus-screen image packages.
- `chr` contains 108 FPK, 49 TMO and 22 SSM files. Repeated numbered FPK names plus `arms00.fpk` suggest distinct variants/components. TMO may contain motion data. SSM is unidentified.
- A user-supplied probe report covered 250 of 363 FPKs in the image directory. All 250 headers matched a 16-byte big-endian main header and 48-byte first entry, with declared archive size equal to file size; all reported first entries were compressed TXD files.
- Only the first entry of each archive was present in that diagnostic report. Full tables and actual compressed payloads have not yet been tested; the character/model archive contents remain unknown.

## Development roadmap

- Run the manifest reader on character directories to identify the actual internal formats.
- Validate parsers using synthetic fixtures and authorized inputs.
- Add model, texture, skeleton and animation importers only after their layouts are verified.
- Keep importers Editor-only and do not bundle proprietary assets.

## Format references

- https://github.com/Traceytrace/Zoids-FMC (game-specific archive workflow)
- https://github.com/NicholasMoser/GNTool/blob/main/docs/tools.md (GameCube FPK support)
- https://github.com/seandngu/fpk-toolset (FPK structure description)
- https://github.com/dvilelaf/battlestadium-don/blob/main/docs/knowledge/03-data-formats.md (related-game PRS variant)

## Tests

Synthetic Edit Mode tests are in `Tests/Editor`. To expose package tests, add `"com.musafirex.zoidsfullmetalcrash2unity"` to the consuming project's manifest `testables` array and use Unity Test Framework. Tests are supplied but have not been executed in Unity.

This project is unofficial and intended for interoperability with files the user is authorized to use.
