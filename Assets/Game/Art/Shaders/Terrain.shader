// Раскраска воксельного мира поверхностями из Configs/Surfaces.json (см. TerrainForwardPass.hlsl).
// Материал создаёт VoxelLevelView из материала мира (World.mat: _BaseMap/_BaseColor/_Smoothness — грейбокс),
// массив текстур — Resources/Surfaces/SurfaceArray (Tools/Art/make_surface_textures.py), карту этажа — SurfaceMap.
// Без deferred-прохода: игра на Forward/Forward+ (веб-сборка — Mobile, Forward).
Shader "ColorsAction/Terrain"
{
    Properties
    {
        [MainTexture] _BaseMap("Greybox Albedo", 2D) = "white" {}
        [MainColor] _BaseColor("Greybox Color", Color) = (1,1,1,1)
        _Cutoff("Alpha Cutoff", Range(0.0, 1.0)) = 0.5
        _Smoothness("Smoothness", Range(0.0, 1.0)) = 0.15
        _Metallic("Metallic", Range(0.0, 1.0)) = 0.0

        [NoScaleOffset] _SurfaceArray("Surface Array", 2DArray) = "" {}
        [NoScaleOffset] _SurfaceMap("Surface Map (per floor)", 2D) = "black" {}
        _SurfaceMapInfo("Surface Map Origin (xy) Size (zw)", Vector) = (0, 0, 1, 1)
        _SurfaceTiling("Surface Tiling (1/m)", Float) = 0.5
        _BlendWidth("Blend Width", Range(0.01, 1.0)) = 0.18
        _BlendNoise("Blend Edge Noise (m)", Range(0.0, 0.45)) = 0.18
        _EdgeGrain("Blend Edge Grain (m)", Range(0.0, 0.3)) = 0.12
        _EdgeGrainScale("Blend Edge Grain Frequency (1/m)", Range(2.0, 20.0)) = 9.0
        _LipWidth("Top Lip on Sides (m)", Range(0.0, 0.5)) = 0.12

        [Header(Greybox Wear)]
        _GreyFloorTint("Greybox Floor Tint", Color) = (0.8, 0.79, 0.87, 1)
        _GreySeam("Seam: half width m, darkness, bevel m, bevel light", Vector) = (0.012, 0.45, 0.05, 0.14)
        _GreyWear("Wear: scuffs, scuff freq 1/m, scratches, block jitter", Vector) = (0.2, 0.8, 1, 0.07)
        _GreyStreaks("Streaks: strength, length m, freq 1/m, -", Vector) = (0.38, 1.8, 4, 0)
        _GreyChips("Chips: chance, radius m, strength, -", Vector) = (0.45, 0.18, 1, 0)
        _VoxelAO("Baked Voxel AO", Range(0.0, 1.0)) = 0.5
        _VoxelAODirect("Baked AO on Direct Light", Range(0.0, 1.0)) = 0.7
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

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex TerrainVertex
            #pragma fragment TerrainFragment

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #pragma multi_compile_instancing
            // Стохастический тайлинг верха (Surfaces.json look.stochastic): SurfaceArt включает не на телефоне.
            #pragma multi_compile_local_fragment _ _TERRAIN_STOCHASTIC

            #include "Assets/Game/Art/Shaders/TerrainForwardPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex TerrainShadowVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Assets/Game/Art/Shaders/TerrainInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            #include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"
            struct TerrainShadowAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 texcoord   : TEXCOORD0;
                float4 terrain    : TEXCOORD1;
                float4 bevel      : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            Varyings TerrainShadowVertex(TerrainShadowAttributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Attributes input = (Attributes)0;
                UNITY_TRANSFER_INSTANCE_ID(v, input);
                input.normalOS = v.normalOS;
                input.texcoord = v.texcoord;
                input.positionOS = v.positionOS;
                input.positionOS.xyz = CurvedWorldBendOS(TerrainBevelOS(v.positionOS.xyz, v.terrain, v.bevel));
                return ShadowPassVertex(input);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex TerrainDepthVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing

            #include "Assets/Game/Art/Shaders/TerrainInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            #include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"
            struct TerrainDepthAttributes
            {
                float4 position : POSITION;
                float2 texcoord : TEXCOORD0;
                float4 terrain  : TEXCOORD1;
                float4 bevel    : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            Varyings TerrainDepthVertex(TerrainDepthAttributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Attributes input = (Attributes)0;
                UNITY_TRANSFER_INSTANCE_ID(v, input);
                input.texcoord = v.texcoord;
                input.position = v.position;
                input.position.xyz = CurvedWorldBendOS(TerrainBevelOS(v.position.xyz, v.terrain, v.bevel));
                return DepthOnlyVertex(input);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex TerrainDepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #pragma multi_compile_instancing

            #include "Assets/Game/Art/Shaders/TerrainInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthNormalsPass.hlsl"
            #include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"
            struct TerrainDepthNormalsAttributes
            {
                float4 positionOS : POSITION;
                float4 tangentOS  : TANGENT;
                float2 texcoord   : TEXCOORD0;
                float3 normal     : NORMAL;
                float4 terrain    : TEXCOORD1;
                float4 bevel      : TEXCOORD2;
                float2 reliefGrad : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            Varyings TerrainDepthNormalsVertex(TerrainDepthNormalsAttributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Attributes input = (Attributes)0;
                UNITY_TRANSFER_INSTANCE_ID(v, input);
                input.tangentOS = v.tangentOS;
                input.texcoord = v.texcoord;
                input.positionOS = v.positionOS;
                float reveal;
                input.positionOS.xyz = CurvedWorldBendOS(TerrainBevelOS(v.positionOS.xyz, v.terrain, v.bevel, reveal));
                input.normal = TerrainReliefNormalOS(v.normal, v.positionOS.xyz, v.bevel, v.reliefGrad, reveal);
                return DepthNormalsVertex(input);
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
