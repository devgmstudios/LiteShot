//! YuNet face detection for Secure Screenshot's Windows app (LiteShot.Core/YuNetDetector.cs), on tract: a pure-Rust
//! ONNX engine, so no ONNX Runtime and nothing that reports usage to anyone. The C# side prepares each pass's input and
//! decodes the faces; this only runs the network. Safe to call from several threads at once.
//!
//! The C interface:
//! - `yunet_new(model, len)`: the engine for an ONNX model, or null (then `yunet_last_error` says why).
//! - `yunet_run(engine, planes, pw, ph, out, out_len)`: 0 when it ran, else 1 (bad arguments), 2 (tract failed) or
//!   3 (a panic, caught). `planes` is 3 × ph × pw floats: the B, G and R planes, pw and ph multiples of 32. `out` gets,
//!   for strides 8, 16 and 32 in turn, with n = (pw / stride) × (ph / stride): cls (n), obj (n), bbox (4n) and kps
//!   (10n) floats, so 16 n per stride.
//! - `yunet_free(engine)`.
//! - `yunet_last_error(buf, cap)`: this thread's last error as UTF-8, up to `cap` bytes; returns its full length.

use std::cell::RefCell;
use std::collections::HashMap;
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::ptr::null_mut;
use std::sync::{Arc, Mutex, MutexGuard};
use tract_onnx::prelude::*;

const STRIDES: [usize; 3] = [8, 16, 32];
/// The model's outputs for each stride, and how many floats each has per anchor.
const OUTPUTS: [(&str, usize); 4] = [("cls", 1), ("obj", 1), ("bbox", 4), ("kps", 10)];

type Plan = Arc<TypedRunnableModel>;

pub struct Engine {
    model: InferenceModel,
    /// For each stride: where its cls, obj, bbox and kps are among the model's outputs.
    outputs: [[usize; 4]; 3],
    /// One optimised plan per padded input size: the tiles of a capture share one, and so do a recording's frames.
    plans: Mutex<HashMap<(usize, usize), Plan>>,
}

impl Engine {
    fn new(onnx: &[u8]) -> TractResult<Self> {
        let model = tract_onnx::onnx().model_for_read(&mut std::io::Cursor::new(onnx))?;
        let names: Vec<String> = model
            .output_outlets()?
            .iter()
            .map(|o| model.outlet_label(*o).map(str::to_string).unwrap_or_else(|| model.node(o.node).name.clone()))
            .collect();
        let mut outputs = [[0; 4]; 3];
        for (k, step) in STRIDES.iter().enumerate() {
            for (j, (kind, _)) in OUTPUTS.iter().enumerate() {
                let name = format!("{kind}_{step}");
                outputs[k][j] = names.iter().position(|n| *n == name).ok_or_else(|| TractError::msg(format!("YuNet has no output {name}")))?;
            }
        }
        Ok(Self { model, outputs, plans: Mutex::new(HashMap::new()) })
    }

    fn plans(&self) -> MutexGuard<'_, HashMap<(usize, usize), Plan>> {
        // A panic while the lock was held leaves only a cache behind it: carry on with it.
        self.plans.lock().unwrap_or_else(|e| e.into_inner())
    }

    fn plan(&self, pw: usize, ph: usize) -> TractResult<Plan> {
        if let Some(plan) = self.plans().get(&(pw, ph)) {
            return Ok(plan.clone());
        }
        let plan = self.model.clone().with_input_fact(0, f32::fact([1, 3, ph, pw]).into())?.into_optimized()?.into_runnable()?;
        self.plans().insert((pw, ph), plan.clone());
        Ok(plan)
    }

    fn run(&self, planes: &[f32], pw: usize, ph: usize, out: &mut [f32]) -> TractResult<()> {
        let input = Tensor::from_shape(&[1, 3, ph, pw], planes)?;
        let results = self.plan(pw, ph)?.run(tvec!(input.into()))?;
        let mut at = 0;
        for (k, step) in STRIDES.iter().enumerate() {
            let anchors = (pw / step) * (ph / step);
            for (j, (kind, width)) in OUTPUTS.iter().enumerate() {
                let values = results[self.outputs[k][j]].try_as_plain_ram()?.as_slice::<f32>()?;
                if values.len() != anchors * width {
                    return Err(TractError::msg(format!("{kind}_{step} has {} values, not {}", values.len(), anchors * width)));
                }
                out[at..at + values.len()].copy_from_slice(values);
                at += values.len();
            }
        }
        Ok(())
    }
}

/// How many floats `yunet_run` writes for a pw × ph input.
fn output_len(pw: usize, ph: usize) -> usize {
    STRIDES.iter().map(|s| (pw / s) * (ph / s) * 16).sum()
}

thread_local! {
    static LAST_ERROR: RefCell<String> = const { RefCell::new(String::new()) };
}

fn fail(message: impl Into<String>) {
    LAST_ERROR.with(|e| *e.borrow_mut() = message.into());
}

fn panic_message(panic: &(dyn std::any::Any + Send)) -> String {
    let text = panic.downcast_ref::<&str>().map(|s| s.to_string()).or_else(|| panic.downcast_ref::<String>().cloned());
    format!("panicked: {}", text.unwrap_or_default())
}

/// # Safety
/// `model` points to `len` readable bytes.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn yunet_new(model: *const u8, len: usize) -> *mut Engine {
    if model.is_null() || len == 0 {
        fail("no model");
        return null_mut();
    }
    // SAFETY: the caller passes `len` readable bytes.
    let onnx = unsafe { std::slice::from_raw_parts(model, len) };
    match catch_unwind(|| Engine::new(onnx)) {
        Ok(Ok(engine)) => Box::into_raw(Box::new(engine)),
        Ok(Err(e)) => {
            fail(format!("{e:#}"));
            null_mut()
        }
        Err(panic) => {
            fail(panic_message(&*panic));
            null_mut()
        }
    }
}

/// # Safety
/// `engine` came from `yunet_new` and isn't freed; `planes` holds 3 × pw × ph floats and `out` `out_len` floats.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn yunet_run(engine: *const Engine, planes: *const f32, pw: usize, ph: usize, out: *mut f32, out_len: usize) -> i32 {
    if engine.is_null() || planes.is_null() || out.is_null() || pw == 0 || ph == 0 || pw % 32 != 0 || ph % 32 != 0 {
        fail("bad arguments");
        return 1;
    }
    if out_len != output_len(pw, ph) {
        fail(format!("the output needs {} floats, not {out_len}", output_len(pw, ph)));
        return 1;
    }
    // SAFETY: the caller keeps the engine alive and passes buffers of these sizes.
    let (engine, planes, out) = unsafe { (&*engine, std::slice::from_raw_parts(planes, 3 * pw * ph), std::slice::from_raw_parts_mut(out, out_len)) };
    match catch_unwind(AssertUnwindSafe(|| engine.run(planes, pw, ph, out))) {
        Ok(Ok(())) => 0,
        Ok(Err(e)) => {
            fail(format!("{e:#}"));
            2
        }
        Err(panic) => {
            fail(panic_message(&*panic));
            3
        }
    }
}

/// # Safety
/// `engine` came from `yunet_new` (or is null), and nothing uses it afterwards.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn yunet_free(engine: *mut Engine) {
    if !engine.is_null() {
        // SAFETY: made by Box::into_raw in yunet_new, freed once.
        drop(unsafe { Box::from_raw(engine) });
    }
}

/// # Safety
/// `buf` has room for `cap` bytes, or is null when `cap` is 0.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn yunet_last_error(buf: *mut u8, cap: usize) -> usize {
    LAST_ERROR.with(|e| {
        let e = e.borrow();
        let n = e.len().min(cap);
        if n > 0 && !buf.is_null() {
            // SAFETY: the caller gives `cap` bytes of room.
            unsafe { std::ptr::copy_nonoverlapping(e.as_ptr(), buf, n) };
        }
        e.len()
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    const MODEL: &[u8] = include_bytes!("../../../src/LiteShot.Core/Models/face_detection_yunet_2026may.onnx");

    #[test]
    fn runs_through_the_c_interface() {
        let engine = unsafe { yunet_new(MODEL.as_ptr(), MODEL.len()) };
        assert!(!engine.is_null());
        let (pw, ph) = (64, 96);
        let planes = vec![128f32; 3 * pw * ph];
        let mut out = vec![f32::NAN; output_len(pw, ph)];
        assert_eq!(unsafe { yunet_run(engine, planes.as_ptr(), pw, ph, out.as_mut_ptr(), out.len()) }, 0);
        assert!(out.iter().all(|v| v.is_finite()));
        // A grey picture has no face: every anchor's score (as the C# side works it out) is low.
        let n = (pw / 8) * (ph / 8);
        let (cls, obj) = (&out[..n], &out[n..2 * n]);
        assert!(cls.iter().zip(obj).all(|(c, o)| (c.clamp(0.0, 1.0) * o.clamp(0.0, 1.0)).sqrt() < 0.5));
        // Wrong sizes are refused, with a reason.
        assert_eq!(unsafe { yunet_run(engine, planes.as_ptr(), pw, ph, out.as_mut_ptr(), out.len() - 1) }, 1);
        let mut buf = [0u8; 200];
        let n = unsafe { yunet_last_error(buf.as_mut_ptr(), buf.len()) };
        assert!(std::str::from_utf8(&buf[..n]).unwrap().contains("floats"));
        unsafe { yunet_free(engine) };
    }

    #[test]
    fn a_bad_model_is_an_error_not_a_crash() {
        let junk = [1u8, 2, 3, 4];
        assert!(unsafe { yunet_new(junk.as_ptr(), junk.len()) }.is_null());
        assert!(unsafe { yunet_last_error(null_mut(), 0) } > 0);
    }
}
