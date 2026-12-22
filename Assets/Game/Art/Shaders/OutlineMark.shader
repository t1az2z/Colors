// Белый контур цели фиксации (LockOnOutline), проход 1 из 2: метит стенсилом (бит 128) все пиксели силуэта цели,
// в том числе закрытые стенами, ничего не рисуя. Очередь — прозрачные (непрозрачным depth priming рендера подменяет
// ZTest на Equal, и закрытые стеной пиксели не метились бы), раньше проходов контура
// (OutlineHull), чтобы оружие врага и его тело метились до того, как рисуется контур любого из них.
Shader "ColorsAction/OutlineMark"
{
    Properties
    {
    }

    SubShader
    {
        Tags { "Queue" = "Transparent+50" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "OutlineMark"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ColorMask 0
            ZWrite Off
            ZTest Always
            Cull Off
            Stencil
            {
                Ref 128
                WriteMask 128
                Comp Always
                Pass Replace
            }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"

            float4 vert(float4 positionOS : POSITION) : SV_POSITION
            {
                return TransformObjectToHClip(CurvedWorldBendOS(positionOS.xyz));
            }

            half4 frag() : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }
}
