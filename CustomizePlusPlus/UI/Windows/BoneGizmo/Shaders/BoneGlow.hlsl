// Bone influence glow. The CPU-skinned copy of the glowing triangles is drawn into an own target, and a pixel only keeps its glow
// where the copy lies on the game's depth buffer, so the glow stays on the visible surface and never shows through what is in front.
// The layout of GlowConstants must match BoneGlowPass.Constants.

cbuffer GlowConstants : register(b0)
{
    row_major float4x4 ToClip; // character model space to clip space, row vectors
    row_major float4x4 ToView; // character model space to view space, row vectors
    float4 Color;              // straight alpha
    float4 DepthParams;        // A, B (view distance = A / (depth - B)), then the used part of the depth texture as a UV scale
    float4 Tolerance;          // inner, outer (metres), extra per metre of distance, max slope tolerance (metres)
    float4 Sizes;              // 1 / target width, 1 / target height, 1 / depth texture width, 1 / depth texture height
};

Texture2D<float> SceneDepth : register(t0);
SamplerState PointClamp : register(s0);

struct VsInput
{
    float3 Position : POSITION;
    float3 Normal : NORMAL;
    float Weight : WEIGHT;
};

struct PsInput
{
    float4 Position : SV_Position;
    float3 ViewPos : VIEWPOS;
    float3 ViewNormal : VIEWNORMAL;
    float ViewDistance : VIEWDISTANCE;
    float Weight : WEIGHT;
};

PsInput VsMain(VsInput input)
{
    PsInput output;
    output.Position = mul(float4(input.Position, 1), ToClip);
    output.ViewPos = mul(float4(input.Position, 1), ToView).xyz;
    output.ViewNormal = mul(input.Normal, (float3x3)ToView);
    output.ViewDistance = output.Position.w;
    output.Weight = input.Weight;
    return output;
}

// 1 where the scene at uv is this pixel's surface, fading to 0 as the scene moves away from it in either direction.
float DepthFade(float2 uv, float viewDistance, float inner, float outer)
{
    float depth = SceneDepth.SampleLevel(PointClamp, uv, 0);
    float denominator = depth - DepthParams.y;
    float sceneDistance = DepthParams.x / denominator;
    // the far plane or a value behind the camera counts as nothing there
    if (abs(denominator) < 1e-7 || sceneDistance <= 0)
        sceneDistance = 1e9;

    return 1 - smoothstep(inner, outer, abs(sceneDistance - viewDistance));
}

float4 PsMain(PsInput input) : SV_Target
{
    float2 uv = input.Position.xy * Sizes.xy * DepthParams.zw;
    float2 texel = Sizes.zw;
    // taps stay on the texel centres of the part of the depth texture the game rendered to
    float2 low = 0.5 * texel;
    float2 high = DepthParams.zw - 0.5 * texel;

    // the fades of the four nearest texel centres, blended bilinearly: at the same resolution a pixel reads exactly its own texel,
    // a lower resolution depth gets a smooth edge; the taps sit on texel centres so the point sampler never has to round
    float2 position = uv / texel - 0.5;
    float2 base = floor(position);
    float2 blend = position - base;
    float2 centre = (base + 0.5) * texel;

    float viewDistance = input.ViewDistance;
    float slope = min(fwidth(viewDistance), Tolerance.w);
    float inner = Tolerance.x + Tolerance.z * viewDistance + slope;
    float outer = Tolerance.y + Tolerance.z * viewDistance + 2.5 * slope;
    float fade00 = DepthFade(clamp(centre, low, high), viewDistance, inner, outer);
    float fade10 = DepthFade(clamp(centre + float2(texel.x, 0), low, high), viewDistance, inner, outer);
    float fade01 = DepthFade(clamp(centre + float2(0, texel.y), low, high), viewDistance, inner, outer);
    float fade11 = DepthFade(clamp(centre + texel, low, high), viewDistance, inner, outer);
    float fade = lerp(lerp(fade00, fade10, blend.x), lerp(fade01, fade11, blend.x), blend.y);
    clip(fade - 1.0 / 512.0);

    float w = saturate(input.Weight);
    float weightFade = smoothstep(0.0, 1.0, w);
    float3 viewDir = normalize(-input.ViewPos);
    float normalLen = length(input.ViewNormal);
    float3 faceNormal = cross(ddx(input.ViewPos), ddy(input.ViewPos));
    float faceLen = length(faceNormal);
    float3 n = normalLen > 1e-4 ? input.ViewNormal / normalLen : (faceLen > 1e-6 ? faceNormal / faceLen : float3(0, 0, 1));
    float ndv = saturate(abs(dot(n, viewDir)));
    float fresnel = pow(1.0 - ndv, 2.0);
    float form = 0.85 + 0.15 * saturate(n.y * 0.5 + 0.5);
    float surfaceAlpha = lerp(0.32, 0.92, fresnel);
    float alpha = Color.a * weightFade * fade * surfaceAlpha;
    float3 rgb = saturate(lerp(Color.rgb * form, float3(1.0, 1.0, 1.0), 0.40 * fresnel));
    return float4(rgb, alpha);
}
