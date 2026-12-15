# Secure Screenshot in Rust

The rewrite of Secure Screenshot as one Rust codebase for Windows and macOS. It's built here, beside the C# Windows
app (`src/`) and the Swift Mac app (`mac/`), on the `rust-rewrite` branch. 1.3.x keeps shipping from `main` until this
does everything the C# app does and passes the same checks. The C# app as released is tagged `v1.3.1`.

**Why:** speed and memory. The C# app bundles .NET (an 82 MB exe), and the test copy used about 2.7 GB while
recording. Each milestone below is measured against the C# app on the same machine and the same pictures.

## Building

```powershell
cd rust
tools\cargo-msvc.cmd test --workspace --release
```

`tools\cargo-msvc.cmd` runs cargo inside Visual Studio's x64 build environment. It's needed where Rust can't find the
MSVC linker by itself: Git Bash's own `link` shadows it, and some sandboxes hide Visual Studio's registration. Where
plain `cargo` works, use that. Release tests are much faster: the pixel and model code is slow unoptimised.

## Layout

| Crate | What | OS calls |
|---|---|---|
| `shot-core` | Images, geometry, Shield blur, and the rules for what "Hide personal info" hides: names (word lists and page layout), emails (also half-typed), phone, card (also wrapped onto a second line) and SSN numbers, keywords | none |
| `shot-faces` | YuNet face detection on [tract](https://github.com/sonos/tract), a pure-Rust ONNX engine compiled in: no runtime DLL, one exe. Also the blur oval for a face | none |

Still to come (see Milestones): `shot-platform` (capture, OCR, clipboard, tray, hotkeys, secure storage,
video encoding, one module per OS), `shot-ui` (overlay, toolbars and windows), `shot-record`, and the
`secure-screenshot` binary.

Data isn't copied: the name lists come from `src/LiteShot/Names/*.txt` and the YuNet model from
`src/LiteShot.Core/Models/`, compiled in with `include_str!`/`include_bytes!`. The hand-picked lists in
`name_lists_data.rs` are generated from the C# `NameLists.cs` by `tools/gen_name_lists.py`. When the C# app is retired,
these move under `rust/`.

## How the port is checked

- **The C# harness's own cases** are ported as tests: every name, email, phone, card, SSN and keyword line from
  `PrivacyAndUpdates.cs` and `RecordingCheck.cs`, the portraits, the side-profile check, and the Shield blur
  detail check from `FacesInCall`.
- **Side by side.** `cargo run --release -p shot-faces --example faces -- <pictures>` prints faces in the same format as
  a small C# program using `LiteShot.Core`. On the 20 harness pictures both find the same faces: boxes within about
  1 px (2–3 px on one, from JPEG decoding), scores within 0.03.
- **Ported exactly.** Rounding is half-to-even like .NET, an intersection that only touches is a zero-size rectangle,
  and the Shield blur random stream is the same AES-256-CTR construction.

## Decisions

- **Faces on tract, not ONNX Runtime.** Same results (above), no native DLL to ship or load, and it builds anywhere
  Rust does, which matters for the Mac. A 5120 × 1440 two-monitor capture takes 375 ms; the C# app's notes say about
  0.4 s. Plans are built per input size and cached, so recordings and tiled captures pay the build cost once.
- **Regex with lookbehind** uses `fancy-regex` only where the C# patterns need it. .NET's `(?<![\w-]|\d\s)` is
  written as two lookbehinds, which mean the same.
- **UI (planned):** the overlay, toolbars, pins and recording bar are drawn by hand, as both current apps already do.
  They'll use [tiny-skia](https://github.com/RazrFalcon/tiny-skia) into a [softbuffer](https://github.com/rust-windowing/softbuffer)
  surface on a [winit](https://github.com/rust-windowing/winit) window, with text by cosmic-text: one drawing code
  path for both OSes, no GPU context, small memory. Tray and menus from `tray-icon`/`muda`, global shortcuts from
  `global-hotkey`. Settings, the review window and the AI windows use the same toolkit. To be confirmed by a prototype
  of the overlay on a 4K and a two-monitor setup before committing to it.
- **Platform (planned):** `windows` crate for capture, Windows OCR, Media Foundation, DPAPI and startup; `objc2` crates
  for ScreenCaptureKit, Vision OCR, AVAssetWriter and the Keychain.

## Milestones

1. **Privacy engine** ✅: Shield blur, personal-info and name rules, YuNet. Ported, tested and checked against C#.
2. **Windows basics:** capture every monitor, Windows OCR, clipboard, PNG save, and a command-line
   `capture --hide out.png` that captures, hides personal info and saves. This measures speed and memory against
   the C# app early.
3. **Overlay:** freeze the screens, select an area or click a window, the toolbar, Copy/Save/Close, Hide info,
   Blur faces, undo and redo. The tray and the capture shortcut.
4. **Markup:** pen, line, arrow, box, circle, marker, text (with the bundled fonts), numbered steps, pixelate and the
   blur brush. The Simple look, Bright mode and button names.
5. **The rest of the app:** settings (read from the C# app's settings file, so updating keeps them), start with
   Windows, updates (same `/v1` API and signed manifests), encrypted share links, pin, viewer, Find, Copy text,
   scrolling capture, keywords and related words.
6. **Screen recording on Windows:** blurred frames, the recording bar with Faces and Text switches, review, trim,
   Keep/Discard.
7. **macOS:** the same app on ScreenCaptureKit, Vision and AVFoundation; a bundle, and CI on a macOS runner.
8. **AI and release:** Edit with AI and Ask AI, the MSI and the Mac zip, publishing, the full harness against Rust,
   then the switch on `main`.
