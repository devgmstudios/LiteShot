//! Finds personal details in OCR'd text: names (see `names`), email addresses (including one still being typed), phone
//! numbers, card and social security numbers, card numbers that wrap onto the next line, and the user's own keywords.
//! A port of the C# app's PersonalInfo.cs; the text comes from the platform's own OCR, on the device.

use super::names::{self, LineSpan, Span};
use super::{OcrWord, Redaction};
use crate::geom::RectF;
use fancy_regex::Regex as FancyRegex;
use regex::Regex;
use std::sync::LazyLock;

static EMAIL: LazyLock<Regex> =
    LazyLock::new(|| Regex::new(r"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}").unwrap());
// One word that is an address still being typed ("daniel.reyes@ex", "maya@"): at least two letters or digits before the
// @, so an @mention isn't one.
static PARTIAL_EMAIL: LazyLock<FancyRegex> =
    LazyLock::new(|| FancyRegex::new(r"^(?=(?:[^@]*[A-Za-z0-9]){2})[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]*[,;:]?$").unwrap());
// Not inside a longer run of digit groups (a card number), so the boundaries also refuse "digit, space, digit". The C#
// pattern's `(?<![\w-]|\d\s)` is written as two lookbehinds, which mean the same.
static PHONE: LazyLock<FancyRegex> = LazyLock::new(|| {
    FancyRegex::new(r"(?<![\w-])(?<!\d\s)(?:\+?\d{1,3}[\s.-]?)?(?:\(\d{2,4}\)|\d{2,4})[\s.-]\d{3,4}[\s.-]\d{3,4}(?![\w-]|\s\d)").unwrap()
});
static SSN: LazyLock<FancyRegex> = LazyLock::new(|| FancyRegex::new(r"(?<!\d)\d{3}-\d{2}-\d{4}(?!\d)").unwrap());
static CARD_LIKE: LazyLock<FancyRegex> = LazyLock::new(|| FancyRegex::new(r"(?<!\d)(?:\d[ -]?){12,18}\d(?!\d)").unwrap());
static DIGIT_GROUP: LazyLock<Regex> = LazyLock::new(|| Regex::new(r"^\+?\d[\d-]*[.,;:]?$").unwrap());

/// Word spans in one OCR line that hold personal details. Spans may overlap; callers merge the areas.
pub fn find_in_line<S: AsRef<str>>(words: &[S], keywords: &[String]) -> Vec<Span> {
    let mut spans = names::find(words);
    if words.is_empty() {
        return spans;
    }

    // Join the words with single spaces, remembering where each starts, so a pattern can run across words.
    let mut line = String::new();
    let mut starts = Vec::with_capacity(words.len());
    for (i, w) in words.iter().enumerate() {
        if i > 0 {
            line.push(' ');
        }
        starts.push(line.len());
        line.push_str(w.as_ref());
    }
    let word_at = |index: usize| match starts.binary_search(&index) {
        Ok(i) => i,
        Err(i) => i.saturating_sub(1),
    };
    let add = |spans: &mut Vec<Span>, index: usize, length: usize| {
        let (first, last) = (word_at(index), word_at(index + length.max(1) - 1));
        spans.push((first, last - first + 1));
    };

    for m in EMAIL.find_iter(&line) {
        add(&mut spans, m.start(), m.len());
    }
    // Half typed: a screen recording catches an address before its end is on screen, and so can a screenshot.
    for (i, w) in words.iter().enumerate() {
        if PARTIAL_EMAIL.is_match(w.as_ref()).unwrap_or(false) {
            spans.push((i, 1));
        }
    }
    for m in PHONE.find_iter(&line).flatten() {
        if (7..=15).contains(&digit_count(m.as_str())) {
            add(&mut spans, m.start(), m.end() - m.start());
        }
    }
    for m in SSN.find_iter(&line).flatten() {
        add(&mut spans, m.start(), m.end() - m.start());
    }
    for m in CARD_LIKE.find_iter(&line).flatten() {
        if luhn(m.as_str()) {
            add(&mut spans, m.start(), m.end() - m.start());
        }
    }
    for raw in keywords {
        let k = raw.trim();
        if k.chars().count() < 2 {
            continue;
        }
        let mut from = 0;
        while let Some((at, len)) = find_ignore_case(&line, k, from) {
            add(&mut spans, at, len);
            from = at + len;
        }
    }
    spans
}

/// Card numbers split over two lines: digit groups at the end of one line and at the start of the line just below it,
/// in the same column, that together make 13 to 19 digits and pass the Luhn check. Returns both parts.
pub fn wrapped_cards(lines: &[Vec<OcrWord>]) -> Vec<LineSpan> {
    let mut found = Vec::new();
    let line_box = |line: &[OcrWord]| line[1..].iter().fold(line[0].bounds, |r, w| r.union(&w.bounds));
    let group = |w: &OcrWord| DIGIT_GROUP.is_match(&w.text);
    for (i, a) in lines.iter().enumerate() {
        if a.is_empty() || !group(&a[a.len() - 1]) {
            continue;
        }
        let mut tail = a.len();
        while tail > 0 && group(&a[tail - 1]) {
            tail -= 1;
        }
        let box_a: RectF = line_box(a);
        let h = box_a.h.max(1.0);
        // The next line down in the same column: starts below this one, within two line heights, overlapping it sideways.
        let mut next = None;
        let mut best = f32::MAX;
        for (j, b) in lines.iter().enumerate() {
            if j == i || b.is_empty() {
                continue;
            }
            let box_b = line_box(b);
            let gap = box_b.y - box_a.bottom();
            if box_b.y <= box_a.y + h * 0.5 || gap > h * 1.5 {
                continue;
            }
            if box_b.x >= box_a.right() || box_b.right() <= box_a.x || (box_b.x - box_a.x).abs() > h * 1.5 {
                continue;
            }
            if gap < best {
                best = gap;
                next = Some(j);
            }
        }
        let Some(next) = next else { continue };
        let b = &lines[next];
        let head = b.iter().take_while(|w| group(w)).count();
        if head == 0 {
            continue;
        }
        let digits_of = |words: &[OcrWord]| words.iter().flat_map(|w| w.text.chars()).filter(char::is_ascii_digit).collect::<String>();
        let first = digits_of(&a[tail..]);
        let digits = first.clone() + &digits_of(&b[..head]);
        // Only if it takes both lines to make a card number: one already complete on its own line is found there.
        if !(13..=19).contains(&digits.len()) || first.len() >= 13 || !luhn(&digits) {
            continue;
        }
        found.push((i, tail, a.len() - tail));
        found.push((next, 0, head));
    }
    found
}

/// Everything in the OCR'd `lines` that "Hide personal info" blurs, as padded areas of an image `w` × `h`: names
/// (from the words and from the layout), emails, phone, card and social security numbers, and `keywords`.
pub fn find_text(lines: &[Vec<OcrWord>], keywords: &[String], w: i32, h: i32) -> Vec<Redaction> {
    let mut found = Vec::new();
    let mut add = |line: &[OcrWord], start: usize, count: usize| {
        if let Some(area) = names::cover(line, start, count, w, h) {
            found.push(Redaction { area, face: false });
        }
    };
    for line in lines {
        let texts: Vec<&str> = line.iter().map(|w| w.text.as_str()).collect();
        for (start, count) in find_in_line(&texts, keywords) {
            add(line, start, count);
        }
    }
    // Names that only the page's layout gives away: a "Name" column, the rest of a list of people.
    for (line, start, count) in names::from_layout(lines) {
        add(&lines[line], start, count);
    }
    // Card numbers the text wraps onto the next line ("… is 4242 4242" / "4242 4242, expiring …").
    for (line, start, count) in wrapped_cards(lines) {
        add(&lines[line], start, count);
    }
    found
}

/// Drops findings that sit inside another one (a name inside a keyword match, say).
pub fn distinct(mut all: Vec<Redaction>) -> Vec<Redaction> {
    all.sort_by_key(|r| std::cmp::Reverse(r.area.area()));
    let mut kept: Vec<Redaction> = Vec::new();
    for r in all {
        let inside = kept.iter().any(|k| {
            k.face == r.face && k.area.intersect(&r.area).is_some_and(|i| i.area() as f64 >= 0.85 * r.area.area() as f64)
        });
        if !inside {
            kept.push(r);
        }
    }
    kept
}

fn digit_count(s: &str) -> usize {
    s.chars().filter(|c| c.is_numeric()).count()
}

fn luhn(s: &str) -> bool {
    let digits: Vec<u32> = s.chars().filter_map(|c| c.to_digit(10)).collect();
    if !(13..=19).contains(&digits.len()) {
        return false;
    }
    let sum: u32 = digits
        .iter()
        .rev()
        .enumerate()
        .map(|(i, &d)| if i % 2 == 1 { if d * 2 > 9 { d * 2 - 9 } else { d * 2 } } else { d })
        .sum();
    sum % 10 == 0
}

/// The next place at or after byte `from` where `needle` appears in `hay`, ignoring case one character at a time (as
/// .NET's OrdinalIgnoreCase does): its byte index and byte length in `hay`.
fn find_ignore_case(hay: &str, needle: &str, from: usize) -> Option<(usize, usize)> {
    let fold = |c: char| {
        let mut up = c.to_uppercase();
        match (up.next(), up.next()) {
            (Some(u), None) => u,
            _ => c,
        }
    };
    let needle: Vec<char> = needle.chars().map(fold).collect();
    for (at, _) in hay[from..].char_indices().map(|(i, c)| (i + from, c)) {
        let mut rest = hay[at..].char_indices();
        let mut end = at;
        let mut ok = true;
        for &n in &needle {
            match rest.next() {
                Some((i, c)) if fold(c) == n => end = at + i + c.len_utf8(),
                _ => {
                    ok = false;
                    break;
                }
            }
        }
        if ok {
            return Some((at, end - at));
        }
    }
    None
}

#[cfg(test)]
mod tests {
    use super::*;

    // The C# harness's cases (PrivacyAndUpdates.cs, PersonalDetails): emails, phone, card and social security
    // numbers and keywords; dates, times and amounts left alone.
    fn expect(line: &str, keywords: &[&str], wanted: &[&str]) {
        let words: Vec<&str> = line.split(' ').filter(|w| !w.is_empty()).collect();
        let keywords: Vec<String> = keywords.iter().map(|k| k.to_string()).collect();
        let mut found: Vec<String> = Vec::new();
        for (s, c) in find_in_line(&words, &keywords) {
            let text = words[s..s + c].join(" ").trim_matches(|ch| ",.:?".contains(ch)).to_string();
            if !found.contains(&text) {
                found.push(text);
            }
        }
        assert!(found.len() == wanted.len() && wanted.iter().all(|w| found.iter().any(|f| f == w)), "{line:?} → {found:?}");
    }

    #[test]
    fn personal_details() {
        expect("Write to sarah.j@acme.com today", &[], &["sarah.j@acme.com"]);
        expect("Call (555) 123-4567 or +1 555 987 6543", &[], &["(555) 123-4567", "+1 555 987 6543"]);
        expect("Card 4111 1111 1111 1111 expires", &[], &["4111 1111 1111 1111"]);
        expect("SSN 123-45-6789 on file", &[], &["123-45-6789"]);
        expect("Ticket for Project Falcon at Acme Corp", &["project falcon", "Acme Corp"], &["Project Falcon", "Acme Corp"]);
        expect("Meeting 10:42 AM on 2026-10-28, revenue up 24% to $4.2M", &[], &[]);
    }

    // RecordingCheck.cs: an address caught while it's being typed; @mentions and a lone @ are not addresses.
    #[test]
    fn addresses_being_typed() {
        let hides = |text: &str, word: usize| {
            let words: Vec<&str> = text.split(' ').collect();
            find_in_line(&words, &[]).iter().any(|&(s, c)| word >= s && word < s + c)
        };
        assert!(hides("Loop in daniel.reyes@ex", 2));
        assert!(hides("reach me at maya@", 3));
        assert!(hides("cc jordan.avery@example.c,", 1));
        assert!(!hides("thanks @maya for this", 1));
        assert!(!hides("a @ b", 1));
        assert!(!hides("x@ sign", 0));
    }

    fn line(y: f32, words: &[&str]) -> Vec<OcrWord> {
        let mut x = 16.0;
        words
            .iter()
            .map(|t| {
                let w = OcrWord { text: t.to_string(), bounds: RectF::new(x, y, t.len() as f32 * 9.0, 18.0) };
                x += t.len() as f32 * 9.0 + 6.0;
                w
            })
            .collect()
    }

    #[test]
    fn a_card_number_wrapped_onto_the_next_line_is_found_on_both() {
        let lines = vec![
            line(20.0, &["Please", "charge", "card", "4242", "4242"]),
            line(44.0, &["4242", "4242,", "expiring", "next", "year."]),
            line(90.0, &["Room", "1234", "5678"]),
        ];
        assert_eq!(wrapped_cards(&lines), vec![(0, 3, 2), (1, 0, 2)]);
        // The two lines with nothing personal and short numbers stay readable.
        let only_room = vec![line(90.0, &["Room", "1234", "5678"]), line(114.0, &["4242", "is", "the", "code"])];
        assert!(wrapped_cards(&only_room).is_empty());
    }

    #[test]
    fn keywords_ignore_case_and_repeat() {
        assert_eq!(find_ignore_case("Falcon and FALCON", "falcon", 0), Some((0, 6)));
        assert_eq!(find_ignore_case("Falcon and FALCON", "falcon", 6), Some((11, 6)));
        assert_eq!(find_ignore_case("Straße", "STRASSE", 0), None);
    }

    #[test]
    fn a_name_inside_a_bigger_finding_is_dropped() {
        use crate::geom::Rect;
        let kept = distinct(vec![
            Redaction { area: Rect::new(10, 10, 20, 10), face: false },
            Redaction { area: Rect::new(0, 0, 100, 40), face: false },
            Redaction { area: Rect::new(10, 10, 20, 10), face: true },
        ]);
        assert_eq!(kept.len(), 2);
    }
}
