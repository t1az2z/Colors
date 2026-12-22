// Густая трава (GrassField): пучки через Graphics.RenderMeshIndirect, вся анимация — в вершинах (GrassInput.hlsl):
// ветер волнами по полю, расступание вокруг игрока и врагов (_GrassPushers), раскрытие зоны — вырастает с панчем,
// когда доходит кольцо (как россыпь ColorsAction/Foliage в режиме 0), изгиб мира. Цвет — градиент корень → кончик,
// разброс между пучками и сухие кончики. Тени принимает, не отбрасывает. Параметры ставит GrassField из Grass.json.
Shader "ColorsAction/Grass"
{
    Properties
    {
        _GrassRoot("Root Color", Color) = (0.24, 0.42, 0.16, 1)
        _GrassTip("Tip Color", Color) = (0.66, 0.79, 0.36, 1)
        _GrassDry("Dry Tip Color (a = share)", Color) = (0.79, 0.77, 0.42, 0.15)
        _GrassWind("Wind (sway m, speed, wave m, flutter m)", Vector) = (0.12, 2.2, 7, 0.025)
        _GrassWindDir("Wind Dir (xz), Blade Height Jitter (z)", Vector) = (0.866, 0.5, 0.2, 0)
        _GrassPush("Push (strength, height, count, color jitter)", Vector) = (1.1, 0.9, 0, 0.12)
        _Smoothness("Smoothness", Range(0.0, 1.0)) = 0.15
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "Lit"
            "IgnoreProjector" = "True"
        }
        LOD 300

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex GrassForwardVertex
            #pragma fragment GrassForwardFragment

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES // тени облаков
            #pragma multi_compile_fragment _ _VISUAL_PIXELTEX // пресет F3 (VisualPreset.hlsl)
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP

            #include "Assets/Game/Art/Shaders/GrassInput.hlsl"
            #define SOFT_OCCLUSION_STRENGTH half(0.25)
            #include "Assets/Game/Art/Shaders/SoftOcclusion.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Game/Art/Shaders/AtmosphereFog.hlsl"
            #include "Assets/Game/Art/Shaders/GroundGlow.hlsl"
            #include "Assets/Game/Art/Shaders/VisualPreset.hlsl"
            // срез перекрытий над игроком (FloorCut.hlsl)
            #pragma multi_compile_fragment _ _FLOOR_CUT
            #include "Assets/Game/Art/Shaders/FloorCut.hlsl"

            struct GrassVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS    : TEXCOORD1;
                half3 color       : TEXCOORD2;
                half3 data        : TEXCOORD3; // x — доля высоты, y — свечение кромки раскрытия, z — доля раскрытия (свет)
                half3 sh          : TEXCOORD4;
            };

            float GrassHash(float x)
            {
                return frac(sin(x * 91.3458) * 47453.5453);
            }

            GrassVaryings GrassForwardVertex(GrassAttributes input)
            {
                GrassVaryings o = (GrassVaryings)0;
                float3 n;
                float t, glow, seed;
                float3 p = GrassVertex(input, n, t, glow, seed);
                float3 positionWS = CurvedWorldBendWS(p);
                o.positionCS = TransformWorldToHClip(positionWS);
                o.positionWS = positionWS;
                // мягкий свет травы: нормаль травинки наполовину смотрит вверх, как у земли под ней
                half3 nn = normalize(lerp(n, float3(0, 1, 0), 0.55));
                o.normalWS = nn;
                o.sh = SampleSH(half3(0, 1, 0));

                float jitter = (GrassHash(seed) * 2.0 - 1.0) * _GrassPush.w;
                GrassInstance gi = _GrassInstances[input.instanceID];
                half3 low, tip;
                half4 dry;
                GrassColors(gi.position, low, tip, dry);
                if (GrassHash(seed + 0.37) < dry.a)
                    tip = dry.rgb;
                half3 col = lerp(low, tip, smoothstep(0.0, 1.0, t));
                col *= 1.0 + jitter;
                col.r *= 1.0 + jitter * 0.5;
                o.color = col;
                float revealed = gi.zone < 0.0 ? 1.0 : max(RevealAmount(RevealInside(RevealZone(gi.zone), gi.position.xz)),
                    RevealAmount(RevealSpotInside(gi.position.xz, gi.position.y)));
                o.data = half3(t, glow, revealed);
                return o;
            }

            half4 GrassForwardFragment(GrassVaryings input, FRONT_FACE_TYPE frontFace : FRONT_FACE_SEMANTIC) : SV_Target
            {
            #ifdef _FLOOR_CUT
                FloorCutClip(CurvedWorldUnbendWS(input.positionWS), input.positionCS.xy);
            #endif
            #if defined(_VISUAL_PIXELTEX)
                // F3: цвет травинки — четыре ступени по высоте
                input.color *= 0.8 + 0.4 * floor(saturate(input.data.x) * 3.99) / 3.0;
            #endif
                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.positionCS = input.positionCS;
                inputData.normalWS = NormalizeNormalPerPixel(input.normalWS);
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
            #if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
            #else
                inputData.shadowCoord = float4(0, 0, 0, 0);
            #endif
                inputData.bakedGI = input.sh;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = input.color;
                surface.metallic = 0;
                surface.smoothness = _Smoothness;
                // у корня темнее: пучок сам себя затеняет
                surface.occlusion = lerp(0.55, 1.0, saturate(input.data.x * 1.6));
                surface.alpha = 1;
                surface.normalTS = half3(0, 0, 1);

                half4 color = UniversalFragmentPBR(inputData, surface);
                color.rgb += input.color * GroundGlow(CurvedWorldUnbendWS(input.positionWS), inputData.normalWS);
            #if defined(_VISUAL_PIXELTEX)
                color.rgb = VisualSteps(color.rgb, input.color);
            #endif
                // свет закрытых зон (Reveal.hlsl): холоднее и ровнее до раскрытия
                color.rgb = RevealLightGrade(color.rgb, input.color, input.data.z);
                color.rgb += _RevealEdgeColor.rgb * (_RevealEdge.y * input.data.y);
                color.rgb = ApplyAtmosphereFog(color.rgb, input.positionWS);
                color.a = 1;
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex GrassDepthVertex
            #pragma fragment GrassDepthFragment

            #include "Assets/Game/Art/Shaders/GrassInput.hlsl"
            #pragma multi_compile_fragment _ _FLOOR_CUT
            #include "Assets/Game/Art/Shaders/FloorCut.hlsl"

            struct GrassDepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 flatWS     : TEXCOORD0; // плоская позиция — для среза перекрытий
            };

            GrassDepthVaryings GrassDepthVertex(GrassAttributes input)
            {
                float3 n;
                float t, glow, seed;
                float3 p = GrassVertex(input, n, t, glow, seed);
                GrassDepthVaryings o;
                o.flatWS = p;
                o.positionCS = TransformWorldToHClip(CurvedWorldBendWS(p));
                return o;
            }

            half GrassDepthFragment(GrassDepthVaryings input) : SV_TARGET
            {
            #ifdef _FLOOR_CUT
                FloorCutClip(input.flatWS, input.positionCS.xy);
            #endif
                return input.positionCS.z;
            }
            ENDHLSL
        }

        // Снимок глубины и нормалей для SSAO: без него на траву ложится затенение углов того, что за ней.
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex GrassDepthVertex
            #pragma fragment GrassDepthFragment
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            #include "Assets/Game/Art/Shaders/GrassInput.hlsl"
            #pragma multi_compile_fragment _ _FLOOR_CUT
            #include "Assets/Game/Art/Shaders/FloorCut.hlsl"

            #include "Assets/Game/Art/Shaders/DepthNormalOutput.hlsl"

            struct GrassDepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 flatWS     : TEXCOORD0; // плоская позиция — для среза перекрытий
                half3 normalWS    : TEXCOORD1;
            };

            GrassDepthVaryings GrassDepthVertex(GrassAttributes input)
            {
                float3 n;
                float t, glow, seed;
                float3 p = GrassVertex(input, n, t, glow, seed);
                GrassDepthVaryings o;
                o.flatWS = p;
                o.normalWS = n;
                o.positionCS = TransformWorldToHClip(CurvedWorldBendWS(p));
                return o;
            }

            void GrassDepthFragment(GrassDepthVaryings input
                , out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
            #ifdef _FLOOR_CUT
                FloorCutClip(input.flatWS, input.positionCS.xy);
            #endif
                outNormalWS = PackDepthNormal(normalize(input.normalWS));
            #ifdef _WRITE_RENDERING_LAYERS
                outRenderingLayers = EncodeMeshRenderingLayer();
            #endif
            }
            ENDHLSL
        }
    }

    FallBack Off
}
