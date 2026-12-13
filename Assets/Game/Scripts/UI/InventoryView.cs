using System.Collections.Generic;
using ColorsAction.Inventory;
using ColorsAction.UI;
using GameCore.DI;
using GameCore.Unity;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Вью экрана инвентаря (GDD v0.3, раздел 9): слева — 3D-превью персонажа с оружием в руках (правый стик или
    /// перетаскивание мышью крутят его) и крестовина предметов 1–4, как в HUD (↑ → ↓ ←); справа — сетка предметов.
    /// Оружие здесь не меняется — только колесом. Мышь: перетаскивание, ПКМ/двойной щелчок — в слот 1–4 и обратно.
    /// Геймпад: D-pad/левый стик — выбор, A — взять/положить, B — закрыть. Вся логика — в <see cref="InventoryScreenViewModel"/>.
    /// Вёрстка — префаб Resources/UI/InventoryScreen (свой Canvas + CanvasScaler 1920×1080), слоты — из префаба InventorySlot.
    /// Превью и подпись оружия, если их нет в префабе (старый префаб с портретом), создаются здесь же.
    /// </summary>
    public sealed class InventoryView : MonoBehaviour
    {
        [SerializeField] private ItemIcons icons;
        [Tooltip("Префаб одного слота (Resources/UI/InventorySlot).")]
        [SerializeField] private SlotView slotPrefab;
        [Tooltip("Куда ставить слоты; координаты ниже — от его левого верхнего угла.")]
        [SerializeField] private RectTransform slotsRoot;
        [Tooltip("Иконка, которая тянется за мышью при перетаскивании (последний дочерний объект корня).")]
        [SerializeField] private Image dragGhost;
        [SerializeField] private TMP_Text description;
        [SerializeField] private TMP_Text help;
        [Tooltip("Картинка 3D-превью персонажа (пусто — создаётся в previewPosition).")]
        [SerializeField] private RawImage previewImage;
        [Tooltip("Подпись под превью: оружие в руках и уровень прокачки (пусто — создаётся).")]
        [SerializeField] private TMP_Text weaponCaption;

        [Header("Раскладка")]
        [SerializeField] private float slotSize = 100f;
        [SerializeField] private float gap = 12f;
        [SerializeField] private Vector2 previewPosition = new Vector2(40, -70);
        [SerializeField] private Vector2 previewSize = new Vector2(260, 300);
        [Tooltip("Центр крестовины предметов 1–4.")]
        [SerializeField] private Vector2 crossCenter = new Vector2(470, -220);
        [SerializeField] private float crossSlotSize = 88f;
        [SerializeField] private float crossGap = 28f;
        [SerializeField] private Vector2 gridOrigin = new Vector2(660, -70);

        private InventoryScreenViewModel vm;
        private GameInput input;
        private InputGlyphs glyphs;
        private PromptLine helpLine;
        private PromptLine descriptionLine;
        private Image crossDpad;
        private bool? crossForGamepad;
        private string crossFamily;
        private Palette palette;
        private CharacterPreview preview;
        private readonly Dictionary<SlotRef, SlotView> slots = new Dictionary<SlotRef, SlotView>();
        private bool dragging;
        private Vector2 navHeld;
        private float navRepeat;

        // Вкладки «Инвентарь | Карта» (карта — отладочная карта мира, есть только в мире в редакторе/dev-сборке).
        private Canvas tabsCanvas;
        private TextMeshProUGUI[] tabLabels;
        private bool mapTab;

        /// <summary>Открыта вкладка карты (для автотестов).</summary>
        public bool MapTab => mapTab;

        /// <summary>Создать экран из префаба и привязать к модели.</summary>
        public static GameObject Create(InventoryView prefab, Transform parent, InventoryScreenViewModel vm, IResolver resolver)
        {
            var view = Instantiate(prefab, parent, false);
            view.name = "InventoryScreen";
            view.Bind(vm, resolver);
            return view.gameObject;
        }

        /// <summary>Превью персонажа (для автотестов).</summary>
        public CharacterPreview Preview => preview;

        private void Bind(InventoryScreenViewModel model, IResolver resolver)
        {
            vm = model;
            input = resolver.Resolve<GameInput>();
            glyphs = resolver.Resolve<InputGlyphs>();
            palette = resolver.Resolve<Palette>();
            ScreenDim.Apply(transform);
            if (dragGhost != null)
            {
                dragGhost.raycastTarget = false;
                dragGhost.gameObject.SetActive(false);
            }

            BuildCharacterPanel();

            foreach (var slot in vm.Slots)
            {
                Vector2 pos;
                float size;
                string caption = null;
                if (slot.Kind == SlotKind.Quick)
                {
                    var (col, row) = vm.PositionOf(slot);
                    // Клетки крестовины вокруг её центра — клетки (1, 4) раскладки модели.
                    var step = crossSlotSize + crossGap;
                    var center = crossCenter + new Vector2((col - 1) * step, -(row - 4) * step);
                    pos = center + new Vector2(-crossSlotSize * 0.5f, crossSlotSize * 0.5f);
                    size = crossSlotSize;
                    caption = (slot.Index + 1).ToString();
                }
                else
                {
                    var (col, row) = vm.PositionOf(slot);
                    col -= InventoryScreenViewModel.GridColumnOffset;
                    pos = gridOrigin + new Vector2(col * (slotSize + gap), -row * (slotSize + gap));
                    size = slotSize;
                }

                var view = Instantiate(slotPrefab, slotsRoot, false);
                view.Init(slot, pos, size, caption, this);
                slots.Add(slot, view);
            }

            vm.Revision.Subscribe(_ => RefreshAll()).DisposeWith(gameObject);
            vm.Highlights.Subscribe(_ => RefreshAll()).DisposeWith(gameObject);
            vm.Cursor.Subscribe(_ => RefreshAll()).DisposeWith(gameObject);
            vm.Held.Subscribe(_ => RefreshAll()).DisposeWith(gameObject);
            // Описание — строкой подсказки: в нём значки ресурсов ({icon:metal}) вместо названий.
            descriptionLine = description != null && glyphs != null ? PromptLine.Replace(description, glyphs) : null;
            vm.Description.Subscribe(t =>
            {
                if (descriptionLine != null)
                    descriptionLine.SetText(t);
                else if (description != null)
                    description.text = t;
            }).DisposeWith(gameObject);
            BuildCrossDpad();
            BuildTabs();
            vm.WeaponCaption.Subscribe(t => weaponCaption.text = t).DisposeWith(gameObject);

            // Звуки: открытие, курсор, взятие предмета, перенос (в слот 1–4 — «надеть»).
            GameAudio.Play("ui.inventory_open");
            vm.Cursor.Subscribe(_ => GameAudio.Play("ui.inventory_cursor"), false).DisposeWith(gameObject);
            vm.Held.Subscribe(h =>
            {
                if (h.HasValue)
                    GameAudio.Play("ui.inventory_move");
            }, false).DisposeWith(gameObject);
            QuickSlotsChanged();
            vm.Revision.Subscribe(_ =>
                GameAudio.Play(QuickSlotsChanged() ? "ui.inventory_equip" : "ui.inventory_move"), false).DisposeWith(gameObject);
        }

        private readonly List<object> quickSnapshot = new List<object>();

        /// <summary>Содержимое слотов 1–4 изменилось с прошлого раза (перенос в слот или из слота — «надеть»).</summary>
        private bool QuickSlotsChanged()
        {
            var changed = false;
            var i = 0;
            foreach (var slot in vm.Slots)
            {
                if (slot.Kind != SlotKind.Quick)
                    continue;
                var item = vm.ItemAt(slot);
                if (i >= quickSnapshot.Count)
                    quickSnapshot.Add(item);
                else if (!ReferenceEquals(quickSnapshot[i], item))
                {
                    quickSnapshot[i] = item;
                    changed = true;
                }

                i++;
            }

            return changed;
        }

        private void OnDestroy()
        {
            if (vm != null)
                GameAudio.Play("ui.inventory_close");
            if (mapTab)
                WorldDebugView.Current?.SetMapOpen(false);
            if (tabsCanvas != null)
                Destroy(tabsCanvas.gameObject);
        }

        /// <summary>
        /// Полоса вкладок над экраном: «Инвентарь» и «Карта», смена — LB/RB (Q/E). Свой канвас поверх карты мира
        /// (<see cref="WorldDebugView"/>), чтобы полоса была видна на обеих вкладках. Без карты мира вкладок нет.
        /// </summary>
        private void BuildTabs()
        {
            if (WorldDebugView.Current == null)
                return;
            var go = new GameObject("InventoryTabs", typeof(RectTransform));
            tabsCanvas = go.AddComponent<Canvas>();
            tabsCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            tabsCanvas.sortingOrder = WorldDebugView.MapSortingOrder + 1;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            var bar = UiFactory.Rect(go.transform, "Bar", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -6f), new Vector2(700f, 56f));
            var names = new[] { "Инвентарь", "Карта" };
            tabLabels = new TextMeshProUGUI[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                var label = UiFactory.Text(bar, "Tab_" + names[i], names[i], 32, TextAnchor.MiddleCenter, UiFactory.TextColor);
                UiFactory.Bold(label);
                UiFactory.Outline(label);
                var r = label.rectTransform;
                r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
                r.anchoredPosition = new Vector2((i - 0.5f) * 220f, 0f);
                r.sizeDelta = new Vector2(210f, 50f);
                var index = i;
                label.raycastTarget = true;
                var button = label.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                button.onClick.AddListener(() => SetMapTab(index == 1));
                tabLabels[i] = label;
            }

            if (glyphs != null)
                foreach (var (key, x) in new[] { ("{action:tabLeft}", -270f), ("{action:tabRight}", 270f) })
                {
                    // Имена разные: PromptLine.Replace ищет готовую строку по имени.
                    var t = UiFactory.Text(bar, "TabKey" + key, string.Empty, 28, TextAnchor.MiddleCenter, UiFactory.MutedText);
                    var r = t.rectTransform;
                    r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
                    r.anchoredPosition = new Vector2(x, 0f);
                    r.sizeDelta = new Vector2(90f, 44f);
                    PromptLine.Replace(t, glyphs).SetText(key);
                }

            // Карта уже открыта по M — экран открывается сразу на её вкладке.
            if (WorldDebugView.MapOpen)
            {
                mapTab = true;
                WorldDebugView.Current.SetMapOpen(true, true);
            }

            RefreshTabs();
        }

        public void SetMapTab(bool map)
        {
            if (tabsCanvas == null || mapTab == map)
                return;
            mapTab = map;
            WorldDebugView.Current?.SetMapOpen(map, true);
            GameAudio.Play("ui.inventory_cursor");
            RefreshTabs();
        }

        private void RefreshTabs()
        {
            if (tabLabels == null)
                return;
            for (int i = 0; i < tabLabels.Length; i++)
                tabLabels[i].color = (i == 1) == mapTab ? UiFactory.Highlight : UiFactory.MutedText;
        }

        /// <summary>Превью и подпись оружия; от старого префаба прячутся портрет, слоты рук и строка статов.</summary>
        private void BuildCharacterPanel()
        {
            var content = slotsRoot != null ? slotsRoot.parent : transform;
            foreach (var legacy in new[] { "Portrait", "QuickTitle" })
            {
                var t = content.Find(legacy);
                if (t != null)
                    t.gameObject.SetActive(false);
            }

            if (previewImage == null)
            {
                var rect = UiFactory.Rect(content, "CharacterPreview", new Vector2(0, 1), new Vector2(0, 1), previewPosition, previewSize);
                previewImage = rect.gameObject.AddComponent<RawImage>();
                rect.SetSiblingIndex(slotsRoot != null ? slotsRoot.GetSiblingIndex() : 0);
            }

            if (weaponCaption == null)
            {
                // Строка статов старого префаба («Уровень 1 · Очки навыков 0») становится подписью оружия.
                var stats = content.Find("Stats");
                weaponCaption = stats != null ? stats.GetComponent<TMP_Text>() : null;
                if (weaponCaption == null)
                    weaponCaption = UiFactory.Text(content, "WeaponCaption", string.Empty, 22, TextAnchor.UpperLeft, UiFactory.TextColor);
                var r = weaponCaption.rectTransform;
                r.anchorMin = r.anchorMax = new Vector2(0, 1);
                r.pivot = new Vector2(0, 1);
                r.sizeDelta = new Vector2(560, 32);
                r.anchoredPosition = previewPosition + new Vector2(0, -previewSize.y - 12);
            }

            preview = CharacterPreview.Attach(previewImage);
        }

        /// <summary>Крестовина геймпада в центре блока 1–4 (между слотами), видна только при игре с геймпада.</summary>
        private void BuildCrossDpad()
        {
            var sprite = glyphs != null ? glyphs.Dpad : null;
            if (sprite == null || slotsRoot == null)
                return;
            var size = crossSlotSize * 0.78f;
            crossDpad = UiFactory.Image(slotsRoot, "CrossDpad", Color.white, new Vector2(0, 1), new Vector2(0.5f, 0.5f), crossCenter, new Vector2(size, size));
            crossDpad.sprite = sprite;
            crossDpad.preserveAspect = true;
            crossDpad.raycastTarget = false;
            crossDpad.gameObject.SetActive(false);
        }

        /// <summary>Геймпад — крестовина в центре и без цифр 1–4 на слотах; клавиатура — цифры.</summary>
        private void UpdateCrossMode()
        {
            var pad = input.UsingGamepad;
            // Смена Xbox ↔ PlayStation без клавиатуры между ними — тоже перерисовать крестовину.
            var family = pad ? input.GamepadFamily : null;
            if (crossForGamepad == pad && crossFamily == family)
                return;
            crossForGamepad = pad;
            crossFamily = family;
            if (crossDpad != null)
            {
                // Крестовина под семейство геймпада (Xbox / PlayStation).
                if (pad && glyphs != null && glyphs.Dpad != null)
                    crossDpad.sprite = glyphs.Dpad;
                crossDpad.gameObject.SetActive(pad);
            }
            foreach (var pair in slots)
                if (pair.Key.Kind == SlotKind.Quick)
                    pair.Value.SetCaptionVisible(!pad);
        }

        private void RefreshAll()
        {
            foreach (var pair in slots)
            {
                var item = vm.ItemAt(pair.Key);
                pair.Value.SetItem(item, item != null ? palette.Get(item.Config.Color) : Color.clear, false, icons);
                pair.Value.SetState(vm.IsHighlighted(pair.Key), vm.Cursor.Value == pair.Key && input.UsingGamepad,
                    vm.Held.Value.HasValue && vm.Held.Value.Value == pair.Key);
            }
        }

        private void Update()
        {
            if (vm == null || vm.IsDisposed)
                return;

            if (helpLine == null && help != null && glyphs != null)
                helpLine = PromptLine.Replace(help, glyphs);
            helpLine?.SetText(glyphs.Strings.Get(input.UsingGamepad ? "inventory.help.gamepad" : "inventory.help.keyboard"));
            UpdateCrossMode();

            if (tabsCanvas != null && (input.Pressed(GameAction.TabLeft) || input.Pressed(GameAction.TabRight)))
                SetMapTab(!mapTab);
            if (mapTab)
            {
                // На карте инвентарь не управляется; B / Esc закрывают экран целиком.
                if (input.Pressed(GameAction.Cancel))
                    vm.Cancel();
                return;
            }

            if (preview != null)
                preview.Rotate(input.PreviewStick.x, Time.unscaledDeltaTime);

            var nav = input.NavigateVector;
            var dir = new Vector2(Mathf.Abs(nav.x) > 0.5f ? Mathf.Sign(nav.x) : 0f, Mathf.Abs(nav.y) > 0.5f ? Mathf.Sign(nav.y) : 0f);
            if (dir != Vector2.zero)
            {
                if (dir != navHeld)
                {
                    navHeld = dir;
                    navRepeat = 0.35f;
                    vm.Navigate((int)dir.x, -(int)dir.y);
                    RefreshAll();
                }
                else if ((navRepeat -= Time.unscaledDeltaTime) <= 0f)
                {
                    navRepeat = 0.12f;
                    vm.Navigate((int)dir.x, -(int)dir.y);
                    RefreshAll();
                }
            }
            else
            {
                navHeld = Vector2.zero;
            }

            if (input.Pressed(GameAction.Submit))
                vm.Confirm();
            else if (input.Pressed(GameAction.Cancel))
                vm.Cancel();
        }

        // ------------------------------------------------------------------ события слотов

        internal void OnHover(SlotRef slot)
        {
            if (!vm.Held.Value.HasValue)
                vm.Hover(slot);
        }

        internal void OnBeginDrag(SlotRef slot, PointerEventData e)
        {
            var item = vm.ItemAt(slot);
            if (item == null || !vm.BeginDrag(slot))
                return;
            dragging = true;
            if (dragGhost != null)
            {
                dragGhost.gameObject.SetActive(true);
                dragGhost.rectTransform.SetAsLastSibling();
                icons.Apply(dragGhost, item, palette.Get(item.Config.Color));
            }

            MoveGhost(e);
        }

        internal void OnDrag(PointerEventData e) => MoveGhost(e);

        internal void OnEndDrag(PointerEventData e)
        {
            if (dragGhost != null)
                dragGhost.gameObject.SetActive(false);
            if (!dragging)
                return;
            dragging = false;
            var target = e.pointerCurrentRaycast.gameObject != null
                ? e.pointerCurrentRaycast.gameObject.GetComponentInParent<SlotView>()
                : null;
            vm.Drop(target != null ? target.Slot : (SlotRef?)null);
            RefreshAll();
        }

        internal void OnQuickUse(SlotRef slot)
        {
            vm.QuickUse(slot);
            RefreshAll();
        }

        private void MoveGhost(PointerEventData e)
        {
            if (dragGhost == null || !dragging)
                return;
            var parent = (RectTransform)dragGhost.rectTransform.parent;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, e.position, null, out var local);
            dragGhost.rectTransform.anchoredPosition = local;
        }
    }
}
