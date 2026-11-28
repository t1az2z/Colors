// Простое небо-градиент для URP: верх → горизонт → низ, мягкое свечение у горизонта, диск и ореол солнца
// по направлению главного света. Материал неба ставит пресет атмосферы (AtmospherePreset.skybox).
Shader "ColorsAction/SkyGradient"
{
    Properties
    {
        [HDR] _TopColor ("Top", Color) = (0.42, 0.55, 0.92, 1)
        [HDR] _HorizonColor ("Horizon", Color) = (0.86, 0.82, 0.96, 1)
        [HDR] _BottomColor ("Bottom", Color) = (0.62, 0.56, 0.80, 1)
        _TopExponent ("Top Falloff", Range(0.05, 4)) = 0.6
        _BottomExponent ("Bottom Falloff", Range(0.05, 4)) = 0.5
        _HorizonOffset ("Horizon Offset", Range(-0.5, 0.5)) = 0
        [HDR] _GlowColor ("Horizon Glow", Color) = (1, 0.92, 0.95, 1)
        _GlowWidth ("Glow Width", Range(0.01, 1)) = 0.12
        _GlowStrength ("Glow Strength", Range(0, 2)) = 0.35
        [HDR] _SunColor ("Sun", Color) = (2, 1.8, 1.5, 1)
        _SunSize ("Sun Size", Range(0, 0.2)) = 0.03
        _SunHalo ("Sun Halo", Range(0, 2)) = 0.4
        _SunHaloSize ("Sun Halo Size", Range(1, 256)) = 12
        _StarsIntensity ("Stars", Range(0, 4)) = 0
        _StarsDensity ("Stars Density", Range(0, 0.2)) = 0.04
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "RenderPipeline" = "UniversalPipeline" "PreviewType" = "Skybox" }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _TopColor;
                half4 _HorizonColor;
                half4 _BottomColor;
                half _TopExponent;
                half _BottomExponent;
                half _HorizonOffset;
                half4 _GlowColor;
                half _GlowWidth;
                half _GlowStrength;
                half4 _SunColor;
                half _SunSize;
                half _SunHalo;
                half _SunHaloSize;
                half _StarsIntensity;
                half _StarsDensity;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 direction : TEXCOORD0;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.direction = v.positionOS.xyz;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 dir = normalize(i.direction);
                float y = dir.y - _HorizonOffset;
                half up = pow(saturate(y), _TopExponent);
                half down = pow(saturate(-y), _BottomExponent);
                half3 color = lerp(_HorizonColor.rgb, _TopColor.rgb, up);
                color = lerp(color, _BottomColor.rgb, down);
                color += _GlowColor.rgb * _GlowStrength * exp(-abs(y) / max(1e-3, _GlowWidth));

                float3 sunDir = normalize(_MainLightPosition.xyz);
                float cosSun = dot(dir, sunDir);
                half disc = smoothstep(1.0 - _SunSize, 1.0 - _SunSize * 0.6, cosSun);
                half halo = pow(saturate(cosSun), _SunHaloSize) * _SunHalo;
                color += _SunColor.rgb * (disc + halo);

                // Звёзды (ночью): точки в ячейках сетки направлений, мерцают, гаснут к горизонту.
                if (_StarsIntensity > 0)
                {
                    float3 p = dir * 180.0;
                    float3 cell = floor(p);
                    float h = frac(sin(dot(cell, float3(12.9898, 78.233, 37.719))) * 43758.5453);
                    float r = length(frac(p) - 0.5);
                    half star = step(1.0 - _StarsDensity, h) * saturate(1.0 - r * 3.0);
                    half twinkle = 0.7 + 0.3 * sin(_Time.y * (2.0 + h * 5.0) + h * 40.0);
                    color += star * twinkle * _StarsIntensity * saturate(dir.y * 3.0);
                }
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
