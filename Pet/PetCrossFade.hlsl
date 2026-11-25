// WPF samplers contain premultiplied color. Interpolate color AND coverage once;
// compositing two separately faded layers otherwise loses 25% alpha at halfway.
sampler2D currentPose : register(s0);
sampler2D previousPose : register(s1);
float amount : register(c0);
float4 main(float2 uv : TEXCOORD) : COLOR
{
    return lerp(tex2D(previousPose, uv), tex2D(currentPose, uv), amount);
}
