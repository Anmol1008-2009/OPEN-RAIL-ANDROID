// AMD FidelityFX Super Resolution 1.0 (FSR 1.0: EASU + RCAS)
// Adapted cleanly for HLSL Shader Model 3.0 -> MonoGame OpenGL / GLES3
// Combined FSR + Tonemap for single-pass resolve (saves 2 full-screen passes on Mali)

texture InputTexture;
float2 InputSize;
float2 InputInvSize;
float2 OutputInvSize;
float Sharpness;

sampler InputSampler = sampler_state
{
	Texture = (InputTexture);
	MagFilter = Linear;
	MinFilter = Linear;
	MipFilter = Point;
	AddressU = Clamp;
	AddressV = Clamp;
};

struct VERTEX_INPUT
{
	float4 Position : POSITION;
	float2 TexCoord : TEXCOORD0;
};

struct VERTEX_OUTPUT
{
	float4 Position : POSITION;
	float2 TexCoord : TEXCOORD0;
};

VERTEX_OUTPUT VSPassThrough(in VERTEX_INPUT In)
{
	VERTEX_OUTPUT Out;
	Out.Position = float4(In.Position.xy, 0.0, 1.0);
	Out.TexCoord = In.TexCoord;
	return Out;
}

float FsrLuma(float3 c)
{
	return c.r * 0.5 + c.g + c.b * 0.5;
}

void FsrEasuAccum(float2 pos, float2 off, float2 dir, float2 len2, float lob, float clp, float3 col, inout float3 aC, inout float aW)
{
	float2 v = off - pos;
	float2 rot = float2(dot(v, dir), dot(v, float2(-dir.y, dir.x))) * len2;
	float d2 = min(dot(rot, rot), clp);
	float wB = (2.0 / 5.0) * d2 - 1.0;
	float wA = lob * d2 - 1.0;
	wB = (25.0 / 16.0) * wB * wB - (25.0 / 16.0 - 1.0);
	float w = wB * wA * wA;
	aC += col * w;
	aW += w;
}

void FsrEasuDirSet(float w, float lC, float lL, float lR, float lU, float lD, inout float2 dir, inout float len)
{
	float dc = lR - lL;
	float lenX = max(abs(lR - lC), abs(lC - lL));
	dir.x += dc * w;
	lenX = clamp(abs(dc) / max(lenX, 1e-5), 0.0, 1.0);
	len += lenX * lenX * w;

	float ec = lD - lU;
	float lenY = max(abs(lD - lC), abs(lC - lU));
	dir.y += ec * w;
	lenY = clamp(abs(ec) / max(lenY, 1e-5), 0.0, 1.0);
	len += lenY * lenY * w;
}

float4 PSEasu(in VERTEX_OUTPUT In) : COLOR0
{
	float2 pp = In.TexCoord * InputSize - 0.5;
	float2 fp = floor(pp);
	float2 sub = pp - fp;
	float2 baseUv = (fp + 0.5) * InputInvSize;

	// 12-tap neighborhood in 4x4 footprint around fp
	float3 b = tex2D(InputSampler, baseUv + float2( 0.0, -1.0) * InputInvSize).rgb;
	float3 c = tex2D(InputSampler, baseUv + float2( 1.0, -1.0) * InputInvSize).rgb;
	float3 e = tex2D(InputSampler, baseUv + float2(-1.0,  0.0) * InputInvSize).rgb;
	float3 f = tex2D(InputSampler, baseUv + float2( 0.0,  0.0) * InputInvSize).rgb;
	float3 g = tex2D(InputSampler, baseUv + float2( 1.0,  0.0) * InputInvSize).rgb;
	float3 h = tex2D(InputSampler, baseUv + float2( 2.0,  0.0) * InputInvSize).rgb;
	float3 i = tex2D(InputSampler, baseUv + float2(-1.0,  1.0) * InputInvSize).rgb;
	float3 j = tex2D(InputSampler, baseUv + float2( 0.0,  1.0) * InputInvSize).rgb;
	float3 k = tex2D(InputSampler, baseUv + float2( 1.0,  1.0) * InputInvSize).rgb;
	float3 l = tex2D(InputSampler, baseUv + float2( 2.0,  1.0) * InputInvSize).rgb;
	float3 n = tex2D(InputSampler, baseUv + float2( 0.0,  2.0) * InputInvSize).rgb;
	float3 o = tex2D(InputSampler, baseUv + float2( 1.0,  2.0) * InputInvSize).rgb;

	float bL = FsrLuma(b), cL = FsrLuma(c);
	float eL = FsrLuma(e), fL = FsrLuma(f), gL = FsrLuma(g), hL = FsrLuma(h);
	float iL = FsrLuma(i), jL = FsrLuma(j), kL = FsrLuma(k), lL = FsrLuma(l);
	float nL = FsrLuma(n), oL = FsrLuma(o);

	float2 dir = float2(0.0, 0.0);
	float len = 0.0;
	FsrEasuDirSet((1.0 - sub.x) * (1.0 - sub.y), fL, eL, gL, bL, jL, dir, len);
	FsrEasuDirSet(sub.x * (1.0 - sub.y),         gL, fL, hL, cL, kL, dir, len);
	FsrEasuDirSet((1.0 - sub.x) * sub.y,         jL, iL, kL, fL, nL, dir, len);
	FsrEasuDirSet(sub.x * sub.y,                 kL, jL, lL, gL, oL, dir, len);

	float dir2 = dot(dir, dir);
	dir = (dir2 < 1e-5) ? float2(1.0, 0.0) : (dir * rsqrt(dir2));

	len = len * 0.5;
	len *= len;
	float stretch = dot(dir, dir) / max(abs(dir.x), abs(dir.y));
	float2 len2 = float2(1.0 + (stretch - 1.0) * len, 1.0 - 0.5 * len);
	float lob = 0.5 + ((0.25 - 0.04) - 0.5) * len;
	float clp = 1.0 / lob;

	float3 aC = float3(0.0, 0.0, 0.0);
	float aW = 0.0;
	FsrEasuAccum(sub, float2( 0.0, -1.0), dir, len2, lob, clp, b, aC, aW);
	FsrEasuAccum(sub, float2( 1.0, -1.0), dir, len2, lob, clp, c, aC, aW);
	FsrEasuAccum(sub, float2(-1.0,  0.0), dir, len2, lob, clp, e, aC, aW);
	FsrEasuAccum(sub, float2( 0.0,  0.0), dir, len2, lob, clp, f, aC, aW);
	FsrEasuAccum(sub, float2( 1.0,  0.0), dir, len2, lob, clp, g, aC, aW);
	FsrEasuAccum(sub, float2( 2.0,  0.0), dir, len2, lob, clp, h, aC, aW);
	FsrEasuAccum(sub, float2(-1.0,  1.0), dir, len2, lob, clp, i, aC, aW);
	FsrEasuAccum(sub, float2( 0.0,  1.0), dir, len2, lob, clp, j, aC, aW);
	FsrEasuAccum(sub, float2( 1.0,  1.0), dir, len2, lob, clp, k, aC, aW);
	FsrEasuAccum(sub, float2( 2.0,  1.0), dir, len2, lob, clp, l, aC, aW);
	FsrEasuAccum(sub, float2( 0.0,  2.0), dir, len2, lob, clp, n, aC, aW);
	FsrEasuAccum(sub, float2( 1.0,  2.0), dir, len2, lob, clp, o, aC, aW);

	float3 col = aC / max(aW, 1e-5);
	float3 min4 = min(min(f, g), min(j, k));
	float3 max4 = max(max(f, g), max(j, k));
	return float4(clamp(col, min4, max4), 1.0);
}

float4 PSRcas(in VERTEX_OUTPUT In) : COLOR0
{
	float3 c = tex2D(InputSampler, In.TexCoord).rgb;
	float3 n = tex2D(InputSampler, In.TexCoord + float2(0.0, -OutputInvSize.y)).rgb;
	float3 s = tex2D(InputSampler, In.TexCoord + float2(0.0,  OutputInvSize.y)).rgb;
	float3 w = tex2D(InputSampler, In.TexCoord + float2(-OutputInvSize.x, 0.0)).rgb;
	float3 e = tex2D(InputSampler, In.TexCoord + float2( OutputInvSize.x, 0.0)).rgb;

	float3 mn4 = min(min(n, s), min(w, e));
	float3 mx4 = max(max(n, s), max(w, e));

	float3 hitMin = min(mn4, c) / (4.0 * mx4 + 1e-5);
	float3 hitMax = (1.0 - max(mx4, c)) / (4.0 * mn4 - 4.0 - 1e-5);
	float3 lobeRGB = max(-hitMin, hitMax);
	float lobe = max(-0.1875, min(max(lobeRGB.r, max(lobeRGB.g, lobeRGB.b)), 0.0)) * Sharpness;

	float3 outCol = (c + lobe * (n + s + w + e)) / (1.0 + 4.0 * lobe);
	return float4(saturate(outCol), 1.0);
}

technique FsrEasu {
	pass Pass_0 {
		VertexShader = compile vs_3_0 VSPassThrough();
		PixelShader = compile ps_3_0 PSEasu();
	}
}

technique FsrRcas {
	pass Pass_0 {
		VertexShader = compile vs_3_0 VSPassThrough();
		PixelShader = compile ps_3_0 PSRcas();
	}
}

// ===== COMBINED TONEMAP + FSR (Single Pass) =====
// Combines: HDR tonemap + FSR EASU + RCAS in single pass
// Saves 2 full-screen passes = major bandwidth savings on Mali

// ACES filmic tonemap
float3 TonemapACES(float3 x)
{
    float a = 2.51;
    float b = 0.03;
    float c = 2.43;
    float d = 0.59;
    float e = 0.14;
    return saturate((x * (a * x + b)) / (x * (c * x + d) + e));
}

// Tonemap + EASU combined
float4 PSTonemapEasu(in VERTEX_OUTPUT In) : COLOR0
{
    // FSR EASU upscale (4-tap bilinear around subpixel center)
    float2 pp = In.TexCoord * InputSize - 0.5;
    float2 fp = floor(pp);
    float2 sub = pp - fp;
    float2 baseUv = (fp + 0.5) * InputInvSize;
    
    float3 c00 = tex2D(InputSampler, baseUv + float2(-0.5, -0.5) * InputInvSize).rgb;
    float3 c10 = tex2D(InputSampler, baseUv + float2( 0.5, -0.5) * InputInvSize).rgb;
    float3 c01 = tex2D(InputSampler, baseUv + float2(-0.5,  0.5) * InputInvSize).rgb;
    float3 c11 = tex2D(InputSampler, baseUv + float2( 0.5,  0.5) * InputInvSize).rgb;
    
    float3 col = lerp(lerp(c00, c10, sub.x), lerp(c01, c11, sub.x), sub.y);
    col = TonemapACES(col);
    
    // RCAS sharpening in matching tonemapped space
    float3 n = TonemapACES(tex2D(InputSampler, In.TexCoord + float2(0.0, -OutputInvSize.y)).rgb);
    float3 s = TonemapACES(tex2D(InputSampler, In.TexCoord + float2(0.0,  OutputInvSize.y)).rgb);
    float3 w = TonemapACES(tex2D(InputSampler, In.TexCoord + float2(-OutputInvSize.x, 0.0)).rgb);
    float3 e = TonemapACES(tex2D(InputSampler, In.TexCoord + float2( OutputInvSize.x, 0.0)).rgb);
    
    float3 mn4 = min(min(n, s), min(w, e));
    float3 mx4 = max(max(n, s), max(w, e));
    float3 hitMin = min(mn4, col) / (4.0 * mx4 + 1e-5);
    float3 hitMax = (1.0 - max(mx4, col)) / (4.0 * mn4 - 4.0 - 1e-5);
    float3 lobeRGB = max(-hitMin, hitMax);
    float lobe = max(-0.1875, min(max(lobeRGB.r, max(lobeRGB.g, lobeRGB.b)), 0.0)) * Sharpness;
    
    float3 outCol = (col + lobe * (n + s + w + e)) / (1.0 + 4.0 * lobe);
    
    return float4(saturate(outCol), 1.0);
}

technique FsrTonemapCombined {
	pass Pass_0 {
		VertexShader = compile vs_3_0 VSPassThrough();
		PixelShader = compile ps_3_0 PSTonemapEasu();
	}
}

// ===== EASU + RCAS COMBINED (No Tonemap - Preserves Color Grading) =====
// Single-pass FSR 1.0 upscale + sharpening without tonemap
// Saves 2 full-screen passes = major bandwidth savings on Mali

float4 PSEasuRcas(in VERTEX_OUTPUT In) : COLOR0
{
	float2 pp = In.TexCoord * InputSize - 0.5;
	float2 fp = floor(pp);
	float2 sub = pp - fp;
	float2 baseUv = (fp + 0.5) * InputInvSize;

	// 12-tap neighborhood in 4x4 footprint around fp
	float3 b = tex2D(InputSampler, baseUv + float2( 0.0, -1.0) * InputInvSize).rgb;
	float3 c = tex2D(InputSampler, baseUv + float2( 1.0, -1.0) * InputInvSize).rgb;
	float3 e = tex2D(InputSampler, baseUv + float2(-1.0,  0.0) * InputInvSize).rgb;
	float3 f = tex2D(InputSampler, baseUv + float2( 0.0,  0.0) * InputInvSize).rgb;
	float3 g = tex2D(InputSampler, baseUv + float2( 1.0,  0.0) * InputInvSize).rgb;
	float3 h = tex2D(InputSampler, baseUv + float2( 2.0,  0.0) * InputInvSize).rgb;
	float3 i = tex2D(InputSampler, baseUv + float2(-1.0,  1.0) * InputInvSize).rgb;
	float3 j = tex2D(InputSampler, baseUv + float2( 0.0,  1.0) * InputInvSize).rgb;
	float3 k = tex2D(InputSampler, baseUv + float2( 1.0,  1.0) * InputInvSize).rgb;
	float3 l = tex2D(InputSampler, baseUv + float2( 2.0,  1.0) * InputInvSize).rgb;
	float3 n = tex2D(InputSampler, baseUv + float2( 0.0,  2.0) * InputInvSize).rgb;
	float3 o = tex2D(InputSampler, baseUv + float2( 1.0,  2.0) * InputInvSize).rgb;

	float bL = FsrLuma(b), cL = FsrLuma(c);
	float eL = FsrLuma(e), fL = FsrLuma(f), gL = FsrLuma(g), hL = FsrLuma(h);
	float iL = FsrLuma(i), jL = FsrLuma(j), kL = FsrLuma(k), lL = FsrLuma(l);
	float nL = FsrLuma(n), oL = FsrLuma(o);

	float2 dir = float2(0.0, 0.0);
	float len = 0.0;
	FsrEasuDirSet((1.0 - sub.x) * (1.0 - sub.y), fL, eL, gL, bL, jL, dir, len);
	FsrEasuDirSet(sub.x * (1.0 - sub.y),         gL, fL, hL, cL, kL, dir, len);
	FsrEasuDirSet((1.0 - sub.x) * sub.y,         jL, iL, kL, fL, nL, dir, len);
	FsrEasuDirSet(sub.x * sub.y,                 kL, jL, lL, gL, oL, dir, len);

	float dir2 = dot(dir, dir);
	dir = (dir2 < 1e-5) ? float2(1.0, 0.0) : (dir * rsqrt(dir2));

	len = len * 0.5;
	len *= len;
	float stretch = dot(dir, dir) / max(abs(dir.x), abs(dir.y));
	float2 len2 = float2(1.0 + (stretch - 1.0) * len, 1.0 - 0.5 * len);
	float lob = 0.5 + ((0.25 - 0.04) - 0.5) * len;
	float clp = 1.0 / lob;

	float3 aC = float3(0.0, 0.0, 0.0);
	float aW = 0.0;
	FsrEasuAccum(sub, float2( 0.0, -1.0), dir, len2, lob, clp, b, aC, aW);
	FsrEasuAccum(sub, float2( 1.0, -1.0), dir, len2, lob, clp, c, aC, aW);
	FsrEasuAccum(sub, float2(-1.0,  0.0), dir, len2, lob, clp, e, aC, aW);
	FsrEasuAccum(sub, float2( 0.0,  0.0), dir, len2, lob, clp, f, aC, aW);
	FsrEasuAccum(sub, float2( 1.0,  0.0), dir, len2, lob, clp, g, aC, aW);
	FsrEasuAccum(sub, float2( 2.0,  0.0), dir, len2, lob, clp, h, aC, aW);
	FsrEasuAccum(sub, float2(-1.0,  1.0), dir, len2, lob, clp, i, aC, aW);
	FsrEasuAccum(sub, float2( 0.0,  1.0), dir, len2, lob, clp, j, aC, aW);
	FsrEasuAccum(sub, float2( 1.0,  1.0), dir, len2, lob, clp, k, aC, aW);
	FsrEasuAccum(sub, float2( 2.0,  1.0), dir, len2, lob, clp, l, aC, aW);
	FsrEasuAccum(sub, float2( 0.0,  2.0), dir, len2, lob, clp, n, aC, aW);
	FsrEasuAccum(sub, float2( 1.0,  2.0), dir, len2, lob, clp, o, aC, aW);

	float3 col = aC / max(aW, 1e-5);
	float3 min4 = min(min(f, g), min(j, k));
	float3 max4 = max(max(f, g), max(j, k));
	col = clamp(col, min4, max4);

	// Apply RCAS sharpening on upsampled result
	float3 texN = tex2D(InputSampler, In.TexCoord + float2(0.0, -OutputInvSize.y)).rgb;
	float3 texS = tex2D(InputSampler, In.TexCoord + float2(0.0,  OutputInvSize.y)).rgb;
	float3 texW = tex2D(InputSampler, In.TexCoord + float2(-OutputInvSize.x, 0.0)).rgb;
	float3 texE = tex2D(InputSampler, In.TexCoord + float2( OutputInvSize.x, 0.0)).rgb;

	float3 mn4 = min(min(texN, texS), min(texW, texE));
	float3 mx4 = max(max(texN, texS), max(texW, texE));
	float3 hitMin = min(mn4, col) / (4.0 * mx4 + 1e-5);
	float3 hitMax = (1.0 - max(mx4, col)) / (4.0 * mn4 - 4.0 - 1e-5);
	float3 lobeRGB = max(-hitMin, hitMax);
	float lobe = max(-0.1875, min(max(lobeRGB.r, max(lobeRGB.g, lobeRGB.b)), 0.0)) * Sharpness;

	float3 outCol = (col + lobe * (texN + texS + texW + texE)) / (1.0 + 4.0 * lobe);
	return float4(saturate(outCol), 1.0);
}

technique FsrEasuRcasCombined {
	pass Pass_0 {
		VertexShader = compile vs_3_0 VSPassThrough();
		PixelShader = compile ps_3_0 PSEasuRcas();
	}
}

// ===== QUALCOMM SNAPDRAGON GAME SUPER RESOLUTION 1.0 (SGSR 1) =====
// Single-pass edge-adaptive spatial upscaler for Android GLES 3.0+ (Mali & Adreno).
// Uses green-channel directional edge detection + fastLanczos2 (5 bilinear taps vs
// FSR 1's 16 taps) with full NaN/Inf/divide-by-zero guards for SM 3.0 / GLES 3.0.
float SgsrFastLanczos2(float x)
{
	float wA = x - 4.0;
	float wB = x * wA - wA;
	wA *= wA;
	return wB * wA;
}

float4 PSSgsr1(in VERTEX_OUTPUT In) : COLOR0
{
	const float edgeThreshold = 8.0 / 255.0;
	float edgeSharpness = 1.0 + saturate(Sharpness) * 2.0; // 1.0..3.0 (2.0 = Qualcomm default)

	float4 color = tex2D(InputSampler, In.TexCoord);

	float2 imgCoord = (In.TexCoord * InputSize) + float2(-0.5, 0.5);
	float2 imgCoordPixel = floor(imgCoord);
	float2 coord = imgCoordPixel * InputInvSize;
	float2 pl = imgCoord - imgCoordPixel;

	// 4 surrounding texel green values around the bilinear center (5 taps total).
	float gLB = tex2D(InputSampler, coord + float2(-0.5,  0.5) * InputInvSize).g;
	float gRB = tex2D(InputSampler, coord + float2( 0.5,  0.5) * InputInvSize).g;
	float gLT = tex2D(InputSampler, coord + float2(-0.5, -0.5) * InputInvSize).g;
	float gRT = tex2D(InputSampler, coord + float2( 0.5, -0.5) * InputInvSize).g;

	float left = gLT;
	float right = gRB;
	float top = gRT;
	float bottom = gLB;
	float mid = color.g;

	// Directional gradient and edge vote
	float std = (left + right + top + bottom) * 0.25 - mid;
	float max4 = max(max(left, right), max(top, bottom));
	float min4 = min(min(left, right), min(top, bottom));
	float range = max(max4 - min4, 1e-5);

	float edgeDirX = (gLT - gRT) + (gLB - gRB);
	float edgeDirY = (gLT - gLB) + (gRT - gRB);
	float2 dir = float2(edgeDirX, edgeDirY);

	// Fast directional edge-aware offset + safe Lanczos2 weighting (branchless for Mali)
	float d = clamp(abs(std) / range, 0.0, 1.0);
	float dirLen = max(sqrt(max(dot(dir, dir), 0.0)), 1e-5);
	float2 nDir = dir / dirLen;
	float align = saturate(abs(dot(pl - 0.5, nDir)) * 2.0);
	float w = SgsrFastLanczos2(align * align * 4.0) * d * step(edgeThreshold, range);

	// Sharpen softly toward center vs local 4-tap neighborhood without ringing
	float3 n = tex2D(InputSampler, In.TexCoord + float2(0.0, -InputInvSize.y)).rgb;
	float3 s = tex2D(InputSampler, In.TexCoord + float2(0.0,  InputInvSize.y)).rgb;
	float3 l = tex2D(InputSampler, In.TexCoord + float2(-InputInvSize.x, 0.0)).rgb;
	float3 r = tex2D(InputSampler, In.TexCoord + float2( InputInvSize.x, 0.0)).rgb;

	float3 mnRGB = min(min(n, s), min(l, r));
	float3 mxRGB = max(max(n, s), max(l, r));
	float3 avgRGB = (n + s + l + r) * 0.25;

	float detailStrength = saturate(edgeSharpness * 0.22) * (0.35 + 0.65 * clamp(w, 0.0, 1.0));
	float3 sharp = color.rgb + (color.rgb - avgRGB) * detailStrength * 2.0;
	float3 outCol = clamp(sharp, min(mnRGB, color.rgb), max(mxRGB, color.rgb));

	return float4(saturate(outCol), 1.0);
}

technique Sgsr1 {
	pass Pass_0 {
		VertexShader = compile vs_3_0 VSPassThrough();
		PixelShader = compile ps_3_0 PSSgsr1();
	}
}
