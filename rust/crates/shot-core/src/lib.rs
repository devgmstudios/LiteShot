//! The part of Secure Screenshot that's the same on Windows and macOS: images, geometry, Shield blur and the rules
//! that decide what personal details to hide. No operating-system calls here; capture, OCR and windows live in the
//! platform crates.

pub mod geom;
pub mod image;
pub mod pixels;
pub mod privacy;
pub mod shield;
