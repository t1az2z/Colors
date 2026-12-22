// Пресет F2 (Rendering/VisualPresets.cs): кадр, нарисованный в низком разрешении, → экран целыми «пикселями».
// На каждый пиксель кадра: контур предмета по глубине, светлая линия на ребре по нормалям, ступени яркости с шахматным
// переходом (Байер 4×4). _PixelArtShift — доля пикселя, на которую камера не доехала до сетки (Pixel Perfect).
Shader "Hidden/ColorsAction/PixelArt"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off

        Pass
        {
            Name "PixelArt"

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareNormalsTexture.hlsl"

            float4 _PixelArtParams; // x — ступеней яркости, y — сила перехода, z — контур, w — ребро
            float4 _PixelArtShift;  // xy — сдвиг в пикселях кадра
            float4 _PixelArtSize;   // xy — размер кадра

            int2 Inside(int2 p)
            {
                return clamp(p, int2(0, 0), int2(_PixelArtSize.xy) - 1);
            }

            float Eye(int2 p)
            {
                return LinearEyeDepth(LoadSceneDepth(Inside(p)), _ZBufferParams);
            }

            float Bayer(int2 p)
            {
                const float m[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
                return (m[(p.x & 3) + (p.y & 3) * 4] + 0.5) / 16.0 - 0.5;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                int2 p = Inside(int2(floor(input.texcoord * _PixelArtSize.xy + _PixelArtShift.xy)));
                half3 c = LOAD_TEXTURE2D_X(_BlitTexture, p).rgb;

                const int2 around[4] = { int2(1, 0), int2(-1, 0), int2(0, 1), int2(0, -1) };
                float depth = Eye(p);
                float3 n = LoadSceneNormals(Inside(p));
                float behind = 0.0, ridge = 0.0;
                for (int i = 0; i < 4; i++)
                {
                    int2 q = p + around[i];
                    float d = Eye(q) - depth;
                    behind = max(behind, d);
                    float3 m = LoadSceneNormals(Inside(q));
                    // одна сторона ребра — та, что смотрит вверх сильнее; соседи по глубине рядом
                    float facing = step(0.0, dot(n - m, float3(0.3, 1.0, 0.2)) - 0.05);
                    ridge = max(ridge, facing * smoothstep(0.25, 0.6, 1.0 - dot(n, m)) * step(abs(d), 0.35));
                }
                float limit = 0.45 + depth * 0.012;
                float outline = smoothstep(limit, limit * 1.5, behind);
                c *= 1.0 - outline * _PixelArtParams.z;
                c *= 1.0 + ridge * (1.0 - outline) * _PixelArtParams.w;

                if (_PixelArtParams.x > 0.5)
                {
                    half3 s = LinearToSRGB(saturate(c));
                    float top = max(max(s.r, s.g), max(s.b, 1e-3));
                    float level = floor(top * _PixelArtParams.x + 0.5 + Bayer(p) * _PixelArtParams.y) / _PixelArtParams.x;
                    s *= max(level, 0.35 / _PixelArtParams.x) / top;
                    c = SRGBToLinear(saturate(s));
                }
                return half4(c, 1.0);
            }
            ENDHLSL
        }
    }
}
