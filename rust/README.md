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
tools\cargo-msvc.cmd build --release -p secure-screenshot
```

`tools\cargo-msvc.cmd` runs cargo inside Visual Studio's x64 build environment. It's needed where Rust can't find the
MSVC linker by itself: Git Bash's own `link` shadows it, and some sandboxes hide Visual Studio's registration. Where
plain `cargo` works, use that. Release tests are much faster: the pixel and model code is slow unoptimised.

Face detection uses ONNX Runtime when `onnxruntime.dll` sits beside the program (copy it from the C# app's NuGet
package, `microsoft.ml.onnxruntime\1.31.0\runtimes\win-x64\native\`), and tract otherwise.

## Layout

| Crate | What | OS calls |
|---|---|---|
| `shot-core` | Images, geometry, resizing, PNG, the blurs (text and Shield blur), and the rules for what "Hide personal info" hides: names (word lists and page layout), emails (also half-typed), phone, card (also wrapped onto a second line) and SSN numbers, keywords | none |
| `shot-faces` | YuNet face detection on ONNX Runtime or tract, and the blur oval for a face | none (ONNX Runtime is a DLL) |
| `shot-platform` | Screen capture, the OS's OCR, the clipboard, memory use. Windows now (GDI, Windows.Media.Ocr, Win32 clipboard); the Mac in milestone 7 | yes |
| `secure-screenshot` | The program. For now a command line: `capture [--hide] [--copy] [-o FILE]`, `hide IN OUT`, `ocr IN`, with timings and memory | |

Still to come: `shot-ui` (overlay, toolbars and windows) and `shot-record`.

Data isn't copied: the name lists come from `src/LiteShot/Names/*.txt` and the YuNet model from
`src/LiteShot.Core/Models/`, compiled in with `include_str!`/`include_bytes!`. The hand-picked lists in
`name_lists_data.rs` are generated from the C# `NameLists.cs` by `tools/gen_name_lists.py`. When the C# app is retired,
these move under `rust/`.

## How the port is checked

- **The C# harness's own cases** are ported as tests: every name, email, phone, card, SSN and keyword line from
  `PrivacyAndUpdates.cs` and `RecordingCheck.cs`, the portraits, the side-profile check, and the Shield blur
  detail check from `FacesInCall`. They pass on both face engines (set `YUNET_ORT_DLL` to test ONNX Runtime).
- **Side by side.** `cargo run --release -p shot-faces --example faces -- <pictures>` prints faces in the same format as
  a small C# program using `LiteShot.Core`. On the 20 harness pictures both find the same faces: boxes within about
  1 px (2–3 px on one, from JPEG decoding), scores within 0.03.
- **Ported exactly.** Rounding is half-to-even like .NET, an intersection that only touches is a zero-size rectangle,
  and the Shield blur random stream is the same AES-256-CTR construction.
- **The same pictures through both apps.** The C# harness writes two scenes with made-up people
  (`--bench-scenes DIR`: the site's chat and dashboard at 2560 × 1440, and its video call with 10 AI-generated faces)
  and runs the C# app's own pipeline on a picture (`--bench IN OUT N`). `secure-screenshot hide IN OUT --repeat N`
  prints the same stages. Both blur the same 12 names in the chat scene, and the same 10 faces and 8 names in the call.

## Speed and memory against the C# app

Hiding personal info in a picture and saving it, on a 32-core PC. Warm runs (the second and third), then the whole
process for three runs, and the process's memory.

| | Find (OCR, faces, rules) | Blur | PNG | Three runs | Peak memory | Private after |
|---|---|---|---|---|---|---|
| **Chat scene, 2560 × 1440** | | | | | | |
| C# 1.3.1 | 489 ms | 4 ms | 25 ms, 83 KB | 1.85 s | 956 MB | 1023 MB |
| Rust, ONNX Runtime | **178–185 ms** | 2 ms | 23 ms, 76 KB | **1.14 s** | **405 MB** | **22 MB** |
| Rust, tract | 522–526 ms | 2 ms | 23 ms, 76 KB | 1.72 s | 482 MB | 17 MB |
| **Video call, 1620 × 942** | | | | | | |
| C# 1.3.1 | 396–416 ms | 80–119 ms | 39 ms, 2.1 MB | 1.92 s | 683 MB | 863 MB |
| Rust, ONNX Runtime | **130–142 ms** | **21 ms** | **7 ms, 1.3 MB** | **0.59 s** | **199 MB** | **23 MB** |
| Rust, tract | 310–325 ms | 21 ms | 7 ms, 1.3 MB | 1.12 s | 341 MB | 16 MB |

The program is 22 MB (the C# exe is 82 MB), plus 16.5 MB for `onnxruntime.dll`.

Not measured yet: live screen capture. Shells started inside the Claude app can't read the screen (`BitBlt` fails with
"the handle is invalid" for both apps), so capture needs checking from a normal terminal.

## Decisions

- **Faces on ONNX Runtime, with tract as the fallback.** Same faces on both. ONNX Runtime (Microsoft's DLL, as the
  C# app ships it, **with telemetry off**, which the C# app doesn't do) is about three times faster than tract. Set up
  as 2 passes at once with half the cores each, and memory patterns off, it also peaks lower:

  | Faces only, chat scene | Time | Peak |
  |---|---|---|
  | ONNX Runtime, 8 passes × 2 threads (the C# app's way) | 140 ms | 859 MB |
  | ONNX Runtime, same, memory patterns off | 139 ms | 638 MB |
  | **ONNX Runtime, 2 passes × 8 threads, patterns off** | **160 ms** | **255 MB** |
  | ONNX Runtime, 1 pass × 16 threads | 237 ms | 144 MB |
  | tract, 8 passes (each on one core) | 520 ms | 390 MB |
  | tract, all 32 cores | 480 ms | 810 MB |

  tract stays compiled in, so faces are still found where the DLL can't load (the C# app falls back to Windows'
  own detector there). Spreading one tract pass over several cores (its `multithread-mm`) was slower, and crashed when
  passes nested. Still to decide: whether the DLL ships beside the exe or inside it, and what the Mac uses (its
  `libonnxruntime.dylib` is 43 MB).
- **OCR straight into Windows' bitmap.** The capture is enlarged (Catmull-Rom, up to 2×, as the C# app does) directly
  into the `SoftwareBitmap` that Windows OCR reads, with no PNG round trip. OCR and faces run at the same time.
- **PNG level by content.** Fast (fdeflate) first; a picture that squeezes below an eighth of its size (text, flat
  areas) is redone at the balanced level. Measured: chat scene 148 KB at fast against 69 KB balanced (16 ms); the video
  call is 1277 KB fast and only 4% smaller balanced, at 148 ms.
- **Regex with lookbehind** uses `fancy-regex` only where the C# patterns need it. .NET's `(?<![\w-]|\d\s)` is
  written as two lookbehinds, which mean the same.
- **UI (planned):** the overlay, toolbars, pins and recording bar are drawn by hand, as both current apps already do.
  They'll use [tiny-skia](https://github.com/RazrFalcon/tiny-skia) into a [softbuffer](https://github.com/rust-windowing/softbuffer)
  surface on a [winit](https://github.com/rust-windowing/winit) window, with text by cosmic-text: one drawing code
  path for both OSes, no GPU context, small memory. Tray and menus from `tray-icon`/`muda`, global shortcuts from
  `global-hotkey`. Settings, the review window and the AI windows use the same toolkit. To be confirmed by a prototype
  of the overlay on a 4K and a two-monitor setup before committing to it.
- **Platform (planned for the Mac):** `objc2` crates for ScreenCaptureKit, Vision OCR, AVAssetWriter and the Keychain.

## Found along the way (in the C# app too)

- **OCR misses some labels.** In the video call, Windows OCR doesn't read "Priya Nair" (grey text on the dark people
  list) or the white "Tom Becker" label on a video tile, so neither app blurs them. The name rules would catch them
  (both names are in the lists). Worth trying: a second OCR pass on a contrast-stretched copy of dark areas.
- **ONNX Runtime telemetry.** Microsoft's Windows builds log usage events (version, CPU, GPU and driver, run timings;
  never images) unless the app turns them off; the C# app 1.3.1 doesn't (fixed on branch `ort-telemetry-off`). Turning
  them off once isn't enough: ONNX Runtime turns them back on whenever an ETW listener attaches, so both apps now turn
  them off before every session and run. Measured with an ETW trace of provider `3a26b1ff-7484-7484-7484-15261f42614d`
  over the C# harness face checks: 564 events in 1.3.1, 4 with the fix, and 210 with a single call when the listener
  attached mid-run. The 4 that remain are ONNX Runtime's start-up events (version, CPU, memory, GPU and driver), sent
  while it starts and before any app can switch it off.

## Milestones

1. **Privacy engine** ✅: Shield blur, personal-info and name rules, YuNet. Ported, tested and checked against C#.
2. **Windows basics** ✅ (live capture still to check from a normal terminal): capture every monitor, Windows OCR,
   clipboard, PNG, and `secure-screenshot capture --hide`. Measured against the C# app above.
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
