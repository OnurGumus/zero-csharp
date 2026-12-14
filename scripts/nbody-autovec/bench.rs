// Reconstructed five-body reference for measure.py. The fixed and dynamic
// entry points differ only in whether the array length reaches the optimizer.
// Run with "fixed STEPS" for the comparison or "dynamic STEPS" for a slice.
use std::time::Instant;
const M: f64 = 4.0 * std::f64::consts::PI * std::f64::consts::PI;
const Y: f64 = 365.24;
const DT: f64 = 0.01;

#[derive(Clone, Copy)]
struct Body {
    x: f64,
    y: f64,
    z: f64,
    u: f64,
    v: f64,
    w: f64,
    m: f64,
}

fn initial() -> [Body; 5] {
    let mut b = [
        Body {
            x: 0.0,
            y: 0.0,
            z: 0.0,
            u: 0.0 * Y,
            v: 0.0 * Y,
            w: 0.0 * Y,
            m: 1.0 * M,
        },
        Body {
            x: 4.84143144246472090,
            y: -1.16032004402742839,
            z: -1.03622044471123109e-1,
            u: 1.66007664274403694e-3 * Y,
            v: 7.69901118419740425e-3 * Y,
            w: -6.90460016972063023e-5 * Y,
            m: 9.54791938424326609e-4 * M,
        },
        Body {
            x: 8.34336671824457987,
            y: 4.12479856412430479,
            z: -4.03523417114321381e-1,
            u: -2.76742510726862411e-3 * Y,
            v: 4.99852801234917238e-3 * Y,
            w: 2.30417297573763929e-5 * Y,
            m: 2.85885980666130812e-4 * M,
        },
        Body {
            x: 1.28943695621391310e1,
            y: -1.51111514016986312e1,
            z: -2.23307578892655734e-1,
            u: 2.96460137564761618e-3 * Y,
            v: 2.37847173959480950e-3 * Y,
            w: -2.96589568540237556e-5 * Y,
            m: 4.36624404335156298e-5 * M,
        },
        Body {
            x: 1.53796971148509165e1,
            y: -2.59193146099879641e1,
            z: 1.79258772950371181e-1,
            u: 2.68067772490389322e-3 * Y,
            v: 1.62824170038242295e-3 * Y,
            w: -9.51592254519715870e-5 * Y,
            m: 5.15138902046611451e-5 * M,
        },
    ];
    let (mut u, mut v, mut w) = (0.0, 0.0, 0.0);
    for p in &b {
        u += p.u * p.m;
        v += p.v * p.m;
        w += p.w * p.m;
    }
    b[0].u = -u / M;
    b[0].v = -v / M;
    b[0].w = -w / M;
    b
}

fn energy(b: &[Body]) -> f64 {
    let mut e = 0.0;
    for (i, a) in b.iter().enumerate() {
        e += (a.u * a.u + a.v * a.v + a.w * a.w) * a.m / 2.0;
        for c in &b[i + 1..] {
            let (x, y, z) = (a.x - c.x, a.y - c.y, a.z - c.z);
            e -= a.m * c.m / (x * x + y * y + z * z).sqrt();
        }
    }
    e
}

#[inline(always)]
fn step(b: &mut [Body]) {
    for i in 0..b.len() {
        let (left, rest) = b.split_at_mut(i + 1);
        let a = &mut left[i];
        for c in rest {
            let (x, y, z) = (a.x - c.x, a.y - c.y, a.z - c.z);
            let d = x * x + y * y + z * z;
            let k = DT / (d * d.sqrt());
            let s = c.m * k;
            let t = a.m * k;
            a.u -= x * s;
            a.v -= y * s;
            a.w -= z * s;
            c.u += x * t;
            c.v += y * t;
            c.w += z * t;
        }
    }
    for a in b {
        a.x += a.u * DT;
        a.y += a.v * DT;
        a.z += a.w * DT;
    }
}

#[inline(never)]
fn fixed(b: &mut [Body; 5], n: usize) {
    for _ in 0..n {
        step(b);
    }
}

#[inline(never)]
fn dynamic(b: &mut [Body], n: usize) {
    for _ in 0..n {
        step(b);
    }
}

fn main() {
    let args: Vec<String> = std::env::args().collect();
    let mut b = initial();
    let n: usize = args[2].parse().unwrap();
    let before = energy(&b);
    let start = Instant::now();
    match args[1].as_str() {
        "fixed" => fixed(&mut b, n),
        "dynamic" => dynamic(std::hint::black_box(&mut b[..]), n),
        _ => panic!(),
    }
    let elapsed = start.elapsed().as_secs_f64();
    println!("{:.6} {:.9} {:.9}", elapsed, before, energy(&b));
    for a in &b {
        for x in [a.x, a.y, a.z, a.u, a.v, a.w] {
            println!("{:016X}", x.to_bits());
        }
    }
}
