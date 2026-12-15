//! Prints the faces YuNet finds in each picture given, one line per face:
//!   cargo run --release -p shot-faces --example faces -- a.jpg b.png
//! The C# app's detector prints the same format, so the two ports can be compared picture by picture.

use shot_core::image::Bgra;
use shot_faces::YuNet;
use std::path::Path;

fn main() {
    let yunet = YuNet::new().expect("YuNet loads");
    for path in std::env::args().skip(1) {
        let img = image::open(&path).unwrap_or_else(|e| panic!("{path}: {e}")).to_rgba8();
        let bgra = Bgra::from_rgba(img.width() as usize, img.height() as usize, img.as_raw());
        let mut faces = yunet.detect(&bgra.data, bgra.width, bgra.height, bgra.stride, 0.6).expect("detect runs");
        faces.sort_by(|a, b| a.bbox.x.total_cmp(&b.bbox.x));
        let name = Path::new(&path).file_name().unwrap().to_string_lossy();
        for f in &faces {
            println!("{name} {:.1} {:.1} {:.1} {:.1} {:.3}", f.bbox.x, f.bbox.y, f.bbox.w, f.bbox.h, f.score);
        }
        if faces.is_empty() {
            println!("{name} none");
        }
    }
}
