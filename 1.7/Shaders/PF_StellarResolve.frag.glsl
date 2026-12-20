#version 450

// Decode the unified RGBA8 output of PF_StellarVolumeCached. Sample the
// packed bits with texelFetch before filtering color, opacity and depth separately.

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

layout(set = 2, binding = 2) uniform sampler2D _StellarStarTex;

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

vec3 spin(vec3 p, float angle)
{
    float c = cos(angle), s = sin(angle);
    return vec3(c * p.x + s * p.z, p.y, -s * p.x + c * p.z);
}

// The main target and the scaled target can both have odd dimensions.
// _StellarDrift.xy contains the reciprocal main viewport dimensions.
ivec2 edge;
vec4 loadStar(ivec2 p)
{
    return texelFetch(_StellarStarTex, clamp(p, ivec2(0), edge), 0);
}

void main()
{
    ivec2 size = textureSize(_StellarStarTex, 0);
    edge = size - 1;
    vec2 pixel = gl_FragCoord.xy * uMaterial._StellarDrift.xy * vec2(size);
    vec4 center = loadStar(ivec2(pixel));
    vec4 bytes = floor(center * 255.0 + .5);
    bool opaque = bytes.a >= 128.0;
    bool haloPass = uMaterial._StellarParams.y > .5;
    if (haloPass == opaque) discard;

    // Separable cubic reconstruction without the four diagonal outer taps.
    vec2 pos = pixel - .5;
    vec2 f = fract(pos);
    ivec2 p = ivec2(floor(pos));
    vec4 a = loadStar(p), b = loadStar(p + ivec2(1,0));
    vec4 c = loadStar(p + ivec2(0,1)), d = loadStar(p + ivec2(1,1));
    vec4 weights = vec4(1.0-f.x, f.x, 1.0-f.x, f.x) * vec4(vec2(1.0-f.y), f.yy);
    vec4 codes = floor(vec4(a.a, b.a, c.a, d.a) * 255.0 + .5);
    vec4 opacity = mix(min(vec4(1.0), floor(codes * .25) / 31.0), codes / 300.0, lessThan(codes, vec4(4.0)));
    float alpha = opaque ? 1.0 : dot(weights, opacity);
    vec3 color = mix(mix(a.rgb,b.rgb,f.x),mix(c.rgb,d.rgb,f.x),f.y);
    vec3 left = mix(loadStar(p + ivec2(-1,0)).rgb,loadStar(p + ivec2(-1,1)).rgb,f.y);
    vec3 right = mix(loadStar(p + ivec2(2,0)).rgb,loadStar(p + ivec2(2,1)).rgb,f.y);
    vec3 top = mix(loadStar(p + ivec2(0,-1)).rgb,loadStar(p + ivec2(1,-1)).rgb,f.x);
    vec3 bottom = mix(loadStar(p + ivec2(0,2)).rgb,loadStar(p + ivec2(1,2)).rgb,f.x);
    vec2 k = .55 * f * (1.0-f);
    vec3 sx = mix(mix(a.rgb,c.rgb,f.y),mix(b.rgb,d.rgb,f.y),1.0-f.x) - mix(left,right,f.x);
    vec3 sy = mix(mix(a.rgb,b.rgb,f.x),mix(c.rgb,d.rgb,f.x),1.0-f.y) - mix(top,bottom,f.y);
    color += k.x*sx + k.y*sy;
    if (max(color.r, max(color.g, color.b)) < .00001) discard;
    vec3 eye = uMaterial._StellarEye.xyz;
    vec3 ray = normalize(vLocalPosition - eye);
    float along = dot(eye, ray);
    float impact = length(cross(eye, ray));
    if (opaque && impact < 1.12 && uMaterial._StellarEye.w > .5)
    {
        float photoT = max(0.0, -along - sqrt(max(1.04 * 1.04 - impact * impact, 0.0)));
        vec3 q = spin(normalize(eye + photoT * ray), -uMaterial._StellarTime.x);
        float detailWeight = 1.0 - smoothstep(1.04, 1.12, impact);
        color += vec3(.13, .26, .23) * ((cachedSurfaceHeat(q) - .82) * detailWeight);
    }
    // Reconstruct the original march grid on the native ray. Storing
    // the index avoids quantizing near-camera depth in units of star radii.
    float sampleT = -along;
    if (opaque)
    {
        float halfSpan = sqrt(max(1.65 * 1.65 - impact * impact, 0.0));
        float start = max(0.0, -along - halfSpan);
        float span = -along + halfSpan - start;
        float stepSize = max(bytes.a < 192.0 ? .019 : .041, span / 64.0);
        sampleT = start + (mod(bytes.a, 64.0) + .5) * stepSize;
    }
    // Corona depth uses the nearest sample, with codes 0..3 reserved for tangent glow.
    else if (bytes.a >= 4.0)
    {
        vec3 bits = mod(bytes.rgb, vec3(2.0));
        float depth = mod(bytes.a, 4.0) * 8.0 + dot(bits, vec3(1.0, 2.0, 4.0));
        sampleT += depth * (2.7 / 31.0) - 1.35;
    }
    sampleT = max(.0001, sampleT);
    vec3 modelPoint = (eye + ray * sampleT) / (2.0 * uMaterial._StellarParams.w);
    vec4 clip = vClip0 * modelPoint.x + vClip1 * modelPoint.y + vClip2 * modelPoint.z + vClip3;
    if (clip.w <= 0.0) discard;
    gl_FragDepth = clamp(clip.z / clip.w, 0.0, 1.0);
    outColor = vec4(clamp(color, vec3(0.0), vec3(1.0)), alpha);
}
