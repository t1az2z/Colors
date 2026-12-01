using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Полоса громкости строки настроек под мышью: нажатие ставит значение в точку курсора, перетаскивание его двигает.
    /// Ловит мышь прозрачная зона «Hit» поверх полосы (шире и выше рамки — в неё легко попасть); щелчок по полосе
    /// не уходит строке (иначе значение ещё и сдвинулось бы на шаг). Доля считается по заливке <c>Fill</c>.
    /// Клавиатура и геймпад листают значение строки как раньше (влево/вправо).
    /// </summary>
    public sealed class MenuSlider : MonoBehaviour, IPointerDownHandler, IPointerClickHandler, IInitializePotentialDragHandler,
        IBeginDragHandler, IDragHandler
    {
        /// <summary>На сколько зона попадания больше полосы: по бокам и сверху/снизу, px холста.</summary>
        private static readonly Vector2 HitPadding = new Vector2(10f, 14f);

        private MainMenuView owner;
        private int index;
        private RectTransform track;

        /// <summary>Повесить на полосу <paramref name="bar"/> (или взять уже повешенную) и привязать к строке.</summary>
        public static MenuSlider Attach(GameObject bar, RectTransform fill, MainMenuView view, int itemIndex)
        {
            var hit = bar.transform.Find("Hit") as RectTransform;
            if (hit == null)
            {
                var go = new GameObject("Hit", typeof(RectTransform));
                hit = (RectTransform)go.transform;
                hit.SetParent(bar.transform, false);
                hit.SetAsLastSibling();
                hit.anchorMin = Vector2.zero;
                hit.anchorMax = Vector2.one;
                hit.offsetMin = -HitPadding;
                hit.offsetMax = HitPadding;
                var image = go.AddComponent<Image>();
                image.color = Color.clear; // прозрачная, но ловит лучи
                image.raycastTarget = true;
            }

            var slider = hit.GetComponent<MenuSlider>() ?? hit.gameObject.AddComponent<MenuSlider>();
            slider.owner = view;
            slider.index = itemIndex;
            slider.track = fill != null ? fill : (RectTransform)bar.transform;
            return slider;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
                Set(eventData);
        }

        public void OnInitializePotentialDrag(PointerEventData eventData) => eventData.useDragThreshold = false;

        public void OnBeginDrag(PointerEventData eventData) => Set(eventData);

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
                Set(eventData);
        }

        /// <summary>Щелчок уже обработан нажатием: строке он не передаётся.</summary>
        public void OnPointerClick(PointerEventData eventData)
        {
        }

        private void Set(PointerEventData eventData)
        {
            if (owner == null || track == null)
                return;
            var cam = eventData.pressEventCamera != null ? eventData.pressEventCamera : eventData.enterEventCamera;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(track, eventData.position, cam, out var local))
                return;
            var r = track.rect;
            owner.OnSlide(index, Mathf.Clamp01(Mathf.InverseLerp(r.xMin, r.xMax, local.x)));
        }
    }
}
