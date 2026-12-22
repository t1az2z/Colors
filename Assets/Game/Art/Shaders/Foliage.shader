// Листва, россыпь и реквизит арт-слоя (ScatterView, PropArtView): раскрытие зоной (панч скейла или серое → цвет),
// ветер в вершинах, альфа-вырезание, двусторонние грани, изгиб мира, туман. См. FoliageInput.hlsl, FoliageForwardPass.hlsl.
// Материалы кита природы делает NatureKitBuilder (Assets/Game/Art/Nature/Materials); россыпь без своего материала —
// копия шаблона Resources/Surfaces/Scatter.mat (держит шейдер в сборке). Тени — проход ShadowCaster; отбрасывать ли,
// решает рендерер (россыпь и кусты — нет, деревья и камни — да).
Shader "ColorsAction/Foliage"
{
    Properties
    {
        [MainTexture] _BaseMap("Albedo", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        _Cutoff("Alpha Cutoff", Range(0.0, 1.0)) = 0.0
        _Smoothness("Smoothness", Range(0.0, 1.0)) = 0.1
        _Metallic("Metallic", Range(0.0, 1.0)) = 0.0
        [Enum(Grow, 0, Grey, 1)] _RevealMode("Reveal Mode", Float) = 0
        _Wind("Wind Sway (m)", Range(0.0, 0.5)) = 0.0
        _WindHeight("Wind Full Height (m)", Range(0.1, 10.0)) = 1.0
        _WindFlutter("Leaf Flutter (m)", Range(0.0, 0.1)) = 0.0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 0
        [Enum(Off, 0, Kit, 1, Castle, 2, KitRegionOnly, 3)] _Recolor("Leaf Palette", Float) = 0
        _RecolorGain("Leaf Palette Gain", Range(0.0, 16.0)) = 1.0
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
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex FoliageVertex
            #pragma fragment FoliageFragment

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES // тени облаков
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #pragma multi_compile_instancing

            // срез перекрытий над игроком (FloorCut.hlsl)
            #pragma multi_compile_fragment _ _FLOOR_CUT
            #pragma multi_compile_fragment _ _VISUAL_NORMALS _VISUAL_PIXELTEX // пресеты F1, F3 (VisualPreset.hlsl)
            #include "Assets/Game/Art/Shaders/FoliageForwardPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex FoliageShadowVertex
            #pragma fragment FoliageShadowFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Assets/Game/Art/Shaders/FoliageInput.hlsl"
            #include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 texcoord   : TEXCOORD0;
                float4 pivot      : TEXCOORD1;
                float2 border     : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
            };

            ShadowVaryings FoliageShadowVertex(ShadowAttributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                ShadowVaryings o;
                float amount, glow;
                float3 p = CurvedWorldBendOS(FoliagePosition(input.positionOS.xyz, input.pivot, input.border, amount, glow));
                float3 positionWS = TransformObjectToWorld(p);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                positionCS = ApplyShadowClamping(positionCS);
                o.positionCS = positionCS;
                o.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
                return o;
            }

            half4 FoliageShadowFragment(ShadowVaryings input) : SV_TARGET
            {
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a - _Cutoff);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex FoliageDepthVertex
            #pragma fragment FoliageDepthFragment
            #pragma multi_compile_instancing

            #include "Assets/Game/Art/Shaders/FoliageInput.hlsl"
            #include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"
            // срез перекрытий над игроком (FloorCut.hlsl)
            #pragma multi_compile_fragment _ _FLOOR_CUT
            #include "Assets/Game/Art/Shaders/FloorCut.hlsl"

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
                float2 texcoord   : TEXCOORD0;
                float4 pivot      : TEXCOORD1;
                float2 border     : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 flatWS     : TEXCOORD1; // плоская позиция — для среза перекрытий
            };

            DepthVaryings FoliageDepthVertex(DepthAttributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                DepthVaryings o;
                float amount, glow;
                float3 p = FoliagePosition(input.positionOS.xyz, input.pivot, input.border, amount, glow);
                o.positionCS = TransformObjectToHClip(CurvedWorldBendOS(p));
                o.flatWS = TransformObjectToWorld(p);
                o.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
                return o;
            }

            half FoliageDepthFragment(DepthVaryings input) : SV_TARGET
            {
            #ifdef _FLOOR_CUT
                FloorCutClip(input.flatWS, input.positionCS.xy);
            #endif
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a - _Cutoff);
                return input.positionCS.z;
            }
            ENDHLSL
        }

        // Снимок глубины и нормалей для SSAO: без него на листву и камни ложится затенение углов того, что за ними.
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex FoliageDepthNormalsVertex
            #pragma fragment FoliageDepthNormalsFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            #include "Assets/Game/Art/Shaders/FoliageInput.hlsl"
            #include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"
            // срез перекрытий над игроком (FloorCut.hlsl)
            #pragma multi_compile_fragment _ _FLOOR_CUT
            #include "Assets/Game/Art/Shaders/FloorCut.hlsl"

            #include "Assets/Game/Art/Shaders/DepthNormalOutput.hlsl"

            struct DepthNormalsAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 texcoord   : TEXCOORD0;
                float4 pivot      : TEXCOORD1;
                float2 border     : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DepthNormalsVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 flatWS     : TEXCOORD1; // плоская позиция — для среза перекрытий
                half3 normalWS    : TEXCOORD2;
            };

            DepthNormalsVaryings FoliageDepthNormalsVertex(DepthNormalsAttributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                DepthNormalsVaryings o;
                float amount, glow;
                float3 p = FoliagePosition(input.positionOS.xyz, input.pivot, input.border, amount, glow);
                o.positionCS = TransformObjectToHClip(CurvedWorldBendOS(p));
                o.flatWS = TransformObjectToWorld(p);
                o.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return o;
            }

            void FoliageDepthNormalsFragment(DepthNormalsVaryings input, FRONT_FACE_TYPE frontFace : FRONT_FACE_SEMANTIC
                , out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
            #ifdef _FLOOR_CUT
                FloorCutClip(input.flatWS, input.positionCS.xy);
            #endif
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a - _Cutoff);
                float3 normalWS = normalize(IS_FRONT_VFACE(frontFace, input.normalWS, -input.normalWS));
                outNormalWS = PackDepthNormal(normalWS);
            #ifdef _WRITE_RENDERING_LAYERS
                outRenderingLayers = EncodeMeshRenderingLayer();
            #endif
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
