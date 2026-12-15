//! What "Hide personal info" finds, from text the platform's OCR read on the device.

mod name_lists;
mod name_lists_data;
pub mod names;
pub mod personal;

use crate::geom::{Rect, RectF};

/// A recognized word and where it is in the source image.
#[derive(Clone, Debug, PartialEq)]
pub struct OcrWord {
    pub text: String,
    pub bounds: RectF,
}

/// Something "Hide personal info" will blur: a stretch of text, or a face (blurred as an oval).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Redaction {
    pub area: Rect,
    pub face: bool,
}

pub use personal::{distinct, find_in_line, find_text, wrapped_cards};
