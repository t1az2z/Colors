// След клинка (toon): лента-меш между рукоятью и остриём (WeaponTrail). Сплошная непрозрачная заливка с чётким
// внутренним краем и яркой кромкой у острия. Возраст точки следа — в альфе вершины (1 — новая, 0 — гаснет):
// с возрастом внутренний край ползёт к острию, и хвост дуги сужается в клин, не становясь полупрозрачным.
// uv.y: 0 — у рукояти, 1 — у острия. _Boost (заряженный удар) — кромка шире и вторая тонкая кромка внутри.
// Изгиб мира и атмосферный туман — как у остальных шейдеров.
Shader "ColorsAction/WeaponTrailToon"
{
    Properties
    {
        [HDR] _Color ("Color (× цвет вершин)", Color) = (1.5, 1.5, 1.5, 1)
        _Inner ("Внутренний край у новой точки (uv.y)", Range(0, 0.9)) = 0.12
        _Rim ("Ширина кромки у острия (uv.y)", Range(0, 0.5)) = 0.14
        _RimLight ("Осветление кромки к белому", Range(0, 1)) = 0.6
        _Taper ("Как быстро сужается хвост", Range(0.2, 3)) = 0.8
        _Boost ("Усиление заряженного удара", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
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

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Inner;
                half _Rim;
                half _RimLight;
                half _Taper;
                half _Boost;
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
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            half Edge(half edge, half x, half w)
            {
                return smoothstep(edge - w, edge + w, x);
            }

            half4 frag(Varyings i) : SV_Target
            {
                half y = i.uv.y;
                half life = saturate(i.color.a);
                half w = max(fwidth(y) * 0.75h, 0.002h);

                // Тело: от внутреннего края до острия; с возрастом край уходит к острию — хвост клином.
                half inner = lerp(1.02h, _Inner, pow(life, _Taper));
                half body = Edge(inner, y, w);

                // Кромка у острия (шире на заряженном ударе) и вторая тонкая кромка внутри дуги.
                half rimStart = 1.0h - _Rim * (1.0h + 0.7h * _Boost);
                half rim = Edge(rimStart, y, w);
                half innerRim = _Boost > 0.0h ? Edge(0.66h, y, w) * (1.0h - Edge(0.66h + 0.05h * _Boost, y, w)) : 0.0h;

                half3 baseColor = i.color.rgb * _Color.rgb;
                half3 light = lerp(baseColor, half3(1.6h, 1.6h, 1.6h), _RimLight);
                half3 rgb = lerp(baseColor, light, saturate(rim + innerRim));
                return half4(ApplyAtmosphereFog(rgb, i.positionWS), body * _Color.a);
            }
            ENDHLSL
        }
    }
}
