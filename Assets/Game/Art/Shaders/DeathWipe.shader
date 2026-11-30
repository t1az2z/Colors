// Экран смерти: полноэкранная заливка клетками (DeathScreenView, Configs/DeathScreen.json).
// Вся геометрия считается здесь: сетка (квадрат / кирпич / шестиугольники-кубы), порядок появления клеток,
// форма роста клетки, деление на два цвета. _Progress: 0 — пусто, 1 — закрыто, 2 — клетки ушли тем же порядком.
// Номера _Order/_Shape/_Split/_Grid совпадают с enum DeathOrder/DeathShape/DeathSplit/DeathGrid.
Shader "ColorsAction/UI/DeathWipe"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _ColorA ("Killer color", Color) = (0.9, 0.25, 0.24, 1)
        _ColorB ("Counter color", Color) = (0.24, 0.75, 0.35, 1)
        _Progress ("Progress", Range(0, 2)) = 0
        _Order ("Order", Float) = 0
        _Shape ("Shape", Float) = 0
        _Split ("Split", Float) = 0
        _Grid ("Grid", Float) = 0
        _Cells ("Cells across", Float) = 16
        _Spread ("Spread", Range(0, 0.95)) = 0.6
        _Spin ("Spin, radians", Float) = 0
        _Pop ("Pop", Float) = 0
        _Invert ("Invert", Float) = 0
        _MirrorX ("Mirror X", Float) = 0
        _MirrorY ("Mirror Y", Float) = 0
        _Seed ("Seed", Float) = 0
        _Bevel ("Bevel", Float) = 0.14
        _Jitter ("Jitter", Float) = 0.05
        _Origin ("Origin (viewport)", Vector) = (0.5, 0.5, 0, 0)
        _Size ("Size (pixels)", Vector) = (1920, 1080, 0, 0)
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" "PreviewType" = "Plane" }
        Cull Off
        ZWrite Off
        ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha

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
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            float4 _ColorA, _ColorB, _Origin, _Size;
            float _Progress, _Order, _Shape, _Split, _Grid, _Cells, _Spread, _Spin, _Pop, _Invert;
            float _MirrorX, _MirrorY, _Seed, _Bevel, _Jitter;

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float Hash(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7)) + _Seed * 17.137) * 43758.5453);
            }

            // Порядок клетки 0..1: 0 — появляется первой.
            float Delay(int order, float2 id, float2 uv, float C, float R, float2 origin)
            {
                float i = id.x, j = id.y;
                float un = saturate(i / max(C - 1, 1));
                float vn = saturate(j / max(R - 1, 1));
                float diag = (un * (C - 1) + vn * (R - 1)) / max(C + R - 2, 1);
                float hi = Hash(float2(i, 7.31));
                float hj = Hash(float2(3.17, j));
                float hc = Hash(id + 0.5);
                float aspect = _Size.x / max(_Size.y, 1);
                float2 pc = float2((uv.x - 0.5) * aspect, uv.y - 0.5);
                float cheb = saturate(max(abs(pc.x) / (0.5 * aspect), abs(pc.y) / 0.5));

                if (order == 0) return diag;
                if (order == 1) return (vn + 0.15 * un) / 1.15;
                if (order == 2) return (un + 0.15 * vn) / 1.15;
                if (order == 3)
                {
                    float k = fmod(j, 2) > 0.5 ? (C - 1 - i) : i;
                    return saturate((j * C + k) / max(C * R - 1, 1));
                }
                if (order == 4)
                {
                    float k = fmod(i, 2) > 0.5 ? (R - 1 - j) : j;
                    return saturate((i * R + k) / max(C * R - 1, 1));
                }
                if (order == 5) return (diag + 0.3 * hj) / 1.3;
                if (order == 6) return saturate(min(diag, 1 - diag) * 2);
                if (order == 7)
                {
                    float2 o = float2((origin.x - 0.5) * aspect, origin.y - 0.5);
                    float2 h = float2(0.5 * aspect, 0.5);
                    float far = length(abs(o) + h);
                    return saturate(length(pc - o) / far);
                }
                if (order == 8)
                {
                    float ring = min(min(i, j), min(C - 1 - i, R - 1 - j));
                    float maxRing = floor((min(C, R) - 1) * 0.5);
                    ring = clamp(ring, 0, maxRing);
                    float ang = frac(atan2(uv.y - 0.5, uv.x - 0.5) / 6.2831853 + 0.25);
                    return saturate((ring + ang) / (maxRing + 1));
                }
                if (order == 9) return frac(atan2(pc.y, pc.x) / 6.2831853 + 0.5 + Hash(float2(_Seed, 1.7)));
                if (order == 10) return (fmod(i + j, 2) > 0.5 ? 0.5 : 0) + diag * 0.5;
                if (order == 11) return hi * 0.6 + vn * 0.4;
                if (order == 12) return hc * 0.7 + vn * 0.3;
                if (order == 13) return cheb;
                if (order == 14) return max(un, vn);
                if (order == 15) return ((fmod(j, 2) > 0.5 ? 1 - un : un) + 0.12 * vn) / 1.12;
                if (order == 16) return saturate((diag + 0.12 * sin(vn * 9.42 + _Seed) + 0.12) / 1.24);
                if (order == 17) return 1 - cheb;
                if (order == 18) return hi * 0.45 + (1 - vn) * 0.55;
                if (order == 19) return (fmod(i, 2) > 0.5 ? 1 - vn : vn) * 0.85 + un * 0.15;
                return diag;
            }

            // Метрика формы в координатах клетки [-1..1]; клетка закрыта формой, когда metric <= amount * max.
            float Metric(int shape, float2 p, out float mMax)
            {
                float2 a = abs(p);
                mMax = 1;
                if (shape == 1) { mMax = 2; return a.x + a.y; }
                if (shape == 2) { mMax = 1.41422; return length(p); }
                if (shape == 3) { mMax = 2; return sqrt(a.x) + sqrt(a.y); }
                if (shape == 4) { mMax = 1.35; return min(a.x, a.y) + 0.35 * max(a.x, a.y); }
                if (shape == 5) { mMax = 1.06; return min(abs(p.x - p.y), abs(p.x + p.y)) * 0.70711 + 0.35 * length(p); }
                if (shape == 6) { mMax = 4; return p.x + p.y + 2; }
                if (shape == 7) { mMax = 2; return p.y + 1; }
                if (shape == 8) { mMax = 2; return p.x + 1; }
                if (shape == 9) { mMax = 1.3661; return max(0.866 * a.x + 0.5 * p.y, -p.y); }
                if (shape == 10) { mMax = 0.866; return max(a.x, 0.5 * a.x + 0.866 * a.y); }
                return max(a.x, a.y);
            }

            bool IsCounter(int split, float2 id, float2 uv, float d, float C, float R)
            {
                if (split == 0) return fmod(id.x + id.y, 2) > 0.5;
                if (split == 1) return fmod(id.y, 2) > 0.5;
                if (split == 2) return fmod(id.x, 2) > 0.5;
                if (split == 3) return fmod(floor((id.x + id.y) * 0.5), 2) > 0.5;
                if (split == 4) return Hash(id + 11.3) > 0.5;
                if (split == 5) return d > 0.5;
                if (split == 6) return uv.x + uv.y > 1;
                float ring = max(abs(id.x - (C - 1) * 0.5), abs(id.y - (R - 1) * 0.5));
                return fmod(floor(ring * 0.5), 2) > 0.5;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 size = max(_Size.xy, 1);
                float2 px = i.uv * size;
                float2 origin = _Origin.xy;
                if (_MirrorX > 0.5) { px.x = size.x - px.x; origin.x = 1 - origin.x; }
                if (_MirrorY > 0.5) { px.y = size.y - px.y; origin.y = 1 - origin.y; }

                float cs = size.x / max(_Cells, 2);
                float2 id, center, local;
                float C, R;
                int grid = (int)(_Grid + 0.5);
                if (grid < 2)
                {
                    float row = floor(px.y / cs);
                    float shift = (grid == 1 && fmod(row, 2) > 0.5) ? cs * 0.5 : 0;
                    float col = floor((px.x + shift) / cs);
                    id = float2(col, row);
                    center = float2((col + 0.5) * cs - shift, (row + 0.5) * cs);
                    local = (px - center) / (cs * 0.5);
                    C = ceil(size.x / cs) + (grid == 1 ? 1 : 0);
                    R = ceil(size.y / cs);
                }
                else
                {
                    // Шестиугольники «острым верхом»: ширина = cs, радиус до вершины s.
                    float s = cs / 1.7320508;
                    float2 r = float2(cs, 3 * s);
                    float2 a = (floor(px / r) + 0.5) * r;
                    float2 b = (floor((px - r * 0.5) / r) + 0.5) * r + r * 0.5;
                    center = distance(px, a) < distance(px, b) ? a : b;
                    id = float2(floor(center.x / cs + 0.01), round(center.y / (1.5 * s)));
                    local = (px - center) / s;
                    C = ceil(size.x / cs) + 1;
                    R = ceil(size.y / (1.5 * s)) + 1;
                }

                float2 uv = saturate(center / size);
                float d = Delay((int)(_Order + 0.5), id, uv, C, R, origin);
                float sp = saturate(_Spread);
                float cover = saturate((_Progress - d * sp) / (1 - sp));
                float uncover = saturate((_Progress - 1 - d * sp) / (1 - sp));
                float amount = cover - uncover;
                if (amount <= 0)
                    return 0;

                float t = amount - 1;
                float eased = _Pop > 0.5 ? 1 + 2.70158 * t * t * t + 1.70158 * t * t : 1 - t * t;

                // Клетка докручивается, пока растёт.
                float angle = _Spin * (1 - amount);
                float sn = sin(angle), cn = cos(angle);
                float2 p = float2(local.x * cn - local.y * sn, local.x * sn + local.y * cn);

                int shape = grid == 2 ? 10 : (int)(_Shape + 0.5);
                float mMax;
                float m = Metric(shape, p, mMax) / mMax;
                float edge = _Invert > 0.5 ? m - (1 - eased) : eased - m;
                float alpha = amount >= 0.999 ? 1 : saturate(edge / max(fwidth(m), 1e-4) + 0.5);
                if (alpha <= 0)
                    return 0;

                bool counter = IsCounter((int)(_Split + 0.5), id, uv, d, C, R);
                float3 color = counter ? _ColorB.rgb : _ColorA.rgb;
                float shade = 1 + (Hash(id + 5.1) - 0.5) * 2 * _Jitter;
                if (grid == 2)
                {
                    // Грани куба: верх светлее, правая как есть, левая темнее.
                    bool top = p.y > 0.57735 * abs(p.x);
                    shade *= top ? 1 + _Bevel * 1.4 : (p.x > 0 ? 1 : 1 - _Bevel * 1.4);
                }
                else
                {
                    // Квадратный кубик: светлая кромка сверху, тёмная снизу.
                    shade *= 1 + _Bevel * smoothstep(0.72, 0.9, p.y) - _Bevel * smoothstep(0.72, 0.9, -p.y);
                }

                return fixed4(color * shade, alpha);
            }
            ENDCG
        }
    }
}
