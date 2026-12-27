# ZoidsFullmetalCrash2Unity

An independent Unity Editor UPM project for researching binary formats in locally supplied files. No proprietary game assets are included or downloaded.

**Version 0.1.0-preview.1 — diagnostic foundation, not a model importer yet.**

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

The scanner is read-only and does not modify or import the source files. It reports file size, bounded hex header, 32-bit words in both byte orders and signature hints in up to 1 MiB per file, with a limit of 250 files per selection. Hits are not proof of a format; a missing hit does not rule out a format. The scanner does not decode compressed data.

## Observations from an initial Unity Project inventory

- A folder under `fpack/yoko/image/vszoids` contains 30 comparatively small FPK files; these could be versus-screen image packages.
- `chr` contains 108 FPK, 49 TMO and 22 SSM files. Repeated numbered FPK names plus `arms00.fpk` suggest distinct variants/components. TMO may contain motion data. SSM is unidentified.
- The above are hypotheses from filenames and file sizes only. No binary headers or decoded models have been verified yet.

## Development roadmap

- Capture representative binary headers and establish actual archive layouts and byte order.
- Validate parsers using synthetic fixtures and authorized inputs.
- Add model, texture, skeleton and animation importers only after their layouts are verified.
- Keep importers Editor-only and do not bundle proprietary assets.

## Tests

Synthetic Edit Mode tests are in `Tests/Editor`. To expose package tests, add `"com.musafirex.zoidsfullmetalcrash2unity"` to the consuming project's manifest `testables` array and use Unity Test Framework. Tests are supplied but have not been executed in Unity.

This project is unofficial and intended for interoperability with files the user is authorized to use.
