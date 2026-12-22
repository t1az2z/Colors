// Карта локаций мира сверху: «столбец → номер палитры локации» (R8, клетка = тексель; 0 — общая палитра).
// Ставит FoliagePalette.ApplyRegions, общая для листвы (ColorsAction/Foliage) и травы (ColorsAction/Grass).
// _LeafRegionParams: xy — клетка (x, z) угла карты, zw — 1 / ширина, 1 / глубина; z = 0 — карты нет.
#ifndef COLORSACTION_REGION_MAP_INCLUDED
#define COLORSACTION_REGION_MAP_INCLUDED

TEXTURE2D(_LeafRegionMap);
SAMPLER(sampler_LeafRegionMap);
float4 _LeafRegionParams;

float RegionSlot(float3 positionWS)
{
    if (_LeafRegionParams.z <= 0.0)
        return 0.0;
    float2 uv = (floor(positionWS.xz) - _LeafRegionParams.xy + 0.5) * _LeafRegionParams.zw;
    return round(SAMPLE_TEXTURE2D_LOD(_LeafRegionMap, sampler_LeafRegionMap, uv, 0).r * 255.0);
}

#endif
