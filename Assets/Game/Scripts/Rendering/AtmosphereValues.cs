using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>Числа пресета атмосферы, которые можно смешивать по часу (<see cref="DayNightProfile"/>).</summary>
    public struct AtmosphereValues
    {
        public Color Background;
        public Color SunColor;
        public float SunIntensity;
        public float SunPitch;
        public float SunYaw;
        public float ShadowStrength;
        public Color AmbientSky;
        public Color AmbientEquator;
        public Color AmbientGround;
        public float AmbientIntensity;
        public float ReflectionIntensity;
        public Color DistanceColor;
        public float DistanceSkyBlend;
        public float DistanceStart;
        public float DistanceEnd;
        public float DistanceMax;
        public float DistanceCurve;
        public Color HeightColor;
        public float HeightSkyBlend;
        public float HeightBase;
        public float HeightThickness;
        public float HeightMax;
        public float HorizonBend;
        public float SkyBrightness;
        public float SkyLift;

        public static AtmosphereValues From(AtmospherePreset p) => new AtmosphereValues
        {
            Background = p.background,
            SunColor = p.sunColor,
            SunIntensity = p.sunIntensity,
            SunPitch = p.sunPitch,
            SunYaw = p.sunYaw,
            ShadowStrength = p.shadowStrength,
            AmbientSky = p.ambientSky,
            AmbientEquator = p.ambientEquator,
            AmbientGround = p.ambientGround,
            AmbientIntensity = p.ambientIntensity,
            ReflectionIntensity = p.reflectionIntensity,
            DistanceColor = p.distanceColor,
            DistanceSkyBlend = p.distanceSkyBlend,
            DistanceStart = p.distanceStart,
            DistanceEnd = p.distanceEnd,
            DistanceMax = p.distanceFog ? p.distanceMax : 0f,
            DistanceCurve = p.distanceCurve,
            HeightColor = p.heightColor,
            HeightSkyBlend = p.heightSkyBlend,
            HeightBase = p.heightBase,
            HeightThickness = p.heightThickness,
            HeightMax = p.heightFog ? p.heightMax : 0f,
            HorizonBend = p.horizonBend,
            SkyBrightness = p.skyBrightness,
            SkyLift = p.skyLift,
        };

        public static AtmosphereValues Lerp(in AtmosphereValues a, in AtmosphereValues b, float t) => new AtmosphereValues
        {
            Background = Color.Lerp(a.Background, b.Background, t),
            SunColor = Color.Lerp(a.SunColor, b.SunColor, t),
            SunIntensity = Mathf.Lerp(a.SunIntensity, b.SunIntensity, t),
            SunPitch = Mathf.Lerp(a.SunPitch, b.SunPitch, t),
            SunYaw = Mathf.LerpAngle(a.SunYaw, b.SunYaw, t),
            ShadowStrength = Mathf.Lerp(a.ShadowStrength, b.ShadowStrength, t),
            AmbientSky = Color.Lerp(a.AmbientSky, b.AmbientSky, t),
            AmbientEquator = Color.Lerp(a.AmbientEquator, b.AmbientEquator, t),
            AmbientGround = Color.Lerp(a.AmbientGround, b.AmbientGround, t),
            AmbientIntensity = Mathf.Lerp(a.AmbientIntensity, b.AmbientIntensity, t),
            ReflectionIntensity = Mathf.Lerp(a.ReflectionIntensity, b.ReflectionIntensity, t),
            DistanceColor = Color.Lerp(a.DistanceColor, b.DistanceColor, t),
            DistanceSkyBlend = Mathf.Lerp(a.DistanceSkyBlend, b.DistanceSkyBlend, t),
            DistanceStart = Mathf.Lerp(a.DistanceStart, b.DistanceStart, t),
            DistanceEnd = Mathf.Lerp(a.DistanceEnd, b.DistanceEnd, t),
            DistanceMax = Mathf.Lerp(a.DistanceMax, b.DistanceMax, t),
            DistanceCurve = Mathf.Lerp(a.DistanceCurve, b.DistanceCurve, t),
            HeightColor = Color.Lerp(a.HeightColor, b.HeightColor, t),
            HeightSkyBlend = Mathf.Lerp(a.HeightSkyBlend, b.HeightSkyBlend, t),
            HeightBase = Mathf.Lerp(a.HeightBase, b.HeightBase, t),
            HeightThickness = Mathf.Lerp(a.HeightThickness, b.HeightThickness, t),
            HeightMax = Mathf.Lerp(a.HeightMax, b.HeightMax, t),
            HorizonBend = Mathf.Lerp(a.HorizonBend, b.HorizonBend, t),
            SkyBrightness = Mathf.Lerp(a.SkyBrightness, b.SkyBrightness, t),
            SkyLift = Mathf.Lerp(a.SkyLift, b.SkyLift, t),
        };
    }
}
