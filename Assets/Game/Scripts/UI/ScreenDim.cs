using UnityEngine;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Тёмная подложка под окнами поверх игры (инвентарь, колесо оружия, пауза, костёр, настройки главного меню): один цвет на все окна, при каждом
    /// появлении плавно проявляется по реальному времени (игра под окном может стоять на паузе).
    /// </summary>
    [RequireComponent(typeof(Image))]
    public sealed class ScreenDim : MonoBehaviour
    {
        /// <summary>Цвет и плотность затемнения.</summary>
        public static readonly Color Color = new Color(0.02f, 0.01f, 0.04f, 0.72f);

        /// <summary>За сколько секунд подложка проявляется.</summary>
        public const float FadeSeconds = 0.15f;

        private Image image;
        private float t;

        /// <summary>Сделать картинку подложкой: общий цвет и проявление при каждом включении.</summary>
        public static void Apply(Image dim)
        {
            if (dim == null)
                return;
            dim.color = Color;
            if (dim.GetComponent<ScreenDim>() == null)
                dim.gameObject.AddComponent<ScreenDim>();
        }

        /// <summary>То же для дочернего объекта <paramref name="name"/> (подложка из префаба).</summary>
        public static void Apply(Transform root, string name = "Dim")
        {
            var child = root != null ? root.Find(name) : null;
            Apply(child != null ? child.GetComponent<Image>() : null);
        }

        private void OnEnable()
        {
            image = GetComponent<Image>();
            t = 0f;
            Show();
        }

        private void Update()
        {
            if (t >= 1f)
                return;
            t = Mathf.MoveTowards(t, 1f, Time.unscaledDeltaTime / FadeSeconds);
            Show();
        }

        private void Show()
        {
            var c = Color;
            c.a *= t;
            image.color = c;
        }
    }
}
