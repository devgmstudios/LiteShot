//! Rectangles with the same rules as System.Drawing's, so ported code gives the same answers: `Rect::round` rounds
//! half to even like `Rectangle.Round`, and an intersection that only touches is a zero-size rectangle, not none.

/// A rectangle in whole pixels.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Hash)]
pub struct Rect {
    pub x: i32,
    pub y: i32,
    pub w: i32,
    pub h: i32,
}

/// A rectangle in fractional pixels.
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct RectF {
    pub x: f32,
    pub y: f32,
    pub w: f32,
    pub h: f32,
}

#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct PointF {
    pub x: f32,
    pub y: f32,
}

impl Rect {
    pub const fn new(x: i32, y: i32, w: i32, h: i32) -> Self {
        Self { x, y, w, h }
    }
    pub const fn right(&self) -> i32 {
        self.x + self.w
    }
    pub const fn bottom(&self) -> i32 {
        self.y + self.h
    }
    pub const fn area(&self) -> i64 {
        self.w as i64 * self.h as i64
    }
    /// The overlap of two rectangles; zero-size when they only touch, `None` when they don't meet.
    pub fn intersect(&self, o: &Rect) -> Option<Rect> {
        let x1 = self.x.max(o.x);
        let x2 = self.right().min(o.right());
        let y1 = self.y.max(o.y);
        let y2 = self.bottom().min(o.bottom());
        (x2 >= x1 && y2 >= y1).then(|| Rect::new(x1, y1, x2 - x1, y2 - y1))
    }
    pub fn intersects(&self, o: &Rect) -> bool {
        o.x < self.right() && self.x < o.right() && o.y < self.bottom() && self.y < o.bottom()
    }
    pub fn contains(&self, x: i32, y: i32) -> bool {
        x >= self.x && x < self.right() && y >= self.y && y < self.bottom()
    }
    pub fn to_f(&self) -> RectF {
        RectF::new(self.x as f32, self.y as f32, self.w as f32, self.h as f32)
    }
}

impl RectF {
    pub const fn new(x: f32, y: f32, w: f32, h: f32) -> Self {
        Self { x, y, w, h }
    }
    pub fn right(&self) -> f32 {
        self.x + self.w
    }
    pub fn bottom(&self) -> f32 {
        self.y + self.h
    }
    pub fn is_empty(&self) -> bool {
        self.w <= 0.0 || self.h <= 0.0
    }
    pub fn union(&self, o: &RectF) -> RectF {
        let x1 = self.x.min(o.x);
        let y1 = self.y.min(o.y);
        RectF::new(x1, y1, self.right().max(o.right()) - x1, self.bottom().max(o.bottom()) - y1)
    }
    /// The overlap of two rectangles; zero-size when they only touch, `None` when they don't meet.
    pub fn intersect(&self, o: &RectF) -> Option<RectF> {
        let x1 = self.x.max(o.x);
        let x2 = self.right().min(o.right());
        let y1 = self.y.max(o.y);
        let y2 = self.bottom().min(o.bottom());
        (x2 >= x1 && y2 >= y1).then(|| RectF::new(x1, y1, x2 - x1, y2 - y1))
    }
    /// Area of the overlap, 0 when they don't meet.
    pub fn overlap_area(&self, o: &RectF) -> f32 {
        self.intersect(o).map_or(0.0, |i| i.w * i.h)
    }
    pub fn inflate(&self, dx: f32, dy: f32) -> RectF {
        RectF::new(self.x - dx, self.y - dy, self.w + 2.0 * dx, self.h + 2.0 * dy)
    }
    /// Each of x, y, width and height rounded half to even, as `Rectangle.Round` does.
    pub fn round(&self) -> Rect {
        let r = |v: f32| v.round_ties_even() as i32;
        Rect::new(r(self.x), r(self.y), r(self.w), r(self.h))
    }
}

/// The union of several rectangles; `None` for none.
pub fn union_all<'a>(mut rects: impl Iterator<Item = &'a RectF>) -> Option<RectF> {
    let first = *rects.next()?;
    Some(rects.fold(first, |a, b| a.union(b)))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn rounds_half_to_even_like_dotnet() {
        assert_eq!(RectF::new(0.5, 1.5, 2.5, 3.5).round(), Rect::new(0, 2, 2, 4));
        assert_eq!(RectF::new(-0.5, -1.5, 2.4, 2.6).round(), Rect::new(0, -2, 2, 3));
    }

    #[test]
    fn touching_rectangles_meet_in_a_line() {
        let a = Rect::new(0, 0, 10, 10);
        assert_eq!(a.intersect(&Rect::new(10, 0, 5, 5)), Some(Rect::new(10, 0, 0, 5)));
        assert_eq!(a.intersect(&Rect::new(11, 0, 5, 5)), None);
        assert!(!a.intersects(&Rect::new(10, 0, 5, 5)));
    }
}
