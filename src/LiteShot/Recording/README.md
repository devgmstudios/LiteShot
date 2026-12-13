# Screen recording (experimental plugin)

A test version of screen recording for the Windows app. It records an area, a window or a whole screen to MP4 (H.264),
with the same privacy as screenshots applied to every frame: names, emails, phone and card numbers, the Keywords to
hide, and faces (Shield blur). Everything runs on the PC: Windows' own OCR, the YuNet face detector already in the app,
and Windows' own H.264 encoder through Media Foundation. Nothing is uploaded, and nothing third-party is downloaded or
bundled. Unblurred frames only ever exist in memory; the file only gets finished, blurred frames.

It's off by default. Until it's turned on it adds no tray menu items, no hotkey and no UI.

## Trying it

It works like a screenshot: select first, then click **Record**.

1. Quit the copy of Secure Screenshot that's running (right-click the tray icon, then Exit). Both copies share one
   "already running" lock, so the test copy can't start while the other one runs; it will say so if you try.
2. Run the test copy, `SecureScreenshot-RecordingTest.exe` (built with `-p:TestBuild=true`, see below). In the test
   copy screen recording is on from the start; in a normal build it stays off until Settings › General › Experimental
   › **Screen recording (test)** turns it on.
3. Press PrtScn (or click the tray icon), select an area or click a window, then click **Record**: the red dot next to
   Copy and Save. It records that area live (annotations aren't part of a recording).
   Settings › General › Experimental › **Start recording**, **Record screen…** in the tray menu and the record shortcut
   (Ctrl+Shift+PrtScn) open the same capture screen with a hint, and light up the Record button once something is
   selected; nothing starts until Record is clicked (or Enter is pressed). **Record full screen** in the tray menu
   starts straight away.
4. A small dark bar by the area shows the time, how many details are being hidden, and Stop. A thin red line marks the
   area. Neither shows up in the video (or in screenshots). Drag the bar to move it.
5. Stop with the bar, the shortcut again, or **Stop recording** in the tray menu. After a moment (the last frames still
   have to be checked) the **review window** opens and plays the recording:
   - Play/Pause (Space), the scrubber, arrow keys for single frames; times show tenths of a second.
   - **Trim start (I)** and **Trim end (O)** cut the recording at the frame showing; the cut parts are greyed out.
   - **Blur an area (B)**: drag a box over the video to blur something the live pass missed. A new box covers the whole
     clip; pick it to set **From here** / **To here**, go back to **Whole clip**, drag it somewhere else, or **Remove**
     it (Delete).
   - **Keep** saves it to the screenshots folder as `Recording_<date>_<time>.mp4` (re-encoded first if it was trimmed
     or has extra boxes: that only ever adds blur), and a notification opens its folder. **Discard** deletes it.
     Closing the window keeps it, so a recording is never lost by accident; so does quitting Secure Screenshot.
   Until then the recording waits in `%TEMP%\Secure Screenshot recordings`, already blurred like everything the recorder
   writes; recordings a crash left there are deleted after two days.
   Recordings have no sound (there's nothing to mute): adding sound would be its own decision, since spoken names
   can't be blurred.
6. When you're done: Exit the test copy from its tray icon and start your usual copy again. It puts the "Start with
   Windows" entry back to itself as it always does (the test copy never touches that entry, and never updates itself).

Settings › General › Experimental also has the shortcut, the two privacy switches, and a warning when the shortcut
can't work on this PC (no keyboard hook, the same keys as another shortcut, keys another app has claimed, or Remote
Desktop, which may keep PrtScn keys on the computer you're sitting at). The frame rate is 15 per second
(`RecordFps` in settings.json; 5 to 30).

The test copy uses the same settings file as the usual copy, so your Keywords to hide carry over. The usual copy
ignores the new recording settings, and drops them the next time it saves its settings.

## How it works

Running OCR and the face detector on every frame is far too slow (a scan of a 1080p frame takes a few hundred ms), so:

- **Capture** (`ScreenFrameSource`): GDI BitBlt of the area, like screenshots, at the chosen frame rate, without the
  pointer. Each frame is cut into 16 px tiles, each with a 64-bit hash.
- **Keyframes** (`ScreenRecorder`): whenever the detectors are free, the newest frame is scanned with the same code as
  screenshots (`PersonalInfo.ScanAsync`: OCR, the personal-info rules, the Keywords, `FaceFinder`). Scans run back to
  back while the screen changes; a frame identical to the last keyframe reuses its findings instead (a still screen
  costs almost nothing).
- **Judging each frame** (`VideoPrivacy`): a frame is held back until the keyframes 1.5 s after it have been scanned,
  then:
  - whatever the keyframes either side of it found is blurred;
  - text found in keyframes from 1 s before to 1.5 s after it is blurred whatever the frame shows there, so an email
    being typed is hidden before it's long enough to be recognised;
  - anything found earlier or later stays blurred for as long as the tiles under it are unchanged ("sticky"), which
    rides out OCR missing a word now and then;
  - a tile counts as checked only if it's unchanged from one of the two keyframes around the frame, and so are the
    tiles around it (2 tiles) and every OCR line it belongs to (widened by two line heights each side: whether
    something is a card number depends on its neighbours);
  - everything else is something no detector has seen, and gets a heavy blur (20 px blocks). When more than 55% of the
    frame is like that (scrolling, switching windows), the whole frame is blurred.
- **Blur** (`FrameRedactor`): text gets the screenshot blur, faces the Shield blur made once from the keyframe that
  found them (a face that hasn't changed keeps the same blur, so there aren't many different random blurs of one face
  to average), unchecked areas the heavy blur. The pointer is drawn on top afterwards.
- **Encoding** (`Mp4Writer`): Media Foundation's sink writer, H.264 High profile, about 0.2 bit per pixel per frame;
  a hardware encoder if Windows offers one, otherwise Microsoft's software encoder. Areas bigger than 3840 × 2160 are
  scaled down to fit.
- **The bar and border** (`RecordingBar`) are left out of all captures with `WDA_EXCLUDEFROMCAPTURE` and never take
  the focus.

### Trade-offs

- **Blur too much rather than too little.** Anything that changed since the last check is blurred until a check has
  seen it: typing, hover effects, a ticking clock, a playing video and scrolling all look blurry while they move, and
  scrolling usually blurs the whole frame for a moment. A still screen is sharp again after one check (well under a
  second for a 1080p screen on a typical PC).
- **Delay and memory.** Frames wait about 1.5 s plus a scan before they're blurred and encoded, so they're held in
  memory: about 250 MB for a 1080p screen at 15 fps. There's a 640 MB cap; past it, frames are written early with only
  what's known so far (still blurred the strict way, just without the head start on half-typed text), and on very
  large screens some frames are skipped.
- **CPU.** While the screen keeps changing, OCR and face detection run back to back on one core. 30 fps mostly costs
  encoding and memory, not more scanning.
- **Same detection as screenshots, no better.** What a screenshot of a frame wouldn't hide, the video won't either
  (for example a card number OCR misreads). Text typed more slowly than 1.5 s ahead of being recognisable shows its
  first letters before then. A Shield-blurred face keeps its outline and colours, as in screenshots.
- **Context the checks can't see.** A tile is trusted when it matches a keyframe and nothing near it or in its line
  changed. A large face pieced together from two different moments (say, a window dragged across it) could in
  principle slip past both keyframes.

## Still rough

- Window recording records the window's rectangle at the moment it was picked: if the window moves, or something covers
  it, the recording shows what's on screen there.
- No audio, no pause, no GIF. The pointer is always drawn.
- Review keeps a compressed preview of every frame in memory (about 100 KB a frame), so a very long recording takes a
  while to load and some memory to review. Re-encoding on Keep runs at roughly real time or faster.
- Review has no "find faces and personal info again" pass yet: the live pass already ran the same detectors.
- A box added in review stays where it's drawn: it doesn't follow what's under it. On the practice page the customer
  record jumps a line up and down as the chat above it types and wraps, so its box has to be drawn over both places.
- Findings from the next 1.5 s are only blurred where they'll be. If the window moves or the page scrolls just as an
  address is finished, the frames before show its first part where nothing covers it; a half-typed address
  ("name.surname@ex") now counts as an email on its own, which covers the usual case.
- Remote Desktop: while the session is disconnected (not just minimized) Windows lets nothing read the screen, and
  recording gets black frames.
- No countdown: recording starts a quarter of a second after the area is picked.
- On Windows older than 10 version 2004 the bar can't be left out of captures; it's placed outside the area when there's
  room, but over a full screen it would be in the video.
- A locked screen or a UAC prompt records black frames.
- Very long recordings haven't been tried; nothing limits the length but disk space.
- No progress while saving beyond "Saving…" on the bar.

## Code

`Recording/` holds the whole plugin. Outside it: `AppSettings` (6 settings), `TrayApp` (menu items, hotkey, tooltip,
"busy" for updates, stop on exit, the one-time notification), `CaptureOverlay.Record.cs` (the Record button and picking)
plus two lines in `CaptureOverlay.Input.cs` and `Toolbar.Insert`, `SettingsForm.BuildExperimental`, and
`PersonalInfo.ScanAsync` (the existing scan, also returning the OCR lines and any
face-detection error; `FindAsync` is unchanged for screenshots).

`-p:TestBuild=true` (the `TEST_BUILD` constant) makes a copy for trying things: it never writes the "Start with
Windows" entry, never checks for or installs updates (so it isn't counted as a copy in use either), says "test copy" in
the tray tooltip, and refuses to start while another copy runs. The test copy was published with:

    dotnet publish src\LiteShot\LiteShot.csproj -c Release -o <folder> -p:TestBuild=true -p:SelfContained=true
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none

## Checks

`tests/LiteShot.Harness`:

- `--recording` (also in the full run): the frame-judging rules on their own; Settings with the experiment off and on
  (the how-to line and Start recording); the capture screen with no Record button while it's off and one just before
  Copy and Save while it's on;
  then a 4.4 s synthetic clip (800 × 480, a made-up name, email, a test card number that passes the Luhn check, a
  keyword, an email typed mid-clip, a scroll, a moving box, and an AI-generated face from `Faces/site`) recorded
  through the real recorder, decoded again with Media Foundation and checked frame by frame: OCR reads none of the
  details, each one's area keeps at most a small share of its detail, a still face keeps the same blur, and ordinary
  text is readable once the screen is still. Writes `41-recording.mp4` and `42-recording-frames.png` (frames next to
  what was on screen).
- `--recording` also checks review: the clip loads and plays; a whole-clip box over the header and a box from 1 to 2 s
  land in the kept file at exactly those frames; Discard leaves no file; trimming to 1–3 s keeps exactly those frames;
  closing the window keeps the recording.
- `--try-page <url> [stills folder]`: the website's practice page (`/try`) in Google Chrome (app window, throwaway
  profile, kept on top), recorded for 14 s with a scroll halfway, reviewed with boxes over the address and account rows
  (which nothing finds on its own), kept, and checked frame by frame with OCR and face detail; then Discard on a copy.
  Shows a browser window for about half a minute; needs the site's dev server.
- `--live-recording`: the same scene in a real window, recorded through GDI, with a magenta window that's left out of
  captures placed inside the area; checks no magenta reaches the video. Shows windows on screen for a few seconds and
  needs an unlocked screen.

## A Mac version would need

The Mac app already has the pieces for single images (ScreenCaptureKit, Vision OCR and face detection,
`LiteShotCore/PersonalInfo.swift`). Recording would need: an `SCStream` for continuous frames (it can exclude the app's
own bar window directly), the keyframe and tile logic above ported to Swift in `LiteShotCore`, `AVAssetWriter` with an
H.264 input and a pixel-buffer adaptor, a Swift port of the Shield blur (the Mac app doesn't have it yet) and the bar. Screen Recording permission
is already required for screenshots. It's a port of a few hundred lines plus testing on CI, not a small change.
