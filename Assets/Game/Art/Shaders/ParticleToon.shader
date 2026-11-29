// Стилизованные (toon) частицы эффектов Resources/Fx: вместо мягкого спада альфы — чёткая форма по порогу
// альфы текстуры (край сглажен на 1 пиксель через fwidth), двухтоновая заливка (светлое ядро у центра формы и
// основной цвет; по желанию тёмная кайма у края) и затухание «съеданием»: падающая альфа частицы поднимает порог,
// и форма сжимается к центру, оставаясь непрозрачной. Для свечений (пятно костра, ореолы) — ступенчатая альфа
// (_Bands > 0): несколько чётких колец вместо размытого пятна. Цвет: цвет вершин × текстура × HDR-цвет (bloom).
// Изгиб мира и атмосферный туман — как у ColorsAction/Particle.
Shader "ColorsAction/ParticleToon"
{
    Properties
    {
        _MainTex ("Texture (alpha = форма/поле расстояния)", 2D) = "white" {}
        [HDR] _Color ("Color", Color) = (1, 1, 1, 1)
        _Cutoff ("Порог формы при полной альфе", Range(0.02, 0.98)) = 0.5
        _Dissolve ("Затухание: 1 — съедание формы, 0 — прозрачность", Range(0, 1)) = 1
        _CoreBand ("Ядро: насколько выше порога", Range(0, 0.6)) = 0.22
        _CoreTint ("Яркость ядра", Range(0.5, 2)) = 1.3
        _EdgeBand ("Кайма у края (ширина по альфе)", Range(0, 0.3)) = 0
        _EdgeTone ("Яркость каймы", Range(0, 1.5)) = 0.75
        _Opacity ("Непрозрачность формы", Range(0, 1)) = 1
        _Bands ("Ступени альфы (0 — одна форма)", Range(0, 6)) = 0
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"
            #include "Assets/Game/Art/Shaders/AtmosphereFog.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                half _Cutoff;
                half _Dissolve;
                half _CoreBand;
                half _CoreTint;
                half _EdgeBand;
                half _EdgeTone;
                half _Opacity;
                half _Bands;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = CurvedWorldBendWS(TransformObjectToWorld(v.positionOS.xyz));
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.color = v.color * _Color;
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                return o;
            }

            half Step(half edge, half x, half w)
            {
                return smoothstep(edge - w, edge + w, x);
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                half a = tex.a;
                half w = max(fwidth(a) * 0.75h, 0.003h);
                half fade = saturate(i.color.a);

                half alpha;
                half core;
                half edge;
                if (_Bands > 0.5h)
                {
                    // Свечение ступенями: N чётких колец, каждое со сглаженным на пиксель краем.
                    half scaled = a * _Bands;
                    half k = floor(scaled);
                    // Переход на следующую ступень — за пиксель: сразу за границей кольца значение ещё прежнее.
                    half aa = saturate((scaled - k) / max(fwidth(scaled), 0.001h));
                    alpha = saturate((k - 1.0h + aa) / _Bands) * fade;
                    core = 0.0h;
                    edge = 0.0h;
                }
                else
                {
                    // Порог: при полной альфе — _Cutoff, к нулю альфы (с _Dissolve) поднимается до 1 — форма тает к центру.
                    half threshold = lerp(_Cutoff, lerp(_Cutoff, 1.02h, 1.0h - fade), _Dissolve);
                    half mask = Step(threshold, a, w);
                    core = Step(threshold + _CoreBand, a, w);
                    edge = _EdgeBand > 0.0h ? 1.0h - Step(threshold + _EdgeBand, a, w) : 0.0h;
                    alpha = mask * lerp(fade, 1.0h, _Dissolve);
                }

                half3 rgb = i.color.rgb * tex.rgb;
                rgb *= lerp(1.0h, _CoreTint, core);
                rgb *= lerp(1.0h, _EdgeTone, edge);
                return half4(ApplyAtmosphereFog(rgb, i.positionWS), alpha * _Opacity);
            }
            ENDHLSL
        }
    }
}
