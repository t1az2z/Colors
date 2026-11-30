using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Вид босса «Chroma A» (этап 2): меши из Blender (Tools/Blender/make_boss_models.py → Art/Models/Boss), материалы и
    /// текстуры (Tools/Art/make_boss_textures.py → Art/Boss). Ассет — Resources/Boss/BossArt, собирает меню
    /// ColorsAction/Art/Build Boss Art (Editor/BossArtBuilder). Нет ассета — <see cref="BossController"/> рисует серые кубы.
    /// </summary>
    [CreateAssetMenu(menuName = "ColorsAction/Boss Art", fileName = "BossArt")]
    public sealed class BossArt : ScriptableObject
    {
        public const string Resource = "Boss/BossArt";

        [Header("Тело: 0 камень, 1 глаза, 2 ядро, 3 брови")]
        public Mesh Body;
        public Material Stone;
        public Material Eyes;
        public Material Core;
        public Material Brow;

        [Header("Кулак: 0 камень, 1 ядро")]
        public Mesh Fist;

        [Header("Трещины по стадиям здоровья (0 — целый): цвет камня и свечение в трещинах")]
        public Texture2D[] StoneStages = new Texture2D[3];
        public Texture2D[] GlowStages = new Texture2D[3];
        [ColorUsage(false, true)] public Color GlowColor = new Color(0.45f, 1.6f, 0.25f);

        [Header("Глаза: обычные и в стане (квадратная спираль)")]
        public Texture2D EyesNormal;
        public Texture2D EyesStun;

        [Header("Ромб: ядро (0 кристалл, 1 свечение граней, 2 скол), 6 уголков, трещины по стадиям")]
        public Mesh CrystalCore;
        public Mesh[] CrystalTips = new Mesh[6];
        public Mesh[] CrystalCracks = new Mesh[2];
        public Material Crystal;
        public Material CrystalGlow;
        public Material CrystalCap;

        [Header("Кольцо осколков (референс 3), камни груды, шлейфы")]
        public Mesh[] Shards = new Mesh[3];
        public Material Shard;
        public Mesh[] Rocks = new Mesh[3];
        public Material Swoosh;

        [Header("Лучи")]
        public Material Beam;
        public Material BeamTrail;

        private static BossArt cached;
        private static bool loaded;

        /// <summary>Ассет из Resources (null — вида нет, босс из серых кубов).</summary>
        public static BossArt Instance
        {
            get
            {
                if (!loaded)
                {
                    cached = Resources.Load<BossArt>(Resource);
                    loaded = true;
                }

                return cached;
            }
        }

        /// <summary>Есть всё нужное для тела и рук.</summary>
        public bool HasBody => Body != null && Fist != null && Stone != null && Eyes != null && Core != null && Brow != null;

        /// <summary>Есть всё нужное для ромба.</summary>
        public bool HasCrystal => CrystalCore != null && Crystal != null && CrystalGlow != null && CrystalCap != null;
    }
}
