//! Finds text that looks like a person's name, so it can be blurred before a screenshot is shared. A port of the C#
//! app's NameFinder.cs. Looks for known first names, a first name followed by a capitalized word or initial ("Sarah
//! Johnson", "John S."), a title and a name ("Dr. Patel"), and common surnames next to a capitalized word ("Xiaoming
//! Zhang", "Zhang Wei"); names run on through particles and suffixes ("Robles de la Fuente", "Aumalo Jr"). Words
//! around a name give it away even when no list knows it ("emailed Maelis Ondrako", "Hi Oriel", "Darvin Kesselring
//! replied"). The page's layout finds the rest: the cells of a column headed "Name", "Customer", "Owner"…, and the other
//! rows of a list whose rows are names. It errs toward blurring.

use super::OcrWord;
use super::name_lists::{LISTS, NameLists};
use crate::geom::{Rect, RectF};

/// A span of words: (first index, word count).
pub type Span = (usize, usize);
/// A span of words in one of several lines: (line, first index, word count).
pub type LineSpan = (usize, usize, usize);

/// The padded area over words `start`…, clipped to the image; `None` if too small.
pub fn cover(line: &[OcrWord], start: usize, count: usize, image_w: i32, image_h: i32) -> Option<Rect> {
    let r = line[start + 1..start + count].iter().fold(line[start].bounds, |r, w| r.union(&w.bounds));
    let pad = 2f32.max(r.h * 0.22);
    let cover = r.inflate(pad, pad).round().intersect(&Rect::new(0, 0, image_w, image_h))?;
    (cover.w > 2 && cover.h > 2).then_some(cover)
}

/// The word spans in one line of text that look like names.
pub fn find<S: AsRef<str>>(words: &[S]) -> Vec<Span> {
    let l = &*LISTS;
    let t: Vec<Token> = words.iter().map(|w| Token::from(w.as_ref(), l)).collect();
    find_tokens(&t, l)
}

fn find_tokens(t: &[Token], l: &NameLists) -> Vec<Span> {
    let mut spans = Vec::new();
    let (mut done, mut i) = (0usize, 0usize);
    while i < t.len() {
        let mut n = match_at(t, i, l);
        // Whatever the lists say, capitalized words right after "emailed", "Hi"… or right before "replied", "wrote"…
        // are a person: "emailed Maelis Ondrako", "Darvin Kesselring replied". Not when they're all everyday words:
        // "emailed Customer Support", "Support replied".
        if n == 0 && i > 0 && l.cues.contains(t[i - 1].lower.as_str()) && !t[i - 1].breaks_after && is_part(&t[i], l) {
            n = following(t, i, 3, l);
        }
        if n == 0 {
            n = before_verb(t, i, l);
        }
        if n > 0 && match_at(t, i, l) == 0 && t[i..i + n].iter().all(|w| plain(w, l)) {
            n = 0;
        }
        if n == 0 {
            i += 1;
            continue;
        }
        // A name found from its second part (a surname, or a first name the lists don't know) takes the capitalized
        // words just before it: "Tavelu" in "Tavelu Nguyen".
        let mut start = i;
        if !l.first_names.contains(t[i].lower.as_str()) {
            while start > done && i - start < 2 && is_part(&t[start - 1], l) && !t[start - 1].breaks_after {
                start -= 1;
            }
        }
        spans.push((start, i + n - start));
        i += n;
        done = i;
    }
    spans
}

fn match_at(t: &[Token], i: usize, l: &NameLists) -> usize {
    let w = &t[i];
    if w.len == 0 {
        return 0;
    }

    // "Dr. Patel", "Mrs Smith": a title, then one or more capitalized words.
    if l.titles.contains(w.lower.as_str()) && i + 1 < t.len() && !w.ends_with_comma && t[i + 1].is_name_word {
        return 1 + following(t, i + 1, 3, l);
    }

    if !w.is_name_word || (i > 0 && l.place_words.contains(t[i - 1].lower.as_str())) {
        return 0;
    }
    let first = l.first_names.contains(w.lower.as_str());
    let mut next = if w.breaks_after { 0 } else { following(t, i + 1, 3, l) };
    // In ALL CAPS only listed words read as names, so a known first name takes the all-caps word after it (and after
    // any initials) as its surname: "MARTA KVELLESTAD", "MARTA J KVELLESTAD".
    if first && w.all_caps && !w.breaks_after {
        let mut j = i + 1;
        while j < i + 1 + next && t[j].is_initial && !t[j].breaks_after {
            j += 1;
        }
        if j == i + 1 + next && j < t.len() && t[j].all_caps && !l.stop.contains(t[j].lower.as_str()) {
            next = j - i;
        }
    }

    // A first name with a surname or initial after it: "Sarah Johnson", "John S.", "Mary Ann Lee". First names that
    // are also words ("Grace Period", "Mark Read") need a known surname or an initial.
    if first
        && next > 0
        && (!l.ambiguous.contains(w.lower.as_str()) || initialed(t, i + 1, l) || l.surnames.contains(t[i + 1].lower.as_str()))
    {
        return 1 + next;
    }

    // A first name on its own, unless it's also an everyday word ("Will", "May", "Grace").
    if first && !l.ambiguous.contains(w.lower.as_str()) && !l.stop.contains(w.lower.as_str()) {
        return 1;
    }

    if l.stop.contains(w.lower.as_str()) || i + 1 >= t.len() {
        return 0;
    }
    let n = &t[i + 1];

    // "Smith, John": surname, comma, first name.
    if w.len > 2 && l.surnames.contains(w.lower.as_str()) && w.ends_with_comma && n.is_name_word && l.first_names.contains(n.lower.as_str()) {
        return 2;
    }
    if w.breaks_after || !n.is_name_word || l.stop.contains(n.lower.as_str()) {
        return 0;
    }

    // An unfamiliar capitalized word next to a common surname ("Xiaoming Zhang"), or surname first ("Zhang Wei").
    // The unfamiliar word can't be an everyday one: "Install Norton".
    if n.len > 2 && l.surnames.contains(n.lower.as_str()) && w.len > 2 && !w.all_caps && !plain(w, l) {
        return 1 + following(t, i + 1, 3, l);
    }
    if w.len > 2 && l.surnames.contains(w.lower.as_str()) && l.first_names.contains(n.lower.as_str()) {
        return 1 + following(t, i + 1, 3, l);
    }
    0
}

/// How many of the next words continue a name: up to `max` capitalized words or initials, with particles between them
/// ("de la", "van", "bin") and a closing suffix ("Jr", "III").
fn following(t: &[Token], from: usize, max: usize, l: &NameLists) -> usize {
    let (mut n, mut words) = (0usize, 0usize);
    while from + n < t.len() {
        let w = &t[from + n];
        if words < max && (w.is_initial || is_part(w, l)) {
            n += 1;
            words += 1;
            if w.breaks_after && !w.is_initial {
                break;
            }
            continue;
        }
        let p = particles(t, from + n, l);
        if p > 0 && words < max {
            n += p;
            continue;
        }
        if l.suffixes.contains(w.lower.as_str()) {
            n += 1;
        }
        break;
    }
    n
}

// One or two particles ("de", "de la") at `at`, followed by a capitalized word; 0 otherwise.
fn particles(t: &[Token], at: usize, l: &NameLists) -> usize {
    let mut p = 0;
    while p < 2 && at + p < t.len() && l.particles.contains(t[at + p].lower.as_str()) && !t[at + p].breaks_after {
        p += 1;
    }
    if p > 0 && at + p < t.len() && is_part(&t[at + p], l) { p } else { 0 }
}

fn is_part(w: &Token, l: &NameLists) -> bool {
    w.is_name_word && !l.stop.contains(w.lower.as_str())
}

// An initial that really is one, "Mark S." or "Mark S Lee", not "Press H" or "Can I".
fn initialed(t: &[Token], k: usize, l: &NameLists) -> bool {
    t[k].is_initial && (t[k].dotted || (t[k].word != "I" && k + 1 < t.len() && is_part(&t[k + 1], l)))
}

// An everyday English word that no list knows as a name: "Install", "Customer", "Support".
fn plain(w: &Token, l: &NameLists) -> bool {
    l.is_word(&w.lower) && !l.first_names.contains(w.lower.as_str()) && !l.surnames.contains(w.lower.as_str())
}

// One to three capitalized words just before a verb like "emailed" or "wrote": "Darvin Kesselring replied", "Oriel wrote".
fn before_verb(t: &[Token], i: usize, l: &NameLists) -> usize {
    let mut k = 0;
    while k < 3 && i + k < t.len() && is_part(&t[i + k], l) && !t[i + k].breaks_after {
        k += 1;
    }
    if k >= 1 && i + k < t.len() && l.said_verbs.contains(t[i + k].lower.as_str()) { k } else { 0 }
}

// ───────────────────────────── layout ─────────────────────────────

/// Names found from where text sits rather than from the words alone: the cells of a column headed "Name", "Customer",
/// "Owner"…, and the other rows of a list most of whose rows are names. Returns spans into `lines` that [`find`]
/// doesn't already cover.
pub fn from_layout(lines: &[Vec<OcrWord>]) -> Vec<LineSpan> {
    let l = &*LISTS;
    let tokens: Vec<Vec<Token>> = lines.iter().map(|line| line.iter().map(|w| Token::from(&w.text, l)).collect()).collect();
    let mut known: Vec<LineSpan> = Vec::new();
    for (i, t) in tokens.iter().enumerate() {
        known.extend(find_tokens(t, l).into_iter().map(|(s, c)| (i, s, c)));
    }

    let mut added: Vec<LineSpan> = Vec::new();
    let add = |span: LineSpan, known: &[LineSpan], added: &mut Vec<LineSpan>| {
        let covered = known.iter().chain(added.iter()).any(|k| k.0 == span.0 && k.1 <= span.1 && span.1 + span.2 <= k.1 + k.2);
        if !covered {
            added.push(span);
        }
    };
    for i in 0..lines.len() {
        for k in 0..tokens[i].len() {
            if l.name_headers.contains(tokens[i][k].lower.as_str()) && !tokens[i][k].breaks_after {
                for span in column(lines, &tokens, i, k, l) {
                    add(span, &known, &mut added);
                }
            }
        }
    }
    let all: Vec<LineSpan> = known.iter().chain(added.iter()).copied().collect();
    for span in list_rows(lines, &tokens, &all, l) {
        add(span, &known, &mut added);
    }
    added
}

fn letters_or_digits(s: &str) -> usize {
    s.chars().filter(|c| c.is_alphanumeric()).count()
}

/// The name cells below the header word (line `hl`, word `hw`): in each row, the first word that starts within the
/// column (a flag or avatar may push it to the right), walking down while the rows keep a steady rhythm. Needs two
/// names, so a stray "Name" label doesn't claim what follows it.
fn column(lines: &[Vec<OcrWord>], tokens: &[Vec<Token>], hl: usize, hw: usize, l: &NameLists) -> Vec<LineSpan> {
    let header = lines[hl][hw].bounds;
    // "Full name", "Customer name": the column starts at the first word of the header.
    let left = if hw > 0 && lines[hl][hw].bounds.x - lines[hl][hw - 1].bounds.right() < header.h * 1.2 {
        lines[hl][hw - 1].bounds.x
    } else {
        header.x
    };
    // A header heads its column: text lined up just above it means this is a cell ("Owner" in a Role column).
    let near = (0.8 * header.h).max(8.0);
    let above = lines.iter().enumerate().filter(|&(i, _)| i != hl).flat_map(|(_, line)| line.iter()).any(|w| {
        (w.bounds.x - left).abs() <= near && w.bounds.bottom() <= header.y && header.y - w.bounds.bottom() < 4.0 * header.h
    });
    if above {
        return Vec::new();
    }
    let mut cells: Vec<(usize, usize, RectF)> = Vec::new();
    for (i, line) in lines.iter().enumerate() {
        if i == hl {
            continue;
        }
        for (k, word) in line.iter().enumerate() {
            // OCR reads flags, ticks and avatars as stray "I", "u" or "|": they don't start a cell.
            if letters_or_digits(&word.text) < 2 {
                continue;
            }
            let b = word.bounds;
            let h = header.h.max(b.h);
            if b.y < header.bottom() || b.x < left - 2.0 * h {
                continue;
            }
            if b.x <= left + (5.0 * h).max(48.0) {
                cells.push((i, k, b));
            }
            break;
        }
    }
    // The column ends at a big gap, or at text that doesn't line up with the cells above it (a footer, say).
    cells.sort_by(|a, b| a.2.y.total_cmp(&b.2.y));
    let mut found = Vec::new();
    let (mut last, mut pitch, mut start) = (header.y, 0f32, f32::NAN);
    for (line, word, b) in cells {
        let gap = b.y - last;
        if gap < b.h * 0.5 {
            continue;
        }
        let h = header.h.max(b.h);
        if gap > if pitch == 0.0 { 6.0 * h } else { (2.5 * pitch).max(3.0 * h) } {
            break;
        }
        if !start.is_nan() && (b.x - start).abs() > (0.8 * h).max(8.0) {
            break;
        }
        if start.is_nan() {
            start = b.x;
        }
        pitch = pitch.max(gap);
        last = b.y;
        let n = run(&lines[line], &tokens[line], word, true, l);
        if n > 0 {
            found.push((line, word, n));
        }
    }
    if found.len() >= 2 { found } else { Vec::new() }
}

/// The other rows of a list of names: lines whose text starts at the same x as a name already found, at the same text
/// height, in an evenly spaced block. When at least a third of the block (and two rows) are known names, the rest are
/// taken as names too: "Annika Brandauer" between "Emma Clarke" and "Wei Zhang".
fn list_rows(lines: &[Vec<OcrWord>], tokens: &[Vec<Token>], known: &[LineSpan], l: &NameLists) -> Vec<LineSpan> {
    let mut found = Vec::new();
    for anchor in known {
        let a = lines[anchor.0][anchor.1].bounds;
        let mut rows: Vec<(usize, usize, usize, RectF)> = Vec::new();
        for (i, line) in lines.iter().enumerate() {
            for (k, word) in line.iter().enumerate() {
                let b = word.bounds;
                if (b.x - a.x).abs() > a.h * 0.6 {
                    continue;
                }
                if (b.h - a.h).abs() <= a.h.max(b.h) * 0.4 {
                    let n = run(line, &tokens[i], k, false, l);
                    if n > 0 {
                        rows.push((i, k, n, b));
                    }
                }
                break;
            }
        }
        rows.sort_by(|x, y| x.3.y.total_cmp(&y.3.y));
        let mut gaps: Vec<f32> = rows.windows(2).map(|p| p[1].3.y - p[0].3.y).collect();
        if gaps.len() < 2 {
            continue;
        }
        gaps.sort_by(f32::total_cmp);
        let typical = gaps[gaps.len() / 2];
        // The evenly spaced block of rows around the anchor.
        let Some(at) = rows.iter().position(|r| r.0 == anchor.0) else { continue };
        let (mut from, mut to) = (at, at);
        while from > 0 && rows[from].3.y - rows[from - 1].3.y <= typical * 1.6 {
            from -= 1;
        }
        while to < rows.len() - 1 && rows[to + 1].3.y - rows[to].3.y <= typical * 1.6 {
            to += 1;
        }
        let block = &rows[from..=to];
        let is_known = |r: &(usize, usize, usize, RectF)| known.iter().any(|s| s.0 == r.0 && s.1 <= r.1 && r.1 < s.1 + s.2);
        let named = block.iter().filter(|r| is_known(r)).count();
        // A row taken on the list's word alone has to end where its name does (or at the next column): a feed's
        // "Absolutely! I've attached…" lines up with the senders above it, but it's a sentence.
        if block.len() >= 3 && named >= 2 && named * 3 >= block.len() {
            found.extend(block.iter().filter(|r| is_known(r) || ends_after(&lines[r.0], r.1 + r.2)).map(|r| (r.0, r.1, r.2)));
        }
    }
    found
}

// True when nothing follows word `at` on its line but stray marks (a tick, an avatar read as "I"), or a gap as wide as a column.
fn ends_after(words: &[OcrWord], at: usize) -> bool {
    let mut next = at;
    while next < words.len() && letters_or_digits(&words[next].text) < 2 {
        next += 1;
    }
    if next >= words.len() {
        return true;
    }
    let prev = words[at - 1].bounds;
    words[next].bounds.x - prev.right() > prev.h * 1.5
}

/// How many words from `k` read as one name: capitalized words, initials, particles and a suffix, with no wide gap
/// between them (a gap that wide is the next column). In a name column, first names that are also everyday words
/// ("Will", "May") count too.
fn run(words: &[OcrWord], t: &[Token], k: usize, in_column: bool, l: &NameLists) -> usize {
    let part = |w: &Token| is_part(w, l) || (in_column && w.is_name_word && l.first_names.contains(w.lower.as_str()));
    if !part(&t[k]) || t[k].len < 2 {
        return 0;
    }
    let mut n = 1;
    while k + n < t.len() && n < 7 && !t[k + n - 1].breaks_after {
        let prev = words[k + n - 1].bounds;
        if words[k + n].bounds.x - prev.right() > prev.h * 1.5 {
            break;
        }
        let w = &t[k + n];
        if part(w) || w.is_initial {
            n += 1;
            continue;
        }
        let p = particles(t, k + n, l);
        if p > 0 {
            n += p;
            continue;
        }
        if l.suffixes.contains(w.lower.as_str()) {
            n += 1;
        }
        break;
    }
    n
}

/// One word as the name rules see it.
struct Token {
    word: String,
    lower: String,
    /// Length in characters.
    len: usize,
    is_name_word: bool,
    is_initial: bool,
    all_caps: bool,
    breaks_after: bool,
    ends_with_comma: bool,
    dotted: bool,
}

const EDGE: &[char] = &[
    '"', '\'', '“', '”', '‘', '’', '(', ')', '[', ']', '{', '}', '<', '>', '«', '»', ',', '.', ';', ':', '!', '?', '*', '•', '·', '|', '/', '\\',
];

impl Token {
    fn from(raw: &str, l: &NameLists) -> Token {
        // OCR runs a word into the next across an ellipsis ("Kevin...sounds"): read the part before it.
        let dots = match raw.find("...") {
            Some(d) if d > 0 => Some(d),
            _ => raw.find('…'),
        };
        let owned;
        let raw = match dots {
            Some(d) if d > 0 => {
                owned = format!("{}.", &raw[..d]);
                owned.as_str()
            }
            _ => raw,
        };
        let mut word = raw.trim().trim_matches(EDGE);
        let chars: Vec<char> = word.chars().collect();
        if chars.len() >= 2 && matches!(chars[chars.len() - 2], '\'' | '’') && matches!(chars[chars.len() - 1], 's' | 'S') {
            let cut = chars[chars.len() - 2].len_utf8() + 1;
            word = &word[..word.len() - cut];
        }
        let len = word.chars().count();
        let end = raw.trim_end();
        let comma = end.ends_with(',');
        let breaks = end.chars().last().is_some_and(|c| ",;:!?)|•".contains(c)) || (end.ends_with('.') && len > 1);
        let first = word.chars().next();
        let initial = len == 1 && first.is_some_and(char::is_uppercase);
        let letters = len >= 2
            && word.chars().all(|c| c.is_alphabetic() || matches!(c, '-' | '\'' | '’'))
            && word.chars().last().is_some_and(char::is_alphabetic);
        let all_caps = letters && word.chars().filter(|c| c.is_alphabetic()).all(char::is_uppercase);
        let lower = word.to_lowercase();
        // ALL-CAPS words are usually labels or acronyms; only treat them as names when they're known names.
        let is_name_word = letters
            && first.is_some_and(char::is_uppercase)
            && (!all_caps || (len >= 3 && (l.first_names.contains(lower.as_str()) || l.surnames.contains(lower.as_str()))));
        Token {
            word: word.to_string(),
            lower,
            len,
            is_name_word,
            is_initial: initial,
            all_caps,
            breaks_after: breaks,
            ends_with_comma: comma,
            dotted: end.ends_with('.'),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    // The C# harness's own cases (tests/LiteShot.Harness/PrivacyAndUpdates.cs, Names). Every name is made up.
    fn expect(line: &str, names: &[&str]) {
        let words: Vec<&str> = line.split(' ').filter(|w| !w.is_empty()).collect();
        let found: Vec<String> = find(&words)
            .into_iter()
            .map(|(s, c)| words[s..s + c].join(" ").trim_matches(|ch| ",.:?".contains(ch)).to_string())
            .collect();
        assert_eq!(found, names, "names in {line:?}");
    }

    #[test]
    fn names_in_lines() {
        expect("Meeting with Sarah Johnson tomorrow", &["Sarah Johnson"]);
        expect("From: John Smith <john@example.com>", &["John Smith"]);
        expect("Hi Priya, thanks for the notes", &["Priya"]);
        expect("Reply to Dr. Patel about it", &["Dr. Patel"]);
        expect("Smith, John", &["Smith, John"]);
        expect("Xiaoming Zhang joined the call", &["Xiaoming Zhang"]);
        expect("Zhang Wei is typing", &["Zhang Wei"]);
        expect("Will you join? Mark as read", &[]);
        expect("Settings Visual Studio Code Total Price", &[]);
        expect("May Update Grace Period", &[]);
        expect("Press H to hide it. Can I help? Our San Francisco office", &[]);
        expect("Thanks to Mark S. for the notes", &["Mark S"]);
        expect("JOHN SMITH SAVE CHANGES", &["JOHN SMITH"]);
        expect("MARTA KVELLESTAD", &["MARTA KVELLESTAD"]);
        expect("MARTA KVELLESTAD SAVE CHANGES", &["MARTA KVELLESTAD"]);
        expect("Ready: MARTA J KVELLESTAD is ready", &["MARTA J KVELLESTAD"]);
        expect("Name ROSALIND T. QUENNEVAL", &["ROSALIND T. QUENNEVAL"]);
        expect("Install Norton Security", &[]);
        expect("SALES REPORT EXPORT", &[]);
        expect("On it. Marcus Lee already shared the draft.", &["Marcus Lee"]);
    }

    #[test]
    fn particles_suffixes_and_unknown_first_names() {
        expect("Valentina Robles de la Fuente joined", &["Valentina Robles de la Fuente"]);
        expect("Tavita Lua Aumalo Jr", &["Tavita Lua Aumalo Jr"]);
        expect("Assigned to Ronan Kilbride today", &["Ronan Kilbride"]);
        expect("Farhan Siddiqui and Noura Almutabbaq", &["Farhan Siddiqui", "Noura Almutabbaq"]);
        expect("Ngozi van der Berg", &["Ngozi van der Berg"]);
        expect("Henry III signed", &["Henry III"]);
        expect("Tavelu Nguyen replied", &["Tavelu Nguyen"]);
        expect("Visit Saudi Arabia or the United Kingdom", &[]);
        expect("Austin Riverside Tour", &[]);
    }

    #[test]
    fn names_given_away_by_the_words_around_them() {
        expect("Darvin Kesselring emailed Maelis Ondrako", &["Darvin Kesselring", "Maelis Ondrako"]);
        expect("emailed Tamsin Vellacourt", &["Tamsin Vellacourt"]);
        expect("Hi Ysolde, the draft is ready", &["Ysolde"]);
        expect("Hello World! Dear Customer, hi Everyone", &[]);
        expect("Tamsk replied to your note", &["Tamsk"]);
        expect("No problem, Kevin...sounds like it could be a problem", &["Kevin...sounds"]);
        expect("Colleen Marbury", &["Colleen Marbury"]);
        expect("wrote a note on Brightwave Capital Group", &[]);
        expect("Visit Jordan or install Norton Security", &[]);
        expect("Emailed yesterday", &[]);
        expect("We emailed Customer Support and Billing replied", &[]);
    }

    fn word(text: &str, x: f32, y: f32, h: f32) -> OcrWord {
        OcrWord { text: text.to_string(), bounds: RectF::new(x, y, text.chars().count() as f32 * h * 0.55, h) }
    }

    // A table: "Name" heads a column of names the lists don't know; the Role column's cells stay. (Capitalized roles
    // would be read as part of the name by the word rules, as in the C# app, so they're lowercase here.)
    #[test]
    fn a_name_column_hides_its_cells() {
        let mut lines = vec![vec![word("Name", 20.0, 10.0, 14.0), word("Role", 300.0, 10.0, 14.0)]];
        for (i, (first, last, role)) in [("Quorrin", "Velasz", "owner"), ("Thessaly", "Brack", "editor"), ("Imrie", "Osterhalt", "viewer")]
            .into_iter()
            .enumerate()
        {
            let y = 40.0 + i as f32 * 30.0;
            lines.push(vec![word(first, 20.0, y, 14.0), word(last, 20.0 + first.len() as f32 * 8.0 + 6.0, y, 14.0), word(role, 300.0, y, 14.0)]);
        }
        // Whatever the lists already know counts too: the layout only adds what they miss.
        let mut found = from_layout(&lines);
        for (i, line) in lines.iter().enumerate() {
            let texts: Vec<&str> = line.iter().map(|w| w.text.as_str()).collect();
            found.extend(find(&texts).into_iter().map(|(s, c)| (i, s, c)));
        }
        for row in 1..=3 {
            assert!(found.iter().any(|s| s.0 == row && s.1 == 0 && s.2 == 2), "row {row} not hidden: {found:?}");
        }
        assert!(!found.iter().any(|s| s.1 + s.2 > 2), "a role was hidden: {found:?}");
    }
}
