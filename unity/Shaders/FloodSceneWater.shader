// Water surface for the minimal demo scene: turbid floodwater in a single color with two scrolling normal
// layers whose strength HurricaneRainDriver drives from the wind speed (_WaveScale, _BumpStrength,
// _DetailStrength under the property names the driver uses), a Fresnel term and a main-light specular
// highlight. The opacity comes from the second UV channel of the mesh, where FloodLevelMover writes it:
// zero at the waterline, rising to one at opacityFadeDepth (5 cm), so the street shows through at the edge.
// URP forward pass, transparent. Not for visionOS passthrough (which allows no code shaders).
Shader "FloodScene/Water"
{
    Properties
    {
        _WaterColor ("Water color", Color) = (0.29, 0.235, 0.16, 1)
        _NormalA ("Normal map A", 2D) = "bump" {}
        _NormalB ("Normal map B", 2D) = "bump" {}
        _TilingA ("Tiling A", Float) = 0.15
        _TilingB ("Tiling B", Float) = 0.45
        _SpeedA ("Scroll A (uv/s)", Vector) = (0.02, 0.013, 0, 0)
        _SpeedB ("Scroll B (uv/s)", Vector) = (-0.03, 0.02, 0, 0)
        _WaveScale ("Wave scale", Float) = 0.05
        Vector1_B9F56378 ("Bump strength", Float) = 0.8
        Vector1_46E42935 ("Detail strength", Float) = 0.5
        _Smoothness ("Smoothness", Range(0, 1)) = 0.9
        _FresnelPower ("Fresnel power", Float) = 4.0
        _SkyColor ("Reflected sky color", Color) = (0.55, 0.58, 0.60, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_NormalA); SAMPLER(sampler_NormalA);
            TEXTURE2D(_NormalB); SAMPLER(sampler_NormalB);
            CBUFFER_START(UnityPerMaterial)
                half4 _WaterColor, _SkyColor;
                float _TilingA, _TilingB, _WaveScale, Vector1_B9F56378, Vector1_46E42935, _Smoothness, _FresnelPower;
                float4 _SpeedA, _SpeedB;
            CBUFFER_END

            // uv1.x is the opacity FloodLevelMover writes for every vertex (uv1.y is the water depth in meters)
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float2 uv1 : TEXCOORD1; };
            struct Varyings { float4 positionHCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float2 uv : TEXCOORD2; float opacity : TEXCOORD3; };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionHCS = p.positionCS;
                OUT.positionWS = p.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = IN.uv;
                OUT.opacity = IN.uv1.x;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 w = IN.positionWS.xz;
                float t = _Time.y;
                float3 nA = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalA, sampler_NormalA, w * _TilingA + _SpeedA.xy * t), Vector1_B9F56378 * saturate(_WaveScale / 0.05));
                float3 nB = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalB, sampler_NormalB, w * _TilingB + _SpeedB.xy * t), Vector1_46E42935 * saturate(_WaveScale / 0.05));
                // tangent space of a horizontal surface: x -> world x, y -> world z, z -> up
                float3 n = normalize(float3(nA.x + nB.x, 2.0, nA.y + nB.y));
                float3 v = normalize(GetWorldSpaceViewDir(IN.positionWS));
                Light l = GetMainLight(TransformWorldToShadowCoord(IN.positionWS));
                float ndl = saturate(dot(n, l.direction));
                float3 h = normalize(l.direction + v);
                float spec = pow(saturate(dot(n, h)), lerp(8.0, 256.0, _Smoothness)) * (0.4 + 1.6 * _Smoothness);
                float fres = pow(1.0 - saturate(dot(n, v)), _FresnelPower);
                half4 water = _WaterColor;
                float3 ambient = SampleSH(n);
                float3 col = water.rgb * (ambient + l.color * (0.25 + 0.75 * ndl) * l.shadowAttenuation);
                col = lerp(col, _SkyColor.rgb, fres * 0.6);
                col += l.color * spec * l.shadowAttenuation;
                return half4(col, saturate(IN.opacity) * water.a);
            }
            ENDHLSL
        }
    }
}
