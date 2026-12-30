// COPYRIGHT 2026 Open Rails Android Port contributors.
// Licensed under GPL-3.0-or-later.
//
// Zero-dependency native ARM64 texture codec for Open Rails Android:
// - DXT1 (0x12) / DXT3 (0x14) / DXT5 (0x16) -> RGBA8888
// - 2x2 RGBA8888 box mipmap downsample
// - ETC1/ETC2 Differential-mode RGB & RGBA encoder (exact parity with MobileTextureCache.cs)

use std::slice;

const ETC_MODIFIER_TABLE: [[i32; 4]; 8] = [
    [2, 8, -2, -8],
    [5, 17, -5, -17],
    [9, 29, -9, -29],
    [13, 42, -13, -42],
    [18, 60, -18, -60],
    [24, 80, -24, -80],
    [33, 106, -33, -106],
    [47, 183, -47, -183],
];

// Khronos EAC alpha modifier table #14
const EAC_TABLE_14: [i32; 8] = [-2, -4, -6, -11, 1, 3, 5, 10];

#[inline(always)]
fn rgb565_to_rgb888(c: u16) -> (i32, i32, i32) {
    let r = (((c >> 11) & 0x1F) as i32 * 255) / 31;
    let g = (((c >> 5) & 0x3F) as i32 * 255) / 63;
    let b = ((c & 0x1F) as i32 * 255) / 31;
    (r, g, b)
}

#[no_mangle]
pub extern "C" fn or_texdec_version() -> i32 {
    1
}

/// Decompress DXT1 (0x12) / DXT3 (0x14) / DXT5 (0x16) block buffer into RGBA8888.
/// Returns 0 on success, negative on invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn or_texdec_dxt_decode(
    src_ptr: *const u8,
    src_len: usize,
    dst_ptr: *mut u8,
    dst_len: usize,
    width: i32,
    height: i32,
    ace_format: i32,
) -> i32 {
    if src_ptr.is_null() || dst_ptr.is_null() || width <= 0 || height <= 0 {
        return -1;
    }
    let w = width as usize;
    let h = height as usize;
    let needed = match w.checked_mul(h).and_then(|p| p.checked_mul(4)) {
        Some(n) => n,
        None => return -2,
    };
    if dst_len < needed {
        return -3;
    }

    let src = slice::from_raw_parts(src_ptr, src_len);
    let dst = slice::from_raw_parts_mut(dst_ptr, needed);

    let dxt1 = ace_format == 0x12;
    let dxt3 = ace_format == 0x14;
    let bx_count = (w + 3) / 4;
    let by_count = (h + 3) / 4;
    let mut pos = 0usize;

    for by in 0..by_count {
        for bx in 0..bx_count {
            let mut alpha = [255u8; 16];

            if dxt3 {
                if pos + 8 > src.len() {
                    return 0;
                }
                for i in 0..8 {
                    let ab = src[pos + i];
                    alpha[i * 2] = (ab & 0x0F) * 17;
                    alpha[i * 2 + 1] = (ab >> 4) * 17;
                }
                pos += 8;
            } else if !dxt1 {
                // DXT5 interpolated alpha
                if pos + 8 > src.len() {
                    return 0;
                }
                let a0 = src[pos] as i32;
                let a1 = src[pos + 1] as i32;
                let mut av = [0i32; 8];
                av[0] = a0;
                av[1] = a1;
                if a0 > a1 {
                    for i in 1..7 {
                        av[i + 1] = ((7 - i as i32) * a0 + i as i32 * a1) / 7;
                    }
                } else {
                    for i in 1..5 {
                        av[i + 1] = ((5 - i as i32) * a0 + i as i32 * a1) / 5;
                    }
                    av[6] = 0;
                    av[7] = 255;
                }
                let mut bits = 0u64;
                for i in 0..6 {
                    bits |= (src[pos + 2 + i] as u64) << (8 * i);
                }
                for i in 0..16 {
                    alpha[i] = av[((bits >> (3 * i)) & 0x7) as usize] as u8;
                }
                pos += 8;
            }

            if pos + 8 > src.len() {
                return 0;
            }
            let c0 = u16::from_le_bytes([src[pos], src[pos + 1]]);
            let c1 = u16::from_le_bytes([src[pos + 2], src[pos + 3]]);
            let (r0, g0, b0) = rgb565_to_rgb888(c0);
            let (r1, g1, b1) = rgb565_to_rgb888(c1);
            let mut r = [r0, r1, 0, 0];
            let mut g = [g0, g1, 0, 0];
            let mut b = [b0, b1, 0, 0];

            if dxt1 && c0 <= c1 {
                r[2] = (r0 + r1) / 2;
                g[2] = (g0 + g1) / 2;
                b[2] = (b0 + b1) / 2;
            } else {
                r[2] = (2 * r0 + r1) / 3;
                g[2] = (2 * g0 + g1) / 3;
                b[2] = (2 * b0 + b1) / 3;
                r[3] = (r0 + 2 * r1) / 3;
                g[3] = (g0 + 2 * g1) / 3;
                b[3] = (b0 + 2 * b1) / 3;
            }

            let idx = u32::from_le_bytes([src[pos + 4], src[pos + 5], src[pos + 6], src[pos + 7]]);
            pos += 8;

            for py in 0..4 {
                let y = by * 4 + py;
                if y >= h {
                    continue;
                }
                for px in 0..4 {
                    let x = bx * 4 + px;
                    if x >= w {
                        continue;
                    }
                    let pixel = py * 4 + px;
                    let code = ((idx >> (2 * pixel)) & 0x3) as usize;
                    let o = (y * w + x) * 4;
                    let mut a = alpha[pixel];
                    if dxt1 && c0 <= c1 && code == 3 {
                        a = 0;
                    }
                    dst[o] = r[code] as u8;
                    dst[o + 1] = g[code] as u8;
                    dst[o + 2] = b[code] as u8;
                    dst[o + 3] = a;
                }
            }
        }
    }
    0
}

/// 2x2 box-filter downsample from RGBA8888 (prev_w x prev_h) into (cur_w x cur_h).
#[no_mangle]
pub unsafe extern "C" fn or_texdec_box_downsample(
    prev_ptr: *const u8,
    prev_w: i32,
    prev_h: i32,
    cur_ptr: *mut u8,
    cur_w: i32,
    cur_h: i32,
) -> i32 {
    if prev_ptr.is_null() || cur_ptr.is_null() || prev_w <= 0 || prev_h <= 0 || cur_w <= 0 || cur_h <= 0 {
        return -1;
    }
    let pw = prev_w as usize;
    let ph = prev_h as usize;
    let cw = cur_w as usize;
    let ch = cur_h as usize;

    let prev = slice::from_raw_parts(prev_ptr, pw * ph * 4);
    let cur = slice::from_raw_parts_mut(cur_ptr, cw * ch * 4);

    for y in 0..ch {
        let sy0 = (y * 2).min(ph - 1);
        let sy1 = (sy0 + 1).min(ph - 1);
        let row0 = sy0 * pw;
        let row1 = sy1 * pw;
        for x in 0..cw {
            let sx0 = (x * 2).min(pw - 1);
            let sx1 = (sx0 + 1).min(pw - 1);
            let i00 = (row0 + sx0) * 4;
            let i10 = (row0 + sx1) * 4;
            let i01 = (row1 + sx0) * 4;
            let i11 = (row1 + sx1) * 4;
            let o = (y * cw + x) * 4;
            for c in 0..4 {
                let sum = prev[i00 + c] as u32
                    + prev[i10 + c] as u32
                    + prev[i01 + c] as u32
                    + prev[i11 + c] as u32
                    + 2;
                cur[o + c] = (sum >> 2) as u8;
            }
        }
    }
    0
}

#[inline(always)]
fn encode_etc_subblock(
    rgba: &[u8],
    w: usize,
    h: usize,
    sx: usize,
    sy: usize,
    y_offset: usize,
    base_r: i32,
    base_g: i32,
    base_b: i32,
    out_idx: &mut [u8; 8],
) -> u8 {
    let mut best_t = 0u8;
    let mut best_err = i32::MAX;
    let mut cand = [0u8; 8];

    for (t, tab) in ETC_MODIFIER_TABLE.iter().enumerate() {
        let mut err = 0i32;
        for i in 0..8 {
            let x = i & 3;
            let y = y_offset + (i >> 2);
            let px = (sx + x).min(w - 1);
            let py = (sy + y).min(h - 1);
            let s = (py * w + px) * 4;
            let pr = rgba[s] as i32;
            let pg = rgba[s + 1] as i32;
            let pb = rgba[s + 2] as i32;

            let mut best_c = 0u8;
            let mut best_pix_err = i32::MAX;
            for (c, &delta) in tab.iter().enumerate() {
                let dr = pr - (base_r + delta).clamp(0, 255);
                let dg = pg - (base_g + delta).clamp(0, 255);
                let db = pb - (base_b + delta).clamp(0, 255);
                let pe = dr * dr + dg * dg + db * db;
                if pe < best_pix_err {
                    best_pix_err = pe;
                    best_c = c as u8;
                }
            }
            err += best_pix_err;
            cand[i] = best_c;
        }
        if err < best_err {
            best_err = err;
            best_t = t as u8;
            *out_idx = cand;
        }
    }
    best_t
}

#[inline]
fn encode_etc2_color_block(rgba: &[u8], w: usize, h: usize, sx: usize, sy: usize, dst: &mut [u8]) {
    let mut r0_sum = 0i32;
    let mut g0_sum = 0i32;
    let mut b0_sum = 0i32;
    let mut r1_sum = 0i32;
    let mut g1_sum = 0i32;
    let mut b1_sum = 0i32;

    for y in 0..4 {
        let py = (sy + y).min(h - 1);
        for x in 0..4 {
            let px = (sx + x).min(w - 1);
            let idx = (py * w + px) * 4;
            if y < 2 {
                r0_sum += rgba[idx] as i32;
                g0_sum += rgba[idx + 1] as i32;
                b0_sum += rgba[idx + 2] as i32;
            } else {
                r1_sum += rgba[idx] as i32;
                g1_sum += rgba[idx + 1] as i32;
                b1_sum += rgba[idx + 2] as i32;
            }
        }
    }

    let r5_0 = (((r0_sum / 8) * 31 + 127) / 255).clamp(0, 31);
    let g5_0 = (((g0_sum / 8) * 31 + 127) / 255).clamp(0, 31);
    let b5_0 = (((b0_sum / 8) * 31 + 127) / 255).clamp(0, 31);
    let r5_1 = (((r1_sum / 8) * 31 + 127) / 255).clamp(0, 31);
    let g5_1 = (((g1_sum / 8) * 31 + 127) / 255).clamp(0, 31);
    let b5_1 = (((b1_sum / 8) * 31 + 127) / 255).clamp(0, 31);

    let dr = r5_1 - r5_0;
    let dg = g5_1 - g5_0;
    let db = b5_1 - b5_0;
    let use_diff = (-4..=3).contains(&dr) && (-4..=3).contains(&dg) && (-4..=3).contains(&db);

    let (base_r0, base_g0, base_b0, base_r1, base_g1, base_b1, r4_0, g4_0, b4_0, r4_1, g4_1, b4_1);
    if use_diff {
        base_r0 = (r5_0 << 3) | (r5_0 >> 2);
        base_g0 = (g5_0 << 3) | (g5_0 >> 2);
        base_b0 = (b5_0 << 3) | (b5_0 >> 2);
        base_r1 = (r5_1 << 3) | (r5_1 >> 2);
        base_g1 = (g5_1 << 3) | (g5_1 >> 2);
        base_b1 = (b5_1 << 3) | (b5_1 >> 2);
        r4_0 = 0; g4_0 = 0; b4_0 = 0; r4_1 = 0; g4_1 = 0; b4_1 = 0;
    } else {
        r4_0 = ((r0_sum / 8 + 8) >> 4).clamp(0, 15);
        g4_0 = ((g0_sum / 8 + 8) >> 4).clamp(0, 15);
        b4_0 = ((b0_sum / 8 + 8) >> 4).clamp(0, 15);
        r4_1 = ((r1_sum / 8 + 8) >> 4).clamp(0, 15);
        g4_1 = ((g1_sum / 8 + 8) >> 4).clamp(0, 15);
        b4_1 = ((b1_sum / 8 + 8) >> 4).clamp(0, 15);
        base_r0 = (r4_0 << 4) | r4_0;
        base_g0 = (g4_0 << 4) | g4_0;
        base_b0 = (b4_0 << 4) | b4_0;
        base_r1 = (r4_1 << 4) | r4_1;
        base_g1 = (g4_1 << 4) | g4_1;
        base_b1 = (b4_1 << 4) | b4_1;
    }

    let mut idx0 = [0u8; 8];
    let mut idx1 = [0u8; 8];
    let t0 = encode_etc_subblock(rgba, w, h, sx, sy, 0, base_r0, base_g0, base_b0, &mut idx0);
    let t1 = encode_etc_subblock(rgba, w, h, sx, sy, 2, base_r1, base_g1, base_b1, &mut idx1);

    if use_diff {
        dst[0] = ((r5_0 << 3) | (dr & 7)) as u8;
        dst[1] = ((g5_0 << 3) | (dg & 7)) as u8;
        dst[2] = ((b5_0 << 3) | (db & 7)) as u8;
        dst[3] = (t0 << 5) | (t1 << 2) | 3; // diff=1, flip=1
    } else {
        dst[0] = ((r4_0 << 4) | r4_1) as u8;
        dst[1] = ((g4_0 << 4) | g4_1) as u8;
        dst[2] = ((b4_0 << 4) | b4_1) as u8;
        dst[3] = (t0 << 5) | (t1 << 2) | 1; // diff=0, flip=1
    }

    let mut msb = 0u32;
    let mut lsb = 0u32;
    for y in 0..4 {
        for x in 0..4 {
            let c = if y < 2 { idx0[(y * 4) + x] } else { idx1[((y - 2) * 4) + x] };
            let p = x * 4 + y;
            if (c & 2) != 0 { msb |= 1 << p; }
            if (c & 1) != 0 { lsb |= 1 << p; }
        }
    }
    dst[4] = (msb >> 8) as u8;
    dst[5] = (msb & 0xFF) as u8;
    dst[6] = (lsb >> 8) as u8;
    dst[7] = (lsb & 0xFF) as u8;
}

#[inline]
fn encode_eac_alpha_block(rgba: &[u8], w: usize, h: usize, sx: usize, sy: usize, dst: &mut [u8]) {
    let mut min_a = 255u8;
    let mut max_a = 0u8;
    let mut a_grid = [0u8; 16];
    for x in 0..4 {
        let px = (sx + x).min(w - 1);
        for y in 0..4 {
            let py = (sy + y).min(h - 1);
            let a = rgba[(py * w + px) * 4 + 3];
            a_grid[x * 4 + y] = a;
            if a < min_a { min_a = a; }
            if a > max_a { max_a = a; }
        }
    }

    if min_a == max_a {
        dst[0] = min_a;
        for b in &mut dst[1..8] { *b = 0; }
        return;
    }

    let base_val = ((min_a as i32 + max_a as i32) / 2).clamp(0, 255);
    let mult = ((max_a as i32 - min_a as i32 + 10) / 21).clamp(1, 15);
    dst[0] = base_val as u8;
    dst[1] = ((mult << 4) | 14) as u8;

    let mut bits = 0u64;
    for &target in &a_grid {
        let t = target as i32;
        let mut best_idx = 4u64;
        let mut best_err = i32::MAX;
        for (k, &m) in EAC_TABLE_14.iter().enumerate() {
            let decoded = (base_val + m * mult).clamp(0, 255);
            let err = (t - decoded).abs();
            if err < best_err {
                best_err = err;
                best_idx = k as u64;
            }
        }
        bits = (bits << 3) | best_idx;
    }
    for b in 0..6 {
        dst[2 + b] = ((bits >> (40 - b * 8)) & 0xFF) as u8;
    }
}

#[no_mangle]
pub unsafe extern "C" fn or_texdec_encode_etc2_rgb(
    rgba_ptr: *const u8,
    width: i32,
    height: i32,
    dst_ptr: *mut u8,
    dst_len: usize,
) -> i32 {
    if rgba_ptr.is_null() || dst_ptr.is_null() || width <= 0 || height <= 0 {
        return -1;
    }
    let w = width as usize;
    let h = height as usize;
    let bw = (w + 3) / 4;
    let bh = (h + 3) / 4;
    let needed = bw * bh * 8;
    if dst_len < needed {
        return -2;
    }

    let rgba = slice::from_raw_parts(rgba_ptr, w * h * 4);
    let dst = slice::from_raw_parts_mut(dst_ptr, needed);

    let mut out_off = 0;
    for by in 0..bh {
        for bx in 0..bw {
            encode_etc2_color_block(rgba, w, h, bx * 4, by * 4, &mut dst[out_off..out_off + 8]);
            out_off += 8;
        }
    }
    0
}

#[no_mangle]
pub unsafe extern "C" fn or_texdec_encode_etc2_rgba(
    rgba_ptr: *const u8,
    width: i32,
    height: i32,
    dst_ptr: *mut u8,
    dst_len: usize,
) -> i32 {
    if rgba_ptr.is_null() || dst_ptr.is_null() || width <= 0 || height <= 0 {
        return -1;
    }
    let w = width as usize;
    let h = height as usize;
    let bw = (w + 3) / 4;
    let bh = (h + 3) / 4;
    let needed = bw * bh * 16;
    if dst_len < needed {
        return -2;
    }

    let rgba = slice::from_raw_parts(rgba_ptr, w * h * 4);
    let dst = slice::from_raw_parts_mut(dst_ptr, needed);

    let mut out_off = 0;
    for by in 0..bh {
        for bx in 0..bw {
            encode_eac_alpha_block(rgba, w, h, bx * 4, by * 4, &mut dst[out_off..out_off + 8]);
            encode_etc2_color_block(rgba, w, h, bx * 4, by * 4, &mut dst[out_off + 8..out_off + 16]);
            out_off += 16;
        }
    }
    0
}
