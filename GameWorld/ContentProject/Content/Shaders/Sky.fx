#include "Pbr/Shared/const_layout.hlsli"
#include "Pbr/Helpers/MathFunctions.hlsli"
#include "Pbr/Helpers/tone_mapping.hlsli"

float4x4 ScreenToWorld;
float3 Light;
float VerticalScale = 1;

Texture2D Panorama;
sampler2D PanoramaSampler = sampler_state
{
	Texture = <Panorama>;
	AddressU = Wrap;
	AddressV = Mirror;
	MinFilter = Linear;
	MagFilter = Linear;
	MipFilter = Point;
};

struct SkyVertex
{
	float4 Position : SV_POSITION;
	float2 Screen : TEXCOORD0;
};

SkyVertex SkyVS(float4 position : POSITION0, float2 uv : TEXCOORD0)
{
	SkyVertex output;
	output.Position = float4(position.xy, 1, 1);
	output.Screen = position.xy;
	return output;
}

// The direction and its place on the panorama are Panorama.ToUv's, and the picture is toned as a metal-roughness model is
float4 SkyPS(SkyVertex input) : SV_TARGET0
{
	float4 world = mul(float4(input.Screen, 0, 1), ScreenToWorld);
	float3 d = normalize(TurnToEnvironment(world.xyz / world.w));
	float2 uv = float2(0.5 + atan2(d.x, d.z) / 6.2831853, (0.5 - asin(clamp(d.y, -1, 1)) / 3.1415927) * VerticalScale);
	float3 light = tex2Dlod(PanoramaSampler, float4(uv, 0, 0)).rgb * Light;
	return float4(_gamma(saturate(Uncharted2ToneMapping(light))), 1);
}

technique Sky
{
	pass P0
	{
		VertexShader = compile vs_5_0 SkyVS();
		PixelShader = compile ps_5_0 SkyPS();
	}
}
