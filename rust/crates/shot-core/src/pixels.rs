//! Pixel work shared by Shield blur and the face detector, on BGRA rows. A port of LiteShot.Core/Pixels.cs.

use crate::geom::Rect;

/// The exact mean colour of each cell of a grid laid over the image. Cell (i, j) covers
/// [left + i·cell_w, left + (i+1)·cell_w) × [top + j·cell_h, top + (j+1)·cell_h); pixels it only partly covers count by
/// their overlap, and outside the image the edge pixels repeat. Returns cols·rows·3 values in B, G, R order.
#[allow(clippy::too_many_arguments)]
pub fn cell_means(
    bgra: &[u8],
    width: usize,
    height: usize,
    stride: usize,
    left: f32,
    top: f32,
    cell_w: f32,
    cell_h: f32,
    cols: usize,
    rows: usize,
) -> Vec<f32> {
    let xs = coverage(left, cell_w, cols, width);
    let ys = coverage(top, cell_h, rows, height);
    let mut means = vec![0f32; cols * rows * 3];
    for j in 0..rows {
        for i in 0..cols {
            let (mut b, mut g, mut r, mut total) = (0f64, 0f64, 0f64, 0f64);
            for &(y, wy) in &ys[j] {
                let row = y * stride;
                for &(x, wx) in &xs[i] {
                    let w = wx as f64 * wy as f64;
                    let o = row + x * 4;
                    b += w * bgra[o] as f64;
                    g += w * bgra[o + 1] as f64;
                    r += w * bgra[o + 2] as f64;
                    total += w;
                }
            }
            let k = (j * cols + i) * 3;
            means[k] = (b / total) as f32;
            means[k + 1] = (g / total) as f32;
            means[k + 2] = (r / total) as f32;
        }
    }
    means
}

/// Writes `window` of the image, resized to `sw` × `sh`, into three float planes (B, G, R, values 0–255) of
/// `plane_width` × `plane_size / plane_width`. Shrinking averages the pixels each output pixel covers; enlarging
/// interpolates bilinearly.
#[allow(clippy::too_many_arguments)]
pub fn to_planes(
    bgra: &[u8],
    width: usize,
    height: usize,
    stride: usize,
    window: Rect,
    sw: usize,
    sh: usize,
    planes: &mut [f32],
    plane_width: usize,
    plane_size: usize,
) {
    let (wx0, wy0, ww, wh) = (window.x as usize, window.y as usize, window.w as usize, window.h as usize);
    if sw == ww && sh == wh {
        for y in 0..sh {
            for x in 0..sw {
                let o = (wy0 + y) * stride + (wx0 + x) * 4;
                let t = y * plane_width + x;
                planes[t] = bgra[o] as f32;
                planes[plane_size + t] = bgra[o + 1] as f32;
                planes[2 * plane_size + t] = bgra[o + 2] as f32;
            }
        }
    } else if sw < ww {
        let means = cell_means(
            bgra,
            width,
            height,
            stride,
            window.x as f32,
            window.y as f32,
            ww as f32 / sw as f32,
            wh as f32 / sh as f32,
            sw,
            sh,
        );
        for y in 0..sh {
            for x in 0..sw {
                let k = (y * sw + x) * 3;
                let t = y * plane_width + x;
                planes[t] = means[k];
                planes[plane_size + t] = means[k + 1];
                planes[2 * plane_size + t] = means[k + 2];
            }
        }
    } else {
        let fx = ww as f32 / sw as f32;
        let fy = wh as f32 / sh as f32;
        let (wmax, hmax) = (width as i64 - 1, height as i64 - 1);
        for y in 0..sh {
            let v = window.y as f32 + (y as f32 + 0.5) * fy - 0.5;
            let y0 = v.floor();
            let wy = v - y0;
            let y0 = y0 as i64;
            let ra = y0.clamp(0, hmax) as usize * stride;
            let rb = (y0 + 1).clamp(0, hmax) as usize * stride;
            for x in 0..sw {
                let u = window.x as f32 + (x as f32 + 0.5) * fx - 0.5;
                let x0 = u.floor();
                let wx = u - x0;
                let x0 = x0 as i64;
                let ca = x0.clamp(0, wmax) as usize * 4;
                let cb = (x0 + 1).clamp(0, wmax) as usize * 4;
                let t = y * plane_width + x;
                for ch in 0..3 {
                    let top = bgra[ra + ca + ch] as f32 * (1.0 - wx) + bgra[ra + cb + ch] as f32 * wx;
                    let bottom = bgra[rb + ca + ch] as f32 * (1.0 - wx) + bgra[rb + cb + ch] as f32 * wx;
                    planes[ch * plane_size + t] = top * (1.0 - wy) + bottom * wy;
                }
            }
        }
    }
}

/// True when a window of the image is nearly one flat colour (a blank margin, an empty desktop).
pub fn is_flat(bgra: &[u8], stride: usize, window: Rect) -> bool {
    let (mut low, mut high) = (255i32, 0i32);
    let mut y = window.y;
    while y < window.bottom() {
        let mut x = window.x;
        while x < window.right() {
            let o = y as usize * stride + x as usize * 4;
            let luma = (bgra[o] as i32 + 2 * bgra[o + 1] as i32 + bgra[o + 2] as i32) / 4;
            low = low.min(luma);
            high = high.max(luma);
            if high - low > 16 {
                return false;
            }
            x += 3;
        }
        y += 3;
    }
    true
}

// For each of `count` cells starting at `start`, the pixels it touches (clamped to the image) and how much of each.
fn coverage(start: f32, cell: f32, count: usize, size: usize) -> Vec<Vec<(usize, f32)>> {
    let max = size as i64 - 1;
    (0..count)
        .map(|i| {
            let a = start + i as f32 * cell;
            let b = a + cell;
            let mut touched = Vec::new();
            let mut p = a.floor() as i64;
            while (p as f32) < b {
                let w = b.min(p as f32 + 1.0) - a.max(p as f32);
                if w > 0.0 {
                    touched.push((p.clamp(0, max) as usize, w));
                }
                p += 1;
            }
            touched
        })
        .collect()
}

/// Gaussian blur with standard deviation `sigma`, in place on one plane, done as the W3C filter spec describes for
/// feGaussianBlur (and browsers implement CSS blur()): three box blurs in each direction. Edge pixels repeat.
pub fn gaussian_blur(plane: &mut [f32], width: usize, height: usize, sigma: f32) {
    let d = (sigma * 3.0 * (2.0 * std::f32::consts::PI).sqrt() / 4.0 + 0.5).floor() as i32;
    if d < 1 {
        return;
    }
    // Odd d: three centred boxes of d. Even d: boxes of d leaning left, then right, then one of d + 1 centred.
    let passes: [(usize, usize); 3] = if d % 2 == 1 {
        let h = ((d - 1) / 2) as usize;
        [(h, h); 3]
    } else {
        let h = (d / 2) as usize;
        [(h, h - 1), (h - 1, h), (h, h)]
    };
    let mut line = vec![0f32; width.max(height)];
    for &(l, r) in &passes {
        for y in 0..height {
            box_line(plane, y * width, 1, width, l, r, &mut line);
        }
    }
    for &(l, r) in &passes {
        for x in 0..width {
            box_line(plane, x, width, height, l, r, &mut line);
        }
    }
}

// Replaces each value of one row or column with the mean of the values from `left` before it to `right` after it.
fn box_line(data: &mut [f32], start: usize, step: usize, count: usize, left: usize, right: usize, line: &mut [f32]) {
    for i in 0..count {
        line[i] = data[start + i * step];
    }
    let last = count as i64 - 1;
    let mut sum = 0f64;
    for k in -(left as i64)..=right as i64 {
        sum += line[k.clamp(0, last) as usize] as f64;
    }
    let n = (left + right + 1) as f32;
    for i in 0..count {
        data[start + i * step] = (sum / n as f64) as f32;
        sum += line[(i + right + 1).min(count - 1)] as f64 - line[i.saturating_sub(left)] as f64;
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn cell_means_of_a_flat_image_are_its_colour() {
        let img = crate::image::Bgra::filled(10, 7, [10, 20, 30, 255]);
        let m = cell_means(&img.data, 10, 7, 40, -1.3, 0.4, 3.5, 2.25, 4, 4);
        assert!(m.chunks(3).all(|c| (c[0] - 10.0).abs() < 1e-4 && (c[1] - 20.0).abs() < 1e-4 && (c[2] - 30.0).abs() < 1e-4));
    }

    #[test]
    fn gaussian_blur_keeps_the_mean_and_spreads_a_spike() {
        let (w, h) = (21, 21);
        let mut p = vec![0f32; w * h];
        p[10 * w + 10] = 441.0;
        gaussian_blur(&mut p, w, h, 2.0);
        let sum: f32 = p.iter().sum();
        assert!((sum - 441.0).abs() < 0.5, "sum {sum}");
        assert!(p[10 * w + 10] < 50.0 && p[10 * w + 12] > 1.0);
    }
}
