#version 450

// Direct or single-pass offscreen 64-step volume. Keep the S3A sample grid and
// depth thresholds. Both passes use the same approximate outer atmosphere
// to keep the surface/halo partition complementary. Disable the noise
// cache to select the original PF_StellarVolumeS3A shader.
// PFViewStellarNoiseCore supplies a linear RGBA32F volume with two texels per cell.
// Use both endpoints' original rounding, including the rounded X difference.
// 72 cells per axis cache the warp and first octaves. 144 also cache the
// second octaves and granulation. In-range convection samples reuse the same
// large table at octave three. Other high frequencies stay procedural.
// Both samplers must be valid before switching from S3A (heat may use the
// engine's 2D default). Never bind the volume variant to an empty 3D slot.
layout(location = 0) in vec3 vLocalPosition;
layout(location = 1) flat in vec4 vClip0;
layout(location = 2) flat in vec4 vClip1;
layout(location = 3) flat in vec4 vClip2;
layout(location = 4) flat in vec4 vClip3;
layout(location = 0) out vec4 outColor;
layout(set = 2, binding = 0) uniform MaterialUniforms
{
    vec4 _StellarEye;
    vec4 _StellarTime;
    vec4 _StellarParams; // steps, halo pass, glow strength, proxy extent
    vec4 _StellarDrift;
    vec4 _StellarArchHeight0;
    vec4 _StellarArchHeight1;
} uMaterial;
layout(set = 2, binding = 1) uniform sampler2D _StellarHeatCache;

layout(set = 2, binding = 2) uniform sampler3D _StellarNoise;

// Matches PFViewStellarHeatCacheCore. Each tile packs four 512x256 frames into RGBA.
vec4 cachedHeatTile(vec2 uv, float tileIndex)
{
    vec2 tile = vec2(mod(tileIndex, 4.0), floor(tileIndex / 4.0));
    vec2 pixel = tile * vec2(514.0, 258.0) + vec2(1.0)
        + vec2(uv.x * 512.0, clamp(uv.y * 256.0, .5, 255.5));
    // UnityStubs.SetPixels32 reverses CPU rows when uploading to Waylith.
    vec2 atlasUv = vec2(pixel.x / 2056.0, 1.0 - pixel.y / 1032.0);
    return textureLod(_StellarHeatCache, atlasUv, 0.0);
}

float cachedSurfaceHeat(vec3 q)
{
    float longitude = atan(q.z, q.x == 0.0 ? 1e-8 : q.x);
    vec2 uv = vec2(longitude / 6.28318530718 + .5, acos(clamp(q.y, -1.0, 1.0)) / 3.14159265359);
    float position = uMaterial._StellarTime.y;
    float frameIndex = floor(position);
    float tileIndex = floor(frameIndex / 4.0);
    int channel = int(mod(frameIndex, 4.0));
    vec4 phases = cachedHeatTile(uv, tileIndex);
    float nextHeat = channel < 3 ? phases[channel + 1] : cachedHeatTile(uv, mod(tileIndex + 1.0, 16.0)).r;
    return mix(phases[channel], nextHeat, fract(position)) * 1.16;
}

float hash(vec3 p)
{
    p = fract(p * vec3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yxz + 33.33);
    return fract((p.x + p.y) * p.z);
}

float noise(vec3 p)
{
    vec3 i = floor(p), f = fract(p);
    f = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    return mix(mix(mix(hash(i), hash(i + vec3(1,0,0)), f.x),
        mix(hash(i + vec3(0,1,0)), hash(i + vec3(1,1,0)), f.x), f.y),
        mix(mix(hash(i + vec3(0,0,1)), hash(i + vec3(1,0,1)), f.x),
        mix(hash(i + vec3(0,1,1)), hash(i + vec3(1,1,1)), f.x), f.y), f.z);
}

bool largeNoiseTable()
{
    return textureSize(_StellarNoise, 0).y == 144;
}

float lattice(vec3 p)
{
    vec3 i = floor(p), f = fract(p);
    f = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    ivec3 b = ivec3(i) * ivec3(2, 1, 1) + textureSize(_StellarNoise, 0) / 2;
    vec4 h0 = texelFetch(_StellarNoise, b, 0);
    vec4 h1 = texelFetchOffset(_StellarNoise, b, 0, ivec3(1, 0, 0));
    return mix(mix(fma(h0.y, f.x, h0.x), fma(h0.w, f.x, h0.z), f.y),
               mix(fma(h1.y, f.x, h1.x), fma(h1.w, f.x, h1.z), f.y), f.z);
}

const mat3 twist = mat3(0.00,0.80,0.60, -0.80,0.36,-0.48, -0.60,-0.48,0.64);

float fbm(vec3 p, bool convectionPass, bool wide, float detail)
{
    // At 64 steps Fbm inputs have length < 32 (warp + altitude + drift).
    // Twist preserves length. The first two levels fit cubes of radius 36/72.
    float v = 0.52 * lattice(p); p = twist * p * 2.03;
    v += 0.27 * (wide ? lattice(p) : noise(p)); p = twist * p * 2.01;
    // Above the bright rim, replace the two fastest octaves with their
    // expected contribution, (.14 + .07) * .5, fading over .04 R.
    float low = v + .105;
    if (detail <= 0.0) return low;
    bool thirdCached = convectionPass && wide && all(lessThan(abs(p), vec3(72.0)));
    v += 0.14 * (thirdCached ? lattice(p) : noise(p)); p = twist * p * 2.03;
    float full = v + 0.07 * noise(p);
    return detail >= 1.0 ? full : mix(low, full, detail);
}

vec3 spin(vec3 p, float angle)
{
    float c = cos(angle), s = sin(angle);
    return vec3(c * p.x + s * p.z, p.y, -s * p.x + c * p.z);
}

float granulation(vec3 p)
{
    vec3 cell = floor(p), f = fract(p);
    float energy = 0.0;
    for (int z = -1; z <= 1; ++z)
    for (int y = -1; y <= 1; ++y)
    for (int x = -1; x <= 1; ++x)
    {
        vec3 g = vec3(float(x), float(y), float(z)), s = cell + g;
        vec3 jitter = vec3(hash(s), hash(s + vec3(37,11,19)), hash(s + vec3(5,53,7)));
        vec3 delta = g + 0.16 + jitter * 0.68 - f;
        energy += exp(-dot(delta, delta) * 8.0) * (0.7 + 0.3 * hash(s + vec3(23,17,61)));
    }
    return smoothstep(0.035, 0.65, energy);
}

float square(float x) { return x * x; }
float cube(float x) { return x * x * x; }
float fifth(float x) { float x2 = x * x; return x2 * x2 * x; }

// Fixed magnetic geometry; generated from the original float anchors and angles.
// xyz = basis; w = cos(width), sin(width), or phase offset respectively.
const vec4 archNormals[8] = vec4[8](
    vec4(0.9077335,0.199501872,0.369078457,0.971337974),
    vec4(-0.840799153,-0.180171251,0.510485172,0.980066597),
    vec4(0.210495234,0.862028182,0.461084813,0.990216017),
    vec4(-0.180027008,-0.930139542,0.320048004,0.97366637),
    vec4(0.270283967,0.15015775,0.950999081,0.988771081),
    vec4(-0.620248139,0.620248139,-0.480192095,0.971337974),
    vec4(0.610396922,-0.350227714,-0.710461915,0.982004225),
    vec4(-0.0907795131,0.988488019,-0.121039346,0.99156189));
const vec4 archTangents[8] = vec4[8](
    vec4(-0.274949431,-0.381590039,0.882491827,0.237702623),
    vec4(0.394945323,-0.849083185,0.350821733,0.198669329),
    vec4(0.00403164607,-0.472413719,0.881367683,0.139543116),
    vec4(-0.195423409,0.352698088,0.915103137,0.227977529),
    vec4(0.887175858,-0.422534227,-0.185428798,0.149438143),
    vec4(0.0746814981,-0.562698185,-0.823282123,0.237702623),
    vec4(-0.0959918723,-0.92303586,0.372545779,0.188858896),
    vec4(-0.805158079,-0.00132365827,0.593058765,0.129634142));
const vec4 archBinormals[8] = vec4[8](
    vec4(0.316895425,-0.902545333,-0.291529149,0.400000006),
    vec4(0.370236427,0.496584356,0.785066247,1.79999995),
    vec4(0.977586567,-0.183664769,-0.102916226,3.20000005),
    vec4(-0.964053929,0.102198415,-0.245266214,4.69999981),
    vec4(0.373986095,0.893821836,-0.247420564,1.10000002),
    vec4(-0.780842423,-0.546500683,0.30269143,5.5999999),
    vec4(-0.786257684,-0.159202218,-0.597037256,2.5),
    vec4(0.586071253,0.151293397,0.796009302,3.9000001));

// Whole-ray exclusion, in the same rotating frame used by sampleStellar().
// With arch <= 1.60 and abs(across) <= .15, an accepted point lies inside
// radius sqrt((1.60*max(height, tangent.w))^2 + .15^2) about n.xyz*n.w.
// Add a .005R guard for basis rounding and the ray transformation. At great
// distances fall back to per-sample rejection to avoid subtractive loss.
uint stellarArches;
uint archMask(vec3 eye, vec3 ray, float phase)
{
    if (dot(eye, eye) > 64.0 * 64.0) return 255u;
    vec3 origin = spin(eye, -phase);
    vec3 dir = spin(ray, -phase);
    uint mask = 0u;
    for (int j = 0; j < 8; ++j)
    {
        vec4 n = archNormals[j];
        float height = j < 4 ? uMaterial._StellarArchHeight0[j] : uMaterial._StellarArchHeight1[j - 4];
        vec3 offset = cross(n.xyz * n.w - origin, dir);
        float extent = 1.60 * max(abs(height), archTangents[j].w);
        if (dot(offset, offset) <= square(extent + .005) + square(.155))
            mask |= 1u << j;
    }
    return mask;
}

float prominences(vec3 p, float phase)
{
    float density = 0.0;
    for (int j = 0; j < 8; ++j)
    {
        if ((stellarArches & (1u << j)) == 0u) continue;
        vec4 n = archNormals[j], tangent = archTangents[j], binormal = archBinormals[j];
        float height = j < 4 ? uMaterial._StellarArchHeight0[j] : uMaterial._StellarArchHeight1[j - 4];
        float radial = dot(p, n.xyz) - n.w;
        float along = dot(p, tangent.xyz);
        float across = dot(p, binormal.xyz);
        float arch = length(vec2(radial / height, along / tangent.w));
        // S1(d): cheap reject. Outside these bounds the tube exp() is < 8.5e-8 of its peak
        // (per-arch bound exp(-((0.40-1)/.14)^2)=1.06e-8; measured max |Δdensity| 6.2e-9).
        if (abs(across) > .15 || arch < .40 || arch > 1.60) continue;
        float tube = exp(-square((arch - 1.0) / .14) - square(across / .032));
        float wisps = .65 + .35 * sin(along * 97.0 + phase * 19.0 + binormal.w);
        density += tube * smoothstep(-.025, .015, radial) * wisps;
    }
    return density;
}

// ── S3-a constants/helpers (all values fixed; no new uniforms) ──
const float SHELL = 1.65;
const float OUTER = 1.42;
const float OUTER_STEP = .12;
// Surface cull: max photosphere extent is 1 + (0.028+0.0025+0.15) = 1.1805R. Offline field scan
// must prove no r > SURFACE_CULL_IMPACT ray reaches the .995 partition (set to 1.42 to disable).
// 1.22 was chosen after the 1.19 boundary failed the pre-registered max-opacity < 0.90 gate
// (dense re-scan 0.9086 @ impact 1.1905); the 1.22 band is re-scanned full before delivery.
const float SURFACE_CULL_IMPACT = 1.22;

// The two draw passes share one density and emission field.
struct StellarSample
{
    vec3 emission;
    float density;
};

StellarSample sampleStellar(vec3 p, float phase, vec3 drift, float surfaceHeat, bool wide)
{
    float r = max(length(p), .0001);
    // Both the corona and the residual photospheric tail have faded here.
    if (r >= 1.62) return StellarSample(vec3(0.0), 0.0);
    vec3 local = spin(p, -phase);
    vec3 q = local / r;
    float altitude = max(r - 1.0, 0.0);

    vec3 warp = vec3(lattice(q * 7.0 + drift), lattice(q * 7.0 + drift.yzx + 7.0),
        lattice(q * 7.0 + drift.zxy + 9.0)) - .5;
    float detail = 1.0 - smoothstep(1.37, 1.41, r);
    vec3 flow = q * 24.0 + warp * 3.0 + vec3(altitude * 5.0, drift.y * .28, altitude * 3.0);
    float stream = fbm(flow, false, wide, detail);
    float filament = cube(smoothstep(.30, .70, stream));
    float envelope = 1.0 - smoothstep(1.17, 1.62, r);
    float corona = uMaterial._StellarTime.z * exp(-altitude * 10.5) * (.018 + filament * .84) * envelope;
    float loopsDensity = (stellarArches != 0u && r > .98 && r < 1.42)
        ? prominences(local, phase) * uMaterial._StellarTime.w * 5.0 : 0.0;

    // Measure from the filament, so raised features retain the detailed field.
    // Once the maximum photosphere height (.0305) is .14 R below this point,
    // its density is at most 32 * exp(-43 * .14). Retain a smooth residual
    // instead of dropping it at that boundary. The .002 offset approximates
    // the mean of the exponential. Its contribution ends at S3A's halo cutoff.
    float limb = altitude - .15 * filament;
    float residual = 32.0 * exp((.002 - limb) * 43.0);
    vec3 coronaColor = vec3(4.6,1.10,.13) * (.65 + stream * .7);
    if (limb > .1705)
    {
        float photo = residual * (1.0 - smoothstep(.25, .2717, limb));
        float density = photo + corona + loopsDensity;
        vec3 cooled = vec3(3.34,.976,.172) * surfaceHeat + vec3(.012,.01,.004);
        return StellarSample(mix(coronaColor, cooled, photo / max(density, .00001)), density);
    }

    float convection = fbm(q * 19.0 + warp * 2.1 + drift * .2, true, wide, 1.0);
    vec3 grain = q * 66.0 + warp * 4.3 + drift;
    float gran = wide ? lattice(grain) : noise(grain);
    float fine = noise(q * 173.0 + warp * 2.0);
    float height = (convection - .5) * .056 + (gran - .5) * .005 + uMaterial._StellarTime.z * .075 * filament;
    float photoDensity = 32.0 * exp(clamp((1.0 - r + height) * 43.0, -22.0, 5.0));
    photoDensity = mix(photoDensity, residual, smoothstep(.15, .1705, limb));
    float density = photoDensity + corona + loopsDensity;

    // surfaceHeat comes from the same prologue (cached or analytic) as legacy.
    float heat = surfaceHeat * (.94 + .12 * convection);
    float spot = pow(max(dot(q, normalize(vec3(-.44,.24,.85))), 0.0), 900.0);
    heat *= 1.0 - spot * .28;
    vec3 photosphere = vec3(2.70,1.60,.50) * heat + vec3(.85,.65,.27) * fifth(fine);
    float cooling = smoothstep(.975, 1.13, r - height);
    vec3 chromosphere = mix(photosphere, vec3(3.5,.82,.09) * heat, cooling * .80);
    vec3 emission = mix(coronaColor, chromosphere, photoDensity / max(density, .00001));
    return StellarSample(emission, density);
}

// Phase-aligned base step: exactly legacy's `max(impact<1.10 ? .019 : .041, (end-start)/budget)`.
float stellarStep(float impact, float span, float budget)
{
    return max(impact < 1.10 ? .019 : .041, span / budget);
}

// Phase-aligned skip of the r > OUTER lead-in: advances by whole legacy steps so the dense
// sampling grid/phase below stays bit-identical to the legacy shader.
float skipOuterEntry(vec3 eye, vec3 ray, float start, float baseStep, float impact)
{
    float tIn = start;
    // Only inward rays (camera outside the shell, or inside it looking in) have an r > OUTER lead-in.
    // Outward rays start outside OUTER and must keep the legacy march from t = start.
    if (impact <= OUTER && dot(eye, ray) < 0.0)
    {
        for (int i = 0; i < 64; ++i)
        {
            if (length(eye + tIn * ray) <= OUTER) break;
            tIn += baseStep;
        }
    }
    return tIn;
}

// Coarse 3-sample integration of an outer (r > OUTER) tail. Same per-sample field/emission model;
// only the step size is coarse (the outer corona contributes ~1e-3 of the radiance).
void integrateCoarse(vec3 eye, vec3 ray, float t0, float t1, float phase, vec3 drift,
    float surfaceHeat, inout vec3 radiance, inout float opacity, inout float depthT, inout float opaqueT)
{
    float len = t1 - t0;
    if (len <= 0.0) return;
    for (int j = 0; j < 3; ++j)
    {
        float tm = t0 + len * (float(j) + .5) / 3.0;
        vec3 p = eye + tm * ray;
        StellarSample s = sampleStellar(p, phase, drift, surfaceHeat, largeNoiseTable());
        float wgt = len / 3.0;
        float alpha = 1.0 - exp(-s.density * wgt);
        radiance += (1.0 - opacity) * s.emission * alpha;
        opacity += (1.0 - opacity) * alpha;
        if (depthT < 0.0 && opacity >= .01) depthT = tm;
        if (opaqueT < 0.0 && opacity >= .5) opaqueT = tm;
    }
}

void main()
{
    vec3 eye = uMaterial._StellarEye.xyz;
    vec3 ray = normalize(vLocalPosition - eye);
    float b = dot(eye, ray), impact = length(cross(eye, ray));
    // A negative pass renders both regions once into an unblended RGBA8 target.
    bool unified = uMaterial._StellarParams.y < -.5;
    bool haloPass = uMaterial._StellarParams.y > .5;
    if (b >= 0.0 && length(eye) >= 1.65) discard;
    if (!unified && !haloPass && impact > 1.42) discard;
    // Forward rays through this inner region are already opaque in the surface pass,
    // including when the camera is inside the corona. Outward rays must still integrate.
    if (haloPass && b < 0.0 && impact < .92) discard;

    // For 64 steps the central 0.90R segment alone has optical depth >5.64.
    // Only skip the halo for rays guaranteed to traverse that full segment.
    if (haloPass && b < -.46 && impact < .98 && uMaterial._StellarParams.x == 64.0
        && dot(eye, eye) <= 4096.0) discard;

    float phase = uMaterial._StellarTime.x;
    vec3 drift = uMaterial._StellarDrift.xyz;

    // S3-a only: surface pass skips the transparent corona ring; must be backed by an offline
    // field scan showing no opacity >= .995 for r > SURFACE_CULL_IMPACT (see shader header).
    if (!unified && !haloPass && impact > SURFACE_CULL_IMPACT) discard;

    float opacity = 0.0, depthT = -1.0, opaqueT = -1.0;
    vec3 radiance = vec3(0.0);

    // Legacy computes h/start/end and the prologue only when the ray intersects the proxy shell;
    // keep that ordering so h <= 0 rays pay no prologue cost (they only get the analytic glow).
    float h = SHELL * SHELL - impact * impact;
    float diskHeat = .82;
    float start = 0.0, baseStep = 1.0;
    if (h > 0.0)
    {
        start = max(0.0, -b - sqrt(h));
        float end = -b + sqrt(h);
        float budget = clamp(uMaterial._StellarParams.x, 4.0, 64.0);

        // ── prologue: identical to legacy (heat cache branch) ──
        float photoT = max(0.0, -b - sqrt(max(1.04 * 1.04 - impact * impact, 0.0)));
        vec3 photoQ = spin(normalize(eye + photoT * ray), -phase);
        float surfaceHeat;
        if (uMaterial._StellarEye.w > .5)
        {
            surfaceHeat = cachedSurfaceHeat(photoQ);
            diskHeat = surfaceHeat;
        }
        else
        {
            vec3 photoWarp = vec3(noise(photoQ * 7.0 + drift), noise(photoQ * 7.0 + drift.yzx + 7.0),
                noise(photoQ * 7.0 + drift.zxy + 9.0)) - .5;
            float cells = granulation(photoQ * 49.0 + photoWarp * 1.9 + drift * 1.1);
            surfaceHeat = .59 + .48 * cells + .09 * noise(photoQ * 130.0 + photoWarp * 2.0);
        }

        stellarArches = archMask(eye, ray, phase);
        float span = end - start;
        baseStep = stellarStep(impact, span, budget);

        // Phase-aligned skip of the r > OUTER lead-in: advance by whole legacy steps.
        float tIn = skipOuterEntry(eye, ray, start, baseStep, impact);
        // On the outgoing surface ray, bound remaining optical depth by
        // 2.85 for 0/1/2 possible arches. With opacity < .88 even this
        // maximum cannot reach .995. Past OUTER only < .038 remains.
        // Derivation and margins: PFViewStellarCachedTests. Assumes the
        // standard 64-step budget and both intensity multipliers at 2.
        int hits = bitCount(stellarArches);
        float stopRadius = hits == 0 ? 1.213 : (hits == 1 ? 1.335 : (hits == 2 ? 1.38 : 1.42));
        float t = tIn;
        // Share one coarse integrator between entry and exit, keeping the
        // original rounding of the three midpoints. Only side 0 marches
        // the dense segment. Schedule side 1 only if it exits the shell.
        float coarseStart = start;
        float coarseEnd = tIn;
        for (int side = 0; side < 2; ++side)
        {
            integrateCoarse(eye, ray, coarseStart, coarseEnd, phase, drift, surfaceHeat, radiance, opacity, depthT, opaqueT);
            if (side != 0) break;
            coarseEnd = coarseStart;
            for (int i = 0; i < 64; ++i)
            {
                if (t > end || opacity > .997) break;
                if (impact <= OUTER && (b + t) > 0.0)
                {
                    float exitR = length(eye + t * ray);
                    if (!unified)
                    {
                        if (!haloPass && opacity < .88 && exitR > stopRadius) discard;
                    }
                    if (exitR > OUTER)
                    {
                        if (!unified)
                        {
                            if (!haloPass && opacity < .994) discard;
                        }
                        coarseStart = t;
                        coarseEnd = end;
                        break;
                    }
                }
                float step = impact > OUTER ? OUTER_STEP : baseStep;
                float tm = t + step * .5;
                vec3 p = eye + tm * ray;
                StellarSample s;
                // A draw-uniform branch lets the compiler specialize the hot
                // path for each table size without duplicating the noise code.
                if (largeNoiseTable())
                    s = sampleStellar(p, phase, drift, surfaceHeat, true);
                else
                    s = sampleStellar(p, phase, drift, surfaceHeat, false);
                float alpha = 1.0 - exp(-s.density * step);
                radiance += (1.0 - opacity) * s.emission * alpha;
                opacity += (1.0 - opacity) * alpha;
                if (depthT < 0.0 && opacity >= .01) depthT = tm;
                if (opaqueT < 0.0 && opacity >= .5) opaqueT = tm;
                t += step;
            }
            if (coarseEnd <= coarseStart) break;
        }
    }

    bool opaque = opacity >= .995;
    if (!unified)
    {
        if (haloPass == opaque) discard;
    }
    float glowFade = 1.0 - smoothstep(1.6, uMaterial._StellarParams.w, impact);
    float glow = exp(-pow(max(impact - 1.02, 0.0) / .22, 1.4)) * glowFade;
    radiance += vec3(.95,.24,.035) * uMaterial._StellarParams.z * glow;
    if (max(radiance.r, max(radiance.g, radiance.b)) < .00001) discard;

    // The visible plasma depth replaces the proxy sphere's back-face depth.
    float sampleT = opaque ? opaqueT : depthT;
    if (sampleT < 0.0) sampleT = max(0.0001, -b);
    vec3 modelPoint = (eye + ray * sampleT) / (2.0 * uMaterial._StellarParams.w);
    vec4 clip = vClip0 * modelPoint.x + vClip1 * modelPoint.y + vClip2 * modelPoint.z + vClip3;
    if (clip.w <= 0.0) discard;
    gl_FragDepth = clamp(clip.z / clip.w, 0.0, 1.0);
    vec3 color = pow(1.0 - exp(-max(radiance, vec3(0.0)) * .76), vec3(.4545));
    if (unified)
    {
        // Subtract the resolvable heat signal here, then restore it at native resolution.
        // Keep the entire tangent ring at 1.04R. Fade only on the way to
        // the outer limb. The coefficients must match PF_StellarResolve.
        float detailWeight = 1.0 - smoothstep(1.04, 1.12, impact);
        color -= vec3(.13, .26, .23) * ((diskHeat - .82) * detailWeight);
        // Waylith camera targets are RGBA8. Opaque pixels retain all
        // three color bytes. Alpha 128..255 stores the march index of the disk.
        float axial = sampleT + b;
        if (opaque)
        {
            // The .5 opacity crossing is in the dense part. The skipped
            // entry is an integer number of steps, so its phase is preserved.
            // Save the step regime too, so adjacent pixels straddling 1.10R
            // cannot decode each other's index with the wrong minimum step.
            float code = min(floor((sampleT - start) / baseStep), 63.0);
            if (impact >= 1.10) code += 64.0;
            outColor = vec4(color, (128.0 + code) / 255.0);
        }
        else if (depthT < 0.0)
        {
            // Faint glow has tangent depth and does not need depth bits.
            outColor = vec4(color, floor(opacity * 300.0 + .5) / 255.0);
        }
        else
        {
            // Five depth bits: two in A and one in each color byte.
            uint depth = uint(clamp((axial + 1.35) / 2.7, 0.0, 1.0) * 31.0 + .5);
            vec3 bits = vec3(uvec3(depth, depth >> 1u, depth >> 2u) & 1u);
            float alpha = max(1.0, floor(opacity * 31.0 + .5));
            outColor = vec4(2.0 * floor(color * 127.0 + .5) + bits, 4.0 * alpha + float(depth >> 3u)) / 255.0;
        }
        return;
    }
    outColor = vec4(color, opaque ? 1.0 : clamp(opacity, 0.0, 1.0));
}
