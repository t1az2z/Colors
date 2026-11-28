// Полноэкранный проход атмосферного тумана поверх непрозрачной сцены (AtmosphereFogFeature, после неба и до
// прозрачных). Позиция пикселя восстанавливается из глубины — она уже изогнутая, как на экране. Небо (дальняя
// плоскость) не трогаем. Формула — AtmosphereFog.hlsl, рисуем цвет тумана с альфой = плотность.
Shader "Hidden/ColorsAction/AtmosphereFog"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off
        ZTest Always
        Cull Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            Name "AtmosphereFog"

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Assets/Game/Art/Shaders/AtmosphereFog.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings vert(uint vertexID : SV_VertexID)
            {
                Varyings o;
                o.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 uv = GetNormalizedScreenSpaceUV(i.positionCS);
                float depth = SampleSceneDepth(uv);
                #if UNITY_REVERSED_Z
                    if (depth <= 1e-6)
                        discard;
                #else
                    if (depth >= 1.0 - 1e-6)
                        discard;
                #endif
                float3 positionWS = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
                return AtmosphereFog(positionWS);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
