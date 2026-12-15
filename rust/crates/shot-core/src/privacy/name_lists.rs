//! Word lists behind the name finder. All lowercase. The hand-picked lists (generated from the C# app's NameLists.cs
//! into name_lists_data.rs) come first; the big lists in src/LiteShot/Names/*.txt (tens of thousands of US, UK,
//! European and Nordic names, built from public data by tools/names/build-name-lists.mjs) are added to them, and where
//! the two disagree the hand-picked lists win. Every word borrows from text compiled into the program: nothing is
//! copied at start-up.

use super::name_lists_data as data;
use std::collections::HashSet;
use std::sync::LazyLock;

const AMBIGUOUS_FILE: &str = include_str!("../../../../../src/LiteShot/Names/first-names-ambiguous.txt");
const FIRST_NAMES_FILE: &str = include_str!("../../../../../src/LiteShot/Names/first-names.txt");
const SURNAMES_FILE: &str = include_str!("../../../../../src/LiteShot/Names/surnames.txt");
const WORDS_FILE: &str = include_str!("../../../../../src/LiteShot/Names/english-words.txt");

type Set = HashSet<&'static str>;

pub struct NameLists {
    pub titles: Set,
    /// Common given names from many cultures.
    pub first_names: Set,
    /// First names that are also everyday words, places or brands; these need a surname next to them.
    pub ambiguous: Set,
    /// Common family names. Surnames that are also everyday words (Black, King, Price, Page…) are left out.
    pub surnames: Set,
    /// Words that put a person right after them: "emailed Maelis Ondrako", "Hi Oriel", "cc Tamsin Vell".
    pub cues: Set,
    /// Verbs that put a person right before them: "Darvin Kesselring replied".
    pub said_verbs: Set,
    /// Words that make the name after them a place: "San Francisco", "Fort Lauderdale", "St Helena".
    pub place_words: Set,
    /// Lowercase words inside family names: "Robles de la Fuente", "van der Berg", "bin Hamdan".
    pub particles: Set,
    /// Words that end a name: "Aumalo Jr", "Ward III".
    pub suffixes: Set,
    /// Column headers whose cells are people's names.
    pub name_headers: Set,
    /// Capitalized words that never start or continue a name: grammar, dates, and interface words.
    pub stop: Set,
    /// Everyday English words (lowercase dictionary entries).
    pub words: Set,
}

fn words(text: &'static str) -> Set {
    text.split_whitespace().collect()
}

fn lines(text: &'static str) -> impl Iterator<Item = &'static str> {
    text.lines().map(str::trim_end).filter(|l| !l.is_empty() && !l.starts_with('#'))
}

pub static LISTS: LazyLock<NameLists> = LazyLock::new(|| {
    let mut first_names = words(data::FIRST_NAMES);
    let mut ambiguous = words(data::AMBIGUOUS);
    // Names that are also words or places only need a surname next to them, unless they're picked by hand.
    let risky: Vec<_> = lines(AMBIGUOUS_FILE).collect();
    ambiguous.extend(risky.iter().copied().filter(|w| !first_names.contains(w)));
    first_names.extend(risky);
    first_names.extend(lines(FIRST_NAMES_FILE));
    let mut surnames = words(data::SURNAMES);
    surnames.extend(lines(SURNAMES_FILE));
    NameLists {
        titles: words(data::TITLES),
        first_names,
        ambiguous,
        surnames,
        cues: words(data::CUES),
        said_verbs: words(data::SAID_VERBS),
        place_words: words(data::PLACE_WORDS),
        particles: words(data::PARTICLES),
        suffixes: words(data::SUFFIXES),
        name_headers: words(data::NAME_HEADERS),
        stop: words(data::STOP),
        words: lines(WORDS_FILE).collect(),
    }
});

impl NameLists {
    /// True for an everyday English word, or its plural or past tense: "install", "settings", "updated".
    pub fn is_word(&self, w: &str) -> bool {
        let has = |s: &str| self.words.contains(s);
        has(w)
            || w.strip_suffix('s').is_some_and(has)
            || w.strip_suffix("es").is_some_and(has)
            || w.strip_suffix("ies").is_some_and(|stem| has(&format!("{stem}y")))
            || w.strip_suffix("ed").is_some_and(|stem| has(stem) || has(&w[..w.len() - 1]))
    }
}
