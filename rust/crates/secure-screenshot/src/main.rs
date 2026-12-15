//! Secure Screenshot. For now a command line for capturing and hiding personal info, with timings and memory use, to
//! measure the Rust port against the C# app as it grows; the tray app and the capture screen come in milestone 3.
//!
//!   secure-screenshot capture [--hide] [--copy] [-o FILE]   capture every monitor
//!   secure-screenshot hide IN OUT                          hide personal info in a picture
//!   secure-screenshot ocr IN                               print the text OCR reads
//! Options: --keyword WORD (repeatable) also hides WORD; --repeat N runs it N times (later runs show the warm speed).
//! Faces are found with ONNX Runtime when onnxruntime.dll is beside this program or given with --ort DLL, else with
//! tract; --tract forces tract. For measuring: --skip-ocr, --skip-faces.

use shot_core::blur;
use shot_core::image::Bgra;
use shot_core::privacy::{self, Redaction};
use shot_faces::YuNet;
use std::path::PathBuf;
use std::process::ExitCode;
use std::time::{Duration, Instant};

struct Options {
    command: String,
    files: Vec<PathBuf>,
    out: Option<PathBuf>,
    hide: bool,
    copy: bool,
    repeat: usize,
    keywords: Vec<String>,
    /// For measuring: leave out OCR or the face detector.
    skip_ocr: bool,
    skip_faces: bool,
    /// Face detection on ONNX Runtime from this DLL instead of tract (built with the `ort` feature).
    ort: Option<PathBuf>,
    tract: bool,
}

fn parse() -> Result<Options, String> {
    let mut args = std::env::args().skip(1);
    let command = args.next().ok_or_else(usage)?;
    let mut o = Options { command, files: Vec::new(), out: None, hide: false, copy: false, repeat: 1, keywords: Vec::new(), skip_ocr: false, skip_faces: false, ort: None, tract: false };
    while let Some(a) = args.next() {
        match a.as_str() {
            "--hide" => o.hide = true,
            "--copy" => o.copy = true,
            "--skip-ocr" => o.skip_ocr = true,
            "--skip-faces" => o.skip_faces = true,
            "--tract" => o.tract = true,
            "--ort" => o.ort = Some(args.next().ok_or("--ort needs the path of onnxruntime.dll")?.into()),
            "-o" | "--out" => o.out = Some(args.next().ok_or("-o needs a file")?.into()),
            "--keyword" => o.keywords.push(args.next().ok_or("--keyword needs a word")?),
            "--repeat" => o.repeat = args.next().and_then(|n| n.parse().ok()).filter(|&n| n > 0).ok_or("--repeat needs a number")?,
            "-h" | "--help" => return Err(usage()),
            _ if a.starts_with('-') => return Err(format!("unknown option {a}\n\n{}", usage())),
            _ => o.files.push(a.into()),
        }
    }
    Ok(o)
}

fn usage() -> String {
    "usage:\n  secure-screenshot capture [--hide] [--copy] [-o FILE]\n  secure-screenshot hide IN OUT\n  secure-screenshot ocr IN\n\
     options: --keyword WORD, --repeat N, --ort DLL, --tract, --skip-ocr, --skip-faces"
        .into()
}

fn main() -> ExitCode {
    shot_platform::init();
    let o = match parse() {
        Ok(o) => o,
        Err(e) => {
            eprintln!("{e}");
            return ExitCode::from(2);
        }
    };
    match run(&o) {
        Ok(()) => {
            let m = shot_platform::memory();
            println!("{:<10} peak {} MB, private {} MB", "memory", m.peak_working_set >> 20, m.private >> 20);
            ExitCode::SUCCESS
        }
        Err(e) => {
            eprintln!("error: {e}");
            ExitCode::FAILURE
        }
    }
}

fn run(o: &Options) -> shot_platform::Result<()> {
    match o.command.as_str() {
        "ocr" => {
            let img = load(o.files.first().ok_or("ocr needs a picture")?)?;
            for line in shot_platform::ocr_words(&img)? {
                println!("{}", line.iter().map(|w| w.text.as_str()).collect::<Vec<_>>().join(" "));
            }
            Ok(())
        }
        "hide" => {
            let [input, output] = &o.files[..] else { return Err("hide needs IN and OUT".into()) };
            let img = timed("load", || load(input))?;
            let yunet = timed("model", || model(o))?;
            println!("{:<24} {}", "face engine", yunet.engine_name());
            for _ in 0..o.repeat {
                let out = hide(&img, o, &yunet)?;
                save(&out, output)?;
            }
            Ok(())
        }
        "capture" => {
            let yunet = if o.hide { Some(timed("model", || model(o))?) } else { None };
            for _ in 0..o.repeat {
                let area = shot_platform::virtual_screen();
                let img = timed(&format!("capture {}x{}", area.w, area.h), || shot_platform::capture(area))?;
                let img = match &yunet {
                    Some(y) => hide(&img, o, y)?,
                    None => img,
                };
                if o.copy {
                    timed("copy", || shot_platform::copy_image(&img))?;
                }
                if let Some(out) = &o.out {
                    save(&img, out)?;
                }
            }
            Ok(())
        }
        other => Err(format!("unknown command {other}\n\n{}", usage()).into()),
    }
}

/// Finds personal details and faces in `img` and blurs them: OCR and the face detector run side by side.
fn hide(img: &Bgra, o: &Options, yunet: &YuNet) -> shot_platform::Result<Bgra> {
    let start = Instant::now();
    let (lines, faces) = std::thread::scope(|s| {
        let faces = s.spawn(|| {
            let t = Instant::now();
            let found = if o.skip_faces { Ok(Vec::new()) } else { yunet.detect(&img.data, img.width, img.height, img.stride, 0.6) };
            (found, t.elapsed())
        });
        let t = Instant::now();
        let lines = if o.skip_ocr { Ok(Vec::new()) } else { shot_platform::ocr_words(img) };
        let ocr_took = t.elapsed();
        (lines.map(|l| (l, ocr_took)), faces.join().expect("the face thread doesn't panic"))
    });
    let (lines, ocr_took) = lines?;
    let (faces, faces_took) = faces;
    let faces = faces.map_err(|e| e.to_string())?;
    report(&format!("ocr ({} lines)", lines.len()), ocr_took);
    report(&format!("faces ({})", faces.len()), faces_took);

    let t = Instant::now();
    let mut found = privacy::find_text(&lines, &o.keywords, img.width as i32, img.height as i32);
    let text = found.len();
    found.extend(
        faces.iter().filter_map(|f| shot_faces::oval_for(f, img.width as i32, img.height as i32)).map(|area| Redaction { area, face: true }),
    );
    let found = privacy::distinct(found);
    report(&format!("rules ({text} text)"), t.elapsed());
    report("find total", start.elapsed());
    Ok(timed(&format!("blur ({})", found.len()), || blur::apply(img, &found)))
}

/// The face detector: on ONNX Runtime when its DLL is given with --ort or sits beside this program, else on tract.
/// --tract forces tract.
fn model(o: &Options) -> shot_platform::Result<YuNet> {
    #[cfg(feature = "ort")]
    if !o.tract {
        let beside = std::env::current_exe().ok().map(|exe| exe.with_file_name("onnxruntime.dll")).filter(|p| p.exists());
        if let Some(dll) = o.ort.clone().or(beside) {
            match YuNet::with_onnx_runtime(&dll) {
                Ok(y) => return Ok(y),
                Err(e) if o.ort.is_some() => return Err(e.to_string().into()),
                Err(e) => eprintln!("ONNX Runtime didn't load ({e}); using tract"),
            }
        }
    }
    #[cfg(not(feature = "ort"))]
    if o.ort.is_some() {
        return Err("--ort needs a build with the `ort` feature".into());
    }
    YuNet::new().map_err(|e| e.to_string().into())
}

fn load(path: &PathBuf) -> shot_platform::Result<Bgra> {
    let img = image::open(path).map_err(|e| format!("{}: {e}", path.display()))?.to_rgba8();
    Ok(Bgra::from_rgba(img.width() as usize, img.height() as usize, img.as_raw()))
}

fn save(img: &Bgra, path: &PathBuf) -> shot_platform::Result<()> {
    let bytes = timed("png", || shot_core::encode::png(img));
    timed(&format!("write ({} KB)", bytes.len() >> 10), || std::fs::write(path, &bytes))?;
    Ok(())
}

fn timed<T>(what: &str, f: impl FnOnce() -> T) -> T {
    let t = Instant::now();
    let r = f();
    report(what, t.elapsed());
    r
}

fn report(what: &str, took: Duration) {
    println!("{:<24} {:>6.0} ms", what, took.as_secs_f64() * 1000.0);
}
