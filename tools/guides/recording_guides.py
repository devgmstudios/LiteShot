# Screen recording (Windows 1.3.0). Loaded by make_guides.py after industry_guides.py.
REC = [
    dict(slug='blur-a-screen-recording', tag='Windows',
         card='Record an area or a window with names, numbers and faces blurred in every frame, then review it.',
         h1='How to record your screen with names and faces blurred',
         title='How to blur names and faces in a screen recording — Secure Screenshot',
         desc='Record your screen on Windows with names, emails, phone and card numbers and faces blurred in every frame, on your PC. Review, trim, then keep an MP4. Free.',
         og_desc='Select an area, click Record: personal details and faces are blurred in every frame, on your PC. Step by step.',
         og='features', crumb='Blur a screen recording', date=('2026-12-13', 'December 13, 2026')),
]

REVIEW = img('record-review', 1400, 1125, "Secure Screenshot's review window after a recording of a video call and a chat: every face and every name, email, phone and card number is blurred, and a dashed box marks an extra blur. Underneath are Play, a scrubber, Blur an area, Discard and Keep.")

REC_LEDE = {
    'blur-a-screen-recording': "Secure Screenshot records an area of your screen, a window or the whole screen, and blurs names, email addresses, phone and card numbers, your own keywords and faces in every frame before the video is saved. It all runs on your PC, and you watch the recording back before you keep it.",
}

REC_BODY = {}

REC_BODY['blur-a-screen-recording'] = f'''
        <div class="answer"><p><b>In short:</b> press {k('PrtScn')}, click a window or drag over an area, then click the red <b>Record</b> button next to Copy and Save. Click <b>Stop</b> on the small bar when you're done, look the recording over, and click <b>Keep</b>. {k('Ctrl', 'Shift', 'PrtScn')} opens the same screen, ready to record.</p></div>

        <h2>Steps</h2>
        <ol>
          <li><b>Get Secure Screenshot 1.3 or later.</b> It's free: get it from the <a href="/download">download page</a>, or update the copy you have under Settings › General › <b>Check for updates</b>.</li>
          <li><b>Select what to record.</b> Press {k('PrtScn')}. The screen freezes; click a window to record just that window, or drag over an area.</li>
          <li><b>Click Record.</b> It's the red dot next to Copy and Save. A thin red line marks the area, and a small dark bar shows the time, how many details are being hidden, and Stop. Neither the line nor the bar is in the video.</li>
          <li><b>Show what you need to.</b> Scroll, type, switch tabs. Anything new on screen stays blurred until it has been checked, so it can look blurry while it moves and sharpens a moment after it stops.</li>
          <li><b>Stop.</b> Click <b>Stop</b> on the bar, press the shortcut again, or choose <b>Stop recording</b> in the tray menu. After a moment the recording opens in the review window.</li>
          <li><b>Review, then keep.</b> Play it back and check it. Click <b>Keep</b> to save it as an MP4 in your screenshots folder, or <b>Discard</b> to delete it. Closing the window keeps it too.</li>
        </ol>

        <figure>{REVIEW}<figcaption>The review window, after recording the <a href="/try">practice page</a>: faces and details blurred in every frame, and an extra box drawn with Blur an area.</figcaption></figure>

        <h2>What gets blurred</h2>
        <ul>
          <li><b>Names, email addresses, phone and card numbers, and IP addresses</b>, found the same way as in a screenshot, including an email address while it's still being typed.</li>
          <li><b>Your keywords:</b> client names, project codes, anything you've added to <b>Keywords to hide</b> in Settings.</li>
          <li><b>Faces</b>, each covered with the same oval Shield blur as in screenshots, which follows the face as the page scrolls.</li>
        </ul>
        <p>The <b>Faces</b> and <b>Text</b> switches on the recording bar turn either kind of blur off or on, from the moment you click them. What was already recorded keeps the blur it had.</p>

        <h2>Blur something it missed</h2>
        <p>No automatic search catches everything, so watch the recording before you share it. In the review window:</p>
        <ul>
          <li>Press {k('B')} or click <b>Blur an area</b>, then drag a box over what should be hidden. A new box covers the whole recording.</li>
          <li>To blur only part of it, click the box, move to a frame and choose <b>From here</b> or <b>To here</b>. {k('Delete')} removes the box.</li>
          <li>A box stays where you draw it. If what's under it moves, draw a box over each place it goes.</li>
          <li>Trim the start and the end with {k('I')} and {k('O')}. Space plays and pauses; the arrow keys step one frame.</li>
        </ul>

        <h2>Good to know</h2>
        <ul>
          <li><b>No sound.</b> Recordings are video only, since spoken names can't be blurred.</li>
          <li><b>Nothing is uploaded.</b> Windows' own text recognition and video encoder and the app's face finder do the work, on your PC. Until you click Keep, the recording waits in a temporary folder, already blurred.</li>
          <li><b>Windows only for now.</b> The Mac beta doesn't record yet.</li>
          <li>Text or a face cut off by the edge of the area, and never fully inside it, isn't found, just as in a screenshot.</li>
          <li>To turn recording off or change its shortcut, open Settings › General › <b>Screen recording</b>.</li>
        </ul>

        <h2>Try it first</h2>
        <p>The <a href="/try">practice page</a> has a video call with AI-generated faces, a chat and a customer record, all made up and always changing. Record it and scroll around to see what gets blurred.</p>'''

RELATED.update({
    'blur-a-screen-recording': ['blur-faces-in-a-screenshot', 'blur-names-in-a-screenshot', 'screenshot-a-single-window'],
})
GROUPS[0][1].insert(2, 'blur-a-screen-recording')

GUIDES.extend(REC)
BY.update({g['slug']: g for g in REC})
LEDE.update(REC_LEDE)
BODY.update(REC_BODY)
