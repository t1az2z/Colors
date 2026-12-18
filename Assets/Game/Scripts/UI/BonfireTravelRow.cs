using UnityEngine;
using UnityEngine.EventSystems;

namespace ColorsAction.Unity
{
    /// <summary>Строка костра во вкладке «Путешествие»: наведение мыши — курсор, щелчок — перенестись.</summary>
    public sealed class BonfireTravelRow : MonoBehaviour, IPointerEnterHandler, IPointerClickHandler
    {
        private BonfireTravelView owner;

        public int Index { get; private set; }

        public void Init(BonfireTravelView view, int index)
        {
            owner = view;
            Index = index;
        }

        public void OnPointerEnter(PointerEventData eventData) => owner?.OnHover(Index);

        public void OnPointerClick(PointerEventData eventData) => owner?.OnClick(Index);
    }
}
