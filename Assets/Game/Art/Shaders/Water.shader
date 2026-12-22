// Стилизованная лоу-поли вода вокруг уровня (Configs/Water.json, сетку строит Level/Water.cs).
// Рассчитана на веб-билд на телефоне (60 fps): без текстур глубины и копии кадра в базовом варианте.
// Волны — сумма трёх синусоид по мировым X/Z в вершинном шейдере; грани плоские: нормаль считается в пикселе
// по производным позиции (ddx/ddy), поэтому каждый треугольник освещён ровно и вода «гранёная».
// Поверх граней — мелкая рябь (четыре синусоиды с аналитическими производными: только свет, вершины не двигает).
// Цвет: мелководье → глубина и полоса пены по расстоянию до берега (_ShoreTex — поле WaterShore, считается при
// постройке уровня). Отражение неба (градиент неба _AtmoSky*, меняется со временем суток) с френелем, блики солнца.
// _SCREEN_REFLECTIONS (только где у качества URP есть текстуры глубины и непрозрачной сцены — PC): берега и
// персонаж отражаются по экрану (короткая трассировка луча по глубине), где не нашлось — небо.
// Изгиб мира (CurvedWorld.hlsl) — после волн, как у остального мира; туман — AtmosphereFog.hlsl.
Shader "ColorsAction/Water"
{
    Properties
    {
        _ShallowColor ("Shallow Color", Color) = (0.56, 0.85, 0.89, 1)
        _DeepColor ("Deep Color", Color) = (0.25, 0.56, 0.71, 1)
        _FoamColor ("Foam Color", Color) = (0.96, 0.98, 1, 1)
        _Opacity ("Opacity", Range(0, 1)) = 0.9
        _DepthFade ("Depth Fade (m from shore)", Float) = 2.5
        _FoamWidth ("Foam Width (m)", Float) = 0.35
        _WaveHeight ("Wave Height (m)", Float) = 0.12
        _WaveLength ("Wave Length (m)", Float) = 7
        _WaveSpeed ("Wave Speed (m/s)", Float) = 1.1
        _WaveDirection ("Wave Direction (deg)", Float) = 30
        _Specular ("Specular", Range(0, 1)) = 0.35
        _Glossiness ("Glossiness", Range(8, 512)) = 160
        _Facets ("Facets", Range(0, 1)) = 0.8
        _Reflection ("Sky Reflection", Range(0, 1)) = 0.6
        _FresnelPower ("Fresnel Power", Range(1, 8)) = 3
        _RippleScale ("Ripple Length (m)", Float) = 1.5
        _RippleStrength ("Ripple Strength", Range(0, 1)) = 0.35
        _RippleSpeed ("Ripple Speed (m/s)", Float) = 0.6
        _ReflectionDistance ("Screen Reflection Distance (m)", Float) = 12
        [NoScaleOffset] _ShoreTex ("Shore Distance", 2D) = "white" {}
        _ShoreRect ("Shore Rect (origin xz, 1/size xz)", Vector) = (0, 0, 0, 0)
        _ShoreMaxDistance ("Shore Max Distance (m)", Float) = 8
    }

    SubShader
    {
        // Сразу после непрозрачных: частицы и силуэт рисуются поверх.
        Tags { "Queue" = "Transparent-100" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Water"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_local_fragment _ _SCREEN_REFLECTIONS
            #pragma multi_compile_fragment _ _LIGHT_COOKIES // тени облаков

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #if defined(_SCREEN_REFLECTIONS)
                #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
                #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            #endif
            #include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"
            #include "Assets/Game/Art/Shaders/AtmosphereFog.hlsl"

            TEXTURE2D(_ShoreTex);
            SAMPLER(sampler_ShoreTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                half4 _FoamColor;
                half _Opacity;
                float _DepthFade;
                float _FoamWidth;
                float _WaveHeight;
                float _WaveLength;
                float _WaveSpeed;
                float _WaveDirection;
                half _Specular;
                half _Glossiness;
                half _Facets;
                half _Reflection;
                half _FresnelPower;
                float _RippleScale;
                half _RippleStrength;
                float _RippleSpeed;
                float _ReflectionDistance;
                float4 _ShoreRect;
                float _ShoreMaxDistance;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0; // с волнами и изгибом — то, что видно на экране
                float2 flatXZ : TEXCOORD1;     // плоские X/Z (до изгиба совпадают — изгиб только по высоте)
                float wave : TEXCOORD2;        // высота волны -1..1: гребни чуть светлее
            };

            float Wave(float2 p, float2 dir, float length, float speed, float time)
            {
                float k = TWO_PI / length;
                return sin(dot(p, dir) * k - time * speed * k);
            }

            // Три волны под разными углами и длинами — без заметного повтора, но крупные и мягкие.
            float WaveHeight(float2 p)
            {
                float a = radians(_WaveDirection);
                float2 d0 = float2(cos(a), sin(a));
                float2 d1 = float2(cos(a + 1.1), sin(a + 1.1));
                float2 d2 = float2(cos(a - 0.8), sin(a - 0.8));
                float t = _Time.y;
                return Wave(p, d0, _WaveLength, _WaveSpeed, t) * 0.55
                     + Wave(p, d1, _WaveLength * 0.61, _WaveSpeed * 0.8, t) * 0.3
                     + Wave(p, d2, _WaveLength * 0.37, _WaveSpeed * 1.3, t) * 0.15;
            }

            // Наклон ряби (градиент высоты по X/Z): четыре синусоиды, производные — аналитически (cos), без шума.
            float2 RippleTerm(float2 p, float angle, float len, float t)
            {
                float2 d = float2(cos(angle), sin(angle));
                float w = TWO_PI / len;
                return d * cos((dot(p, d) - t) * w) * w * len;
            }

            float2 RippleSlope(float2 p)
            {
                float a = radians(_WaveDirection);
                float t = _Time.y * _RippleSpeed;
                float l = _RippleScale;
                float2 g = RippleTerm(p, a + 0.35, l, t)
                         + RippleTerm(p, a + 1.9, l * 0.73, t * 1.3)
                         + RippleTerm(p, a - 1.2, l * 0.52, t * 1.6)
                         + RippleTerm(p, a + 2.8, l * 0.41, t * 1.9);
                return g * 0.06;
            }

            // Расстояние до берега, метры (за полем — открытая вода).
            float ShoreDistance(float2 xz)
            {
                float2 uv = (xz - _ShoreRect.xy) * _ShoreRect.zw;
                if (any(uv < 0.0) || any(uv > 1.0) || _ShoreRect.z <= 0.0)
                    return _ShoreMaxDistance;
                return SAMPLE_TEXTURE2D(_ShoreTex, sampler_ShoreTex, uv).r * _ShoreMaxDistance;
            }

            #if defined(_SCREEN_REFLECTIONS)
            // Отражение по экрану: шагаем по отражённому лучу в мире, проецируем на экран и сравниваем с глубиной сцены.
            // rgb — цвет отражённого, a — уверенность (0 — не нашли, берём небо).
            half4 ScreenReflection(float3 origin, float3 dir)
            {
                const int steps = 20;
                float stepLength = _ReflectionDistance / steps;
                float t = stepLength * 0.5;
                [loop] for (int k = 0; k < steps; k++)
                {
                    float3 p = origin + dir * t;
                    float4 cs = TransformWorldToHClip(p);
                    float4 sp = ComputeScreenPos(cs);
                    float2 uv = sp.xy / sp.w;
                    if (any(uv < 0.0) || any(uv > 1.0))
                        return 0;
                    float scene = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
                    float behind = cs.w - scene;
                    if (behind > 0.02 && behind < stepLength * 2.0 + 0.3)
                    {
                        float2 edge = saturate(min(uv, 1.0 - uv) * 8.0);
                        half fade = edge.x * edge.y * (1.0 - (float)k / steps);
                        return half4(SampleSceneColor(uv), fade);
                    }
                    t += stepLength;
                }
                return 0;
            }
            #endif

            Varyings vert(Attributes input)
            {
                Varyings o;
                float3 ws = TransformObjectToWorld(input.positionOS.xyz);
                o.flatXZ = ws.xz;
                float h = WaveHeight(ws.xz);
                ws.y += h * _WaveHeight;
                ws = CurvedWorldBendWS(ws);
                o.positionWS = ws;
                o.wave = h;
                o.positionCS = TransformWorldToHClip(ws);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // Плоская нормаль грани по производным позиции; смотрим, чтобы глядела вверх.
                float3 n = normalize(cross(ddy(i.positionWS), ddx(i.positionWS)));
                n *= sign(n.y + 1e-5);
                // Волны пологие: наклон граней усиливаем, чтобы треугольники читались (0 — ровно, 1 — ×6).
                n = normalize(float3(n.x * _Facets * 6.0, n.y, n.z * _Facets * 6.0));
                // Рябь — только свет: наклоняем нормаль.
                float2 slope = RippleSlope(i.flatXZ) * _RippleStrength;
                n = normalize(n + float3(-slope.x, 0.0, -slope.y));

                float shore = ShoreDistance(i.flatXZ);
                half3 color = lerp(_ShallowColor.rgb, _DeepColor.rgb, saturate(shore / max(0.01, _DepthFade)));
                color *= 1.0 + i.wave * 0.06;

                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS), i.positionWS, half4(1, 1, 1, 1));
                half shadow = lerp(0.55, 1.0, light.shadowAttenuation);
                half ndl = saturate(dot(n, light.direction));
                half3 lit = color * (0.55 + 0.45 * ndl) * shadow * lerp(half3(1, 1, 1), light.color, 0.5);

                // Отражение: небо (тот же градиент, что над головой, меняется по часу), на PC поверх — берега и персонаж по экрану.
                float3 view = normalize(GetWorldSpaceViewDir(i.positionWS));
                float3 r = reflect(-view, n);
                r.y = abs(r.y);
                half3 reflected = AtmosphereSkyColor(r) * _AtmoParams.z; // градиент неба по часу суток
                #if defined(_SCREEN_REFLECTIONS)
                    half4 screen = ScreenReflection(i.positionWS + n * 0.05, r);
                    reflected = lerp(reflected, screen.rgb, screen.a);
                #endif
                half ndv = saturate(dot(n, view));
                half fresnel = lerp(0.2, 1.0, pow(1.0 - ndv, _FresnelPower));
                lit = lerp(lit, reflected * shadow, saturate(_Reflection * fresnel));

                // Блик солнца: на ряби рассыпается искрами.
                float3 halfDir = normalize(light.direction + view);
                half spec = pow(saturate(dot(n, halfDir)), _Glossiness) * _Specular * (_Glossiness / 48.0) * light.shadowAttenuation;
                lit += spec * light.color;

                // Пена: ровная полоса у берега, край чуть «дышит», чтобы не была мёртвой линией.
                half foam = 0;
                if (_FoamWidth > 0)
                {
                    float wobble = 0.75 + 0.25 * sin(_Time.y * 1.7 + i.flatXZ.x * 0.9 + i.flatXZ.y * 0.7);
                    foam = step(shore, _FoamWidth * wobble);
                }
                lit = lerp(lit, _FoamColor.rgb, foam);
                half alpha = lerp(_Opacity, 1.0, foam);
                // Вдали от берега вода непрозрачна: под ней только низ уровня и пустота.
                alpha = lerp(alpha, 1.0, saturate(shore / (_DepthFade * 2.0)));

                lit = ApplyAtmosphereFog(lit, i.positionWS);
                return half4(lit, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
