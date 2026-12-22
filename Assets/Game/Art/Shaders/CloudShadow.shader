// Тени облаков: рисует бесшовную карту «сколько солнца проходит» в маленькую RenderTexture — её солнце носит как cookie
// (CloudShadows.cs), поэтому тень одинаково ложится на землю, траву, листву, модели и воду. Два слоя шума плывут
// с разной скоростью: облака медленно меняют форму, а не едут одним штампом.
Shader "Hidden/ColorsAction/CloudShadow"
{
    Properties
    {
        _Period ("Cells per tile", Float) = 5
        _Cover ("Cover", Range(0, 1)) = 0.45
        _Softness ("Edge softness", Range(0.02, 0.5)) = 0.14
        _Strength ("Strength", Range(0, 1)) = 0.5
        _Scroll ("Scroll (tiles): layer 1 xy, layer 2 zw", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float _Period, _Cover, _Softness, _Strength;
            float4 _Scroll;

            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            V vert(appdata_img v)
            {
                V o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                return o;
            }

            float2 Hash2(float2 cell, float period)
            {
                cell -= floor(cell / period) * period; // повтор через period клеток — карта бесшовная
                float3 p = frac(float3(cell.xyx) * float3(0.1031, 0.1030, 0.0973) + period * 0.017);
                p += dot(p, p.yzx + 33.33);
                return frac((p.xx + p.yz) * p.zy);
            }

            // Округлые клубы: 1 в центре ближайшей точки, 0 — дальше клетки от неё.
            float Puffs(float2 uv, float period)
            {
                float2 p = uv * period, cell = floor(p);
                float best = 1.0;
                for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++)
                    {
                        float2 c = cell + float2(x, y);
                        float2 d = c + Hash2(c, period) - p;
                        best = min(best, dot(d, d));
                    }
                return 1.0 - sqrt(best);
            }

            half4 frag(V i) : SV_Target
            {
                float2 a = i.uv + _Scroll.xy, b = i.uv + _Scroll.zw;
                float n = Puffs(a, _Period) * 0.5 + Puffs(b, _Period - 2.0) * 0.3 + Puffs(a, _Period * 3.0) * 0.2;
                float edge = lerp(0.8, 0.3, _Cover);
                float cloud = smoothstep(edge - _Softness, edge + _Softness, n);
                return 1.0 - cloud * _Strength;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
