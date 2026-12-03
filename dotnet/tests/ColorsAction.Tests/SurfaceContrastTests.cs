using System.Collections.Generic;
using System.IO;
using ColorsAction.Configs;
using ColorsAction.Level;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Контраст раскрытого мира с грейбоксом (<see cref="SurfaceContrast"/>): средние цвета кадров массива
    /// (SurfaceArrayKeys.json <c>colors</c>) с видом поверхностей из Surfaces.json против цветов грейбокса и порогов
    /// Reveal.json <c>contrast</c>; оттенок слоёв для шейдера (<see cref="SurfaceLayers"/>).
    /// </summary>
    public class SurfaceContrastTests
    {
        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        private static (string[] keys, string[] colors) ArrayKeys()
        {
            var root = Path.GetDirectoryName(Path.GetDirectoryName(TestPaths.ConfigsRoot()))!;
            var keysFile = Path.Combine(root, "Game", "Resources", "Surfaces", "SurfaceArrayKeys.json");
            var json = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(keysFile));
            return (json["keys"]!.ToObject<string[]>(), json["colors"]?.ToObject<string[]>());
        }

        [Test]
        public void RealCatalog_NoRevealedSurfaceCloseToGreybox()
        {
            var (keys, colors) = ArrayKeys();
            Assert.That(colors, Is.Not.Null.And.Length.EqualTo(keys.Length),
                "средние цвета кадров: python Tools/Art/make_surface_textures.py --stats");
            var rule = Configs().Load<RevealConfig>(RevealConfig.Key).Contrast;
            var surfaces = Configs().LoadTable<SurfaceConfig>(ConfigKeys.Surfaces);
            var problems = SurfaceContrast.Check(surfaces, keys, colors, rule);
            var errors = problems.FindAll(p => !p.Exempt);
            Assert.That(errors, Is.Empty, "поверхности, похожие на грейбокс:\n" + string.Join("\n", errors));
            foreach (var id in rule.Exempt)
                Assert.That(surfaces.ContainsKey(id), $"исключение контраста {id} — нет такой поверхности");
            var exempt = problems.FindAll(p => p.Exempt);
            if (exempt.Count > 0)
                TestContext.Out.WriteLine("исключения контраста (близки к грейбоксу):\n" + string.Join("\n", exempt));
        }

        [Test]
        public void RealCatalog_StoneKeepsTextureHue_SlightlyDarker()
        {
            var surfaces = Configs().LoadTable<SurfaceConfig>(ConfigKeys.Surfaces);
            foreach (var id in new[] { "stone", "cobble" })
            {
                var look = surfaces[id].Look;
                Assert.That(look.Tint, Is.Null, $"{id}: без оттенка — цвет исходной текстуры");
                Assert.That(look.VariantTint, Is.Null, $"{id}: вариант без оттенка (без бурого и оливкового)");
                Assert.That(look.Saturation, Is.EqualTo(1f), $"{id}: насыщенность исходная");
                Assert.That(look.Brightness, Is.InRange(0.8f, 0.95f), $"{id}: чуть темнее исходной текстуры");
            }

            var stone = surfaces["stone"].Look;
            var side = SurfaceColor.ParseOrWhite(stone.SideTint);
            Assert.That(side.R == side.G && side.G == side.B, $"бока камня — нейтральные, без оттенка: {stone.SideTint}");
            Assert.That(stone.SideSaturation, Is.EqualTo(1f));
        }

        [Test]
        public void Check_MarksExemptSurfaces()
        {
            var keys = new[] { "Surfaces/stone", "Surfaces/stone_side" };
            var colors = new[] { "#B1A096", "#D0D2D6" };
            var rule = new RevealContrastConfig { Exempt = new List<string> { "stone" } };
            var catalog = new Dictionary<string, SurfaceConfig>
            {
                ["stone"] = new SurfaceConfig { Id = "stone", Top = "Surfaces/stone", Side = "Surfaces/stone_side", Look = new SurfaceLook() }
            };
            var problems = SurfaceContrast.Check(catalog, keys, colors, rule);
            Assert.That(problems, Has.Count.EqualTo(2));
            Assert.That(problems.TrueForAll(p => p.Exempt), "исключение — помечено, не ошибка");
        }

        [Test]
        public void TooClose_NeedsBothValueAndSaturationNear()
        {
            var rule = new RevealContrastConfig { MinValueDelta = 0.2f, MinSaturationDelta = 0.18f };
            var grey = SurfaceColor.ParseOrWhite("#C2BFD2");
            Assert.That(SurfaceContrast.TooClose(SurfaceColor.ParseOrWhite("#B1A096"), grey, rule, out _, out _), Is.True,
                "бледный серо-бежевый камень — почти грейбокс");
            Assert.That(SurfaceContrast.TooClose(SurfaceColor.ParseOrWhite("#5A5A5E"), grey, rule, out _, out _), Is.False,
                "тёмный серый — отличается яркостью");
            Assert.That(SurfaceContrast.TooClose(SurfaceColor.ParseOrWhite("#D8C38E"), grey, rule, out _, out _), Is.False,
                "песок той же яркости — отличается насыщенностью");
        }

        [Test]
        public void Check_FindsUntintedPaleStone_AndTintFixesIt()
        {
            var keys = new[] { "Surfaces/stone", "Surfaces/stone_side" };
            var colors = new[] { "#B1A096", "#D0D2D6" };
            var rule = new RevealContrastConfig();
            var catalog = new Dictionary<string, SurfaceConfig>
            {
                ["stone"] = new SurfaceConfig { Id = "stone", Top = "Surfaces/stone", Side = "Surfaces/stone_side", Look = new SurfaceLook() }
            };
            var problems = SurfaceContrast.Check(catalog, keys, colors, rule);
            Assert.That(problems, Has.Count.EqualTo(2), string.Join("\n", problems));

            catalog["stone"].Look = new SurfaceLook { Tint = "#CDAA80", Saturation = 1.15f, SideTint = "#C49A6E", SideSaturation = 1.5f };
            Assert.That(SurfaceContrast.Check(catalog, keys, colors, rule), Is.Empty);
        }

        [Test]
        public void Layers_TintAndSideTint_ForShader()
        {
            var catalog = new Dictionary<string, SurfaceConfig>
            {
                ["stone"] = new SurfaceConfig
                {
                    Top = "Surfaces/stone_top", Side = "Surfaces/stone_side",
                    Look = new SurfaceLook { Tint = "#FF8000", Saturation = 1.2f, VariantTint = "#00FF00", Variant = "Surfaces/moss", SideTint = "#808080", SideBrightness = 0.5f }
                },
                ["grass"] = new SurfaceConfig { Top = "Surfaces/grass_top", Side = "Surfaces/dirt_side", Look = new SurfaceLook() }
            };
            var layers = new SurfaceLayers(catalog, new[] { "Surfaces/stone_top", "Surfaces/stone_side", "Surfaces/moss", "Surfaces/grass_top", "Surfaces/dirt_side" });
            var top = layers.Look(1);
            Assert.That(top.Tint.R, Is.EqualTo(1f).Within(1e-4));
            Assert.That(top.Tint.G, Is.EqualTo(SurfaceColor.ToLinear(128 / 255f)).Within(1e-4), "оттенок — в линейном пространстве");
            Assert.That(top.Saturation, Is.EqualTo(1.2f));
            Assert.That(top.VariantTint.G, Is.EqualTo(1f).Within(1e-4));
            Assert.That(top.VariantTint.R, Is.EqualTo(0f).Within(1e-4));
            var side = layers.SideLook(2);
            Assert.That(side.Tint.R, Is.EqualTo(SurfaceColor.ToLinear(128 / 255f) * 0.5f).Within(1e-4), "оттенок × яркость боков");
            Assert.That(layers.SideLook(5).Tint.R, Is.EqualTo(1f), "бока без sideTint — без оттенка");
            Assert.That(layers.Look(4).Tint.R, Is.EqualTo(1f), "вид без tint — белый");
            Assert.That(layers.Look(4).VariantTint.B, Is.EqualTo(1f));
        }

        [Test]
        public void RealCatalog_StoneHasMossInSeams_ForShader()
        {
            var surfaces = Configs().LoadTable<SurfaceConfig>(ConfigKeys.Surfaces);
            var moss = surfaces["stone"].Look.Moss;
            Assert.That(moss, Is.Not.Null, "камень: мох в швах");
            Assert.That(moss.Amount, Is.InRange(0.05f, 0.7f), "мха немного");
            var c = SurfaceColor.ParseOrWhite(moss.Color);
            Assert.That(c.G, Is.GreaterThan(c.R).And.GreaterThan(c.B), $"мох зелёный: {moss.Color}");

            var (keys, _) = ArrayKeys();
            var layers = new SurfaceLayers(surfaces, keys);
            var look = layers.Look(System.Array.IndexOf(keys, surfaces["stone"].Top) + 1);
            Assert.That(look.MossAmount, Is.EqualTo(moss.Amount));
            Assert.That(look.MossHeight, Is.EqualTo(moss.Height));
            Assert.That(look.MossColor.G, Is.EqualTo(c.G).Within(1e-4));
            Assert.That(layers.Look(System.Array.IndexOf(keys, surfaces["sand"].Top) + 1).MossAmount, Is.EqualTo(0f), "у песка мха нет");
        }

        [Test]
        public void Validate_RejectsBadMoss()
        {
            var s = new SurfaceConfig { Id = "x", Top = "a", Look = new SurfaceLook { Moss = new SurfaceMoss { Color = "green" } } };
            Assert.That(() => s.OnConfigLoaded(), Throws.InvalidOperationException);
            s.Look.Moss = new SurfaceMoss { Amount = 2f };
            Assert.That(() => s.OnConfigLoaded(), Throws.InvalidOperationException);
        }

        [Test]
        public void Validate_RejectsBadTint()
        {
            var s = new SurfaceConfig { Id = "x", Top = "a", Look = new SurfaceLook { Tint = "orange" } };
            Assert.That(() => s.OnConfigLoaded(), Throws.InvalidOperationException);
        }
    }
}
