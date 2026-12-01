using UnityEngine;
using UnityEngine.EventSystems;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Стрелка ‹ или › у значения строки настроек: щелчок листает значение. Место и зона попадания —
    /// <see cref="MainMenuView.LayoutValue"/>.
    /// </summary>
    public sealed class MenuArrow : MonoBehaviour, IPointerEnterHandler, IPointerClickHandler
    {
        private MainMenuView owner;
        private int index;
        private int direction;

        public void Init(MainMenuView view, int itemIndex, int dir)
        {
            owner = view;
            index = itemIndex;
            direction = dir;
        }

        public void OnPointerEnter(PointerEventData eventData) => owner?.OnHover(index);

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
                owner?.OnArrow(index, direction);
        }
    }
}
