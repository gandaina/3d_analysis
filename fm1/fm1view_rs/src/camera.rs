//! Orbit camera (port of common\Rendering\OrbitCamera.cs) and the System.Numerics matrices it uses.
//! Matrices are row-major with row vectors (v * M), right-handed, depth 0..1: the HLSL reads them `row_major`.

pub type V3 = [f32; 3];
pub type M4 = [[f32; 4]; 4];

pub fn add(a: V3, b: V3) -> V3 {
    [a[0] + b[0], a[1] + b[1], a[2] + b[2]]
}
pub fn sub(a: V3, b: V3) -> V3 {
    [a[0] - b[0], a[1] - b[1], a[2] - b[2]]
}
pub fn mul(a: V3, s: f32) -> V3 {
    [a[0] * s, a[1] * s, a[2] * s]
}
pub fn dot(a: V3, b: V3) -> f32 {
    a[0] * b[0] + a[1] * b[1] + a[2] * b[2]
}
pub fn cross(a: V3, b: V3) -> V3 {
    [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]
}
pub fn length(a: V3) -> f32 {
    dot(a, a).sqrt()
}
pub fn normalize(a: V3) -> V3 {
    mul(a, 1.0 / length(a))
}

/// Matrix4x4.CreateLookAt
pub fn look_at(eye: V3, target: V3, up: V3) -> M4 {
    let z = normalize(sub(eye, target));
    let x = normalize(cross(up, z));
    let y = cross(z, x);
    [
        [x[0], y[0], z[0], 0.0],
        [x[1], y[1], z[1], 0.0],
        [x[2], y[2], z[2], 0.0],
        [-dot(x, eye), -dot(y, eye), -dot(z, eye), 1.0],
    ]
}

/// Matrix4x4.CreatePerspectiveFieldOfView
pub fn perspective(fov: f32, aspect: f32, near: f32, far: f32) -> M4 {
    let ys = 1.0 / (fov * 0.5).tan();
    let xs = ys / aspect;
    let r = far / (near - far);
    [[xs, 0.0, 0.0, 0.0], [0.0, ys, 0.0, 0.0], [0.0, 0.0, r, -1.0], [0.0, 0.0, near * r, 0.0]]
}

pub fn mat_mul(a: &M4, b: &M4) -> M4 {
    let mut m = [[0.0; 4]; 4];
    for i in 0..4 {
        for j in 0..4 {
            m[i][j] = (0..4).map(|k| a[i][k] * b[k][j]).sum();
        }
    }
    m
}

pub const DEFAULT_YAW: f32 = 35.0;
pub const DEFAULT_PITCH: f32 = 16.0;

/// Yaw/pitch in degrees around a target; yaw 0 looks at the car from +Z (its front); 35/16 shows the front
/// and the car's left side.
pub struct OrbitCamera {
    pub target: V3,
    pub yaw: f32,
    pub pitch: f32,
    pub distance: f32,
    pub fov: f32,
}

impl Default for OrbitCamera {
    fn default() -> Self {
        OrbitCamera { target: [0.0; 3], yaw: DEFAULT_YAW, pitch: DEFAULT_PITCH, distance: 10.0, fov: 35.0 }
    }
}

impl OrbitCamera {
    pub fn eye(&self) -> V3 {
        let (y, p) = (self.yaw.to_radians(), self.pitch.to_radians());
        add(self.target, mul([p.cos() * y.sin(), p.sin(), p.cos() * y.cos()], self.distance))
    }

    pub fn view_proj(&self, aspect: f32) -> M4 {
        let view = look_at(self.eye(), self.target, [0.0, 1.0, 0.0]);
        let near = (self.distance * 0.005).max(0.001);
        let far = self.distance * 20.0 + 100.0;
        mat_mul(&view, &perspective(self.fov.to_radians(), aspect.max(0.01), near, far))
    }

    /// Look at a box from the current angles so that it fills the view.
    pub fn frame(&mut self, mut min: V3, mut max: V3) {
        if !min[0].is_finite() || !max[0].is_finite() || min[0] > max[0] {
            min = [-1.0; 3];
            max = [1.0; 3];
        }
        self.target = mul(add(min, max), 0.5);
        let radius = (length(sub(max, min)) / 2.0).max(0.01);
        // a car is long and low: its diagonal overstates it
        self.distance = radius / (self.fov.to_radians() / 2.0).tan() * 0.75;
    }

    pub fn orbit(&mut self, dx: f32, dy: f32) {
        self.yaw -= dx * 0.4;
        self.pitch = (self.pitch + dy * 0.4).clamp(-89.0, 89.0);
    }

    pub fn zoom(&mut self, steps: f32) {
        self.distance = (self.distance * 0.88f32.powf(steps)).max(0.01);
    }

    /// Move the target in the view plane by pixels of a viewport of the given height.
    pub fn pan(&mut self, dx: f32, dy: f32, viewport_height: f32) {
        let forward = normalize(sub(self.target, self.eye()));
        let right = normalize(cross(forward, [0.0, 1.0, 0.0]));
        let up = cross(right, forward);
        let per_pixel = 2.0 * self.distance * (self.fov.to_radians() / 2.0).tan() / viewport_height.max(1.0);
        self.target = add(self.target, mul(add(mul(right, -dx), mul(up, dy)), per_pixel));
    }
}
