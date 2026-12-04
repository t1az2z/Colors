// Внешнее кольцо колеса оружия (WeaponWheel.Ring, концепт Tools/UI/ref_wheel_ring_concept.png): сияние по траектории
// окружности без спрайта. Подкова: самая толстая и непрозрачная часть сверху (код поворачивает её к противоположному
// цвету), к концам тоньше и прозрачнее (фейд альфы _FadeAngle/_FadeAlpha), разрыв снизу. Белая сердцевина, тело и ореол — цвета вершин (Image.color,
// в нём и альфа CanvasGroup). Все размеры — в пикселях квадрата _Size.
Shader "ColorsAction/UI/WheelRing"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _Size ("Quad size, px", Float) = 960
        _Radius ("Ring radius, px", Float) = 414
        _Width ("Half width at the top, px", Float) = 7
        _WidthEnd ("Half width at the ends, px", Float) = 1.5
        _Gap ("Gap, degrees", Range(0, 300)) = 80
        _FadeAngle ("Fade: angle from the top where alpha reaches Fade Alpha, degrees", Range(1, 180)) = 120
        _FadeAlpha ("Fade: alpha at Fade Angle", Range(0, 1)) = 0.05
        _Falloff ("Fade curve (1 — linear)", Range(0.3, 6)) = 1
        _Glow ("Glow width, px", Float) = 18
        _GlowStrength ("Glow strength", Range(0, 2)) = 0.7
        _Core ("White core", Range(0, 1)) = 0.35
        _Peak ("Extra brightness at the top (opposite colour)", Range(0, 3)) = 1.2
        _PeakSpread ("Peak spread, degrees", Range(5, 180)) = 45

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" "PreviewType" = "Plane" "CanUseSpriteAtlas" = "True" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            float _Size, _Radius, _Width, _WidthEnd, _Gap, _FadeAngle, _FadeAlpha, _Falloff, _Glow, _GlowStrength, _Core, _Peak, _PeakSpread;

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 p = (i.uv - 0.5) * _Size;
                float r = length(p);
                float ath = abs(degrees(atan2(p.x, p.y))); // 0 — верх, 180 — низ
                float endAng = 180.0 - _Gap * 0.5;
                float u = saturate(ath / endAng);
                // Фейд альфы: 1 сверху (у противоположного цвета) → _FadeAlpha на _FadeAngle (соседи выбранного сектора),
                // дальше хвосты гаснут до нуля к концам подковы.
                float f = saturate(ath / _FadeAngle);
                float strength = lerp(1.0, _FadeAlpha, pow(f, _Falloff));
                strength *= lerp(1.0, 0.0, saturate((ath - _FadeAngle) / max(endAng - _FadeAngle, 1.0)));

                float halfW = lerp(_Width, _WidthEnd, u);
                float off = abs(r - _Radius);
                float d = off - halfW;
                float aa = max(fwidth(r), 1e-3);
                float body = saturate(0.5 - d / aa);
                float glow = exp(-pow(max(d, 0.0) / _Glow, 2.0)) * _GlowStrength;

                // Пик у противоположного цвета: ореол шире и сильнее, сердцевина белее.
                float peak = exp(-pow(ath / _PeakSpread, 2.0)) * _Peak;
                glow = exp(-pow(max(d, 0.0) / (_Glow * (1.0 + 0.6 * peak)), 2.0)) * _GlowStrength * (1.0 + peak);

                float t = saturate(off / max(halfW, 1e-3));
                float core = saturate(body * (1.0 - t * t) * _Core * (1.0 + peak));
                float3 rgb = lerp(i.color.rgb, float3(1, 1, 1), core);
                float a = saturate(max(body, glow)) * strength;
                return fixed4(rgb, a * i.color.a);
            }
            ENDCG
        }
    }
}
