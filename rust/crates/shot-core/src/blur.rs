//! The blurs drawn over what "Hide personal info" finds, and by the Blur tool. A port of BlurShape in the C# app's
//! Annotations.cs. Text is shrunk to a few pixels per letter before it's smoothed, so the blur can't be reversed, and
//! drawn inside a rounded rectangle; faces get Shield blur (see `shield`) inside an oval.

use crate::geom::{Rect, RectF};
use crate::image::Bgra;
use crate::privacy::Redaction;
use crate::resize::{self, Filter};
use crate::shield;

/// The block size for blurring text of this height: about one block per letter (BlurFor in the C# app).
pub fn text_strength(area: Rect) -> f32 {
    3f32.max(area.h as f32 * 0.32)
}

/// Blurs `area` of `src` into `dst` (the same size), inside a rounded rectangle: the area is shrunk to blocks of
/// `size` pixels, the blocks are smoothed into their neighbours, and the result is enlarged again bicubically.
pub fn text(src: &Bgra, dst: &mut Bgra, area: RectF, size: f32) {
    let Some(r) = area.round().intersect(&src.bounds()) else { return };
    if r.w < 2 || r.h < 2 {
        return;
    }
    let block = 2.max(size.round_ties_even() as i32);
    let (w, h) = (((r.w + block - 1) / block).max(1) as usize, ((r.h + block - 1) / block).max(1) as usize);
    let region = src.crop(r).expect("inside the image");
    let mut small = resize::resize(&region, w, h, Filter::Bilinear);
    box_blur(&mut small);
    // Bicubic enlarging of the tiny copy is what turns the blocks into a smooth blur.
    let big = resize::resize(&small, r.w as usize, r.h as usize, Filter::Bicubic);

    // Drawn inside the shape's rounded rectangle, antialiased.
    let radius = (area.w.min(area.h) / 2.0).min(3f32.max(size));
    for y in 0..r.h as usize {
        for x in 0..r.w as usize {
            let (px, py) = (r.x as f32 + x as f32 + 0.5, r.y as f32 + y as f32 + 0.5);
            let cover = rounded_rect_cover(area, radius, px, py);
            if cover <= 0.0 {
                continue;
            }
            let s = (y * r.w as usize + x) * 4;
            let o = (r.y as usize + y) * dst.stride + (r.x as usize + x) * 4;
            for ch in 0..3 {
                let v = big.data[s + ch] as f32 * cover + dst.data[o + ch] as f32 * (1.0 - cover);
                dst.data[o + ch] = v.round() as u8;
            }
        }
    }
}

/// Shield blur over the oval in `area` of `src`, drawn into `dst`.
pub fn face(src: &Bgra, dst: &mut Bgra, area: RectF, strength: f32) {
    let strength = strength.clamp(5.0, 50.0);
    if let Some(patch) = shield::render(&src.data, src.width, src.height, src.stride, area, shield::Shape::Ellipse, strength, 0.0, &[]) {
        shield::blend(&patch, &mut dst.data, dst.stride);
    }
}

/// Every finding blurred, each from the original pixels (as "Hide personal info" does when it saves).
pub fn apply(src: &Bgra, found: &[Redaction]) -> Bgra {
    let mut out = src.clone();
    for r in found {
        if r.face {
            face(src, &mut out, r.area.to_f(), shield::DEFAULT_STRENGTH);
        } else {
            text(src, &mut out, r.area.to_f(), text_strength(r.area));
        }
    }
    out
}

// How much of the pixel centred at (px, py) is inside the rounded rectangle: a 1 px antialiased edge.
fn rounded_rect_cover(r: RectF, radius: f32, px: f32, py: f32) -> f32 {
    // The signed distance to a rounded box: negative inside.
    let qx = (px - r.x - r.w / 2.0).abs() - (r.w / 2.0 - radius);
    let qy = (py - r.y - r.h / 2.0).abs() - (r.h / 2.0 - radius);
    let distance = (qx.max(0.0).powi(2) + qy.max(0.0).powi(2)).sqrt() + qx.max(qy).min(0.0) - radius;
    (0.5 - distance).clamp(0.0, 1.0)
}

// One 3×3 box blur pass, in place, so neighbouring blocks blend.
fn box_blur(img: &mut Bgra) {
    let (w, h) = (img.width, img.height);
    if w < 2 && h < 2 {
        return;
    }
    let copy = img.data.clone();
    for y in 0..h {
        for x in 0..w {
            for c in 0..4 {
                let (mut sum, mut n) = (0u32, 0u32);
                for yy in y.saturating_sub(1)..=(y + 1).min(h - 1) {
                    for xx in x.saturating_sub(1)..=(x + 1).min(w - 1) {
                        sum += copy[yy * img.stride + xx * 4 + c] as u32;
                        n += 1;
                    }
                }
                img.data[y * img.stride + x * 4 + c] = (sum / n) as u8;
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    // Black text-like stripes on white.
    fn stripes(w: usize, h: usize) -> Bgra {
        let mut img = Bgra::filled(w, h, [255, 255, 255, 255]);
        for y in 10..30 {
            for x in (10..190).filter(|x| x % 6 < 2) {
                let o = y * img.stride + x * 4;
                img.data[o..o + 3].copy_from_slice(&[0, 0, 0]);
            }
        }
        img
    }

    #[test]
    fn text_blur_smooths_inside_and_leaves_outside() {
        let src = stripes(200, 40);
        let mut out = src.clone();
        let area = RectF::new(8.0, 8.0, 184.0, 24.0);
        text(&src, &mut out, area, text_strength(area.round()));
        // Inside: the stripes are gone, everything is a mid grey.
        let (lo, hi) = (12..28).flat_map(|y| (20..180).map(move |x| (x, y))).fold((255u8, 0u8), |(lo, hi), (x, y)| {
            let v = out.pixel(x, y)[0];
            (lo.min(v), hi.max(v))
        });
        assert!(hi - lo < 40 && lo > 100 && hi < 230, "inside ranges {lo}..{hi}");
        // Outside the area nothing changes.
        assert_eq!(out.pixel(2, 2), src.pixel(2, 2));
        assert_eq!(out.pixel(195, 35), src.pixel(195, 35));
    }

    #[test]
    fn rounded_corners_are_left_alone() {
        let src = stripes(200, 40);
        let mut out = src.clone();
        let area = RectF::new(10.0, 10.0, 60.0, 20.0);
        text(&src, &mut out, area, 8.0);
        // The very corner pixel is outside the 8 px rounding.
        assert_eq!(out.pixel(10, 10), src.pixel(10, 10));
        assert_ne!(out.pixel(40, 20), src.pixel(40, 20));
    }

    #[test]
    fn cover_is_one_inside_zero_outside() {
        let r = RectF::new(0.0, 0.0, 100.0, 40.0);
        assert_eq!(rounded_rect_cover(r, 10.0, 50.0, 20.0), 1.0);
        assert_eq!(rounded_rect_cover(r, 10.0, 0.5, 0.5), 0.0);
        assert_eq!(rounded_rect_cover(r, 10.0, 101.0, 20.0), 0.0);
        assert!((rounded_rect_cover(r, 10.0, 99.5, 20.0) - 1.0).abs() < 1e-6);
    }
}
