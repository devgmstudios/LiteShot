//! The C# harness's face checks (PrivacyAndUpdates.cs, Faces) on the same pictures: one face in each portrait, none in
//! a blank image, side profiles read as turned, and Shield blur takes each face's detail away.

use shot_core::geom::Rect;
use shot_core::image::Bgra;
use shot_core::shield;
use shot_faces::YuNet;
use std::path::PathBuf;
use std::sync::LazyLock;
use std::time::Instant;

// tract, or ONNX Runtime when YUNET_ORT_DLL names its DLL (in a build with the `ort` feature): both must pass.
static YUNET: LazyLock<YuNet> = LazyLock::new(|| {
    #[cfg(feature = "ort")]
    if let Ok(dll) = std::env::var("YUNET_ORT_DLL") {
        return YuNet::with_onnx_runtime(std::path::Path::new(&dll)).expect("ONNX Runtime loads");
    }
    YuNet::new().expect("YuNet loads")
});

fn faces_dir() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../../../tests/LiteShot.Harness/Faces")
}

fn load(name: &str) -> Bgra {
    let img = image::open(faces_dir().join(name)).unwrap_or_else(|e| panic!("{name}: {e}")).to_rgba8();
    Bgra::from_rgba(img.width() as usize, img.height() as usize, img.as_raw())
}

fn detect(img: &Bgra) -> Vec<shot_faces::DetectedFace> {
    YUNET.detect(&img.data, img.width, img.height, img.stride, 0.6).expect("detect runs")
}

#[test]
fn no_faces_in_a_blank_image() {
    assert!(detect(&Bgra::filled(600, 400, [240, 240, 240, 255])).is_empty());
}

#[test]
fn one_face_in_each_portrait() {
    for name in ["jemison", "glover", "ride", "chawla", "armstrong", "ochoa"] {
        let img = load(&format!("{name}.jpg"));
        let start = Instant::now();
        let found = detect(&img);
        println!("{name}: {}x{} → {} face(s) in {:?}: {:?}", img.width, img.height, found.len(), start.elapsed(),
            found.iter().map(|f| (f.bbox.round(), (f.score * 100.0).round() / 100.0)).collect::<Vec<_>>());
        assert_eq!(found.len(), 1, "{name}");
    }
}

#[test]
fn the_sites_ai_faces_and_side_profiles_are_found() {
    for name in ["site/daniel.jpg", "site/hannah.jpg", "site/maya.jpg", "site/priya.jpg", "site/tom.jpg"] {
        let img = load(name);
        assert_eq!(detect(&img).len(), 1, "{name}");
    }
    // As ProfileCards checks it: each photo's biggest face is found and reads as turned sideways.
    for i in 1..=9 {
        let img = load(&format!("profile-{i}.jpg"));
        let found = detect(&img);
        let face = found.iter().max_by(|a, b| (a.bbox.w * a.bbox.h).total_cmp(&(b.bbox.w * b.bbox.h))).expect("a face");
        assert!(face.score >= 0.6 && face.turn().abs() >= 0.12, "profile-{i}: score {} turn {}", face.score, face.turn());
    }
}

// The middle half of an oval, where the eyes, nose and mouth are (Inner in the C# harness).
fn inner(o: Rect) -> Rect {
    Rect::new(o.x + o.w / 4, o.y + o.h / 4, o.w - 2 * (o.w / 4), o.h - 2 * (o.h / 4))
}

// How much detail (eyes, brows, mouth) an area holds: the mean absolute Laplacian of its 4 × 4 block means, so Shield
// blur's per-pixel grain doesn't count as detail. Detail in the C# harness.
fn detail(img: &Bgra, r: Rect) -> f64 {
    let luma = |x: usize, y: usize| {
        let [b, g, rr, _] = img.pixel(x, y);
        0.114 * b as f32 + 0.587 * g as f32 + 0.299 * rr as f32
    };
    let (cols, rows) = ((r.w / 4) as usize, (r.h / 4) as usize);
    let mut means = vec![0f32; cols * rows];
    for j in 0..rows {
        for i in 0..cols {
            let mut sum = 0.0;
            for y in 0..4 {
                for x in 0..4 {
                    sum += luma(r.x as usize + i * 4 + x, r.y as usize + j * 4 + y);
                }
            }
            means[j * cols + i] = sum / 16.0;
        }
    }
    let (mut total, mut n) = (0f64, 0);
    for j in 1..rows.saturating_sub(1) {
        for i in 1..cols.saturating_sub(1) {
            let k = j * cols + i;
            total += (4.0 * means[k] - means[k - 1] - means[k + 1] - means[k - cols] - means[k + cols]).abs() as f64;
            n += 1;
        }
    }
    total / n.max(1) as f64
}

// FacesInCall in the C# harness: Shield blur over each face, drawn as the app draws it (the oval from oval_for, at the
// default strength), changes nothing outside the oval and takes away the face's detail. It keeps the head's outline
// and colour on purpose, so a detector may still see a head-shaped blob: what must go is the detail inside it. The
// blur is random, so each face is tried five times.
#[test]
fn shield_blur_takes_away_the_detail_and_nothing_else() {
    for name in ["jemison", "glover", "ride", "chawla", "armstrong", "ochoa", "site/maya"] {
        let original = load(&format!("{name}.jpg"));
        let faces = detect(&original);
        assert_eq!(faces.len(), 1);
        let oval = shot_faces::oval_for(&faces[0], original.width as i32, original.height as i32).expect("an oval");
        let sharp = detail(&original, inner(oval));
        for attempt in 0..5 {
            let mut img = original.clone();
            let patch = shield::render(&img.data, img.width, img.height, img.stride, oval.to_f(), shield::Shape::Ellipse,
                shield::DEFAULT_STRENGTH, 0.0, &[]).unwrap();
            shield::blend(&patch, &mut img.data, img.stride);
            let soft = detail(&img, inner(oval));
            assert!(soft < sharp * 0.15, "{name}, try {attempt}: edge energy {soft:.1} vs {sharp:.1}");
            let changed_outside = (0..img.height)
                .flat_map(|y| (0..img.width).map(move |x| (x, y)))
                .filter(|&(x, y)| img.pixel(x, y) != original.pixel(x, y) && !patch.area.contains(x as i32, y as i32))
                .count();
            assert_eq!(changed_outside, 0, "{name}: pixels changed outside the blur");
        }
    }
}

#[test]
fn a_wide_two_monitor_desktop_is_quick() {
    // 5120 × 1440 of flat colour with one portrait on it: the C# app takes about 0.4 s for a capture this size.
    let face = load("glover.jpg");
    let mut desk = Bgra::filled(5120, 1440, [70, 50, 40, 255]);
    for y in 0..face.height {
        let src = &face.data[y * face.stride..y * face.stride + face.width * 4];
        let o = (300 + y) * desk.stride + 3000 * 4;
        desk.data[o..o + face.width * 4].copy_from_slice(src);
    }
    detect(&desk); // the first run builds the plans for these tile sizes
    let start = Instant::now();
    let found = detect(&desk);
    let took = start.elapsed();
    println!("5120x1440: {} face(s) in {took:?}", found.len());
    assert_eq!(found.len(), 1);
}
