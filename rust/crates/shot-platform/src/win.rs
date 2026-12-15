//! Windows: GDI screen capture, Windows.Media.Ocr, the Win32 clipboard. Ports of the C# app's ScreenCapture.cs,
//! OcrService.cs and ImageOutput.CopyToClipboard.

use super::{Memory, Result};
use fast_image_resize::images::{Image, ImageRef};
use fast_image_resize::{FilterType, PixelType, ResizeAlg, ResizeOptions, Resizer};
use shot_core::geom::{Rect, RectF};
use shot_core::image::Bgra;
use shot_core::privacy::OcrWord;
use windows::Graphics::Imaging::{BitmapAlphaMode, BitmapBufferAccessMode, BitmapPixelFormat, SoftwareBitmap};
use windows::Media::Ocr::OcrEngine;
use windows::Win32::Foundation::{HANDLE, HGLOBAL};
use windows::Win32::Graphics::Gdi::*;
use windows::Win32::System::Com::{COINIT_MULTITHREADED, CoInitializeEx};
use windows::Win32::System::DataExchange::{CloseClipboard, EmptyClipboard, OpenClipboard, RegisterClipboardFormatW, SetClipboardData};
use windows::Win32::System::Memory::{GMEM_MOVEABLE, GlobalAlloc, GlobalLock, GlobalUnlock};
use windows::Win32::System::Ole::CF_DIB;
use windows::Win32::System::ProcessStatus::{GetProcessMemoryInfo, PROCESS_MEMORY_COUNTERS, PROCESS_MEMORY_COUNTERS_EX};
use windows::Win32::System::Threading::GetCurrentProcess;
use windows::Win32::System::WinRT::IMemoryBufferByteAccess;
use windows::Win32::UI::HiDpi::{DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2, SetProcessDpiAwarenessContext};
use windows::Win32::UI::WindowsAndMessaging::*;
use windows::core::{Interface, w};

pub fn init() {
    unsafe {
        // Fails harmlessly when a manifest has already set it.
        let _ = SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        let _ = CoInitializeEx(None, COINIT_MULTITHREADED);
    }
}

pub fn virtual_screen() -> Rect {
    unsafe {
        Rect::new(
            GetSystemMetrics(SM_XVIRTUALSCREEN),
            GetSystemMetrics(SM_YVIRTUALSCREEN),
            GetSystemMetrics(SM_CXVIRTUALSCREEN),
            GetSystemMetrics(SM_CYVIRTUALSCREEN),
        )
    }
}

pub fn capture(area: Rect) -> Result<Bgra> {
    if area.w <= 0 || area.h <= 0 {
        return Err("nothing to capture: the area is empty".into());
    }
    let (w, h) = (area.w as usize, area.h as usize);
    let mut data = vec![0u8; w * h * 4];
    unsafe {
        let screen = GetDC(None);
        if screen.is_invalid() {
            return Err("can't read the screen".into());
        }
        let mem = CreateCompatibleDC(Some(screen));
        let bitmap = CreateCompatibleBitmap(screen, area.w, area.h);
        let old = SelectObject(mem, bitmap.into());
        let copied = BitBlt(mem, 0, 0, area.w, area.h, Some(screen), area.x, area.y, SRCCOPY);
        SelectObject(mem, old);
        // Top-down 32-bit rows, straight into our buffer.
        let mut info = BITMAPINFO {
            bmiHeader: BITMAPINFOHEADER {
                biSize: size_of::<BITMAPINFOHEADER>() as u32,
                biWidth: area.w,
                biHeight: -area.h,
                biPlanes: 1,
                biBitCount: 32,
                biCompression: BI_RGB.0,
                ..Default::default()
            },
            ..Default::default()
        };
        let lines = GetDIBits(mem, bitmap, 0, area.h as u32, Some(data.as_mut_ptr().cast()), &mut info, DIB_RGB_COLORS);
        let _ = DeleteObject(bitmap.into());
        let _ = DeleteDC(mem);
        ReleaseDC(None, screen);
        copied?;
        if lines != area.h {
            return Err("the screen couldn't be read".into());
        }
    }
    // GDI leaves alpha at 0; the screen is opaque.
    for a in data.iter_mut().skip(3).step_by(4) {
        *a = 255;
    }
    Ok(Bgra { width: w, height: h, stride: w * 4, data })
}

pub fn ocr_words(img: &Bgra) -> Result<Vec<Vec<OcrWord>>> {
    let engine = OcrEngine::TryCreateFromUserProfileLanguages()
        .map_err(|_| "No OCR language is installed. Add one under Settings › Time & language › Language & region.")?;
    // Upscaling helps with small screen text; cap the work for big multi-monitor captures.
    let max = OcrEngine::MaxImageDimension()? as f32;
    let (iw, ih) = (img.width as f32, img.height as f32);
    let mut scale = 2f32.min((16_000_000f32 / (iw * ih).max(1.0)).sqrt());
    scale = 1f32.max(scale.min((max / iw).min(max / ih)));
    let (sw, sh) = (((iw * scale) as usize).max(1), ((ih * scale) as usize).max(1));

    // The image goes straight into the OCR's own bitmap, enlarged on the way: no PNG round trip, no extra copies.
    let bitmap = SoftwareBitmap::CreateWithAlpha(BitmapPixelFormat::Bgra8, sw as i32, sh as i32, BitmapAlphaMode::Premultiplied)?;
    {
        let buffer = bitmap.LockBuffer(BitmapBufferAccessMode::Write)?;
        let plane = buffer.GetPlaneDescription(0)?;
        let reference = buffer.CreateReference()?;
        let access: IMemoryBufferByteAccess = reference.cast()?;
        let (mut ptr, mut capacity) = (std::ptr::null_mut(), 0u32);
        unsafe { access.GetBuffer(&mut ptr, &mut capacity)? };
        let bytes = unsafe { std::slice::from_raw_parts_mut(ptr, capacity as usize) };
        let (start, stride) = (plane.StartIndex as usize, plane.Stride as usize);
        if stride == sw * 4 {
            resize_into(img, &mut bytes[start..start + sw * sh * 4], sw, sh)?;
        } else {
            let mut packed = vec![0u8; sw * sh * 4];
            resize_into(img, &mut packed, sw, sh)?;
            for y in 0..sh {
                bytes[start + y * stride..start + y * stride + sw * 4].copy_from_slice(&packed[y * sw * 4..(y + 1) * sw * 4]);
            }
        }
        reference.Close()?;
        buffer.Close()?;
    }
    let result = engine.RecognizeAsync(&bitmap)?.join()?;
    let mut lines = Vec::new();
    for line in result.Lines()? {
        let mut words = Vec::new();
        for word in line.Words()? {
            let b = word.BoundingRect()?;
            words.push(OcrWord {
                text: String::from_utf16_lossy(&word.Text()?),
                bounds: RectF::new(b.X / scale, b.Y / scale, b.Width / scale, b.Height / scale),
            });
        }
        lines.push(words);
    }
    Ok(lines)
}

// `img` resized to sw × sh with Catmull-Rom (GDI+'s high-quality bicubic), into packed rows in `out`.
fn resize_into(img: &Bgra, out: &mut [u8], sw: usize, sh: usize) -> Result<()> {
    let packed;
    let data = if img.stride == img.width * 4 {
        &img.data[..img.width * img.height * 4]
    } else {
        packed = img.crop(img.bounds()).ok_or("empty image")?;
        &packed.data[..]
    };
    if sw == img.width && sh == img.height {
        out.copy_from_slice(data);
        return Ok(());
    }
    let from = ImageRef::new(img.width as u32, img.height as u32, data, PixelType::U8x4)?;
    let mut to = Image::from_slice_u8(sw as u32, sh as u32, out, PixelType::U8x4)?;
    let options = ResizeOptions::new().resize_alg(ResizeAlg::Convolution(FilterType::CatmullRom));
    Resizer::new().resize(&from, &mut to, &options)?;
    Ok(())
}

pub fn copy_image(img: &Bgra) -> Result<()> {
    // A bottom-up 24-bit DIB: what every app reads.
    let row = (img.width * 3).div_ceil(4) * 4;
    let header = BITMAPINFOHEADER {
        biSize: size_of::<BITMAPINFOHEADER>() as u32,
        biWidth: img.width as i32,
        biHeight: img.height as i32,
        biPlanes: 1,
        biBitCount: 24,
        biCompression: BI_RGB.0,
        biSizeImage: (row * img.height) as u32,
        ..Default::default()
    };
    let mut dib = Vec::with_capacity(size_of::<BITMAPINFOHEADER>() + row * img.height);
    dib.extend_from_slice(unsafe { std::slice::from_raw_parts((&header as *const BITMAPINFOHEADER).cast::<u8>(), size_of::<BITMAPINFOHEADER>()) });
    for y in (0..img.height).rev() {
        let start = dib.len();
        for p in img.data[y * img.stride..y * img.stride + img.width * 4].chunks_exact(4) {
            dib.extend_from_slice(&p[..3]);
        }
        dib.resize(start + row, 0);
    }
    let png = shot_core::encode::png(img);

    unsafe {
        // Another app may have the clipboard open for a moment: try for about a second.
        let mut tries = 0;
        while OpenClipboard(None).is_err() {
            tries += 1;
            if tries == 10 {
                return Err("the clipboard is busy".into());
            }
            std::thread::sleep(std::time::Duration::from_millis(100));
        }
        let result = (|| -> Result<()> {
            EmptyClipboard()?;
            set_clipboard(CF_DIB.0 as u32, &dib)?;
            set_clipboard(RegisterClipboardFormatW(w!("PNG")), &png)?;
            Ok(())
        })();
        CloseClipboard()?;
        result
    }
}

// Hands a copy of `bytes` to the clipboard, which owns it from then on.
unsafe fn set_clipboard(format: u32, bytes: &[u8]) -> Result<()> {
    unsafe {
        let memory: HGLOBAL = GlobalAlloc(GMEM_MOVEABLE, bytes.len())?;
        let at = GlobalLock(memory);
        if at.is_null() {
            return Err("out of memory for the clipboard".into());
        }
        std::ptr::copy_nonoverlapping(bytes.as_ptr(), at.cast::<u8>(), bytes.len());
        let _ = GlobalUnlock(memory);
        SetClipboardData(format, Some(HANDLE(memory.0)))?;
    }
    Ok(())
}

pub fn memory() -> Memory {
    let mut counters = PROCESS_MEMORY_COUNTERS_EX { cb: size_of::<PROCESS_MEMORY_COUNTERS_EX>() as u32, ..Default::default() };
    unsafe {
        let _ = GetProcessMemoryInfo(GetCurrentProcess(), (&mut counters as *mut PROCESS_MEMORY_COUNTERS_EX).cast::<PROCESS_MEMORY_COUNTERS>(), counters.cb);
    }
    Memory { peak_working_set: counters.PeakWorkingSetSize, private: counters.PrivateUsage }
}
