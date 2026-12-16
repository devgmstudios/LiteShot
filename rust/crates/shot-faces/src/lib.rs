//! YuNet (Shiqi Yu et al., OpenCV Zoo, MIT license): a 230 KB face detector, run on the CPU, nothing uploaded. A port
//! of the C# app's LiteShot.Core/YuNetDetector.cs; decoding follows OpenCV's FaceDetectorYN. Safe to use from several
//! threads at once.
//!
//! Two engines run the model, with the same results. ONNX Runtime (the `ort` feature, Microsoft's DLL, telemetry off)
//! is about three times faster and, set up as here, needs less memory at its peak; tract, a pure-Rust ONNX engine
//! compiled into the program, needs nothing beside it, so it's the fallback when the DLL can't be loaded.

use rayon::prelude::*;
use shot_core::geom::{PointF, Rect, RectF};
use shot_core::pixels;
use std::collections::HashMap;
use std::sync::{Arc, Mutex};
use tract_onnx::prelude::*;

const MODEL: &[u8] = include_bytes!("../../../../src/LiteShot.Core/Models/face_detection_yunet_2026may.onnx");
const STRIDES: [usize; 3] = [8, 16, 32];

/// Faces up to this tall (in image pixels) are also looked for at twice the size.
const SMALL_FACE: f32 = 40.0;

// A side profile may score from PROFILE_SCORE up when its landmarks show a turn of at least PROFILE_TURN (frontal faces
// measure under 0.05, profiles 0.14 to 0.3), and YuNet scores it at least MIRROR_SCORE when it looks again, mirrored.
// Hands, knees and patterns that come close to a face don't survive the mirror.
const PROFILE_SCORE: f32 = 0.35;
const PROFILE_TURN: f32 = 0.12;
const MIRROR_SCORE: f32 = 0.3;

/// A face YuNet found: its box in image pixels (brow to chin, cheek to cheek), a confidence from 0 to 1, and its five
/// landmarks (right eye, left eye, nose tip, right and left mouth corners; "right" is the person's right, on the
/// viewer's left).
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct DetectedFace {
    pub bbox: RectF,
    pub score: f32,
    pub landmarks: [PointF; 5],
}

impl DetectedFace {
    /// How far the head is turned: the nose's offset from between the eyes, as a share of the box's width. About 0
    /// for a face looking at the camera, ±0.2 or more for a side profile; positive when the face points to the
    /// viewer's right.
    pub fn turn(&self) -> f32 {
        if self.bbox.w <= 0.0 {
            return 0.0;
        }
        let [right_eye, left_eye, nose, ..] = self.landmarks;
        (nose.x - (right_eye.x + left_eye.x) / 2.0) / self.bbox.w
    }
}

/// The oval to blur for one face. YuNet's box runs from the brow to the chin and cheek to cheek: take in a few percent
/// more on each side, and a little extra above for the forehead. A head turned to the side also needs its ear and the
/// back of the head (away from the nose), the tip of the nose, and more below for a beard, in step with how far it's
/// turned. `None` when what's left inside the image is too small. A port of FaceFinder.OvalFor.
pub fn oval_for(face: &DetectedFace, image_w: i32, image_h: i32) -> Option<Rect> {
    // Faces looking at the camera turn less than 0.05; profiles 0.13 and more.
    let k = ((face.turn().abs() - 0.05) / 0.08).clamp(0.0, 1.0);
    let mix = |frontal: f32, profile: f32| frontal + (profile - frontal) * k;
    let (back, front) = (mix(0.10, 0.45), mix(0.10, 0.15));
    let facing_right = face.turn() > 0.0;
    let (left, right) = if facing_right { (back, front) } else { (front, back) };
    let (top, bottom) = (mix(0.16, 0.25), mix(0.08, 0.28));
    // The margins are fractions of the face's size, and at least 3 px: boxes around tiny faces are less exact.
    let margin = |share: f32, side: f32| 3f32.max(side * share);
    let b = face.bbox;
    let (x0, y0) = (b.x - margin(left, b.w), b.y - margin(top, b.h));
    let (x1, y1) = (b.right() + margin(right, b.w), b.bottom() + margin(bottom, b.h));
    let cover = RectF::new(x0, y0, x1 - x0, y1 - y0).round().intersect(&Rect::new(0, 0, image_w, image_h))?;
    (cover.w > 4 && cover.h > 4).then_some(cover)
}

type Plan = Arc<TypedRunnableModel>; // into_runnable() gives the Arc

// How many passes run at once. Each pass in flight holds its own intermediate tensors (about 45 MB for a 1440 px tile),
// so this decides the peak memory. Measured on a 2560 × 1440 capture with 32 cores (rust/README.md):
// - tract runs a pass on one core: 8 at once took 520 ms and 390 MB at peak, all 32 took 480 ms and 810 MB.
//   (Spreading a pass over the cores with tract's multithread-mm was slower, and crashed when passes nested.)
// - ONNX Runtime spreads a pass over several cores: 2 passes of 8 threads took 160 ms and 255 MB; 8 passes of 2
//   threads (the C# app's way) 140 ms and 860 MB.
const TRACT_PASSES: usize = 8;
#[cfg(feature = "ort")]
const ORT_PASSES: usize = 2;

pub struct YuNet {
    engine: Engine,
    /// Runs the passes, PASSES_AT_ONCE at a time.
    passes: rayon::ThreadPool,
}

/// What runs the model: tract (compiled in) or, with the `ort` feature, ONNX Runtime from a DLL.
enum Engine {
    Tract {
        model: InferenceModel,
        /// For each stride: where its cls, obj, bbox and kps outputs are in the model's outputs.
        outputs: [[usize; 4]; 3],
        /// One optimised plan per padded input size: tiles of one capture all share one, and so do the frames of a
        /// recording.
        plans: Mutex<HashMap<(usize, usize), Plan>>,
    },
    #[cfg(feature = "ort")]
    Ort(onnx_runtime::OrtEngine),
}

impl Engine {
    fn tract() -> TractResult<Self> {
        let model = tract_onnx::onnx().model_for_read(&mut std::io::Cursor::new(MODEL))?;
        let names: Vec<String> = model
            .output_outlets()?
            .iter()
            .map(|o| model.outlet_label(*o).map(str::to_string).unwrap_or_else(|| model.node(o.node).name.clone()))
            .collect();
        let find = |name: String| names.iter().position(|n| *n == name).ok_or_else(|| TractError::msg(format!("YuNet has no output {name}")));
        let mut outputs = [[0; 4]; 3];
        for (k, step) in STRIDES.iter().enumerate() {
            for (j, kind) in OUTPUT_KINDS.iter().enumerate() {
                outputs[k][j] = find(format!("{kind}_{step}"))?;
            }
        }
        Ok(Engine::Tract { model, outputs, plans: Mutex::new(HashMap::new()) })
    }

    /// Runs the model on `data` (BGR planes, pw × ph) and hands its outputs to `f`.
    fn infer<R>(&self, data: Vec<f32>, pw: usize, ph: usize, f: impl FnOnce([[&[f32]; 4]; 3]) -> R) -> TractResult<R> {
        match self {
            Engine::Tract { model, outputs: at, plans } => {
                let plan = {
                    let cached = plans.lock().unwrap().get(&(pw, ph)).cloned();
                    match cached {
                        Some(p) => p,
                        None => {
                            let p = model.clone().with_input_fact(0, f32::fact([1, 3, ph, pw]).into())?.into_optimized()?.into_runnable()?;
                            plans.lock().unwrap().insert((pw, ph), p.clone());
                            p
                        }
                    }
                };
                let input = Tensor::from_shape(&[1, 3, ph, pw], &data)?;
                drop(data);
                let outputs = plan.run(tvec!(input.into()))?;
                let mut slices = [[&[][..]; 4]; 3];
                for k in 0..3 {
                    for j in 0..4 {
                        slices[k][j] = floats(&outputs[at[k][j]])?;
                    }
                }
                Ok(f(slices))
            }
            #[cfg(feature = "ort")]
            Engine::Ort(engine) => engine.infer(data, pw, ph, f),
        }
    }
}

const OUTPUT_KINDS: [&str; 4] = ["cls", "obj", "bbox", "kps"];

#[cfg(feature = "ort")]
mod onnx_runtime {
    //! ONNX Runtime, loaded from Microsoft's DLL (as the C# app uses it), with its telemetry off. ort's `run` needs
    //! a session to itself, so there's one per pass running at once, kept for the next capture.
    use super::{MODEL, OUTPUT_KINDS, STRIDES};
    use ort::session::{Session, builder::GraphOptimizationLevel};
    use ort::value::Tensor;
    use std::sync::Mutex;
    use tract_onnx::prelude::{TractError, TractResult};

    fn msg(e: impl std::fmt::Display) -> TractError {
        TractError::msg(e.to_string())
    }

    pub struct OrtEngine {
        env: ort::environment::Environment,
        idle: Mutex<Vec<Session>>,
    }

    impl OrtEngine {
        pub fn new(dll: &std::path::Path) -> TractResult<Self> {
            let env = ort::init_from(dll).map_err(msg)?.with_name("secure-screenshot").with_telemetry(false).build().map_err(msg)?;
            Ok(Self { env, idle: Mutex::new(Vec::new()) })
        }

        /// ONNX Runtime turns its telemetry back on whenever an ETW listener (such as Windows' diagnostic data service)
        /// attaches to its provider, so it's turned off again before every session and every run; it only sets a flag.
        /// The four start-up events it sends while the environment is made can't be stopped from here.
        fn telemetry_off(&self) {
            use ort::AsPointer;
            let api = ort::api();
            // SAFETY: `env` is a live environment for as long as `self`; a non-null status is ours to release.
            unsafe {
                let status = (api.DisableTelemetryEvents)(self.env.ptr());
                if !status.0.is_null() {
                    (api.ReleaseStatus)(status.0);
                }
            }
        }

        fn session(&self) -> TractResult<Session> {
            self.telemetry_off();
            if let Some(s) = self.idle.lock().unwrap().pop() {
                return Ok(s);
            }
            // Half the cores (at most 8) for each of the two passes at once. Memory patterns plan a run's buffers for
            // one input size; tiles come in several sizes, so they only add memory (860 MB at peak against 640 MB).
            let cores = std::thread::available_parallelism().map_or(4, |n| n.get());
            let threads = (cores / super::ORT_PASSES).clamp(1, 8);
            Session::builder(&self.env)
                .map_err(msg)?
                .with_optimization_level(GraphOptimizationLevel::All)
                .map_err(msg)?
                .with_intra_threads(threads)
                .map_err(msg)?
                .with_inter_threads(1)
                .map_err(msg)?
                .with_memory_pattern(false)
                .map_err(msg)?
                .commit_from_memory(MODEL)
                .map_err(msg)
        }

        pub fn infer<R>(&self, data: Vec<f32>, pw: usize, ph: usize, f: impl FnOnce([[&[f32]; 4]; 3]) -> R) -> TractResult<R> {
            let mut session = self.session()?;
            let result = (|| {
                let input = Tensor::from_array(([1usize, 3, ph, pw], data)).map_err(msg)?;
                self.telemetry_off();
                let outputs = session.run(ort::inputs![input]).map_err(msg)?;
                let mut slices = [[&[][..]; 4]; 3];
                for (k, step) in STRIDES.iter().enumerate() {
                    for (j, kind) in OUTPUT_KINDS.iter().enumerate() {
                        let name = format!("{kind}_{step}");
                        let value = outputs.get(&name).ok_or_else(|| msg(format!("YuNet has no output {name}")))?;
                        slices[k][j] = value.try_extract_tensor::<f32>().map_err(msg)?.1;
                    }
                }
                Ok(f(slices))
            })();
            self.idle.lock().unwrap().push(session);
            result
        }
    }
}

#[derive(Clone, Copy)]
struct Pass {
    window: Rect,
    sw: usize,
    sh: usize,
    max_face: f32,
    min_score: f32,
    profile_score: f32,
}

impl YuNet {
    /// YuNet on tract, compiled into the program.
    pub fn new() -> TractResult<Self> {
        Self::with_engine(Engine::tract()?)
    }

    /// YuNet on ONNX Runtime, loaded from `dll` (onnxruntime.dll, or libonnxruntime.dylib on a Mac).
    #[cfg(feature = "ort")]
    pub fn with_onnx_runtime(dll: &std::path::Path) -> TractResult<Self> {
        Self::with_engine(Engine::Ort(onnx_runtime::OrtEngine::new(dll)?))
    }

    /// Which engine runs the model: "tract" or "ONNX Runtime".
    pub fn engine_name(&self) -> &'static str {
        match self.engine {
            Engine::Tract { .. } => "tract",
            #[cfg(feature = "ort")]
            Engine::Ort(_) => "ONNX Runtime",
        }
    }

    fn with_engine(engine: Engine) -> TractResult<Self> {
        let at_once = match engine {
            Engine::Tract { .. } => TRACT_PASSES,
            #[cfg(feature = "ort")]
            Engine::Ort(_) => ORT_PASSES,
        };
        let cores = std::thread::available_parallelism().map_or(4, |n| n.get());
        let passes = rayon::ThreadPoolBuilder::new()
            .num_threads(at_once.min(cores))
            .thread_name(|i| format!("yunet-pass-{i}"))
            .build()
            .map_err(|e| TractError::msg(e.to_string()))?;
        Ok(Self { engine, passes })
    }

    /// Finds the faces in an image given as BGRA rows. YuNet sees faces from about 10 to 300 pixels across, so: the
    /// image is searched at full size, in overlapping tiles so a huge multi-monitor capture is never shrunk; again at
    /// twice the size for faces under about 20 px (avatars, thumbnails), skipping blank areas; and at a quarter, a
    /// sixteenth… while a face filling the image could be bigger than YuNet sees. The passes run in parallel and are
    /// merged at the end. Side profiles score lower than faces seen from the front, so a weaker face whose landmarks
    /// say it's turned sideways is kept too, once YuNet finds it again in a mirrored copy of that spot.
    pub fn detect(&self, bgra: &[u8], width: usize, height: usize, stride: usize, min_score: f32) -> TractResult<Vec<DetectedFace>> {
        let mut passes = Vec::new();
        // Full size. Tiles overlap by more than the largest face YuNet sees, so every face is whole in one of them.
        passes.extend(tiles(width, height, 1.0, 1600.0, 320.0, f32::MAX, min_score, PROFILE_SCORE));
        // Twice the size, for the small faces only (bigger ones are measured better at full size), skipping blank
        // areas. A tiny face scores lower, so this pass takes slightly weaker ones; text, code and icons still don't.
        passes.extend(
            tiles(width, height, 2.0, 1024.0, 96.0, SMALL_FACE, min_score * 0.8, 0.0)
                .into_iter()
                .filter(|p| !pixels::is_flat(bgra, stride, p.window)),
        );
        // Smaller, for faces bigger than YuNet sees at full size.
        let mut scale = 0.25f32;
        while width.min(height) as f32 * scale * 4.0 > 300.0 {
            let sw = (width as f32 * scale).round_ties_even() as usize;
            let sh = (height as f32 * scale).round_ties_even() as usize;
            if sw.min(sh) < 10 {
                break;
            }
            let window = Rect::new(0, 0, width as i32, height as i32);
            passes.push(Pass { window, sw, sh, max_face: f32::MAX, min_score, profile_score: PROFILE_SCORE });
            scale /= 4.0;
        }

        // The biggest first, so a large tile doesn't start last and hold everything up.
        passes.sort_by_key(|p| std::cmp::Reverse(p.sw.div_ceil(32) * p.sh.div_ceil(32)));
        let found: Vec<Vec<(DetectedFace, bool)>> = self.passes.install(|| {
            passes.par_iter().map(|p| self.run(bgra, width, height, stride, p)).collect::<TractResult<_>>()
        })?;
        let all = found.into_iter().flatten();
        let (weak, mut sure): (Vec<_>, Vec<_>) = all.partition(|(_, weak)| *weak);
        let mut sure: Vec<DetectedFace> = sure.drain(..).map(|(f, _)| f).collect();
        let weak: Vec<DetectedFace> = suppress(weak.into_iter().map(|(f, _)| f).collect())
            .into_iter()
            .filter(|c| !sure.iter().any(|s| overlap(&s.bbox, &c.bbox) > 0.3))
            .collect();
        let confirmed: Vec<bool> = self.passes.install(|| {
            weak.par_iter().map(|c| self.confirmed(bgra, width, height, stride, c)).collect::<TractResult<_>>()
        })?;
        sure.extend(weak.into_iter().zip(confirmed).filter(|(_, ok)| *ok).map(|(f, _)| f));
        Ok(suppress(sure))
    }

    // The faces one pass keeps, and whether each is a weak side profile. A face cut by the window's inner edge is left
    // to the neighbouring tile, which holds it whole.
    fn run(&self, bgra: &[u8], width: usize, height: usize, stride: usize, pass: &Pass) -> TractResult<Vec<(DetectedFace, bool)>> {
        let w = pass.window;
        let lowest = if pass.profile_score > 0.0 { pass.min_score.min(pass.profile_score) } else { pass.min_score };
        let (fw, fh) = (width as f32, height as f32);
        let (left, top, right, bottom) = (w.x as f32, w.y as f32, w.right() as f32, w.bottom() as f32);
        Ok(self
            .detect_at(bgra, width, height, stride, w, pass.sw, pass.sh, lowest)?
            .into_iter()
            .filter(|f| {
                let b = f.bbox;
                let cut = (left > 0.0 && b.x < left + 2.0)
                    || (top > 0.0 && b.y < top + 2.0)
                    || (right < fw && b.right() > right - 2.0)
                    || (bottom < fh && b.bottom() > bottom - 2.0);
                !cut && b.h <= pass.max_face && (f.score >= pass.min_score || f.turn().abs() >= PROFILE_TURN)
            })
            .map(|f| (f, f.score < pass.min_score))
            .collect())
    }

    /// A second look at a weak side profile: the area around it, mirrored and sized so the face is about 100 px. A
    /// real profile reads as a face facing the other way; a near miss on fabric or a hand usually doesn't.
    fn confirmed(&self, bgra: &[u8], width: usize, height: usize, stride: usize, candidate: &DetectedFace) -> TractResult<bool> {
        let b = candidate.bbox;
        let Some(area) = b.inflate(b.w * 0.75, b.h * 0.75).round().intersect(&Rect::new(0, 0, width as i32, height as i32)) else {
            return Ok(false);
        };
        if area.w < 8 || area.h < 8 {
            return Ok(false);
        }
        let (aw, ah) = (area.w as usize, area.h as usize);
        let mut flipped = vec![0u8; aw * ah * 4];
        for y in 0..ah {
            for x in 0..aw {
                let src = (area.y as usize + y) * stride + (area.right() as usize - 1 - x) * 4;
                flipped[(y * aw + x) * 4..(y * aw + x) * 4 + 4].copy_from_slice(&bgra[src..src + 4]);
            }
        }
        let scale = (100.0 / b.h).clamp(0.25, 2.0);
        let sw = 1.max((aw as f32 * scale).round_ties_even() as usize);
        let sh = 1.max((ah as f32 * scale).round_ties_even() as usize);
        let mirrored = RectF::new(area.right() as f32 - b.right(), b.y - area.y as f32, b.w, b.h);
        let found = self.detect_at(&flipped, aw, ah, aw * 4, Rect::new(0, 0, area.w, area.h), sw, sh, MIRROR_SCORE)?;
        Ok(found.iter().any(|f| overlap(&f.bbox, &mirrored) > 0.4))
    }

    // One pass over `window` of the image, resized to sw × sh. YuNet takes BGR planes of raw 0–255 values, padded with
    // zeros to a multiple of 32. Boxes come back in image pixels.
    #[allow(clippy::too_many_arguments)]
    fn detect_at(
        &self,
        bgra: &[u8],
        width: usize,
        height: usize,
        stride: usize,
        window: Rect,
        sw: usize,
        sh: usize,
        min_score: f32,
    ) -> TractResult<Vec<DetectedFace>> {
        let pw = sw.div_ceil(32) * 32;
        let ph = sh.div_ceil(32) * 32;
        let plane = pw * ph;
        let mut data = vec![0f32; 3 * plane];
        pixels::to_planes(bgra, width, height, stride, window, sw, sh, &mut data, pw, plane);
        self.engine.infer(data, pw, ph, |outputs| decode(outputs, window, sw, sh, pw, ph, min_score))
    }
}

// YuNet's outputs, per stride, as cls, obj, bbox and kps, decoded into faces in image pixels.
fn decode(outputs: [[&[f32]; 4]; 3], window: Rect, sw: usize, sh: usize, pw: usize, ph: usize, min_score: f32) -> Vec<DetectedFace> {
    {
        let mut faces = Vec::new();
        let kx = window.w as f32 / sw as f32;
        let ky = window.h as f32 / sh as f32;
        let (wx, wy) = (window.x as f32, window.y as f32);
        for (k, &step) in STRIDES.iter().enumerate() {
            let (cols, rows) = (pw / step, ph / step);
            let [cls, obj, bbox, kps] = outputs[k];
            let s = step as f32;
            for r in 0..rows {
                for c in 0..cols {
                    let i = r * cols + c;
                    let score = (cls[i].clamp(0.0, 1.0) * obj[i].clamp(0.0, 1.0)).sqrt();
                    if score < min_score {
                        continue;
                    }
                    let (cf, rf) = (c as f32, r as f32);
                    let cx = (cf + bbox[i * 4]) * s;
                    let cy = (rf + bbox[i * 4 + 1]) * s;
                    let w = bbox[i * 4 + 2].exp() * s;
                    let h = bbox[i * 4 + 3].exp() * s;
                    let landmarks = std::array::from_fn(|n| PointF {
                        x: wx + (cf + kps[i * 10 + 2 * n]) * s * kx,
                        y: wy + (rf + kps[i * 10 + 2 * n + 1]) * s * ky,
                    });
                    faces.push(DetectedFace {
                        bbox: RectF::new(wx + (cx - w / 2.0) * kx, wy + (cy - h / 2.0) * ky, w * kx, h * ky),
                        score,
                        landmarks,
                    });
                }
            }
        }
        faces
    }
}

fn floats(t: &TValue) -> TractResult<&[f32]> {
    t.try_as_plain_ram()?.as_slice::<f32>()
}

// Tiles covering the image at `scale`, at most `tile` × `tile` pixels each (at that scale), overlapping by `overlap`.
#[allow(clippy::too_many_arguments)]
fn tiles(width: usize, height: usize, scale: f32, tile: f32, overlap: f32, max_face: f32, min_score: f32, profile_score: f32) -> Vec<Pass> {
    let mut out = Vec::new();
    for (x, w) in split(width as i32, tile / scale, overlap / scale) {
        for (y, h) in split(height as i32, tile / scale, overlap / scale) {
            out.push(Pass {
                window: Rect::new(x, y, w, h),
                sw: 1.max((w as f32 * scale).round_ties_even() as usize),
                sh: 1.max((h as f32 * scale).round_ties_even() as usize),
                max_face,
                min_score,
                profile_score,
            });
        }
    }
    out
}

// How much two boxes overlap, as a share of the smaller one.
fn overlap(a: &RectF, b: &RectF) -> f32 {
    match a.intersect(b) {
        Some(i) if !i.is_empty() => i.w * i.h / (a.w * a.h).min(b.w * b.h),
        _ => 0.0,
    }
}

// Splits `size` pixels into as few equal, overlapping spans of at most `max` as it takes.
fn split(size: i32, max: f32, overlap: f32) -> Vec<(i32, i32)> {
    if size as f32 <= max {
        return vec![(0, size)];
    }
    let n = ((size as f32 - overlap) / (max - overlap)).ceil() as i32;
    let length = ((size as f32 + (n - 1) as f32 * overlap) / n as f32).ceil() as i32;
    (0..n).map(|i| (((i as f32 * (length as f32 - overlap)) as i32).min(size - length), length)).collect()
}

// Non-maximum suppression: keep the best of any boxes that overlap by IoU 0.3, or where one sits mostly inside another
// (the same face found at two scales).
fn suppress(mut faces: Vec<DetectedFace>) -> Vec<DetectedFace> {
    faces.sort_by(|a, b| b.score.total_cmp(&a.score));
    let mut kept: Vec<DetectedFace> = Vec::new();
    for f in faces {
        let duplicate = kept.iter().any(|k| {
            let both = k.bbox.overlap_area(&f.bbox);
            let (a, b) = (k.bbox.w * k.bbox.h, f.bbox.w * f.bbox.h);
            both / (a + b - both) > 0.3 || both / a.min(b) > 0.6
        });
        if !duplicate {
            kept.push(f);
        }
    }
    kept
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn splits_like_the_csharp_app() {
        assert_eq!(split(1000, 1600.0, 320.0), vec![(0, 1000)]);
        assert_eq!(split(5120, 1600.0, 320.0), vec![(0, 1520), (1200, 1520), (2400, 1520), (3600, 1520)]);
    }
}
