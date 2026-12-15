//! Saving images. Screenshots are opaque, so PNGs are written as RGB without alpha: smaller files (as the C# app
//! does).
//!
//! Compression level by content. Measured on the benchmark scenes (rust/README.md): a 2560 × 1440 screen of text and
//! windows is 148 KB in 3 ms at the fast level, 69 KB in 16 ms at the balanced one; a 1620 × 942 video call (photos) is
//! 1277 KB in 6 ms fast and only 4% smaller balanced, at 148 ms. So the fast level goes first, and a picture that
//! squeezed well (mostly flat areas and text) is redone at the balanced level, which is quick on such pictures.

use crate::image::Bgra;

/// The image as PNG bytes.
pub fn png(img: &Bgra) -> Vec<u8> {
    let mut rgb = Vec::with_capacity(img.width * img.height * 3);
    for y in 0..img.height {
        let row = &img.data[y * img.stride..y * img.stride + img.width * 4];
        for p in row.chunks_exact(4) {
            rgb.extend_from_slice(&[p[2], p[1], p[0]]);
        }
    }
    let fast = encode(img.width, img.height, &rgb, png::Compression::Fast);
    // Under an eighth of the raw size: text and flat areas, where the balanced level pays off.
    if fast.len() * 8 < rgb.len() { encode(img.width, img.height, &rgb, png::Compression::Balanced) } else { fast }
}

fn encode(width: usize, height: usize, rgb: &[u8], level: png::Compression) -> Vec<u8> {
    let mut out = Vec::with_capacity(rgb.len() / 8);
    {
        let mut encoder = png::Encoder::new(&mut out, width as u32, height as u32);
        encoder.set_color(png::ColorType::Rgb);
        encoder.set_depth(png::BitDepth::Eight);
        encoder.set_compression(level);
        // 96 dpi, as Windows' own screenshots are tagged: 3780 pixels per metre.
        encoder.set_pixel_dims(Some(png::PixelDimensions { xppu: 3780, yppu: 3780, unit: png::Unit::Meter }));
        let mut writer = encoder.write_header().expect("writing to memory");
        writer.write_image_data(rgb).expect("writing to memory");
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn writes_a_png_that_reads_back() {
        let mut img = Bgra::filled(37, 21, [10, 20, 30, 255]);
        img.data[4 * 5..4 * 5 + 3].copy_from_slice(&[200, 100, 50]);
        let bytes = png(&img);
        assert_eq!(&bytes[..8], b"\x89PNG\r\n\x1a\n");
        let back = image::load_from_memory(&bytes).unwrap().to_rgba8();
        assert_eq!((back.width(), back.height()), (37, 21));
        assert_eq!(back.get_pixel(5, 0).0, [50, 100, 200, 255]);
        assert_eq!(back.get_pixel(0, 0).0, [30, 20, 10, 255]);
    }

    #[test]
    fn noisy_pictures_read_back_too() {
        // Pseudo-random pixels don't squeeze, so they stay at the fast level.
        let mut img = Bgra::filled(64, 64, [0, 0, 0, 255]);
        let mut x = 12345u32;
        for p in img.data.chunks_exact_mut(4) {
            x = x.wrapping_mul(1103515245).wrapping_add(12345);
            p[..3].copy_from_slice(&x.to_le_bytes()[..3]);
        }
        let back = image::load_from_memory(&png(&img)).unwrap().to_rgba8();
        assert_eq!(back.get_pixel(10, 10).0[..3], [img.pixel(10, 10)[2], img.pixel(10, 10)[1], img.pixel(10, 10)[0]]);
    }
}
