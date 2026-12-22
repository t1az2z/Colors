"""Builds ColorsAction/Lit and ColorsAction/Unlit from the project's URP Lit/Unlit shaders.

The copies are identical to URP except that every pass that matters on screen (forward, gbuffer, shadow
caster, depth, depth-normals) runs its vertices through CurvedWorldBendOS first (Assets/Game/Art/Shaders/
CurvedWorld.hlsl), and the forward pass adds the atmospheric fog (AtmosphereFog.hlsl) to the final colour:
no full-screen pass and no depth texture, so it stays cheap in the web build on phones. Material properties and the inspector stay the same as URP's, so a material just switches
shader. Re-run after a URP upgrade:  python Tools/Shaders/make_curved_urp_shaders.py
"""
import glob
import os
import re
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "Game", "Art", "Shaders")

# vertex entry -> field with the object-space position in its Attributes
FIELDS = {
    "LitPassVertex": "positionOS",
    "LitGBufferPassVertex": "positionOS",
    "UnlitPassVertex": "positionOS",
    "ShadowPassVertex": "positionOS",
    "DepthOnlyVertex": "position",
    "DepthNormalsVertex": "positionOS",
}

WRAPPER = """
            // ColorsAction: искривление мира (см. CurvedWorld.hlsl)
            #include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"
            Varyings Curved{entry}(Attributes input)
            {{
                UNITY_SETUP_INSTANCE_ID(input);
                input.{field}.xyz = CurvedWorldBendOS(input.{field}.xyz);
                return {entry}(input);
            }}
"""


# Forward passes (found by their include) whose fragment also gets the atmospheric fog.
FOG_PASSES = ("LitForwardPass.hlsl", "UnlitForwardPass.hlsl")

FOG_WRAPPER = """
            // ColorsAction: атмосферный туман (см. AtmosphereFog.hlsl) поверх итогового цвета
            #include "Assets/Game/Art/Shaders/AtmosphereFog.hlsl"
            void Fogged{entry}(
                Varyings input
                , out half4 outColor : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {{
                {entry}(input, outColor
            #ifdef _WRITE_RENDERING_LAYERS
                    , outRenderingLayers
            #endif
                );
                outColor.rgb = ApplyAtmosphereFogCS(outColor.rgb, input.positionCS);
            }}
"""

# Lit forward only: material keyword _REVEAL_LIGHT (grey props, doors, chests of the level — LevelBuilder) grades the lit
# colour by how revealed the point is (column zone map + bonfire spots, Reveal.hlsl), before the fog. Off — plain URP.
# With _REVEAL_PAINT as well (objects whose look changes on reveal: the drawbridge — DrawBridge) _BaseColor is the grey
# of the closed world and _SpecColor.rgb the painted albedo (unused by the metallic workflow and already in the material
# CBUFFER, so the SRP batcher stays on); _SpecColor.a > 0 — zone number for the whole object, else the column zone map.
# The lit colour is re-tinted grey → paint by the revealed share, the ring front glows like the terrain's.
# Without _REVEAL_PAINT closed objects get greyer (RevealObjectTint) unless _SpecColor.a < 0 (objects with their own
# colour: the blue crate stacks — LevelBuilder.KeepOwnColor).
REVEAL_LIGHT_KEYWORD = ("#pragma shader_feature_local_fragment _REVEAL_LIGHT\n            "
                        "#pragma shader_feature_local_fragment _REVEAL_PAINT\n            ")

REVEAL_WRAPPER = """
            // ColorsAction: свет закрытых зон (Reveal.hlsl) — только у материалов с _REVEAL_LIGHT (реквизит уровня)
            #include "Assets/Game/Art/Shaders/Reveal.hlsl"
            #include "Assets/Game/Art/Shaders/FloorCut.hlsl"
            void Revealed{entry}(
                Varyings input
                , out half4 outColor : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {{
            #ifdef _REVEAL_LIGHT
                // срез перекрытий над игроком (FloorCut.hlsl): только объекты уровня, игрок и враги не режутся
                FloorCutClipCS(input.positionCS);
            #endif
                {entry}(input, outColor
            #ifdef _WRITE_RENDERING_LAYERS
                    , outRenderingLayers
            #endif
                );
            #ifdef _REVEAL_LIGHT
                float depth = input.positionCS.z;
                #if !UNITY_REVERSED_Z
                    depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
                #endif
                float3 p = CurvedWorldUnbendWS(ComputeWorldSpacePosition(GetNormalizedScreenSpaceUV(input.positionCS), depth, UNITY_MATRIX_I_VP));
                half3 albedo = SampleAlbedoAlpha(input.uv, TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap)).rgb * _BaseColor.rgb;
            #ifdef _REVEAL_PAINT
                // раскраска объекта по раскрытию: серый _BaseColor → _SpecColor.rgb, кромка кольца светится
                float glow;
                float revealed = RevealAtPointGlow(p, _SpecColor.a, glow);
                half3 painted = lerp(albedo, _SpecColor.rgb, revealed);
                outColor.rgb *= painted / max(albedo, 0.02);
                // мост — свой исходный цвет, без серости объектов закрытых зон
                outColor.rgb = RevealLightGrade(outColor.rgb, painted, revealed);
                outColor.rgb += _RevealEdgeColor.rgb * (_RevealEdge.y * glow);
            #else
                float revealed = RevealAtPoint(p);
                outColor.rgb = RevealLightGrade(outColor.rgb, albedo, revealed);
                // _SpecColor.a < 0 — объект со своим цветом (синие ящики, LevelBuilder.KeepOwnColor): без серости
                if (_SpecColor.a >= 0.0)
                    outColor.rgb = RevealObjectTint(outColor.rgb, revealed);
            #endif
            #endif
            }}
"""


# Depth passes of Lit: level objects (_REVEAL_LIGHT) are cut like in the forward pass (FloorCut.hlsl), so the depth
# texture matches the picture. The vertex keeps the flat (unbent) world position in an extra interpolator (TEXCOORD7,
# free in URP's DepthOnly/DepthNormals varyings). Without the keyword — URP as is.
CUT_DEPTH_KEYWORD = "#pragma shader_feature_local_fragment _REVEAL_LIGHT\n            "

CUT_VERTEX_WRAPPER = """
            // ColorsAction: искривление мира (см. CurvedWorld.hlsl) + плоская позиция для среза перекрытий (FloorCut.hlsl)
            #include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"
            #include "Assets/Game/Art/Shaders/FloorCut.hlsl"
            struct CutVaryings
            {{
                Varyings base;
                float3 cutWS : TEXCOORD7;
            }};
            CutVaryings Curved{entry}(Attributes input)
            {{
                UNITY_SETUP_INSTANCE_ID(input);
                CutVaryings o;
                o.cutWS = TransformObjectToWorld(input.{field}.xyz);
                input.{field}.xyz = CurvedWorldBendOS(input.{field}.xyz);
                o.base = {entry}(input);
                return o;
            }}
"""

CUT_DEPTH_WRAPPER = """
            // ColorsAction: срез перекрытий над игроком (FloorCut.hlsl) — только у материалов уровня с _REVEAL_LIGHT
            half Cut{entry}(CutVaryings input) : SV_TARGET
            {{
            #ifdef _REVEAL_LIGHT
                FloorCutClip(input.cutWS, input.base.positionCS.xy);
            #endif
                return {entry}(input.base);
            }}
"""

CUT_DEPTH_NORMALS_WRAPPER = """
            // ColorsAction: срез перекрытий над игроком (FloorCut.hlsl) — только у материалов уровня с _REVEAL_LIGHT
            void Cut{entry}(
                CutVaryings input
                , out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {{
            #ifdef _REVEAL_LIGHT
                FloorCutClip(input.cutWS, input.base.positionCS.xy);
            #endif
                {entry}(input.base, outNormalWS
            #ifdef _WRITE_RENDERING_LAYERS
                    , outRenderingLayers
            #endif
                );
            }}
"""


# Lit forward only: visual presets F1/F3 (normal maps, pixel textures) — VisualLit.hlsl swaps URP's lighting call.
VISUAL_KEYWORD = "#pragma multi_compile_fragment _ _VISUAL_NORMALS _VISUAL_PIXELTEX\n            "
VISUAL_INCLUDE = '#include "Assets/Game/Art/Shaders/VisualLit.hlsl"\n            '


def convert(src_path, name, dst_path):
    text = open(src_path, encoding="utf-8").read()
    text = re.sub(r'Shader\s+"[^"]+"', f'Shader "{name}"', text, count=1)
    # Split by HLSL blocks and patch the ones whose vertex entry we know.
    parts = re.split(r"(HLSLPROGRAM.*?ENDHLSL)", text, flags=re.S)
    patched = 0
    for i, part in enumerate(parts):
        if not part.startswith("HLSLPROGRAM"):
            continue
        m = re.search(r"#pragma vertex (\w+)", part)
        if not m or m.group(1) not in FIELDS:
            continue
        entry = m.group(1)
        part = part.replace(m.group(0), f"#pragma vertex Curved{entry}", 1)
        fm = re.search(r"#pragma fragment (\w+)", part)
        cut_depth = bool(fm) and name == "ColorsAction/Lit" and entry in ("DepthOnlyVertex", "DepthNormalsVertex")
        extra = (CUT_VERTEX_WRAPPER if cut_depth else WRAPPER).format(entry=entry, field=FIELDS[entry]).lstrip("\n")
        if fm and any(p in part for p in FOG_PASSES):
            frag = fm.group(1)
            if "/LitForwardPass.hlsl" in part:
                # Lit: свет закрытых зон, поверх него туман (FoggedRevealed…)
                part = part.replace(fm.group(0), REVEAL_LIGHT_KEYWORD + VISUAL_KEYWORD + f"#pragma fragment FoggedRevealed{frag}", 1)
                forward = re.search(r'#include "[^"]*/LitForwardPass\.hlsl"', part).group(0)
                part = part.replace(forward, VISUAL_INCLUDE + forward, 1)
                extra += REVEAL_WRAPPER.format(entry=frag).lstrip("\n")
                frag = "Revealed" + frag
            else:
                part = part.replace(fm.group(0), f"#pragma fragment Fogged{frag}", 1)
            extra += FOG_WRAPPER.format(entry=frag).lstrip("\n")
        elif cut_depth:
            frag = fm.group(1)
            part = part.replace(fm.group(0), CUT_DEPTH_KEYWORD + f"#pragma fragment Cut{frag}", 1)
            wrapper = CUT_DEPTH_WRAPPER if entry == "DepthOnlyVertex" else CUT_DEPTH_NORMALS_WRAPPER
            extra += wrapper.format(entry=frag).lstrip("\n")
        part = part[: -len("ENDHLSL")].rstrip(" ") + extra + "            ENDHLSL"
        parts[i] = part
        patched += 1
    header = (
        f"// GENERATED by Tools/Shaders/make_curved_urp_shaders.py from {os.path.basename(src_path)} (URP). Do not edit by hand.\n"
        f"// URP shader + искривление мира (CurvedWorld.hlsl) в проходах forward/gbuffer/shadow/depth,\n"
        f"// атмосферный туман (AtmosphereFog.hlsl) в forward-проходе.\n"
    )
    open(dst_path, "w", encoding="utf-8", newline="\n").write(header + "".join(parts))
    print(f"{dst_path}: {patched} passes patched")


def main():
    urp = sorted(glob.glob(os.path.join(ROOT, "Library", "PackageCache", "com.unity.render-pipelines.universal@*", "Shaders")))
    if not urp:
        sys.exit("URP package not found in Library/PackageCache")
    shaders = urp[-1]
    convert(os.path.join(shaders, "Lit.shader"), "ColorsAction/Lit", os.path.join(OUT, "CurvedLit.shader"))
    convert(os.path.join(shaders, "Unlit.shader"), "ColorsAction/Unlit", os.path.join(OUT, "CurvedUnlit.shader"))


if __name__ == "__main__":
    main()
