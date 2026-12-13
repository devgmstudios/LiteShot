# Writes server/public/guides.html and server/public/guides/*.html from one template, so every guide has the same
# head (title, description, canonical, OG/Twitter, robots, JSON-LD), nav, footer and download block as the site.
#   python tools/guides/make_guides.py server/public   then   node server/tools/stamp.mjs
# It overwrites every guide page; add a new guide's URL to server/public/sitemap.xml by hand.
import html, json, pathlib, sys

PUB = pathlib.Path(sys.argv[1])
SITE = 'https://securescreenshot.com'
DATE, DATE_TEXT = '2026-12-12', 'December 12, 2026'
CSP = ("default-src 'self'; img-src 'self' data: https://*.google-analytics.com https://*.googletagmanager.com; style-src 'self'; "
       "script-src 'self' https://*.googletagmanager.com; connect-src 'self' https://*.google-analytics.com "
       "https://*.analytics.google.com https://*.googletagmanager.com; base-uri 'none'; form-action 'none'")
OG = {
    'home': "Secure Screenshot: the same chat before and after, with names blurred on your PC.",
    'features': "Secure Screenshot's toolbars, every button named, over a chat window.",
    'compliance': "Share screenshots, not client data: a chat with names hidden on the PC.",
    'download': "The Secure Screenshot app icon, for Windows 10 and 11 and macOS 14 and later.",
}
a = lambda s: html.escape(s, quote=True)

GUIDES = [
    dict(slug='blur-names-in-a-screenshot', tag='Windows',
         card='Names, emails, and phone and card numbers blurred as you capture, found on your PC.',
         h1='How to blur names in a screenshot on Windows',
         title='How to blur names in a screenshot on Windows — Secure Screenshot',
         desc='Blur names, email addresses and phone and card numbers in a Windows screenshot automatically, on your PC, with the free Secure Screenshot. Nothing is uploaded.',
         og_desc='Press PrtScn and drag: names and personal details are blurred on your PC before you copy or save. Step by step.',
         og='home', crumb='Blur names in a screenshot'),
    dict(slug='blur-faces-in-a-screenshot', tag='Windows and Mac',
         card='One key covers every face with an oval blur: video calls, team pages, photos.',
         h1='How to blur faces in a screenshot',
         title='How to blur faces in a screenshot — Secure Screenshot',
         desc='Blur every face in a screenshot with one key. Secure Screenshot finds faces on your computer and covers each with an oval blur. Free for Windows and Mac.',
         og_desc='Press F and every face in your screenshot is covered with an oval blur, found on your computer. Step by step.',
         og='features', crumb='Blur faces in a screenshot'),
    dict(slug='hide-card-numbers-in-a-screenshot', tag='Windows and Mac',
         card='Card and phone numbers are hidden for you; account numbers take two keys, or one setting for good.',
         h1='How to hide card and account numbers before you share a screenshot',
         title='Hide card and account numbers in a screenshot — Secure Screenshot',
         desc='Card and phone numbers are blurred automatically on your computer; account numbers you cover in two keys or add as keywords. Step by step, for Windows and Mac.',
         og_desc='What Secure Screenshot hides on its own, what it doesn\'t, and how to cover account numbers before you share.',
         og='compliance', crumb='Hide card and account numbers'),
    dict(slug='redact-a-screenshot-on-mac', tag='Mac beta',
         card='Emails, phone and card numbers and faces pixelated as you capture, with macOS\'s own recognition.',
         h1='How to redact a screenshot on a Mac',
         title='How to redact a screenshot on a Mac — Secure Screenshot',
         desc='Hide emails, phone and card numbers and faces in a Mac screenshot automatically, with the text and face recognition built into macOS. Free beta, macOS 14+.',
         og_desc='Press ⌘⇧9 and drag: emails, phone and card numbers and faces are pixelated on your Mac before you copy. Step by step.',
         og='download', crumb='Redact a screenshot on a Mac'),
]
BY = {g['slug']: g for g in GUIDES}
url = lambda slug: f'{SITE}/guides/{slug}'


def k(*keys):
    return ' '.join(f'<kbd>{x}</kbd>' for x in keys)


def img(name, w, h, alt, small=None, sizes=None):
    extra = ''
    if small:
        extra = f' srcset="/img/shots/{name}-{small}.webp {small}w, /img/shots/{name}.webp {w}w" sizes="{sizes}"'
    return f'<img src="/img/shots/{name}.webp"{extra} alt="{a(alt)}" width="{w}" height="{h}" loading="lazy">'


NAMES_BEFORE = "A chat thread with the names Sarah Johnson, Dr. Patel, Priya Patel, Marcus Lee, Wang Wei and Emma Davis readable."
NAMES_AFTER = "The same chat thread captured by Secure Screenshot, every name blurred and the messages still readable."
PAIR_SIZES = '(max-width: 640px) calc(100vw - 80px), 430px'
TOOLBAR = img('look-names', 1400, 1065, "Secure Screenshot's editor over a chat window with button names on. The right-hand toolbar has the drawing tools, then Hide info, Pixelate, Blur brush and Blur faces.")
FIND = img('find', 1400, 1149, "A chat window captured in Secure Screenshot with the find bar open: Patel is typed, 1 of 3, and the three places Patel appears are outlined in yellow.")

LEDE = {
    'blur-names-in-a-screenshot': "Secure Screenshot finds names, email addresses and phone and card numbers in what you capture, and blurs them before you copy or save. It reads the screen with the text recognition built into Windows, so nothing is uploaded to find them.",
    'blur-faces-in-a-screenshot': "Video calls, team pages, photos from an event: press F and Secure Screenshot covers every face it finds with an oval blur. Faces are found on your computer; nothing is uploaded.",
    'hide-card-numbers-in-a-screenshot': "Secure Screenshot blurs full card numbers and phone numbers on its own. Account numbers come in too many shapes to spot reliably, so those you mark yourself, once or for good. Here's how to do both.",
    'redact-a-screenshot-on-mac': "The Secure Screenshot beta for Mac pixelates emails, phone and card numbers, your own keywords and faces as you capture, using the text and face recognition built into macOS. Nothing is uploaded.",
}

BODY = {}

BODY['blur-names-in-a-screenshot'] = f'''
        <div class="answer"><p><b>In short:</b> install Secure Screenshot, switch on <b>Hide personal info</b> in Settings › Capture, then press {k('PrtScn')} and drag over what you want. Names and personal details are blurred before the screenshot leaves the editor. {k('H')} turns it on and off.</p></div>

        <h2>Steps</h2>
        <ol>
          <li><b>Install Secure Screenshot.</b> It's free and open source: get the installer or the portable .exe from the <a href="/download">download page</a>. It waits in the tray, by the clock.</li>
          <li><b>Switch on Hide personal info.</b> Right-click the tray icon, choose <b>Settings</b>, and under <b>Capture › Privacy</b> switch on <b>Hide personal info</b>. It stays on for every capture until you switch it off.</li>
          <li><b>Capture.</b> Press {k('PrtScn')}. The screen freezes and dims; click a window to take all of it, or drag over an area.</li>
          <li><b>Check, then copy or save.</b> A moment later the names and details are blurred, and a note says how many were hidden. Look it over, then press {k('Ctrl', 'C')} to copy or {k('Ctrl', 'S')} to save. If you copy before Secure Screenshot has finished looking, it finishes first, so nothing slips out.</li>
        </ol>

        <div class="shot-pair">
          <figure>{img('names-before', 810, 471, NAMES_BEFORE, 640, PAIR_SIZES)}<figcaption>Before: a team chat, every name readable.</figcaption></figure>
          <figure>{img('names-after', 810, 471, NAMES_AFTER, 640, PAIR_SIZES)}<figcaption>After: the names blurred, beside each message and inside the text.</figcaption></figure>
        </div>

        <h2>Just this once</h2>
        <p>You don't need the setting to hide names in one screenshot. In the editor, press {k('H')} or click <b>Hide info</b> on the toolbar. Secure Screenshot remembers it for your next captures; press {k('H')} again to switch it off and show everything.</p>
        <figure>{TOOLBAR}<figcaption>The privacy tools sit together on the right-hand toolbar: Hide info, Pixelate, Blur brush and Blur faces. Shown with button names on, under Settings › Capture › Easy to see.</figcaption></figure>

        <h2>What it finds</h2>
        <ul>
          <li><b>Names:</b> full names like “Sarah Johnson” or “John S.”, a title and a name like “Dr. Patel”, common first names and surnames, and names the page's layout gives away, such as the cells of a column headed Name or Customer. When it's unsure, it blurs.</li>
          <li><b>Email addresses</b> and <b>phone numbers</b>.</li>
          <li><b>Card numbers</b>, with or without spaces. See <a href="/guides/hide-card-numbers-in-a-screenshot">hiding card and account numbers</a> for what is and isn't caught.</li>
          <li><b>Faces</b>, each covered by an oval blur.</li>
          <li><b>Your keywords:</b> client names, fund names, project codes. Add them under Settings › Capture › Privacy › <b>Keywords to hide</b>, separated by commas.</li>
        </ul>

        <h2>If it misses something</h2>
        <p>No automatic search catches everything, so look over the screenshot before you send it. Then:</p>
        <ul>
          <li>Press {k('U')} for the blur brush and paint over anything still showing, or {k('B')} to pixelate an area.</li>
          <li>Add a name it doesn't know to <b>Keywords to hide</b>, and it's blurred on every capture from then on.</li>
          <li>Blurred something you want to keep? Click that blur and press {k('Delete')}.</li>
        </ul>

        <h2>Nothing is uploaded</h2>
        <p>Secure Screenshot reads the screen with the text recognition built into Windows, on your PC. A screenshot only leaves it if you upload it or use AI; the <a href="/privacy">privacy page</a> lists everything the app sends.</p>
        <p>On a Mac? The Mac beta hides emails, phone and card numbers and faces, but doesn't find names on its own yet. See <a href="/guides/redact-a-screenshot-on-mac">how to redact a screenshot on a Mac</a>.</p>'''

BODY['blur-faces-in-a-screenshot'] = f'''
        <div class="answer"><p><b>In short:</b> capture with {k('PrtScn')} ({k('⌘', '⇧', '9')} on a Mac), then press {k('F')} or click <b>Blur faces</b>. Every face it finds is covered. To bring one face back, click its blur and press {k('Delete')}.</p></div>

        <h2>Steps on Windows</h2>
        <ol>
          <li><b>Install Secure Screenshot</b> from the <a href="/download">download page</a>. It's free, and it waits in the tray.</li>
          <li><b>Capture.</b> Press {k('PrtScn')}, then click the window or drag over the area with the faces.</li>
          <li><b>Press {k('F')}</b>, or click <b>Blur faces</b> on the toolbar. Each face gets an oval Shield blur by <a href="https://faceprivacy.ai/blur/">FacePrivacy.ai</a>, sized to cover the head, including faces turned to the side.</li>
          <li><b>Copy or save</b> with {k('Ctrl', 'C')} or {k('Ctrl', 'S')}.</li>
        </ol>

        <div class="shot-pair">
          <figure>{img('call-before', 1620, 942, "A video call captured in Secure Screenshot before blurring: the presenter in the large view and four people in smaller tiles, every face visible.")}<figcaption>Before: a video call, every face showing.</figcaption></figure>
          <figure>{img('call-after', 1620, 942, "The same video call after Blur faces: every face covered by an oval blur, from the large speaker view to the small pictures in the list.")}<figcaption>After {k('F')}: every face covered, the small pictures in the list too.</figcaption></figure>
        </div>

        <h2>Steps on a Mac</h2>
        <ol>
          <li><b>Capture.</b> Press {k('⌘', '⇧', '9')} and drag over the area. (New to the Mac beta? <a href="/guides/redact-a-screenshot-on-mac">Here's how to set it up.</a>)</li>
          <li><b>Press {k('F')}</b>, or click <b>Blur faces</b>. Each face is covered with an oval of pixels, and a note says how many were found.</li>
          <li><b>Copy or save</b> with {k('⌘', 'C')} or {k('⌘', 'S')}.</li>
        </ol>

        <h2>Every capture, automatically</h2>
        <p><b>Hide personal info</b> covers faces too, along with emails and phone and card numbers (and names, on Windows). Switch it on under Settings › Capture › Privacy on Windows, or choose <b>Hide Personal Info</b> from the menu bar icon on a Mac. {k('H')} switches it on and off in the editor.</p>

        <h2>Faces it misses, and faces you want</h2>
        <ul>
          <li>Very small or half-hidden faces can be missed, so look before you send. {k('B')} pixelates any area you drag over; on Windows, {k('U')} paints with the blur brush.</li>
          <li>To show one face again, such as your own, click its blur and press {k('Delete')}.</li>
        </ul>

        <h2>Found on your computer</h2>
        <p>On Windows, faces are found by a face detector that runs on your PC (or by the one built into Windows, if it can't load). On a Mac, by Apple's Vision framework. The screenshot isn't uploaded to find them, and the <a href="/privacy">privacy page</a> lists everything the app ever sends.</p>'''

BODY['hide-card-numbers-in-a-screenshot'] = f'''
        <div class="answer"><p><b>In short:</b> switch on <b>Hide personal info</b> and capture: full card numbers and phone numbers are blurred for you. Cover an account number with Pixelate ({k('B')}), or add it to <b>Keywords to hide</b> so it's hidden in every capture.</p></div>

        <h2>What's hidden for you</h2>
        <ul>
          <li><b>Card numbers:</b> 13 to 19 digits, run together or in groups with spaces or dashes, that pass the check digit every card number carries. Order numbers and other long numbers that fail the check are left alone.</li>
          <li><b>Phone numbers</b> in the usual formats, with or without a country code.</li>
          <li><b>Email addresses</b>, faces, and on Windows, <b>names</b>.</li>
        </ul>
        <p>Not recognized on their own: bank account numbers, IBANs, routing and sort codes, policy, member and case numbers, and cards shown masked, like •••• 4242. Those come in too many shapes to spot reliably, so you cover them yourself. It takes two keys.</p>

        <h2>Steps</h2>
        <ol>
          <li><b>Switch on Hide personal info.</b> On Windows, right-click the tray icon and choose Settings › Capture › Privacy. On a Mac, click the menu bar icon and choose Hide Personal Info.</li>
          <li><b>Capture</b> with {k('PrtScn')} ({k('⌘', '⇧', '9')} on a Mac) and select the area. Card and phone numbers are blurred a moment later.</li>
          <li><b>Find the account numbers.</b> Not sure where a number appears? Press {k('Ctrl', 'F')} ({k('⌘', 'F')} on a Mac) and type part of it: every place it appears is outlined.</li>
          <li><b>Cover them.</b> Press {k('B')} and drag a box over each one to pixelate it. On Windows you can also press {k('U')} and paint over it with the blur brush.</li>
          <li><b>Copy or save.</b> What you copy or save is the covered picture.</li>
        </ol>
        <figure>{FIND}<figcaption>Find outlines every match on screen, so a number that appears in three places is covered in all three.</figcaption></figure>
        <figure>{TOOLBAR}<figcaption>Pixelate and the blur brush sit under Hide info on the right-hand toolbar. Windows, with button names on.</figcaption></figure>

        <h2>The same numbers every time</h2>
        <p>If you often share screenshots that show the same accounts, a fund's, a client's or your own, add each number to <b>Keywords to hide</b>: under Settings › Capture › Privacy on Windows, or in Settings… from the menu bar icon on a Mac. Type it the way it appears on screen, spaces included, and separate several with commas. From then on it's hidden in every capture while Hide personal info is on. Check the first capture to see it caught.</p>

        <h2>Before you send</h2>
        <p>Look over the whole screenshot, small print and edges included. Automatic hiding helps, but it can't know every number that matters to you. Everything is found on your computer, and the screenshot isn't uploaded to look; the <a href="/privacy">privacy page</a> lists what the app sends.</p>'''

BODY['redact-a-screenshot-on-mac'] = f'''
        <div class="answer"><p><b>In short:</b> install the Mac beta, choose <b>Hide Personal Info</b> from its menu bar icon, then press {k('⌘', '⇧', '9')} and drag. Emails, phone and card numbers, your keywords and faces are pixelated before you copy with {k('⌘', 'C')}.</p></div>

        <h2>Steps</h2>
        <ol>
          <li><b>Install the beta.</b> Download the .zip from the <a href="/download#mac">download page</a>, unzip it, drag Secure Screenshot to Applications and open it. macOS asks before opening an app from the web: choose <b>System Settings › Privacy &amp; Security › Open Anyway</b>.</li>
          <li><b>Allow Screen Recording</b> when macOS asks. Every screenshot app needs it.</li>
          <li><b>Turn on Hide Personal Info.</b> Click the Secure Screenshot icon in the menu bar and choose <b>Hide Personal Info</b>. It stays on until you turn it off.</li>
          <li><b>Capture.</b> Press {k('⌘', '⇧', '9')} and drag over the area. A moment later emails, phone and card numbers, your keywords and faces are pixelated, and a note says “Personal info hidden”.</li>
          <li><b>Cover anything else</b> with Pixelate: press {k('B')} and drag a box. {k('F')} covers faces on their own.</li>
          <li><b>Copy or save</b> with {k('⌘', 'C')} or {k('⌘', 'S')}.</li>
        </ol>

        <h2>Just this once</h2>
        <p>In the editor, press {k('H')} or click <b>Hide info</b> on the toolbar to pixelate personal details in this screenshot. Press {k('H')} again to take it off.</p>

        <h2>Names on a Mac</h2>
        <p>The Mac beta doesn't find names on its own yet; the Windows app does. Add the names you need hidden, clients or colleagues, to <b>Keywords to hide</b> in <b>Settings…</b> from the menu bar icon, separated by commas. Or pixelate them with {k('B')}.</p>

        <h2>Account numbers</h2>
        <p>Full card numbers are caught, but bank account numbers and other references aren't recognized on their own. Pixelate them with {k('B')}, or add the ones you see often to Keywords to hide. <a href="/guides/hide-card-numbers-in-a-screenshot">More on card and account numbers</a>.</p>

        <h2>Found on your Mac</h2>
        <p>Secure Screenshot reads text and finds faces with Apple's Vision framework, which runs on your Mac. A screenshot only leaves it if you upload it or use AI; the <a href="/privacy">privacy page</a> lists everything the app sends. Look over each screenshot before you share it: automatic hiding helps, but it can miss things.</p>'''


exec(open(pathlib.Path(__file__).with_name('more_guides.py'), encoding='utf-8').read())
exec(open(pathlib.Path(__file__).with_name('industry_guides.py'), encoding='utf-8').read())
exec(open(pathlib.Path(__file__).with_name('recording_guides.py'), encoding='utf-8').read())


def head(title, desc, og_desc, path, og, graph):
    canon = SITE + path
    ld = json.dumps({'@context': 'https://schema.org', '@graph': graph}, indent=2, ensure_ascii=False)
    ld = '\n'.join('  ' + line for line in ld.splitlines())
    return f'''<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>{a(title)}</title>
  <meta name="description" content="{a(desc)}">
  <meta http-equiv="Content-Security-Policy" content="{CSP}">
  <meta name="theme-color" content="#fafafa" media="(prefers-color-scheme: light)">
  <meta name="theme-color" content="#111113" media="(prefers-color-scheme: dark)">
  <link rel="canonical" href="{canon}">
  <meta name="robots" content="index, follow, max-image-preview:large">
  <meta property="og:type" content="article">
  <meta property="og:site_name" content="Secure Screenshot">
  <meta property="og:locale" content="en_US">
  <meta property="og:title" content="{a(title)}">
  <meta property="og:description" content="{a(og_desc)}">
  <meta property="og:url" content="{canon}">
  <meta property="og:image" content="{SITE}/img/og/{og}.png">
  <meta property="og:image:type" content="image/png">
  <meta property="og:image:width" content="1200">
  <meta property="og:image:height" content="630">
  <meta property="og:image:alt" content="{a(OG[og])}">
  <meta name="twitter:card" content="summary_large_image">
  <meta name="twitter:title" content="{a(title)}">
  <meta name="twitter:description" content="{a(og_desc)}">
  <meta name="twitter:image" content="{SITE}/img/og/{og}.png">
  <meta name="twitter:image:alt" content="{a(OG[og])}">
  <link rel="icon" href="/favicon.ico" sizes="any">
  <link rel="apple-touch-icon" href="/img/apple-touch-icon.png">
  <link rel="icon" type="image/png" sizes="256x256" href="/img/icon-256.png">
  <link rel="manifest" href="/site.webmanifest">
  <link rel="stylesheet" href="/styles.css">
  <script src="/boot.js"></script>
  <script src="/app.js" defer></script>
  <script type="application/ld+json">
{ld}
  </script>
</head>
<body class="sub">

  <header class="nav glass">
    <a class="brand" href="/"><img src="/img/icon-96.webp" alt="" width="30" height="30">Secure Screenshot</a>
    <nav class="nav-links" aria-label="Site">
      <a href="/#privacy">Privacy</a>
      <a href="/#how">How it works</a>
      <a href="/compliance">For compliance</a>
      <a href="/features">Features</a>
      <a href="/changelog">What's new</a>
    </nav>
    <a class="btn btn-primary" href="/download">Download</a>
  </header>
'''


FOOT = '''
  <footer class="wrap">
    <div class="foot">
      <span>© 2026 Devgm, LLC · MIT licensed</span>
      <nav aria-label="Footer">
        <a href="/features">Features</a>
        <a href="/guides">Guides</a>
        <a href="/compliance">For compliance teams</a>
        <a href="/download">Download</a>
        <a href="/changelog">What's new</a>
        <a href="https://github.com/devgmstudios/LiteShot">GitHub</a>
        <a href="/license">License</a>
        <a href="/privacy">Privacy policy</a>
      </nav>
    </div>
  </footer>
</body>
</html>
'''

DOWNLOAD = '''
    <section id="download" class="wrap">
      <div class="download glass reveal">
        <img src="/img/icon-256.webp" alt="" width="150" height="150" loading="lazy">
        <div>
          <h2>Get Secure Screenshot.</h2>
          <p class="section-lede tight">Free for Windows 10 and 11, and in beta for Mac. Open source, no account.</p>
          <div class="cta">
            <a class="btn btn-primary" href="/download/installer" data-download="msi"><svg class="icon"><use href="/icons.svg#i-download"/></svg><span data-label="msi">Windows installer</span></a>
            <a class="btn btn-glass glass" href="/download/portable" data-download="portable"><span data-label="portable">Portable .exe</span></a>
            <a class="btn btn-glass glass" href="/download#mac"><svg class="icon"><use href="/icons.svg#i-laptop"/></svg>Mac beta</a>
          </div>
          <p class="fine"><a href="/download">Checksums, VirusTotal reports and requirements</a> · <a href="/features">Every feature</a></p>
        </div>
      </div>
    </section>
'''

ORG = {'@type': 'Organization', '@id': f'{SITE}/#org', 'name': 'Devgm, LLC', 'url': f'{SITE}/',
       'logo': {'@type': 'ImageObject', 'url': f'{SITE}/img/icon-256.png'}}


def crumbs(*items):
    return {'@type': 'BreadcrumbList', 'itemListElement': [
        {'@type': 'ListItem', 'position': i + 1, 'name': n, 'item': u} for i, (n, u) in enumerate(items)]}


def card(g, level):
    return (f'<a class="guide-card glass" href="/guides/{g["slug"]}"><span class="guide-tag">{g["tag"]}</span>'
            f'<{level}>{a(g["h1"])}</{level}><p>{a(g["card"])}</p><span class="more">Read the guide →</span></a>')


def write(rel, text):
    path = PUB / rel
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding='utf-8', newline='\n')
    print('wrote', rel, len(text))


for g in GUIDES:
    path = f'/guides/{g["slug"]}'
    date, date_text = g.get('date', (DATE, DATE_TEXT))
    graph = [
        crumbs(('Secure Screenshot', f'{SITE}/'), ('Guides', f'{SITE}/guides'), (g['crumb'], url(g['slug']))),
        {'@type': 'TechArticle', '@id': f'{url(g["slug"])}#article', 'headline': g['h1'], 'description': g['desc'],
         'url': url(g['slug']), 'mainEntityOfPage': url(g['slug']), 'image': f'{SITE}/img/og/{g["og"]}.png',
         'datePublished': date, 'dateModified': date, 'inLanguage': 'en', 'proficiencyLevel': 'Beginner',
         'author': {'@type': 'Organization', 'name': 'Devgm, LLC', 'url': f'{SITE}/'}, 'publisher': ORG,
         'about': {'@id': f'{SITE}/#app'}},
    ]
    others = '\n        '.join(card(BY[o], 'h3') for o in RELATED[g['slug']])
    page = head(g['title'], g['desc'], g['og_desc'], path, g['og'], graph) + f'''
  <main>
    <section class="wrap page-hero guide-hero">
      <p class="kicker"><a href="/guides">Guides</a></p>
      <h1 class="page-title">{a(g['h1'])}</h1>
      <p class="lede">{LEDE[g['slug']]}</p>
      <p class="guide-meta">{g.get('meta') or (g['tag'] if g['tag'] != 'Windows' else 'Windows 10 and 11')} · Updated <time datetime="{date}">{date_text}</time></p>
    </section>
    <section class="wrap">
      <article class="glass prose guide">{BODY[g['slug']]}
      </article>
    </section>
    <section class="wrap more-guides">
      <h2>More guides</h2>
      <div class="guide-list three">
        {others}
      </div>
    </section>
{DOWNLOAD}  </main>
''' + FOOT
    write(f'guides/{g["slug"]}.html', page)

# The index.
title = 'Screenshot guides for Windows and Mac — Secure Screenshot'
desc = 'Step-by-step guides for Windows and Mac: blur names, faces and numbers in screenshots and screen recordings, capture a window or a long page, and share.'
og_desc = 'Blur names, faces and numbers, capture a window or a long page, copy text, pin and share. Short guides for Windows and Mac.'
graph = [
    crumbs(('Secure Screenshot', f'{SITE}/'), ('Guides', f'{SITE}/guides')),
    {'@type': 'CollectionPage', '@id': f'{SITE}/guides#page', 'name': 'Secure Screenshot guides', 'description': desc,
     'url': f'{SITE}/guides', 'inLanguage': 'en', 'publisher': ORG,
     'mainEntity': {'@type': 'ItemList', 'itemListElement': [
         {'@type': 'ListItem', 'position': i + 1, 'url': url(g['slug']), 'name': g['h1']} for i, g in enumerate(GUIDES)]}},
]
assert sorted(sum((slugs for _, slugs in GROUPS), [])) == sorted(BY), 'every guide in exactly one group'
groups = '\n'.join(f'''    <section class="wrap guide-group">
      <h2>{a(title)}</h2>
      <div class="guide-list">
        {chr(10).join('        ' + card(BY[s], 'h3') for s in slugs).lstrip()}
      </div>
    </section>''' for title, slugs in GROUPS)
page = head(title, desc, og_desc, '/guides', 'features', graph).replace('<meta property="og:type" content="article">', '<meta property="og:type" content="website">') + f'''
  <main>
    <section class="wrap page-hero">
      <p class="kicker">Guides</p>
      <h1 class="page-title">Screenshots, step by step.</h1>
      <p class="lede">Short, step-by-step guides for Secure Screenshot on Windows and Mac: hiding names, faces and numbers before a screenshot or a screen recording leaves your computer, capturing, marking up and sharing it, and how support, healthcare, finance, HR and school teams use it.</p>
    </section>
{groups}
{DOWNLOAD}  </main>
''' + FOOT
write('guides.html', page)
