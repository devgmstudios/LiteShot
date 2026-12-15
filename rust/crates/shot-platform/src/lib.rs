//! What Secure Screenshot needs from the operating system: capturing the screen, reading text with the OCR built into
//! the OS, the clipboard, and how much memory the process uses. One module per OS behind the same functions; the Mac
//! module comes with milestone 7.

use shot_core::geom::Rect;
use shot_core::image::Bgra;
use shot_core::privacy::OcrWord;

pub type Error = Box<dyn std::error::Error + Send + Sync>;
pub type Result<T> = std::result::Result<T, Error>;

/// This process's memory use, in bytes.
#[derive(Clone, Copy, Debug, Default)]
pub struct Memory {
    /// The most physical memory the process has held at once.
    pub peak_working_set: usize,
    /// Memory only this process can use, now (private bytes / commit charge).
    pub private: usize,
}

#[cfg(windows)]
mod win;
#[cfg(windows)]
use win as os;

#[cfg(not(windows))]
mod os {
    use super::*;
    const NOT_YET: &str = "not available on this OS yet";
    pub fn init() {}
    pub fn virtual_screen() -> Rect {
        Rect::default()
    }
    pub fn capture(_area: Rect) -> Result<Bgra> {
        Err(NOT_YET.into())
    }
    pub fn ocr_words(_img: &Bgra) -> Result<Vec<Vec<OcrWord>>> {
        Err(NOT_YET.into())
    }
    pub fn copy_image(_img: &Bgra) -> Result<()> {
        Err(NOT_YET.into())
    }
    pub fn memory() -> Memory {
        Memory::default()
    }
}

/// Call once at start-up, before any window: makes the process see physical pixels on every monitor (per-monitor DPI
/// aware) and sets up the OS's component runtime for this thread.
pub fn init() {
    os::init()
}

/// Every monitor together, in physical pixels; its corner can be negative (a monitor left of or above the main one).
pub fn virtual_screen() -> Rect {
    os::virtual_screen()
}

/// The pixels of `area` of the screen (physical pixels, in virtual-screen coordinates), without the mouse pointer.
pub fn capture(area: Rect) -> Result<Bgra> {
    os::capture(area)
}

/// The text in `img`, line by line, each word with where it is in `img`. Uses the OCR built into the OS, on the device.
pub fn ocr_words(img: &Bgra) -> Result<Vec<Vec<OcrWord>>> {
    os::ocr_words(img)
}

/// Puts `img` on the clipboard as a bitmap and as a PNG (browsers and chat apps prefer the PNG).
pub fn copy_image(img: &Bgra) -> Result<()> {
    os::copy_image(img)
}

pub fn memory() -> Memory {
    os::memory()
}
