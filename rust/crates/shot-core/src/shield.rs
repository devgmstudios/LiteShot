//! Shield blur 4.2.1 by FacePrivacy.ai: an outline-preserving blur that can't be reversed. A port of
//! LiteShot.Core/ShieldBlur.cs, itself a port of the reference module (faceprivacy.ai/lib/shield-blur-4.2.1.js),
//! following technical note FP-TN-01 v1.1, <https://faceprivacy.ai/research/shield-blur/> (section numbers below are
//! the note's). The region is reduced to about eight blocks across on a randomly shifted grid, pulled toward its mean
//! colour, dithered and quantised, then smoothed and grained: the outline and colours survive, the face does not.
//! Shield Blur License 1.0 (MIT with attribution): show [`CREDIT`], linked to [`CREDIT_URL`], where users can see it.

use crate::geom::{Rect, RectF};
use crate::pixels;
use aes::Aes256;
use aes::cipher::{BlockCipherEncrypt, KeyInit};
use sha2::{Digest, Sha256};
use zeroize::Zeroize;

pub const VERSION: &str = "4.2.1";
pub const CREDIT: &str = "Shield blur by FacePrivacy.ai";
pub const CREDIT_URL: &str = "https://faceprivacy.ai";
pub const DEFAULT_STRENGTH: f32 = 20.0;

const LABEL: &str = "faceprivacy-shield-v4.2"; // the algorithm's label: unchanged in 4.2.1
const PULL: f64 = 0.45;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Shape {
    Ellipse,
    Rect,
}

/// Shield blur's result for one region: `area` in image pixels, and `pixels` holding it as BGRA rows (area.w · 4
/// bytes each) with straight alpha. The alpha is the shape's soft-edged mask, so drawing the patch over the image
/// applies the blur and leaves everything outside the shape alone.
pub struct Patch {
    pub area: Rect,
    pub pixels: Vec<u8>,
}

/// Blurs `region` (the box around a face, with some margin) of an image given as BGRA rows. `strength` is the
/// reference tool's Blur slider (5–50); `brush` the brush diameter when the area was painted; `entropy` optional
/// extra random bytes to mix in. Returns `None` when the region is too small to blur.
#[allow(clippy::too_many_arguments)]
pub fn render(
    bgra: &[u8],
    width: usize,
    height: usize,
    stride: usize,
    region: RectF,
    shape: Shape,
    strength: f32,
    brush: f32,
    entropy: &[u8],
) -> Option<Patch> {
    let s = strength.clamp(5.0, 50.0);
    let pad = s.ceil() as i32 + 4;
    let x0 = ((region.x - pad as f32).floor() as i32).max(0);
    let y0 = ((region.y - pad as f32).floor() as i32).max(0);
    let x1 = ((region.right() + pad as f32).ceil() as i32).min(width as i32);
    let y1 = ((region.bottom() + pad as f32).ceil() as i32).min(height as i32);
    let (w, h) = (x1 - x0, y1 - y0);
    if w < 2 || h < 2 || region.w <= 0.0 || region.h <= 0.0 {
        return None;
    }
    let (w, h) = (w as usize, h as usize);

    // §3.1 Block size, and the grid's random phase.
    let c = 12f32.max((brush / 6.0).max(w.min(h) as f32 / 8.0));
    let nx = 2usize.max((w as f32 / c).ceil() as usize + 1);
    let ny = 2usize.max((h as f32 / c).ceil() as usize + 1);
    let mut stream = random_stream(8 + nx * ny * 3 + w * h, entropy);
    let phi_x = stream[0] as f32 / 256.0 * c;
    let phi_y = stream[1] as f32 / 256.0 * c;

    // §3.2 Each block's mean colour, kept at 8 bits per channel like the reference's tiny canvas. q is R, G, B.
    let means = pixels::cell_means(bgra, width, height, stride, x0 as f32 - phi_x, y0 as f32 - phi_y, c, c, nx, ny);
    let mut q = vec![0f64; nx * ny * 3];
    for k in 0..nx * ny {
        for ch in 0..3 {
            q[k * 3 + ch] = to_byte(means[k * 3 + 2 - ch] as f64);
        }
    }

    // §3.3 Pull every block 45% toward the mean of the blocks whose centre is inside the shape, then add noise that
    // is mostly shared by the three channels, and quantise each channel to a step of 10.
    let (rx, ry, rw, rh) = (region.x - x0 as f32, region.y - y0 as f32, region.w, region.h);
    let mut mean = [0f64; 3];
    let mut inside = 0usize;
    for j in 0..ny {
        for i in 0..nx {
            if !is_inside(shape, i as f32 * c - phi_x + c / 2.0, j as f32 * c - phi_y + c / 2.0, rx, ry, rw, rh) {
                continue;
            }
            for ch in 0..3 {
                mean[ch] += q[(j * nx + i) * 3 + ch];
            }
            inside += 1;
        }
    }
    if inside > 0 {
        for m in &mut mean {
            *m /= inside as f64;
        }
    }
    for k in 0..nx * ny {
        let lum = (stream[8 + k * 3] % 13) as i32 - 6;
        for ch in 0..3 {
            let mut v = q[k * 3 + ch];
            if inside > 0 {
                v = to_byte(v + PULL * (mean[ch] - v));
            }
            let nu = lum + if ch == 0 { 0 } else { (stream[8 + k * 3 + ch] % 3) as i32 - 1 };
            q[k * 3 + ch] = (((v + nu as f64) / 10.0 + 0.5).floor() * 10.0).clamp(0.0, 255.0);
        }
    }

    // §3.4 Upsample the blocks bilinearly back onto the shifted grid, smooth with a Gaussian, then add grain.
    let mut planes = [vec![0f32; w * h], vec![0f32; w * h], vec![0f32; w * h]];
    for py in 0..h {
        let v = (py as f32 + 0.5 + phi_y) / c - 0.5;
        let j0 = v.floor();
        let fy = (v - j0) as f64;
        let j0 = j0 as i64;
        let ja = j0.clamp(0, ny as i64 - 1) as usize;
        let jb = (j0 + 1).clamp(0, ny as i64 - 1) as usize;
        for px in 0..w {
            let u = (px as f32 + 0.5 + phi_x) / c - 0.5;
            let i0 = u.floor();
            let fx = (u - i0) as f64;
            let i0 = i0 as i64;
            let ia = i0.clamp(0, nx as i64 - 1) as usize;
            let ib = (i0 + 1).clamp(0, nx as i64 - 1) as usize;
            for (ch, plane) in planes.iter_mut().enumerate() {
                let top = q[(ja * nx + ia) * 3 + ch] * (1.0 - fx) + q[(ja * nx + ib) * 3 + ch] * fx;
                let bottom = q[(jb * nx + ia) * 3 + ch] * (1.0 - fx) + q[(jb * nx + ib) * 3 + ch] * fx;
                plane[py * w + px] = (top * (1.0 - fy) + bottom * fy) as f32;
            }
        }
    }
    for plane in &mut planes {
        pixels::gaussian_blur(plane, w, h, 3f32.max(0.6 * s));
    }

    // Keep it to the region's shape, with a soft 1 px edge.
    let mut m = mask(shape, w, h, rx, ry, rw, rh);
    pixels::gaussian_blur(&mut m, w, h, 1.0);

    let mut out = vec![0u8; w * h * 4];
    let g0 = 8 + nx * ny * 3;
    for i in 0..w * h {
        let grain = (stream[g0 + i] % 9) as i32 - 4;
        let px = |v: f32| (to_byte(v as f64) as i32 + grain).clamp(0, 255) as u8;
        out[i * 4] = px(planes[2][i]);
        out[i * 4 + 1] = px(planes[1][i]);
        out[i * 4 + 2] = px(planes[0][i]);
        out[i * 4 + 3] = to_byte(m[i] as f64 * 255.0) as u8;
    }
    stream.zeroize();
    Some(Patch { area: Rect::new(x0, y0, w as i32, h as i32), pixels: out })
}

/// Draws a patch over an image given as BGRA rows (source-over, straight alpha).
pub fn blend(patch: &Patch, bgra: &mut [u8], stride: usize) {
    let a = patch.area;
    let (w, h) = (a.w as usize, a.h as usize);
    for y in 0..h {
        for x in 0..w {
            let p = (y * w + x) * 4;
            let o = (a.y as usize + y) * stride + (a.x as usize + x) * 4;
            let alpha = patch.pixels[p + 3] as u32;
            if alpha == 0 {
                continue;
            }
            for ch in 0..3 {
                bgra[o + ch] = ((patch.pixels[p + ch] as u32 * alpha + bgra[o + ch] as u32 * (255 - alpha) + 127) / 255) as u8;
            }
        }
    }
}

fn is_inside(shape: Shape, px: f32, py: f32, rx: f32, ry: f32, rw: f32, rh: f32) -> bool {
    match shape {
        Shape::Rect => px >= rx && py >= ry && px < rx + rw && py < ry + rh,
        Shape::Ellipse => sq((px - rx - rw / 2.0) / (rw / 2.0)) + sq((py - ry - rh / 2.0) / (rh / 2.0)) <= 1.0,
    }
}

// How much of each pixel the shape covers: exact for a rectangle, 4 × 4 samples near an ellipse's edge.
fn mask(shape: Shape, w: usize, h: usize, rx: f32, ry: f32, rw: f32, rh: f32) -> Vec<f32> {
    let mut m = vec![0f32; w * h];
    let band = 1.0 / (rw / 2.0).min(rh / 2.0);
    for py in 0..h {
        for px in 0..w {
            let (fx, fy) = (px as f32, py as f32);
            let cover = match shape {
                Shape::Rect => {
                    ((fx + 1.0).min(rx + rw) - fx.max(rx)).clamp(0.0, 1.0) * ((fy + 1.0).min(ry + rh) - fy.max(ry)).clamp(0.0, 1.0)
                }
                Shape::Ellipse => {
                    let d = (sq((fx + 0.5 - rx - rw / 2.0) / (rw / 2.0)) + sq((fy + 0.5 - ry - rh / 2.0) / (rh / 2.0))).sqrt();
                    if d <= 1.0 - band {
                        1.0
                    } else if d >= 1.0 + band {
                        0.0
                    } else {
                        let mut n = 0;
                        for sy in 0..4 {
                            for sx in 0..4 {
                                let (qx, qy) = (fx + (sx as f32 + 0.5) / 4.0, fy + (sy as f32 + 0.5) / 4.0);
                                if is_inside(shape, qx, qy, rx, ry, rw, rh) {
                                    n += 1;
                                }
                            }
                        }
                        n as f32 / 16.0
                    }
                }
            };
            m[py * w + px] = cover;
        }
    }
    m
}

/// §4: the random stream. SHA-256 over the version label, 32 bytes from the system CSPRNG and any extra entropy is the
/// key for AES-256-CTR over zeros, from a random counter block whose last 64 bits count (as Web Crypto's AES-CTR with
/// length 64 does).
fn random_stream(length: usize, entropy: &[u8]) -> Vec<u8> {
    let mut seed = Vec::with_capacity(LABEL.len() + 32 + entropy.len());
    seed.extend_from_slice(LABEL.as_bytes());
    let mut fresh = [0u8; 32];
    getrandom::fill(&mut fresh).expect("the system random number generator failed");
    seed.extend_from_slice(&fresh);
    seed.extend_from_slice(entropy);
    let mut key = Sha256::digest(&seed);
    seed.zeroize();
    fresh.zeroize();

    let mut counter = [0u8; 16];
    getrandom::fill(&mut counter).expect("the system random number generator failed");
    let low = u64::from_be_bytes(counter[8..].try_into().unwrap());
    let cipher = Aes256::new(&key);
    key.as_mut_slice().zeroize();
    let blocks = length.div_ceil(16);
    let mut stream = Vec::with_capacity(blocks * 16);
    for b in 0..blocks {
        let mut block = aes::Block::default();
        block[..8].copy_from_slice(&counter[..8]);
        block[8..].copy_from_slice(&low.wrapping_add(b as u64).to_be_bytes());
        cipher.encrypt_block(&mut block);
        stream.extend_from_slice(&block);
    }
    stream.truncate(length);
    stream
}

// How Uint8ClampedArray stores a number: rounded half to even, clamped to 0–255.
fn to_byte(v: f64) -> f64 {
    v.round_ties_even().clamp(0.0, 255.0)
}

fn sq(v: f32) -> f32 {
    v * v
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::image::Bgra;

    // A face-like test card: dark eyes and mouth on a skin tone, on a light background.
    fn card() -> Bgra {
        let mut img = Bgra::filled(200, 200, [235, 235, 235, 255]);
        for y in 40..160 {
            for x in 50..150 {
                let o = y * img.stride + x * 4;
                let dark = ((70..90).contains(&y) && ((70..85).contains(&x) || (115..130).contains(&x)))
                    || ((125..135).contains(&y) && (80..120).contains(&x));
                img.data[o..o + 3].copy_from_slice(if dark { &[30, 30, 40] } else { &[120, 160, 210] });
            }
        }
        img
    }

    #[test]
    fn blurs_inside_the_oval_and_leaves_the_rest() {
        let img = card();
        let region = RectF::new(50.0, 40.0, 100.0, 120.0);
        let patch = render(&img.data, img.width, img.height, img.stride, region, Shape::Ellipse, DEFAULT_STRENGTH, 0.0, &[])
            .expect("a patch");
        let mut out = img.clone();
        blend(&patch, &mut out.data, out.stride);
        // Outside the patch nothing changes; the corners of the patch are outside the oval too.
        assert_eq!(out.pixel(5, 5), img.pixel(5, 5));
        let a = patch.area;
        assert_eq!(out.pixel(a.x as usize + 1, a.y as usize + 1), img.pixel(a.x as usize + 1, a.y as usize + 1));
        // The eyes and mouth are gone: the darkest pixel in the face is far lighter than they were.
        let darkest = (60..140).flat_map(|y| (60..140).map(move |x| (x, y))).map(|(x, y)| out.pixel(x, y)[0]).min().unwrap();
        assert!(darkest > 70, "darkest {darkest}");
    }

    #[test]
    fn two_runs_differ_so_it_cannot_be_averaged_away() {
        let img = card();
        let region = RectF::new(50.0, 40.0, 100.0, 120.0);
        let a = render(&img.data, 200, 200, 800, region, Shape::Ellipse, 20.0, 0.0, &[]).unwrap();
        let b = render(&img.data, 200, 200, 800, region, Shape::Ellipse, 20.0, 0.0, &[]).unwrap();
        assert_ne!(a.pixels, b.pixels);
    }

    #[test]
    fn too_small_gives_nothing() {
        let img = card();
        assert!(render(&img.data, 200, 200, 800, RectF::new(10.0, 10.0, 0.0, 5.0), Shape::Rect, 20.0, 0.0, &[]).is_none());
    }
}
