# Third batch: tips and "Where this helps" for every task guide, and five pages by team. Loaded by make_guides.py.
SUPPORT, HEALTH, FINANCE, HR, SCHOOLS = ('/guides/screenshots-for-customer-support', '/guides/screenshots-for-healthcare',
                                         '/guides/screenshots-for-finance-and-accounting', '/guides/screenshots-for-hr-and-recruiting',
                                         '/guides/screenshots-for-teachers-and-schools')


def where(*items):
    lis = '\n'.join(f'          <li><b>{who}:</b> {what} <a href="{href}">{label} →</a></li>' for who, what, href, label in items)
    return f'''

        <h2>Where this helps</h2>
        <ul>
{lis}
        </ul>'''


def tips(*items, title='Good to know'):
    lis = '\n'.join(f'          <li>{t}</li>' for t in items)
    return f'''

        <h2>{title}</h2>
        <ul>
{lis}
        </ul>'''


EXTRA = {
    'blur-names-in-a-screenshot': tips(
        'Select only what you need. A smaller area means less to hide and less to check.',
        f'Hide personal info stays on between captures. When a screenshot should show names, press {k("H")} to switch it off, and again to switch it back on.',
        'Names inside pictures are read like any other text, but small, faint or handwritten names can be missed.',
        title='Tips') + where(
        ('Customer support', 'escalate a ticket or chat without the customer\'s name and email in it.', SUPPORT, 'Screenshots for customer support'),
        ('HR and recruiting', 'post a hiring pipeline in a team channel without candidates\' names.', HR, 'Screenshots for HR and recruiting'),
        ('Teachers', 'ask IT about a gradebook problem without showing students\' names.', SCHOOLS, 'Screenshots for teachers and schools')),
    'blur-faces-in-a-screenshot': tips(
        'Faces in profile pictures and avatars count as faces too; tiny ones are the easiest to miss.',
        'A blurred face can still be recognized from a name label under it. Hide personal info blurs names too (on Windows); on a Mac, pixelate the label with B.',
        title='Tips') + where(
        ('Healthcare', 'report a problem with a telehealth call without the patient on camera.', HEALTH, 'Screenshots for healthcare'),
        ('HR and recruiting', 'note an interview call\'s settings without the candidate\'s face.', HR, 'Screenshots for HR and recruiting'),
        ('Teachers', 'share a video lesson in a newsletter without students\' faces.', SCHOOLS, 'Screenshots for teachers and schools')),
    'hide-card-numbers-in-a-screenshot': where(
        ('Finance and accounting', 'ask about a statement line without the card or client details.', FINANCE, 'Screenshots for finance and accounting'),
        ('Customer support', 'send an order screen to billing without the customer\'s card number.', SUPPORT, 'Screenshots for customer support')),
    'redact-a-screenshot-on-mac': tips(
        'Hide Personal Info stays on until you turn it off from the menu bar icon or press H in the editor.',
        'Pixelate covers the area you drag with large blocks; drag a little wider than the text so no edge of it shows.',
        f'Need names hidden every time? Add them to Keywords to hide; the <a href="/guides/blur-client-names-in-screenshots">keywords guide</a> shows how they match.',
        title='Tips') + where(
        ('Customer support', 'share a chat with the customer\'s email and phone number hidden.', SUPPORT, 'Screenshots for customer support'),
        ('Finance and accounting', 'send a dashboard with card numbers and client codes hidden.', FINANCE, 'Screenshots for finance and accounting')),
    'mark-up-a-screenshot': tips(
        f'Numbered steps ({k("N")}) read better than lots of arrows when you\'re explaining a process.',
        'Drawings are part of the picture once you copy or save it, so check spelling before you send.',
        f'A box ({k("R")}) or a highlight ({k("M")}) points at something without covering it; to hide something, pixelate it with {k("B")} instead.',
        title='Tips') + where(
        ('Customer support', 'reply to a customer with numbered steps to the setting they need.', SUPPORT, 'Screenshots for customer support'),
        ('Teachers', 'make a quick how-to for students: where to find homework, how to hand it in.', SCHOOLS, 'Screenshots for teachers and schools')),
    'find-text-on-screen': tips(
        'Find only searches what you captured. If the text is further down a long page, take a scrolling screenshot first.',
        'Text in pictures, videos and remote desktops can be found too, as long as it\'s clear enough to read.',
        title='Tips') + where(
        ('Finance and accounting', 'find every place a client\'s number appears before you cover it.', FINANCE, 'Screenshots for finance and accounting'),
        ('Customer support', 'find a customer\'s name in a long thread before you send it on.', SUPPORT, 'Screenshots for customer support')),
    'copy-text-from-a-screenshot': where(
        ('Customer support', 'copy an error code from a remote session or a customer\'s picture into a ticket.', SUPPORT, 'Screenshots for customer support'),
        ('Finance and accounting', 'copy figures out of a viewer that won\'t let you select them. Check the numbers before you use them.', FINANCE, 'Screenshots for finance and accounting'),
        ('Teachers', 'copy text from a slide in a recorded lesson into your notes.', SCHOOLS, 'Screenshots for teachers and schools')),
    'pin-a-screenshot-on-top': tips(
        'A pin is a picture: it doesn\'t update when the window you captured changes. Capture again for fresh numbers.',
        'Pins stay on your screen only; nothing is saved or shared until you copy, save or upload.',
        'Sharing your screen in a meeting? Close pins with private details first, since everyone sees them.',
        title='Tips') + where(
        ('Finance and accounting', 'keep last month\'s figures beside the sheet you\'re filling in.', FINANCE, 'Screenshots for finance and accounting'),
        ('Customer support', 'keep a customer\'s settings in view while you write the reply.', SUPPORT, 'Screenshots for customer support')),
    'share-a-screenshot-with-a-private-link': tips(
        'Choose 1 hour when the person will look straight away; a shorter life means less time for the link to travel.',
        'Hide personal info before you upload: the link shows exactly what you uploaded.',
        'Check whether your organization allows sharing through outside services before you use links for work screenshots.',
        title='Tips') + where(
        ('Customer support', 'send an engineer a screenshot by link that\'s gone by tomorrow.', SUPPORT, 'Screenshots for customer support'),
        ('HR and recruiting', 'share a pipeline view with a hiring manager, names blurred, for the length of a meeting.', HR, 'Screenshots for HR and recruiting')),
    'screenshot-a-single-window': tips(
        'Capturing one window leaves out everything around it: other tabs, notifications, the patient list or the inbox behind it.',
        'Menus and tooltips stay open, because the screen freezes the moment you press PrtScn.',
        title='Tips') + where(
        ('Healthcare', 'capture just the error message, not the patient list behind it.', HEALTH, 'Screenshots for healthcare'),
        ('Customer support', 'capture just the ticket, without your other customers\' chats beside it.', SUPPORT, 'Screenshots for customer support')),
    'blur-client-names-in-screenshots': where(
        ('Finance and accounting', 'client codes, fund names and deal names hidden in every dashboard you capture.', FINANCE, 'Screenshots for finance and accounting'),
        ('Customer support', 'your biggest accounts and partner brands hidden from screenshots you send outside the team.', SUPPORT, 'Screenshots for customer support'),
        ('HR and recruiting', 'a confidential role or team name hidden until it\'s announced.', HR, 'Screenshots for HR and recruiting')),
    'take-a-scrolling-screenshot': tips(
        'Close cookie banners and chat pop-ups before you start; they can get in the way of the page.',
        'Pages that change as you scroll, like live feeds, may stitch unevenly. Check the result before you send it.',
        title='Tips') + where(
        ('Customer support', 'a whole chat thread in one picture for an escalation.', SUPPORT, 'Screenshots for customer support'),
        ('Finance and accounting', 'a long statement or report in one image.', FINANCE, 'Screenshots for finance and accounting'),
        ('Teachers', 'a whole gradebook page, names blurred, for a question to IT.', SCHOOLS, 'Screenshots for teachers and schools')),
}
for slug, extra in EXTRA.items():
    BODY[slug] += extra

TEAM_TAG = 'Windows and Mac'
TEAMS = [
    dict(slug='screenshots-for-customer-support', tag=TEAM_TAG, meta='Windows and Mac',
         card='Tickets, chats and CRM screens without the customer\'s details.',
         h1='Screenshots for customer support teams',
         title='Screenshots for customer support teams — Secure Screenshot',
         desc='Share tickets, chats and CRM screens without the customer\'s details: names, emails, and phone and card numbers blurred on your computer as you capture.',
         og_desc='Tickets, chats and CRM screens, shared without the customer\'s name, email or card number. How support teams use Secure Screenshot.',
         og='home', crumb='Customer support'),
    dict(slug='screenshots-for-healthcare', tag=TEAM_TAG, meta='Windows and Mac',
         card='Schedules, portals and telehealth calls with fewer patient details in view.',
         h1='Screenshots for healthcare teams',
         title='Screenshots for healthcare teams — Secure Screenshot',
         desc='Keep patient names and faces out of screenshots of schedules, portals and telehealth calls, blurred on your computer as you capture. Windows and Mac.',
         og_desc='Schedules, portals and telehealth calls, shared with fewer patient details in view. How healthcare teams use Secure Screenshot.',
         og='features', crumb='Healthcare'),
    dict(slug='screenshots-for-finance-and-accounting', tag=TEAM_TAG, meta='Windows and Mac',
         card='Dashboards, statements and client screens without client details.',
         h1='Screenshots for finance and accounting teams',
         title='Screenshots for finance and accounting — Secure Screenshot',
         desc='Share dashboards, statements and client screens without client details: names, emails, card and phone numbers blurred, client codes added as keywords.',
         og_desc='Dashboards, statements and client screens, shared without client names, card numbers or client codes.',
         og='compliance', crumb='Finance and accounting'),
    dict(slug='screenshots-for-hr-and-recruiting', tag=TEAM_TAG, meta='Windows and Mac',
         card='Pipelines, interview calls and org charts without candidates\' details.',
         h1='Screenshots for HR and recruiting teams',
         title='Screenshots for HR and recruiting teams — Secure Screenshot',
         desc='Share candidate pipelines, interview calls and org charts without names, emails, phone numbers or faces, blurred on your computer as you capture.',
         og_desc='Pipelines, interview calls and org charts, shared without candidates\' names, contact details or faces.',
         og='home', crumb='HR and recruiting'),
    dict(slug='screenshots-for-teachers-and-schools', tag=TEAM_TAG, meta='Windows and Mac',
         card='Class lists, gradebooks and video lessons without students\' names or faces.',
         h1='Screenshots for teachers and schools',
         title='Screenshots for teachers and schools — Secure Screenshot',
         desc='Share class lists, gradebooks and video lessons without students\' names or faces, blurred on your computer as you capture. Free for Windows and Mac.',
         og_desc='Class lists, gradebooks and video lessons, shared without students\' names or faces. How schools use Secure Screenshot.',
         og='features', crumb='Teachers and schools'),
]

TEAM_LEDE = {
    'screenshots-for-customer-support': "Support teams screenshot all day: a ticket for an engineer, a chat for a colleague, a CRM screen for a bug report. Secure Screenshot blurs the customer's details as you capture, so the screenshot shows the problem, not the person.",
    'screenshots-for-healthcare': "Clinic and practice staff screenshot schedules for colleagues, portal errors for IT and settings for vendors. Secure Screenshot blurs names, contact details and faces as you capture, on your computer, so fewer patient details end up in a screenshot by accident.",
    'screenshots-for-finance-and-accounting': "Finance teams screenshot dashboards for reviews, statements for questions and client screens for support tickets. Secure Screenshot blurs names, emails, and card and phone numbers as you capture, plus the client and fund names you add yourself.",
    'screenshots-for-hr-and-recruiting': "Recruiters and HR teams screenshot candidate pipelines for hiring managers, interview calls for notes and org charts for new starters. Secure Screenshot blurs names, emails, phone numbers and faces as you capture.",
    'screenshots-for-teachers-and-schools': "Teachers screenshot gradebooks for colleagues, class lists for IT and video lessons for parents. Secure Screenshot blurs students' names and faces as you capture, so you can share the screen without sharing the students.",
}


def link(slug, text):
    return f'<a href="/guides/{slug}">{text}</a>'


CHECK = 'Look over every screenshot before you send it. Automatic hiding can miss unusual names, small or faint text and tiny faces.'
MAC_NAMES = 'On a Mac, names aren\'t found on their own yet: pixelate them with ' + k('B') + ', or add the ones you see often to Keywords to hide.'

TEAM_BODY = {}

TEAM_BODY['screenshots-for-customer-support'] = f'''
        <div class="answer"><p><b>In short:</b> switch on <b>Hide personal info</b> once, add your biggest accounts to <b>Keywords to hide</b>, and every ticket or chat you capture has the customer's name, email, and phone and card numbers blurred before you paste it anywhere.</p></div>

        <h2>What support teams share</h2>
        <ul>
          <li>Tickets and chat threads, to escalate a problem or ask a colleague.</li>
          <li>CRM, order and billing screens, for bug reports and handovers.</li>
          <li>Step-by-step replies that show a customer where a setting is.</li>
        </ul>

        <h2>What to hide on them</h2>
        <ul>
          <li><b>Customer names and email addresses</b>, blurred for you (names on Windows).</li>
          <li><b>Phone and card numbers</b>, blurred for you.</li>
          <li><b>Faces</b> in profile pictures and on video calls.</li>
          <li><b>Account names and partner brands:</b> add the ones you see often to Keywords to hide.</li>
          <li><b>Order numbers and account IDs</b> aren't recognized on their own: pixelate them with {k('B')} when the person you're sending to doesn't need them.</li>
        </ul>
        <div class="shot-pair">
          <figure>{img('names-before', 810, 471, NAMES_BEFORE, 640, PAIR_SIZES)}<figcaption>A chat as it is on screen.</figcaption></figure>
          <figure>{img('names-after', 810, 471, NAMES_AFTER, 640, PAIR_SIZES)}<figcaption>The same chat captured with Hide personal info on.</figcaption></figure>
        </div>

        <h2>What helps</h2>
        <ul>
          <li>{link('blur-names-in-a-screenshot', 'Hide personal info')}: names, emails, phone and card numbers blurred on every capture.</li>
          <li>{link('blur-client-names-in-screenshots', 'Keywords to hide')}: account and brand names you choose.</li>
          <li>{link('mark-up-a-screenshot', 'Arrows, labels and numbered steps')} for replies that show the way.</li>
          <li>{link('take-a-scrolling-screenshot', 'Scrolling capture')} for a whole chat thread in one picture.</li>
          <li>{link('share-a-screenshot-with-a-private-link', 'Private links')} that delete themselves within 24 hours.</li>
        </ul>

        <h2>Step by step: escalate a ticket to engineering</h2>
        <ol>
          <li><b>Once:</b> switch on Hide personal info, and add your largest accounts to Keywords to hide (Windows: Settings › Capture › Privacy).</li>
          <li><b>Capture the ticket.</b> Press {k('PrtScn')} and click the ticket's window ({link('screenshot-a-single-window', 'just that window')}, not your other chats).</li>
          <li><b>Check the blurs.</b> Pixelate the order number with {k('B')} if engineering doesn't need it.</li>
          <li><b>Point at the problem.</b> {k('A')} for an arrow at the error, {k('T')} for a short note.</li>
          <li><b>Send it.</b> {k('Ctrl', 'C')} and paste it into the engineering channel, or {k('Ctrl', 'D')} for a link that deletes itself.</li>
        </ol>

        <h2>Good to know</h2>
        <ul>
          <li>{CHECK}</li>
          <li>Sending a how-to to a customer? Make sure no other customer's details are in it.</li>
          <li>{MAC_NAMES}</li>
        </ul>'''

TEAM_BODY['screenshots-for-healthcare'] = f'''
        <div class="answer"><p><b>In short:</b> switch on <b>Hide personal info</b> and capture only the part of the screen you need. Names, phone numbers, emails and faces are blurred as you capture; pixelate anything else, like record numbers, with {k('B')}.</p></div>

        <h2>What healthcare teams share</h2>
        <ul>
          <li>Schedules and patient lists, to ask a colleague about a booking.</li>
          <li>Errors in portals and record systems, for IT and vendors.</li>
          <li>Telehealth call problems, for whoever looks after the video platform.</li>
          <li>Training material that shows how to use a system.</li>
        </ul>

        <h2>What to hide on them</h2>
        <ul>
          <li><b>Patient names</b> on schedules, lists and portals: blurred for you on Windows. {MAC_NAMES}</li>
          <li><b>Phone numbers and email addresses</b>, blurred for you.</li>
          <li><b>Faces</b> on telehealth calls: press {k('F')}, or let Hide personal info cover them.</li>
          <li><b>Record numbers, dates of birth and room numbers</b> aren't recognized on their own: pixelate them with {k('B')}, or leave them out by selecting a smaller area.</li>
        </ul>
        <figure>{CAPTURE}<figcaption>Point at a window and click to capture just that window, not what's open behind it.</figcaption></figure>

        <h2>What helps</h2>
        <ul>
          <li>{link('screenshot-a-single-window', 'Capturing one window')}, so the list behind it stays out.</li>
          <li>{link('blur-names-in-a-screenshot', 'Hide personal info')} and {link('blur-faces-in-a-screenshot', 'Blur faces')}.</li>
          <li>{link('find-text-on-screen', 'Find')}, to see every place a name appears before you send.</li>
          <li>{link('mark-up-a-screenshot', 'Arrows and labels')} for training material.</li>
        </ul>

        <h2>Step by step: report a scheduling-system error to IT</h2>
        <ol>
          <li><b>Once:</b> switch on Hide personal info (Windows: Settings › Capture › Privacy; Mac: the menu bar icon).</li>
          <li><b>Capture only the error.</b> Press {k('PrtScn')} and click the error message's window, or drag over just the part IT needs.</li>
          <li><b>Check.</b> Names and numbers are blurred; pixelate record numbers or dates of birth with {k('B')}.</li>
          <li><b>Point at the problem</b> with an arrow ({k('A')}) and a short note ({k('T')}).</li>
          <li><b>Send it the way your organization allows.</b> {k('Ctrl', 'C')} and paste it into the approved channel.</li>
        </ol>

        <h2>Good to know</h2>
        <ul>
          <li>Secure Screenshot helps keep details out of screenshots. It doesn't replace your organization's rules for patient information or its training: follow them, and check every screenshot before you send it.</li>
          <li>Private links put the screenshot on file.securescreenshot.com, encrypted. Check whether your organization allows outside services before you use them.</li>
          <li>Everything Secure Screenshot finds, it finds on your computer: nothing is uploaded to look. The <a href="/privacy">privacy page</a> lists what the app sends.</li>
        </ul>'''

TEAM_BODY['screenshots-for-finance-and-accounting'] = f'''
        <div class="answer"><p><b>In short:</b> add your client codes and fund names to <b>Keywords to hide</b>, switch on <b>Hide personal info</b>, and capture as usual. Names, emails, and card and phone numbers are blurred for you; cover account numbers with {k('B')}.</p></div>

        <h2>What finance teams share</h2>
        <ul>
          <li>Dashboards and reports, for reviews and status updates.</li>
          <li>Statements, invoices and ledgers, in questions to colleagues.</li>
          <li>Client portals and CRM screens, in support tickets.</li>
        </ul>

        <h2>What to hide on them</h2>
        <ul>
          <li><b>Client names and emails</b>, blurred for you (names on Windows).</li>
          <li><b>Card numbers and phone numbers</b>, blurred for you.</li>
          <li><b>Client codes, fund and deal names:</b> add them to Keywords to hide once.</li>
          <li><b>Bank account numbers, IBANs and reference numbers</b> aren't recognized on their own: pixelate them with {k('B')}, or add the ones you see often as keywords. {link('hide-card-numbers-in-a-screenshot', 'More on card and account numbers')}.</li>
        </ul>
        <figure>{MARKUP}<figcaption>A dashboard with an arrow and a label, ready for a review.</figcaption></figure>

        <h2>What helps</h2>
        <ul>
          <li>{link('blur-client-names-in-screenshots', 'Keywords to hide')} for client codes, funds and deals.</li>
          <li>{link('find-text-on-screen', 'Find')}, to cover a number everywhere it appears.</li>
          <li>{link('take-a-scrolling-screenshot', 'Scrolling capture')} for long statements.</li>
          <li>{link('pin-a-screenshot-on-top', 'Pins')} to keep figures beside the sheet you're working in.</li>
          <li>The <a href="/compliance">page for finance and compliance teams</a>.</li>
        </ul>

        <h2>Step by step: ask a colleague about a statement line</h2>
        <ol>
          <li><b>Once:</b> add client codes to Keywords to hide and switch on Hide personal info.</li>
          <li><b>Capture the statement.</b> Press {k('PrtScn')} and drag over the part you're asking about; press {k('S')} for a long one.</li>
          <li><b>Cover the account number.</b> {k('Ctrl', 'F')} and type part of it, then pixelate each match with {k('B')}.</li>
          <li><b>Point at the line</b> with an arrow ({k('A')}) and your question ({k('T')}).</li>
          <li><b>Copy it</b> with {k('Ctrl', 'C')} and paste it into the message.</li>
        </ol>

        <h2>Good to know</h2>
        <ul>
          <li>Card numbers shown masked, like •••• 4242, are left as they are.</li>
          <li>{CHECK}</li>
          <li>Secure Screenshot helps keep client details out of screenshots; it doesn't replace your firm's rules for handling them.</li>
        </ul>'''

TEAM_BODY['screenshots-for-hr-and-recruiting'] = f'''
        <div class="answer"><p><b>In short:</b> switch on <b>Hide personal info</b> and capture as usual: candidates' names, emails and phone numbers, and faces, are blurred before the screenshot leaves the editor.</p></div>

        <h2>What HR and recruiting teams share</h2>
        <ul>
          <li>Hiring pipelines, as a status update for a team channel.</li>
          <li>Candidate profiles and interview calls, for notes or a problem with the platform.</li>
          <li>Org charts and team pages, for new starters.</li>
          <li>Errors in HR systems, for IT.</li>
        </ul>

        <h2>What to hide on them</h2>
        <ul>
          <li><b>Candidate and employee names</b>, blurred for you on Windows, including the cells of a column headed Name. {MAC_NAMES}</li>
          <li><b>Emails and phone numbers</b>, blurred for you.</li>
          <li><b>Faces</b> on interview calls and in profile photos.</li>
          <li><b>Salaries and employee IDs</b> aren't recognized on their own: pixelate them with {k('B')}.</li>
          <li><b>A confidential role or team name:</b> add it to Keywords to hide until it's announced.</li>
        </ul>
        <div class="shot-pair">
          <figure>{img('call-before', 1620, 942, "A video call before blurring: the presenter in the large view and four people in smaller tiles, every face visible.")}<figcaption>A video call as it is on screen.</figcaption></figure>
          <figure>{img('call-after', 1620, 942, "The same video call after Blur faces: every face covered by an oval blur.")}<figcaption>After {k('F')}: every face covered.</figcaption></figure>
        </div>

        <h2>What helps</h2>
        <ul>
          <li>{link('blur-names-in-a-screenshot', 'Hide personal info')} for names and contact details.</li>
          <li>{link('blur-faces-in-a-screenshot', 'Blur faces')} for interview calls and photos.</li>
          <li>{link('blur-client-names-in-screenshots', 'Keywords to hide')} for confidential roles and teams.</li>
          <li>{link('share-a-screenshot-with-a-private-link', 'Private links')} that delete themselves after a meeting.</li>
        </ul>

        <h2>Step by step: post a pipeline update</h2>
        <ol>
          <li><b>Once:</b> switch on Hide personal info.</li>
          <li><b>Capture the pipeline.</b> Press {k('PrtScn')} and drag over the board; {k('S')} takes a long one in one picture.</li>
          <li><b>Check.</b> Names are blurred and the stages and counts still read; pixelate anything else with {k('B')}.</li>
          <li><b>Mark it up:</b> {k('N')} numbers the stages you want to talk about.</li>
          <li><b>Post it</b> with {k('Ctrl', 'C')}, or share a link that deletes itself with {k('Ctrl', 'D')} (1 hour, if you set it in Settings).</li>
        </ol>

        <h2>Good to know</h2>
        <ul>
          <li>{CHECK}</li>
          <li>Hiring managers who need names can see them in your hiring system; the screenshot doesn't have to carry them.</li>
          <li>Secure Screenshot helps keep personal details out of screenshots; it doesn't replace your organization's rules for candidate and employee data.</li>
        </ul>'''

TEAM_BODY['screenshots-for-teachers-and-schools'] = f'''
        <div class="answer"><p><b>In short:</b> switch on <b>Hide personal info</b> and capture as usual: students' names in class lists and gradebooks are blurred for you on Windows, and {k('F')} covers every face on a video class.</p></div>

        <h2>What teachers and schools share</h2>
        <ul>
          <li>Gradebooks and class lists, to ask IT or a colleague about a problem.</li>
          <li>Video lessons, for a newsletter or a how-to for parents.</li>
          <li>How-tos for students: where to find homework, how to hand it in.</li>
        </ul>

        <h2>What to hide on them</h2>
        <ul>
          <li><b>Students' names</b> in class lists and gradebooks: blurred for you on Windows, including the cells of a column headed Name. {MAC_NAMES}</li>
          <li><b>Faces</b> on video classes: press {k('F')}.</li>
          <li><b>Parents' emails and phone numbers</b>, blurred for you.</li>
          <li><b>Student ID numbers</b> aren't recognized on their own: pixelate them with {k('B')}.</li>
        </ul>
        <figure>{img('call-after', 1620, 942, "A video call captured in Secure Screenshot with every face covered by an oval blur, from the large view to the small pictures in the list.")}<figcaption>Every face covered with one key. A video class works the same way.</figcaption></figure>

        <h2>What helps</h2>
        <ul>
          <li>{link('blur-names-in-a-screenshot', 'Hide personal info')} for names and contact details.</li>
          <li>{link('blur-faces-in-a-screenshot', 'Blur faces')} for video classes.</li>
          <li>{link('mark-up-a-screenshot', 'Numbered steps and labels')} for how-tos.</li>
          <li>{link('take-a-scrolling-screenshot', 'Scrolling capture')} for a whole gradebook page.</li>
        </ul>

        <h2>Step by step: make a how-to for students</h2>
        <ol>
          <li><b>Once:</b> switch on Hide personal info.</li>
          <li><b>Capture the page</b> students will use: press {k('PrtScn')} and click its window.</li>
          <li><b>Check</b> that no student's name or face is showing; pixelate anything left with {k('B')}.</li>
          <li><b>Number the steps</b> with {k('N')}, and add a short label to each with {k('T')}.</li>
          <li><b>Copy it</b> with {k('Ctrl', 'C')} and paste it into your class page.</li>
        </ol>

        <h2>Good to know</h2>
        <ul>
          <li>{CHECK}</li>
          <li>Secure Screenshot helps keep students' details out of screenshots; it doesn't replace your school's rules for sharing them.</li>
          <li>Secure Screenshot is free, with no ads and no account, and it doesn't need an internet connection to hide names and faces.</li>
        </ul>'''

RELATED.update({
    'screenshots-for-customer-support': ['blur-names-in-a-screenshot', 'mark-up-a-screenshot', 'share-a-screenshot-with-a-private-link'],
    'screenshots-for-healthcare': ['screenshot-a-single-window', 'blur-faces-in-a-screenshot', 'blur-names-in-a-screenshot'],
    'screenshots-for-finance-and-accounting': ['hide-card-numbers-in-a-screenshot', 'blur-client-names-in-screenshots', 'find-text-on-screen'],
    'screenshots-for-hr-and-recruiting': ['blur-faces-in-a-screenshot', 'blur-names-in-a-screenshot', 'blur-client-names-in-screenshots'],
    'screenshots-for-teachers-and-schools': ['blur-faces-in-a-screenshot', 'mark-up-a-screenshot', 'take-a-scrolling-screenshot'],
})
GROUPS.append(('By team', [t['slug'] for t in TEAMS]))

GUIDES.extend(TEAMS)
BY.update({g['slug']: g for g in TEAMS})
LEDE.update(TEAM_LEDE)
BODY.update(TEAM_BODY)
