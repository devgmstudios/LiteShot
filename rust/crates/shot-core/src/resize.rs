//! Resizing BGRA images, with SIMD (fast_image_resize).

use crate::image::Bgra;
use fast_image_resize::images::{Image, ImageRef};
use fast_image_resize::{FilterType, PixelType, ResizeAlg, ResizeOptions, Resizer};

#[derive(Clone, Copy, Debug)]
pub enum Filter {
    /// Averages what each output pixel covers when shrinking; linear when enlarging.
    Bilinear,
    /// Catmull-Rom bicubic, what GDI+ calls high-quality bicubic.
    Bicubic,
}

/// `src` resized to `width` × `height`.
pub fn resize(src: &Bgra, width: usize, height: usize, filter: Filter) -> Bgra {
    let width = width.max(1);
    let height = height.max(1);
    if width == src.width && height == src.height {
        return src.clone();
    }
    // The resizer reads packed rows; capture buffers already are (32-bit rows need no padding).
    let packed;
    let data = if src.stride == src.width * 4 {
        &src.data[..src.width * src.height * 4]
    } else {
        packed = src.crop(src.bounds()).expect("a non-empty image");
        &packed.data[..]
    };
    let from = ImageRef::new(src.width as u32, src.height as u32, data, PixelType::U8x4).expect("the buffer fits");
    let mut to = Image::new(width as u32, height as u32, PixelType::U8x4);
    let alg = ResizeAlg::Convolution(match filter {
        Filter::Bilinear => FilterType::Bilinear,
        Filter::Bicubic => FilterType::CatmullRom,
    });
    Resizer::new().resize(&from, &mut to, &ResizeOptions::new().resize_alg(alg)).expect("same pixel types");
    Bgra { width, height, stride: width * 4, data: to.into_vec() }
}
