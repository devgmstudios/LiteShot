//! Blurs every face in a picture as the app does and saves the result beside the original, for looking at:
//!   cargo run --release -p shot-faces --example blur -- photo.jpg out.png

use shot_core::image::Bgra;
use shot_core::shield;
use shot_faces::{YuNet, oval_for};

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let [input, output] = &args[..] else { panic!("usage: blur <picture> <out.png>") };
    let img = image::open(input).expect("the picture opens").to_rgba8();
    let original = Bgra::from_rgba(img.width() as usize, img.height() as usize, img.as_raw());
    let mut blurred = original.clone();
    let faces = YuNet::new().unwrap().detect(&original.data, original.width, original.height, original.stride, 0.6).unwrap();
    for f in &faces {
        let Some(oval) = oval_for(f, original.width as i32, original.height as i32) else { continue };
        if let Some(p) = shield::render(&original.data, original.width, original.height, original.stride, oval.to_f(),
            shield::Shape::Ellipse, shield::DEFAULT_STRENGTH, 0.0, &[])
        {
            shield::blend(&p, &mut blurred.data, blurred.stride);
        }
    }
    // Before and after, side by side.
    let (w, h) = (original.width, original.height);
    let mut pair = image::RgbaImage::new((w * 2 + 12) as u32, h as u32);
    for (dx, src) in [(0, &original), (w + 12, &blurred)] {
        let rgba = src.to_rgba();
        for y in 0..h {
            for x in 0..w {
                let o = (y * w + x) * 4;
                pair.put_pixel((dx + x) as u32, y as u32, image::Rgba([rgba[o], rgba[o + 1], rgba[o + 2], 255]));
            }
        }
    }
    pair.save(output).expect("the picture saves");
    println!("{} face(s) blurred → {output}", faces.len());
}
