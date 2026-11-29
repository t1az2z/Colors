// Россыпь по раскрашенному миру (ScatterView): панч скейла при раскрытии зоны, изгиб мира, туман.
// См. ScatterForwardPass.hlsl. Материал делает ScatterView из материала ассета (_BaseMap, _BaseColor, гладкость),
// шаблон — Resources/Surfaces/Scatter.mat (держит шейдер в сборке). Теней не отбрасывает (дёшево для телефона).
Shader "ColorsAction/Scatter"
{
    Properties
    {
        [MainTexture] _BaseMap("Albedo", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        _Cutoff("Alpha Cutoff", Range(0.0, 1.0)) = 0.0
        _Smoothness("Smoothness", Range(0.0, 1.0)) = 0.1
        _Metallic("Metallic", Range(0.0, 1.0)) = 0.0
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
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ScatterVertex
            #pragma fragment ScatterFragment

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #pragma multi_compile_instancing

            #include "Assets/Game/Art/Shaders/ScatterForwardPass.hlsl"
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
            #pragma target 3.0
            #pragma vertex ScatterDepthVertex
            #pragma fragment ScatterDepthFragment
            #pragma multi_compile_instancing

            #include "Assets/Game/Art/Shaders/ScatterInput.hlsl"
            #include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
                float4 pivot      : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 ScatterDepthVertex(DepthAttributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float4 zone = RevealZone(input.pivot.w);
                float inside = RevealInside(zone, input.pivot.xz);
                float s = RevealPunch(inside / max(zone.w, 0.01));
                float3 p = input.pivot.xyz + (input.positionOS.xyz - input.pivot.xyz) * s;
                return TransformObjectToHClip(CurvedWorldBendOS(p));
            }

            half ScatterDepthFragment(float4 positionCS : SV_POSITION) : SV_TARGET
            {
                return positionCS.z;
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
