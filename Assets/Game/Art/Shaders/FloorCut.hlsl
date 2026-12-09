// Срез перекрытий над игроком (Configs/FloorCut.json, логика — FloorCut, глобальные ставит FloorCutView каждый кадр).
// Всё выше высоты среза растворяется дизерингом там, где срез действует:
//   (а) круг вокруг игрока — _FloorCut.y (сила 0..1, растёт за fadeTime, когда над игроком есть перекрытие); это
//       цилиндр вдоль линии игрок→камера (круг перпендикулярен взгляду, на экране — круг) с полусферой у игрока;
//   (б) связная крыша — карта столбцов _FloorCutMap (R — насколько скрыт столбец, 0..1, у каждого своя анимация).
// Только вид: проходы глубины (DepthOnly/DepthNormals) режут так же, чтобы глубина совпадала с картинкой; тень
// скрытое перекрытие отбрасывает по-прежнему (ShadowCaster не трогаем).
// Подключают Terrain, Foliage, Grass и Lit (только материалы уровня с _REVEAL_LIGHT — игрок и враги не режутся).
// Без FloorCutView глобальные нули — ничего не режется. Код среза — только под глобальным ключом _FLOOR_CUT (его
// включает FloorCutView, когда вариант не «выкл.»): без него в шейдерах нет discard и ранний z-тест не теряется.
#ifndef COLORSACTION_FLOOR_CUT_INCLUDED
#define COLORSACTION_FLOOR_CUT_INCLUDED

float4 _FloorCut;        // x — высота среза (м, плоский мир), y — сила круга 0..1, z — радиус круга (м), w — мягкость края (м;
                         // 0 — чёткий край: круг растёт от игрока радиусом z × y)
float4 _FloorCutCenter;  // xyz — начало оси цилиндра (центр тела игрока, плоский мир), w — 1: срез включён
float4 _FloorCutAxis;    // xyz — единичное направление оси от игрока к камере (плоский мир)
float4 _FloorCutCap;     // rgb — цвет разреза, a — яркость сечения (материал тела блока × a, обратные грани и крышка)
float4 _FloorCutLine;    // rgb — цвет линии разреза, a — её толщина, м (0 — без линии)
float4 _FloorCutStyle;   // сечение: x — размытие (уровень мипа текстуры), y — сила пятен, z — размер пятен (м),
                         // w — затемнение к глубине под срезом, доля за метр
TEXTURE2D(_FloorCutMap); // R — доля скрытия столбца
float4 _FloorCutMapInfo; // xy — столбец левого нижнего пикселя, zw — размер (0 — карты нет)

// Грани блоков лежат ровно на границе столбцов: точку для карты столбцов сдвигают внутрь блока на столько по нормали
// (иначе внешняя грань стены попадает в соседний столбец через раз — рваный треугольный узор).
#define FLOOR_CUT_INSET 0.02

// Порядковый дизеринг 4×4 (0..1) по пикселю экрана.
static const float FloorCutBayer[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

float FloorCutDither(float2 pixel)
{
    uint2 p = (uint2)pixel % 4;
    return (FloorCutBayer[p.y * 4 + p.x] + 0.5) / 16.0;
}

// Расстояние от точки до оси выреза — луча от игрока к камере (за игроком — до самого игрока: полусфера).
float FloorCutAxisDistance(float3 flatWS)
{
    float3 v = flatWS - _FloorCutCenter.xyz;
    float t = max(dot(v, _FloorCutAxis.xyz), 0.0);
    return length(v - _FloorCutAxis.xyz * t);
}

// Насколько скрыта точка плоского мира (0 — видна, 1 — скрыта).
float FloorCutAmount(float3 flatWS)
{
    if (_FloorCutCenter.w < 0.5 || flatWS.y <= _FloorCut.x + 0.02)
        return 0.0;
    float d = FloorCutAxisDistance(flatWS);
    float circle = _FloorCut.w > 1e-3
        ? _FloorCut.y * saturate((_FloorCut.z - d) / _FloorCut.w)
        : (d < _FloorCut.z * _FloorCut.y ? 1.0 : 0.0);
    float map = 0.0;
    float2 c = floor(flatWS.xz) - _FloorCutMapInfo.xy;
    if (_FloorCutMapInfo.z > 0.0 && all(c >= 0.0) && all(c < _FloorCutMapInfo.zw))
        map = LOAD_TEXTURE2D(_FloorCutMap, int2(c)).r;
    return max(circle, map);
}

// Отбросить пиксель скрытой части. pixel — SV_Position.xy.
void FloorCutClip(float3 flatWS, float2 pixel)
{
    float a = FloorCutAmount(flatWS);
    if (a > 0.0)
        clip(FloorCutDither(pixel) - a);
}

// Гладкий шум 0..1 по точке мира (значения в узлах решётки 1 м, трилинейно со сглаживанием).
float FloorCutHash(float3 p)
{
    p = frac(p * 0.3183099 + 0.1);
    p *= 17.0;
    return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float FloorCutNoise(float3 p)
{
    float3 i = floor(p);
    float3 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(lerp(FloorCutHash(i), FloorCutHash(i + float3(1, 0, 0)), f.x),
                     lerp(FloorCutHash(i + float3(0, 1, 0)), FloorCutHash(i + float3(1, 1, 0)), f.x), f.y),
                lerp(lerp(FloorCutHash(i + float3(0, 0, 1)), FloorCutHash(i + float3(1, 0, 1)), f.x),
                     lerp(FloorCutHash(i + float3(0, 1, 1)), FloorCutHash(i + float3(1, 1, 1)), f.x), f.y), f.z);
}

// Радиус круга сейчас: чёткий край растёт от игрока, мягкий — сразу полный (сила — прозрачностью).
float FloorCutRadius()
{
    return _FloorCut.w > 1e-3 ? _FloorCut.z : _FloorCut.z * _FloorCut.y;
}

// Линия разреза в видимой точке (0 или 1): полоса по верху срезанной стены (точка чуть выше среза скрыта) и край
// чёткого круга на верхах выше среза. normalWS — нормаль видимой стороны.
float FloorCutLine(float3 flatWS, float3 normalWS)
{
    if (_FloorCutCenter.w < 0.5 || _FloorCutLine.a <= 0.0)
        return 0.0;
    float w = _FloorCutLine.a;
    float cutY = _FloorCut.x;
    float edge = 0.0;
    if (abs(normalWS.y) < 0.5 && flatWS.y <= cutY + 0.02 && flatWS.y > cutY - w)
        edge = step(0.5, FloorCutAmount(float3(flatWS.x, cutY + 0.05, flatWS.z)));
    // край круга — только на верхах: на стене, идущей вдоль края, полоса вышла бы широкой
    if (_FloorCut.w <= 1e-3 && _FloorCut.y > 0.0 && flatWS.y > cutY + 0.02 && normalWS.y > 0.5)
    {
        float d = FloorCutAxisDistance(flatWS) - FloorCutRadius();
        edge = max(edge, d >= 0.0 && d < w ? 1.0 : 0.0);
    }
    return edge;
}

// Трава у выреза (0..1 — множитель роста пучка): пучок выше среза у края круга (до метра) или рядом со скрытым
// столбцом крыши становится ниже и пропадает, чтобы не нависать над вырезом. Без среза — 1.
float FloorCutGrassScale(float3 root)
{
    if (_FloorCutCenter.w < 0.5 || root.y <= _FloorCut.x + 0.02)
        return 1.0;
    float s = 1.0;
    if (_FloorCut.y > 0.0)
        s = saturate(FloorCutAxisDistance(root) - FloorCutRadius());
    if (_FloorCutMapInfo.z > 0.0)
    {
        float m = 0.0;
        [unroll] for (int i = 0; i < 4; i++)
        {
            float2 off = i == 0 ? float2(0.6, 0.0) : i == 1 ? float2(-0.6, 0.0) : i == 2 ? float2(0.0, 0.6) : float2(0.0, -0.6);
            float2 c = floor(root.xz + off) - _FloorCutMapInfo.xy;
            if (all(c >= 0.0) && all(c < _FloorCutMapInfo.zw))
                m = max(m, LOAD_TEXTURE2D_LOD(_FloorCutMap, int2(c), 0).r);
        }
        s = min(s, 1.0 - m);
    }
    return s;
}

// То же по SV_Position (проходы без мировой позиции в varyings): точка восстанавливается по глубине пикселя
// и выпрямляется из изгиба мира (CurvedWorld.hlsl должен быть подключён).
float3 FloorCutFlatFromCS(float4 positionCS)
{
    float depth = positionCS.z;
#if !UNITY_REVERSED_Z
    depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
#endif
    float3 p = ComputeWorldSpacePosition(GetNormalizedScreenSpaceUV(positionCS), depth, UNITY_MATRIX_I_VP);
    return CurvedWorldUnbendWS(p);
}

void FloorCutClipCS(float4 positionCS)
{
    if (_FloorCutCenter.w < 0.5)
        return;
    FloorCutClip(FloorCutFlatFromCS(positionCS), positionCS.xy);
}

#endif
