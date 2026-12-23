# Screen recording

Screen recording for the Windows app. It records an area, a window or a whole screen to MP4 (H.264), with the same
privacy as screenshots applied to every frame: names, emails, phone and card numbers, IP addresses, the Keywords to hide, and faces
(Shield blur). Everything runs on the PC: Windows' own OCR, the YuNet face detector already in the app, and Windows'
own H.264 encoder through Media Foundation. Nothing is uploaded, and nothing third-party is downloaded or bundled.
Unblurred frames only ever exist in memory; the file only gets finished, blurred frames.

It's on by default. Settings › General › Screen recording › **Record the screen** turns it off; off, it adds no Record
button, no tray menu items and no hotkey. Someone who updates from a version without it gets one notification saying
how to start a recording (a few seconds after the "updated" one); someone new finds the Record button on the capture
screen.

## Using it

It works like a screenshot: select first, then click **Record**.

1. Press PrtScn (or click the tray icon), select an area or click a window, then click **Record**: the red dot next to
   Copy and Save. It records that area live (annotations aren't part of a recording).
   Settings › General › Screen recording › **Start recording**, **Record screen…** in the tray menu and the record
   shortcut (Ctrl+Shift+PrtScn) open the same capture screen with a hint, and light up the Record button once something
   is selected; nothing starts until Record is clicked (or Enter is pressed). **Record full screen** in the tray menu
   starts straight away.
2. A small dark bar by the area shows the time, how many details are being hidden, two switches and Stop. A thin red
   line marks the area. Neither shows up in the video (or in screenshots). Drag the bar to move it.
   - **Faces** turns face blurring off and on; **Text** does the same for names, emails, phone and card numbers, IP
     addresses and the Keywords to hide. Lit with a tick is on. A switch counts from the moment it's clicked: what was already
     recorded keeps what it had (the unblurred picture is never kept, so blur can't be taken off afterwards, only
     added in review). They start as Settings says; switching here doesn't change Settings.
   - With both off nothing is blurred, not even what changed and hasn't been checked yet.
3. Stop with the bar, the shortcut again, or **Stop recording** in the tray menu. After a moment (the last frames still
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

Settings › General › Screen recording also has the shortcut, the two privacy switches, and a warning when the shortcut
can't work on this PC (no keyboard hook, the same keys as another shortcut, keys another app has claimed, or Remote
Desktop, which may keep PrtScn keys on the computer you're sitting at). The frame rate is 15 per second
(`RecordFps` in settings.json; 5 to 30).

The setting is `ScreenRecording` in settings.json. While recording was a test it was `ExperimentalRecording`; that name
is still read (so a choice made in a test copy carries over) and never written.

### A test copy

To try a change without touching the installed copy, build a test copy (`-p:TestBuild=true`, see Code below) and run it
as `SecureScreenshot-RecordingTest.exe`:

1. Quit the copy of Secure Screenshot that's running (right-click the tray icon, then Exit). Both copies share one
   "already running" lock, so the test copy can't start while the other one runs; it will say so if you try.
2. Run the test copy. It uses the same settings file, so your Keywords to hide carry over.
3. When you're done: Exit the test copy from its tray icon and start your usual copy again. It puts the "Start with
   Windows" entry back to itself as it always does (the test copy never touches that entry, and never updates itself).

## How it works

Running OCR and the face detector on every frame is far too slow (a scan of a 1080p frame takes a few hundred ms), so:

- **Capture** (`ScreenFrameSource`): GDI BitBlt of the area, like screenshots, at the chosen frame rate, without the
  pointer. Each frame is fingerprinted (`FrameHash`): every pixel row is cut into 16 px strips with a 64-bit hash each,
  and every 16 × 16 tile gets a hash made from its 16 strips. Tiles tell what changed in place; strips can be lined up
  at any height, so they tell where things went when they moved.
- **Keyframes** (`ScreenRecorder`): whenever the detectors are free, the newest frame is scanned with the same code as
  screenshots (`PersonalInfo.ScanAsync`: OCR, the personal-info rules, the Keywords, `FaceFinder`). Scans run back to
  back while the screen changes; a frame identical to the last keyframe reuses its findings instead (a still screen
  costs almost nothing). Text and faces are both always looked for, whatever the switches say, so switching one back
  on is covered from that moment.
- **Judging each frame** (`VideoPrivacy`): a frame is held back until the keyframes 1.5 s after it have been scanned,
  then, against each keyframe it's judged by:
  - **moves** first: rows of the frame are looked up in the keyframe (every 4th strip column, every 3rd row), and the
    vertical shifts that at least 8 rows agree on are how parts of the screen moved: a page scrolling under a fixed
    header gives two, "not moved" and the scroll. Up to 4 besides "not moved" are followed;
  - whatever the keyframes either side of it found is blurred **where it is in this frame**: everywhere the tiles
    under it, moved by one of the moves, show what the keyframe had there. Every such place, not just the best fit: a
    page can show the same thing twice (one test card number on several rows, the same avatar down a list), and a line
    half under a header that stays put has fewer tiles left to match than a whole copy of it further down, so covering
    only the best fit once left that half readable. If it's nowhere to be seen it's kept where it was only if something changed
    there that no move explains (text being typed); otherwise that spot now shows something else a keyframe checked,
    and blurring it would only lag behind the scroll (which is what it used to do);
  - text found in keyframes from 1 s before to 1.5 s after it is blurred the same way, so an email being typed is
    hidden before it's long enough to be recognised;
  - anything found earlier or later stays blurred for as long as the frame shows it exactly, moved or not ("sticky"),
    which rides out OCR missing a word now and then;
  - a tile counts as checked if it shows what one of the two keyframes around the frame showed, where it was or moved,
    and no tile around it (2 tiles) is something that keyframe never showed, and no OCR line it belongs to is broken
    up (partly changed, or partly moved differently; lines are widened by two line heights each side, since whether
    something is a card number depends on its neighbours);
  - everything else is something no detector has seen, and gets a heavy blur (20 px blocks). When more than 55% of the
    frame is like that (switching windows, scrolling faster than the scans keep up), the whole frame is blurred.
- **Cut-off lines** (`CutLines`): a line of text cut off by the top or bottom of the frame, or by a bar across it that
  the page scrolls under (a fixed header or footer), is easy for a person to read but not for OCR, which drops the
  letters whose tops are cut (the @ first). Each keyframe finds them from the pixels (ink in the row next to the edge,
  ending within 64 rows), and they get the heavy blur whatever OCR made of them, followed as they scroll but never
  over the bar that cut them. While a page scrolls fast every line is cut off for a moment somewhere; on a slow PC the
  keyframes either side may only ever see it cut, which is how such lines used to leak.
- **Faces.** YuNet (the face detector screenshots use) runs on every keyframe, a few times a second. A face found is
  covered with the Shield blur, made once from that keyframe: a face that hasn't changed, or has only scrolled, keeps
  the same blur in later keyframes, so a video never shows many different random blurs of one face that could be
  averaged back towards it. Between keyframes a face is blurred wherever the frame still shows it, moved or not. A
  face that moves by itself (someone shifting in a video call) changes its tiles, so it gets the heavy blur until the
  next keyframe finds it where it is now; one that appears gets the heavy blur until a keyframe sees it. A face that
  scrolls half under a header that stays put is too little for YuNet to find, so the blur from a keyframe that saw it
  whole (up to 8 s before or 1.5 s after) is drawn on the rows that still show it, and not over the header.
- **Blur** (`FrameRedactor`): text gets the screenshot blur, as strong as for the whole line also when only part of it
  is in the frame, faces their Shield blur (drawn as far down as they've scrolled), unchecked areas and cut-off lines
  the heavy blur. The pointer is drawn on top afterwards.
- **Switches**: the bar's Faces and Text switches are kept as a timeline; each frame uses what was on when it was
  captured, not when it's written (which is a second or two later).
- **Encoding** (`Mp4Writer`): Media Foundation's sink writer, H.264 High profile, about 0.2 bit per pixel per frame;
  a hardware encoder if Windows offers one, otherwise Microsoft's software encoder. Areas bigger than 3840 × 2160 are
  scaled down to fit.
- **The bar and border** (`RecordingBar`) are left out of all captures with `WDA_EXCLUDEFROMCAPTURE` and never take
  the focus.

### Trade-offs

- **Blur too much rather than too little.** Anything that changed since the last check is blurred until a check has
  seen it: typing, hover effects, a ticking clock and a playing video look blurry while they move. Scrolling is
  followed (up and down), so only what scrolls into view is blurred until it's checked; scrolling faster than the
  scans can keep up, sideways scrolling, zooming and smooth-scrolled pages that redraw text slightly differently at
  each position still blur until they settle. A still screen is sharp again after one check (well under a second for a
  1080p screen on a typical PC).
- **Delay and memory.** Frames wait about 1.5 s plus a scan before they're blurred and encoded, so they're held in
  memory: about 250 MB for a 1080p screen at 15 fps. There's a 640 MB cap; past it, frames are written early with only
  what's known so far (still blurred the strict way, just without the head start on half-typed text), and on very
  large screens some frames are skipped.
- **CPU.** While the screen keeps changing, OCR and face detection run back to back on one core, even with both
  switches off (so they're ready when switched back on). 30 fps mostly costs encoding and memory, not more scanning.
  Following moves costs a few milliseconds a frame (looking rows up in each keyframe with findings near it).
- **Same detection as screenshots, no better.** What a screenshot of a frame wouldn't hide, the video won't either
  (for example a card number OCR misreads). Text typed more slowly than 1.5 s ahead of being recognisable shows its
  first letters before then. A Shield-blurred face keeps its outline and colours, as in screenshots. A line of text cut
  off by an edge is blurred whatever it says (see Cut-off lines); a face cut off by the edge of the recorded area and
  never shown whole (the top of a head) isn't found, as in a screenshot of the same area. Once it has been seen whole,
  its blur follows it out of view.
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

`Recording/` holds all of it; `RecordingPlugin` is the one class the rest of the app talks to. Outside it:
`AppSettings` (7 settings, and the old setting name), `TrayApp` (menu items, hotkey, tooltip, "busy" for updates, stop
on exit, the one-time notification), `CaptureOverlay.Record.cs` (the Record button and picking) plus two lines in
`CaptureOverlay.Input.cs` and `Toolbar.Insert`, `SettingsForm.BuildRecording`, and
`PersonalInfo.ScanAsync` (the existing scan, also returning the OCR lines and any
face-detection error; `FindAsync` is unchanged for screenshots).

`-p:TestBuild=true` (the `TEST_BUILD` constant) makes a copy for trying things: it never writes the "Start with
Windows" entry, never checks for or installs updates (so it isn't counted as a copy in use either), says "test copy" in
the tray tooltip, and refuses to start while another copy runs. The test copy was published with:

    dotnet publish src\LiteShot\LiteShot.csproj -c Release -o <folder> -p:TestBuild=true -p:SelfContained=true
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none

## Checks

`tests/LiteShot.Harness`:

- `--recording` (also in the full run): the frame-judging rules on their own; the setting (on by default, the old name
  read and never written); Settings with recording off and on (the how-to line and Start recording); the capture
  screen with no Record button while it's off and one just before Copy and Save while it's on;
  then a 4.4 s synthetic clip (800 × 480, a made-up name, email, a test card number that passes the Luhn check, a
  keyword, an email typed mid-clip, a scroll, a moving box, and an AI-generated face from `Faces/site`) recorded
  through the real recorder, decoded again with Media Foundation and checked frame by frame: OCR reads none of the
  details, each one's area keeps at most a small share of its detail, a still face keeps the same blur, and ordinary
  text is readable once the screen is still. Writes `41-recording.mp4` and `42-recording-frames.png` (frames next to
  what was on screen).
- `--recording` also scrolls a support inbox (fixed header, 40 rows) up and down through the real recorder: an
  800 × 480 clip at 750 px a second, and a full-HD one at 2250 px a second (a quick flick of the wheel), each checked
  frame by frame for readable details, and the full-HD one again without following the scroll, which must leave
  clearly fewer ordinary lines sharp. Text that OCR can't read while it's flush against the header (Windows OCR skips
  it) is still covered from keyframes that saw it lower down. 2026-12-18: no leaks in four runs; 97% of ordinary lines
  sharp at 2250 px/s following the scroll against 42–44% without.
- `--recording` also checks review: the clip loads and plays; a whole-clip box over the header and a box from 1 to 2 s
  land in the kept file at exactly those frames; Discard leaves no file; trimming to 1–3 s keeps exactly those frames;
  closing the window keeps the recording.
- `--try-page <url> [stills folder]`: the website's practice page (`/try`) in Google Chrome (app window, throwaway
  profile, kept on top), recorded for 14 s with a scroll halfway, reviewed with boxes over the address and account rows
  (which nothing finds on its own), kept, and checked frame by frame with OCR and face detail; then Discard on a copy.
  Shows a browser window for about half a minute; needs the site's dev server.
- `--try-scroll <url>`: the practice page in Chrome, scrolled up and down quickly with the mouse wheel (eight notches
  each way, three times) while recording, once following the scroll and once not. Each video frame is matched to the
  screen grab it came from and checked with OCR and face detail; leaks are saved next to what the screen showed.
  2026-12-13: following the scroll, nothing readable and no face with its features in 32 checked frames (111 face
  checks), 55% of the page left sharp while scrolling against 35% without.
- `--review-stress <mp4> [rounds]`: the review window's Keep over and over, with exceptions printed rather than shown
  (Keep once closed the window from a pool thread, which could throw while a control was being created).
- `--live-recording`: the same scene in a real window, recorded through GDI, with a magenta window that's left out of
  captures placed inside the area; checks no magenta reaches the video. Shows windows on screen for a few seconds and
  needs an unlocked screen.

## A Mac version would need

The Mac app already has the pieces for single images (ScreenCaptureKit, Vision OCR and face detection,
`LiteShotCore/PersonalInfo.swift`). Recording would need: an `SCStream` for continuous frames (it can exclude the app's
own bar window directly), the keyframe and tile logic above ported to Swift in `LiteShotCore`, `AVAssetWriter` with an
H.264 input and a pixel-buffer adaptor, a Swift port of the Shield blur (the Mac app doesn't have it yet) and the bar. Screen Recording permission
is already required for screenshots. It's a port of a few hundred lines plus testing on CI, not a small change.
