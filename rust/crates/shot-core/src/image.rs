//! A captured image: 32-bit BGRA rows, the layout screen capture gives on Windows and macOS, so nothing is converted.

use crate::geom::Rect;

#[derive(Clone)]
pub struct Bgra {
    pub width: usize,
    pub height: usize,
    /// Bytes per row: at least `width * 4`; capture APIs often pad rows.
    pub stride: usize,
    pub data: Vec<u8>,
}

impl Bgra {
    /// A new image filled with one colour.
    pub fn filled(width: usize, height: usize, [b, g, r, a]: [u8; 4]) -> Self {
        let mut data = Vec::with_capacity(width * height * 4);
        for _ in 0..width * height {
            data.extend_from_slice(&[b, g, r, a]);
        }
        Self { width, height, stride: width * 4, data }
    }

    /// Wraps BGRA rows; `None` when the buffer is too small for the size given.
    pub fn from_raw(width: usize, height: usize, stride: usize, data: Vec<u8>) -> Option<Self> {
        (stride >= width * 4 && data.len() >= stride * height.saturating_sub(1) + width * 4)
            .then_some(Self { width, height, stride, data })
    }

    /// From RGBA rows without padding (as image decoders give them).
    pub fn from_rgba(width: usize, height: usize, rgba: &[u8]) -> Self {
        let mut data = rgba[..width * height * 4].to_vec();
        for p in data.chunks_exact_mut(4) {
            p.swap(0, 2);
        }
        Self { width, height, stride: width * 4, data }
    }

    /// RGBA rows without padding (for image encoders).
    pub fn to_rgba(&self) -> Vec<u8> {
        let mut out = Vec::with_capacity(self.width * self.height * 4);
        for y in 0..self.height {
            let row = &self.data[y * self.stride..y * self.stride + self.width * 4];
            for p in row.chunks_exact(4) {
                out.extend_from_slice(&[p[2], p[1], p[0], p[3]]);
            }
        }
        out
    }

    pub fn bounds(&self) -> Rect {
        Rect::new(0, 0, self.width as i32, self.height as i32)
    }

    /// The pixel at (x, y) as [b, g, r, a].
    pub fn pixel(&self, x: usize, y: usize) -> [u8; 4] {
        let o = y * self.stride + x * 4;
        [self.data[o], self.data[o + 1], self.data[o + 2], self.data[o + 3]]
    }

    /// A copy of `area` (clipped to the image) as a new image.
    pub fn crop(&self, area: Rect) -> Option<Bgra> {
        let a = area.intersect(&self.bounds())?;
        if a.w <= 0 || a.h <= 0 {
            return None;
        }
        let (w, h) = (a.w as usize, a.h as usize);
        let mut data = Vec::with_capacity(w * h * 4);
        for y in 0..h {
            let o = (a.y as usize + y) * self.stride + a.x as usize * 4;
            data.extend_from_slice(&self.data[o..o + w * 4]);
        }
        Some(Bgra { width: w, height: h, stride: w * 4, data })
    }
}
