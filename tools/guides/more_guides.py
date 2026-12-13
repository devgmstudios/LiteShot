# The second batch of guides: tasks other than hiding things. Loaded by make_guides.py after the first four.
MORE = [
    dict(slug='mark-up-a-screenshot', tag='Windows and Mac',
         card='Arrows, boxes, labels and numbered steps, each one key away.',
         h1='How to add arrows and text to a screenshot',
         title='How to add arrows and text to a screenshot — Secure Screenshot',
         desc='Add arrows, boxes, text labels and numbered steps to a screenshot in seconds, each with a one-letter key. Free for Windows and Mac, nothing to upload.',
         og_desc='Press PrtScn, drag, then A for an arrow and T for a label. Every tool is one key away. Step by step.',
         og='features', crumb='Add arrows and text to a screenshot'),
    dict(slug='find-text-on-screen', tag='Windows and Mac',
         card='Search any app for a word, even ones with no search of their own.',
         h1='How to find a word on your screen, in any app',
         title='How to find text on screen in any app — Secure Screenshot',
         desc='Search any window for a word, even apps with no search of their own. Secure Screenshot reads the screen on your computer and outlines every match.',
         og_desc='Capture the screen, press Ctrl F and type: every match is outlined, read on your computer. Step by step.',
         og='features', crumb='Find text on screen'),
    dict(slug='copy-text-from-a-screenshot', tag='Windows and Mac',
         card='Take the text out of images, videos and apps that won\'t let you select it.',
         h1='How to copy text from a screenshot',
         title='How to copy text from a screenshot (OCR) — Secure Screenshot',
         desc='Copy the text out of any part of your screen: images, videos, apps that won\'t let you select it. Read on your computer, offline. Free for Windows and Mac.',
         og_desc='Capture the text, press Ctrl Shift C, paste it anywhere. Read on your computer, offline. Step by step.',
         og='features', crumb='Copy text from a screenshot'),
    dict(slug='pin-a-screenshot-on-top', tag='Windows and Mac',
         card='Keep a screenshot floating above your other windows while you work.',
         h1='How to pin a screenshot on top of your other windows',
         title='Pin a screenshot on top of other windows — Secure Screenshot',
         desc='Keep a screenshot floating above every window while you work: a design beside your code, numbers beside an email. Zoom, fade or click through it.',
         og_desc='Press Ctrl T and the screenshot floats above every window. Zoom, fade, rotate or click through it. Step by step.',
         og='features', crumb='Pin a screenshot on top'),
    dict(slug='share-a-screenshot-with-a-private-link', tag='Windows and Mac',
         card='Encrypted before it leaves your computer, and gone within 24 hours.',
         h1='How to share a screenshot with a link that deletes itself',
         title='Share a screenshot with a self-deleting link — Secure Screenshot',
         desc='Send a screenshot as a private link: encrypted on your computer before upload, the key only in the link, deleted within 24 hours. Windows and Mac.',
         og_desc='Press Ctrl D: the screenshot is encrypted on your computer, uploaded, and the link copied. It deletes itself within 24 hours.',
         og='home', crumb='Share a screenshot with a private link'),
    dict(slug='screenshot-a-single-window', tag='Windows and Mac',
         card='Point at a window and click once. No cropping afterwards.',
         h1='How to screenshot just one window',
         title='How to screenshot just one window — Secure Screenshot',
         desc='Capture exactly one window with one click: Secure Screenshot outlines the window under the pointer, so there\'s nothing to crop. Free for Windows and Mac.',
         og_desc='Press PrtScn, point at a window, click once. Exactly that window, nothing to crop. Step by step.',
         og='features', crumb='Screenshot one window'),
    dict(slug='blur-client-names-in-screenshots', tag='Windows and Mac',
         card='Add client, fund or project names once; they\'re blurred in every capture.',
         h1='How to blur client and project names in every screenshot',
         title='Blur client and project names in screenshots — Secure Screenshot',
         desc='Add client, fund or project names once and Secure Screenshot blurs them in every screenshot you take, on your computer. Free for Windows and Mac.',
         og_desc='Type your client and project names into Keywords to hide once; every capture blurs them. Step by step.',
         og='compliance', crumb='Blur client and project names'),
    dict(slug='take-a-scrolling-screenshot', tag='Windows and Mac',
         card='A whole long page, chat or sheet in one image, scrolled for you.',
         h1='How to take a scrolling screenshot of a long page',
         title='How to take a scrolling screenshot — Secure Screenshot',
         desc='Capture a whole long page, chat or document in one image: Secure Screenshot scrolls it for you and stitches the parts together. Free for Windows and Mac.',
         og_desc='Press PrtScn, point at what scrolls and press S: it scrolls by itself and stitches one tall image. Step by step.',
         og='features', crumb='Take a scrolling screenshot'),
]

MORE_LEDE = {
    'mark-up-a-screenshot': "Press PrtScn, drag over what you want, and the drawing tools are already beside it. Every tool has a one-letter key, and anything you draw can be moved, recolored or resized afterwards.",
    'find-text-on-screen': "Some things can't be searched: a remote desktop, a video, a picture of a document, an app with no search box. Capture the screen and press Ctrl F: Secure Screenshot reads it with the text recognition built into your computer and outlines every match.",
    'copy-text-from-a-screenshot': "Text in a picture, a video, an error message or an app that won't let you select it: capture it and press Ctrl Shift C. Secure Screenshot reads it with the text recognition built into your computer and puts it on the clipboard.",
    'pin-a-screenshot-on-top': "A pinned screenshot floats above every window, so a design can sit next to your code, or the numbers next to the email you're writing. Drag it anywhere; it stays on top until you close it.",
    'share-a-screenshot-with-a-private-link': "Ctrl D encrypts the screenshot on your computer, uploads it to file.securescreenshot.com and copies a link. The key that opens it is only in that link, so nobody else can see it, us included, and it deletes itself after the time you chose: 24 hours at most.",
    'screenshot-a-single-window': "No cropping afterwards: press PrtScn, point at a window and click. Secure Screenshot outlines the window under the pointer, so you know exactly what you'll get before you click.",
    'blur-client-names-in-screenshots': "The names that matter most to you aren't in any list: clients, funds, deals, project code names. Add them to Keywords to hide once, and every capture blurs them wherever they appear, before you copy or save.",
    'take-a-scrolling-screenshot': "A web page, a long chat, a spreadsheet: press S and Secure Screenshot scrolls it for you, a little at a time, and stitches what it sees into one tall image. It works in web apps with a side menu too.",
}

MARKUP = img('markup', 1237, 951, "A Q3 dashboard marked up in Secure Screenshot: an arrow and a Best quarter yet! label pointing at revenue.")
CAPTURE = img('capture', 1332, 1062, "Secure Screenshot's capture screen: the desktop frozen and dimmed, and the chat window under the pointer outlined in blue with its size, 1200 by 930.")
PIN = img('pin', 1400, 983, "The Q3 KPI cards pinned as a floating screenshot above a chat window.")
SHARE = img('share', 1200, 875, "What a shared link opens: the screenshot on file.securescreenshot.com, decrypted in the browser, with Deletes in 23 h 59 min, Download and Copy image.")
BOTTOM_BAR = img('look-names', 1400, 1065, "Secure Screenshot's editor over a chat window with button names on. The bottom toolbar runs Scroll, Upload, Share, Search, Print, AI edit, Ask AI, Pin, Copy text, Find, Copy, Save and Close.")

MORE_BODY = {}

MORE_BODY['mark-up-a-screenshot'] = f'''
        <div class="answer"><p><b>In short:</b> capture with {k('PrtScn')} ({k('⌘', '⇧', '9')} on a Mac), press {k('A')} and drag to draw an arrow, press {k('T')} and click to type a label, then copy with {k('Ctrl', 'C')}. {k('Ctrl', 'Z')} undoes anything.</p></div>

        <h2>Steps</h2>
        <ol>
          <li><b>Capture.</b> Press {k('PrtScn')} and drag over the area, or click a window. The drawing tools appear down the right, the actions along the bottom.</li>
          <li><b>Point with an arrow.</b> Press {k('A')} and drag from where the arrow starts to the thing it points at.</li>
          <li><b>Add a label.</b> Press {k('T')}, click where the text goes and type. {k('Enter')} starts a new line; {k('Esc')} finishes.</li>
          <li><b>Frame or highlight.</b> {k('R')} draws a box, {k('E')} a circle, {k('M')} the highlighter, {k('L')} a straight line and {k('P')} the pen.</li>
          <li><b>Number the steps.</b> Press {k('N')}, then click each place in order: 1, 2, 3.</li>
          <li><b>Copy or save.</b> {k('Ctrl', 'C')} copies and {k('Ctrl', 'S')} saves ({k('⌘', 'C')} and {k('⌘', 'S')} on a Mac). {k('Enter')} copies too.</li>
        </ol>
        <figure>{MARKUP}<figcaption>An arrow ({k('A')}) and a label ({k('T')}) on a dashboard, ready to paste into a message.</figcaption></figure>

        <h2>Change it afterwards</h2>
        <ul>
          <li>Click anything you drew to pick it up again: drag it to move it, or choose another color while it's selected.</li>
          <li>{k('Delete')} removes it. {k('Ctrl', 'Z')} undoes and {k('Ctrl', 'Y')} redoes ({k('⌘', 'Z')} and {k('⇧', '⌘', 'Z')} on a Mac).</li>
        </ul>

        <h2>Colors, sizes and text</h2>
        <p>The <b>Color</b> button on the toolbar holds the colors and line sizes. On Windows there are thirteen colors plus any color you like, five sizes for every tool, and text in built-in fonts or your own, bold or italic, plain or with an outline, a label background or a shadow.</p>

        <h2>Not sure which button is which?</h2>
        <p>Turn on <b>Button names</b> and every toolbar button shows its name: under Settings › Capture › Easy to see on Windows, or from the menu bar icon on a Mac.</p>
        <p>Hiding something instead of pointing at it? {k('B')} pixelates any area you drag over, and <a href="/guides/blur-names-in-a-screenshot">Hide personal info</a> blurs names and numbers for you.</p>'''

MORE_BODY['find-text-on-screen'] = f'''
        <div class="answer"><p><b>In short:</b> press {k('PrtScn')}, drag over the area or click a window, then press {k('Ctrl', 'F')} ({k('⌘', 'F')} on a Mac) and type. Every match is outlined; {k('Enter')} steps through them.</p></div>

        <h2>Steps</h2>
        <ol>
          <li><b>Capture.</b> Press {k('PrtScn')} ({k('⌘', '⇧', '9')} on a Mac) and select the area or window you want to search.</li>
          <li><b>Open Find.</b> Press {k('Ctrl', 'F')}, or click <b>Find</b> on the bottom toolbar. On Windows, {k('F3')} works too.</li>
          <li><b>Type.</b> Every place it appears is outlined in yellow as you type, and the bar counts them: “1 of 3”.</li>
          <li><b>Step through.</b> {k('Enter')} goes to the next match; on Windows, {k('Shift', 'Enter')} goes back.</li>
          <li><b>Keep them marked</b>, if you like: {k('Ctrl', 'Enter')} on Windows, or <b>Highlight</b> on a Mac, marks every match with the highlighter, so they stay in the screenshot.</li>
        </ol>
        <figure>{FIND}<figcaption>“Patel” typed into Find: three matches outlined, the first of them current.</figcaption></figure>

        <h2>Smarter than exact matches</h2>
        <ul>
          <li><b>Any case, any accent:</b> “cafe” finds Café, and phrases work across words.</li>
          <li><b>Related words:</b> no “fish” on screen? Salmon, trout and tuna light up in blue instead. The word list is built in and works offline.</li>
        </ul>

        <h2>Read on your computer</h2>
        <p>The screen is read with the text recognition built into Windows, or Apple's Vision framework on a Mac. Nothing is uploaded to search it.</p>
        <p>Found what you were looking for? <a href="/guides/copy-text-from-a-screenshot">Copy the text out</a>, point at it with an <a href="/guides/mark-up-a-screenshot">arrow</a>, or press {k('B')} and drag to pixelate it.</p>'''

MORE_BODY['copy-text-from-a-screenshot'] = f'''
        <div class="answer"><p><b>In short:</b> press {k('PrtScn')}, drag over the text, then press {k('Ctrl', 'Shift', 'C')} ({k('⌘', '⇧', 'C')} on a Mac) or click <b>Copy text</b>. Paste it anywhere.</p></div>

        <h2>Steps</h2>
        <ol>
          <li><b>Capture the text.</b> Press {k('PrtScn')} ({k('⌘', '⇧', '9')} on a Mac) and drag over just the text you want. A tighter box means less to tidy up afterwards.</li>
          <li><b>Copy the text.</b> Press {k('Ctrl', 'Shift', 'C')}, or click <b>Copy text</b> on the bottom toolbar. A note says “Text copied”. On Windows it shows the start of the text, or tells you if there was none it could read.</li>
          <li><b>Paste it</b> wherever you need it with {k('Ctrl', 'V')} ({k('⌘', 'V')} on a Mac).</li>
        </ol>
        <figure>{BOTTOM_BAR}<figcaption>Copy text sits on the bottom toolbar, between Pin and Find. Shown with button names on.</figcaption></figure>

        <h2>Good to know</h2>
        <ul>
          <li>On Windows, text is read in the languages you've added to Windows. On a Mac, Apple's text recognition does the reading.</li>
          <li>Only need one word or number? <a href="/guides/find-text-on-screen">Find</a> shows where it is first.</li>
          <li>Small, blurry or stylized text reads less well; capture it larger if you can, by zooming the page first.</li>
        </ul>

        <h2>Offline, on your computer</h2>
        <p>The text is read on your computer and goes only to your clipboard. Nothing is uploaded, and the <a href="/privacy">privacy page</a> lists everything the app ever sends.</p>'''

MORE_BODY['pin-a-screenshot-on-top'] = f'''
        <div class="answer"><p><b>In short:</b> capture with {k('PrtScn')}, then press {k('Ctrl', 'T')} ({k('⌘', 'T')} on a Mac) or click <b>Pin</b>. The screenshot floats above every window. Double-click it to close it.</p></div>

        <h2>Steps</h2>
        <ol>
          <li><b>Capture.</b> Press {k('PrtScn')} ({k('⌘', '⇧', '9')} on a Mac) and select what you want to keep in view. Mark it up first if you like.</li>
          <li><b>Pin it.</b> Press {k('Ctrl', 'T')}, or click <b>Pin</b> on the bottom toolbar. The screenshot stays where it was, now floating above every window.</li>
          <li><b>Put it where you want it.</b> Drag it anywhere. Drag an edge or a corner to resize it; it keeps its shape.</li>
          <li><b>Close it</b> with a double-click ({k('Esc')} works too on a Mac).</li>
        </ol>
        <figure>{PIN}<figcaption>A row of KPI cards pinned above a chat window, so the numbers stay in view while you write.</figcaption></figure>

        <h2>What a pin can do</h2>
        <ul>
          <li><b>Zoom:</b> scroll over it.</li>
          <li><b>Fade:</b> {k('Ctrl')} and scroll on Windows, {k('⌥')} and scroll on a Mac.</li>
          <li><b>Click through:</b> {k('T')} lets clicks pass through to the window underneath. To make it clickable again, choose <b>Make pins clickable</b> from the tray menu (the menu bar icon on a Mac).</li>
          <li><b>Turn it around:</b> {k('R')} and {k('L')} rotate it, {k('H')} and {k('V')} flip it, and the arrow keys nudge it.</li>
          <li><b>Everything else:</b> right-click the pin.</li>
        </ul>
        <p>On Windows, <b>Close all pins</b> in the tray menu clears them in one go.</p>'''

MORE_BODY['share-a-screenshot-with-a-private-link'] = f'''
        <div class="answer"><p><b>In short:</b> capture with {k('PrtScn')}, press {k('Ctrl', 'D')} ({k('⌘', 'D')} on a Mac) or click <b>Upload</b>, and paste the link. It stops working after 24 hours, or sooner if you choose.</p></div>

        <h2>Steps</h2>
        <ol>
          <li><b>Capture</b> with {k('PrtScn')} ({k('⌘', '⇧', '9')} on a Mac). Mark it up, and <a href="/guides/blur-names-in-a-screenshot">hide anything personal</a>, before you upload.</li>
          <li><b>Upload it.</b> Press {k('Ctrl', 'D')}, or click <b>Upload</b> on the bottom toolbar. The screenshot is encrypted on your computer, uploaded, and the link is copied.</li>
          <li><b>Paste the link</b> into a chat or an email. Whoever opens it sees the screenshot, decrypted in their browser, with how long it has left, <b>Download</b> and <b>Copy image</b>.</li>
        </ol>
        <figure>{SHARE}<figcaption>What the link opens: the screenshot on file.securescreenshot.com, with the time it has left.</figcaption></figure>

        <h2>Choose how long it lasts</h2>
        <p>Links delete themselves after 1, 12 or 24 hours. Pick one under <b>Delete uploaded links after</b>: in Settings › Cloud &amp; AI on Windows, or in Settings… from the menu bar icon on a Mac.</p>

        <h2>Delete it sooner</h2>
        <p>Every link you made is listed under <b>Recent uploads</b> in the tray menu (the menu bar icon on a Mac), where <b>Delete now</b> removes it early. On Windows, <b>Copy link</b> and <b>Open in browser</b> are there too.</p>

        <h2>Post it</h2>
        <p>On Windows, the <b>Share</b> button posts the same private link to X, Facebook, Reddit, Pinterest or VK, or starts an email with it.</p>

        <h2>Who can open it</h2>
        <p>The screenshot is encrypted on your computer before it leaves, and the key lives only in the link, so file.securescreenshot.com can't open it. Anyone who has the link can, until it's deleted: send it only to people who should see the screenshot. The <a href="/privacy">privacy page</a> has the details.</p>'''

MORE_BODY['screenshot-a-single-window'] = f'''
        <div class="answer"><p><b>In short:</b> press {k('PrtScn')} ({k('⌘', '⇧', '9')} on a Mac), move the pointer over the window and click once. Then copy with {k('Ctrl', 'C')}.</p></div>

        <h2>Steps</h2>
        <ol>
          <li><b>Press {k('PrtScn')}.</b> Every screen freezes and dims, so menus and tooltips stay put.</li>
          <li><b>Point at the window.</b> The window under the pointer is outlined; on Windows its size in pixels shows beside it.</li>
          <li><b>Click once.</b> Exactly that window is selected, and the tools appear beside it.</li>
          <li><b>Adjust, if you need to.</b> Drag the selection's edges, or use the arrow keys: they move it a pixel at a time, and with {k('Shift')} they resize it.</li>
          <li><b>Copy or save</b> with {k('Ctrl', 'C')} or {k('Ctrl', 'S')} ({k('⌘', 'C')} and {k('⌘', 'S')} on a Mac).</li>
        </ol>
        <figure>{CAPTURE}<figcaption>The frozen, dimmed screen, with the chat window under the pointer outlined and its size, 1200 × 930, shown.</figcaption></figure>

        <h2>Other ways to capture</h2>
        <ul>
          <li><b>Any area:</b> drag instead of clicking.</li>
          <li><b>Everything on screen:</b> {k('Ctrl', 'A')} ({k('⌘', 'A')} on a Mac) selects it all.</li>
          <li><b>The full screen, saved straight away:</b> {k('Shift', 'PrtScn')} on Windows.</li>
          <li><b>The same area again:</b> {k('Ctrl', 'PrtScn')} on Windows reopens the area you used last.</li>
          <li><b>A page longer than the window:</b> see <a href="/guides/take-a-scrolling-screenshot">scrolling screenshots</a>.</li>
        </ul>
        <p>Using another key for screenshots? Change it under Settings › Shortcuts on Windows.</p>'''

MORE_BODY['blur-client-names-in-screenshots'] = f'''
        <div class="answer"><p><b>In short:</b> open Settings, type your words into <b>Keywords to hide</b>, separated by commas, and switch on <b>Hide personal info</b>. From then on, every capture blurs them.</p></div>

        <h2>Steps</h2>
        <ol>
          <li><b>Open Settings.</b> On Windows, right-click the tray icon, choose <b>Settings</b> and go to <b>Capture › Privacy</b>. On a Mac, choose <b>Settings…</b> from the menu bar icon.</li>
          <li><b>Add your keywords</b> to <b>Keywords to hide</b>, separated by commas: for example, <i>Acme Corp, Project Falcon</i>.</li>
          <li><b>Switch on Hide personal info.</b> Keywords are hidden whenever it's on, so it has to be.</li>
          <li><b>Capture as usual.</b> Each keyword is blurred wherever it appears, along with emails and phone and card numbers, and names on Windows.</li>
        </ol>
        <figure>{img('names-after', 810, 471, NAMES_AFTER, 640, '(max-width: 640px) calc(100vw - 80px), 810px')}<figcaption>Hide personal info at work. Your keywords are blurred the same way as these names.</figcaption></figure>

        <h2>How keywords match</h2>
        <ul>
          <li><b>Case doesn't matter:</b> “acme corp” hides ACME Corp.</li>
          <li><b>Inside longer text too:</b> “Falcon” is hidden in “Project Falcon Q3”, and inside longer words.</li>
          <li><b>Phrases</b> work across words on the same line.</li>
          <li>Each keyword needs at least two characters. Write it the way it appears on screen.</li>
        </ul>

        <h2>Check the first one</h2>
        <p>The screen is read with text recognition, so check your first capture to see each keyword caught. If one slips through, press {k('B')} and drag to pixelate it (on Windows, {k('U')} paints with the blur brush), and add the spelling it showed to your keywords.</p>

        <h2>Kept on your computer</h2>
        <p>Your keywords stay in Secure Screenshot's settings on your computer, and the screen is read there too. Nothing is uploaded to find them. For numbers, see <a href="/guides/hide-card-numbers-in-a-screenshot">hiding card and account numbers</a>.</p>'''

MORE_BODY['take-a-scrolling-screenshot'] = f'''
        <div class="answer"><p><b>In short:</b> press {k('PrtScn')}, point at the window that scrolls (or drag over just the part that scrolls), press {k('S')} and wait. It stops at the end of the page; then copy or save.</p></div>

        <h2>Steps</h2>
        <ol>
          <li><b>Scroll to where it should start</b>, usually the top of the page.</li>
          <li><b>Press {k('PrtScn')}</b> ({k('⌘', '⇧', '9')} on a Mac), then point at the window, or drag over just the part that scrolls: the chat, not the whole app around it.</li>
          <li><b>Press {k('S')}</b>, or click <b>Scroll</b> on the bottom toolbar. Secure Screenshot turns the mouse wheel over that area and takes a picture each time the page comes to rest. Keys and clicks are held back from the page meanwhile, so nothing gets clicked by accident.</li>
          <li><b>Let it finish.</b> It stops at the end of the page or at its height limit, or when you press {k('Esc')} or click.</li>
          <li><b>Check, then copy or save.</b> The long image opens in the editor; scroll with the mouse wheel to see all of it, mark it up, then {k('Ctrl', 'C')} or {k('Ctrl', 'S')}.</li>
        </ol>
        <figure>{BOTTOM_BAR}<figcaption>Scroll is the first button on the bottom toolbar. Shown with button names on.</figcaption></figure>

        <h2>On a Mac</h2>
        <p>It works the same way. The first time, macOS asks you to allow Secure Screenshot under <b>Accessibility</b>, which it needs to turn the wheel and hold back clicks.</p>

        <h2>Good to know</h2>
        <ul>
          <li>On Windows, <b>Scrolling capture</b> in the tray menu starts one too.</li>
          <li>Pages that keep loading more as you scroll stop at the height limit.</li>
          <li><a href="/guides/blur-names-in-a-screenshot">Hide personal info</a> works on the whole long page, not just the part you could see.</li>
        </ul>'''

# Three related guides at the foot of each page.
RELATED = {
    'blur-names-in-a-screenshot': ['blur-client-names-in-screenshots', 'blur-faces-in-a-screenshot', 'hide-card-numbers-in-a-screenshot'],
    'blur-faces-in-a-screenshot': ['blur-names-in-a-screenshot', 'share-a-screenshot-with-a-private-link', 'redact-a-screenshot-on-mac'],
    'hide-card-numbers-in-a-screenshot': ['blur-client-names-in-screenshots', 'blur-names-in-a-screenshot', 'share-a-screenshot-with-a-private-link'],
    'redact-a-screenshot-on-mac': ['blur-faces-in-a-screenshot', 'hide-card-numbers-in-a-screenshot', 'take-a-scrolling-screenshot'],
    'mark-up-a-screenshot': ['screenshot-a-single-window', 'pin-a-screenshot-on-top', 'blur-names-in-a-screenshot'],
    'find-text-on-screen': ['copy-text-from-a-screenshot', 'mark-up-a-screenshot', 'take-a-scrolling-screenshot'],
    'copy-text-from-a-screenshot': ['find-text-on-screen', 'pin-a-screenshot-on-top', 'screenshot-a-single-window'],
    'pin-a-screenshot-on-top': ['mark-up-a-screenshot', 'copy-text-from-a-screenshot', 'screenshot-a-single-window'],
    'share-a-screenshot-with-a-private-link': ['blur-names-in-a-screenshot', 'mark-up-a-screenshot', 'blur-faces-in-a-screenshot'],
    'screenshot-a-single-window': ['take-a-scrolling-screenshot', 'mark-up-a-screenshot', 'share-a-screenshot-with-a-private-link'],
    'blur-client-names-in-screenshots': ['blur-names-in-a-screenshot', 'hide-card-numbers-in-a-screenshot', 'share-a-screenshot-with-a-private-link'],
    'take-a-scrolling-screenshot': ['screenshot-a-single-window', 'find-text-on-screen', 'blur-names-in-a-screenshot'],
}

# The index, in two groups.
GROUPS = [
    ('Hide what shouldn\'t be shared', ['blur-names-in-a-screenshot', 'blur-faces-in-a-screenshot', 'hide-card-numbers-in-a-screenshot',
                                        'blur-client-names-in-screenshots', 'redact-a-screenshot-on-mac']),
    ('Capture, mark up and share', ['screenshot-a-single-window', 'take-a-scrolling-screenshot', 'mark-up-a-screenshot',
                                    'find-text-on-screen', 'copy-text-from-a-screenshot', 'pin-a-screenshot-on-top',
                                    'share-a-screenshot-with-a-private-link']),
]

GUIDES.extend(MORE)
BY.update({g['slug']: g for g in MORE})
LEDE.update(MORE_LEDE)
BODY.update(MORE_BODY)
