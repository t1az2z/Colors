using ColorsAction.Configs;
using System.Collections.Generic;
using ColorsAction.Progression;
using ColorsAction.UI;
using GameCore.DI;
using GameCore.Unity;
using TMPro;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Меню костра (префаб Resources/UI/BonfireMenu со своим Canvas + CanvasScaler 1920×1080): оружие игрока строками,
    /// по 3 апгрейда в строке. Геймпад: D-pad/стик — выбор, A — изучить, B — уйти от костра.
    /// Мышь: наведение — описание, щелчок — изучить; Esc — уйти. Логика — <see cref="BonfireScreenViewModel"/>.
    /// Префаб по макету Tools/UI/ref_bonfire.png собирает <c>ColorsAction → UI → Rebuild Bonfire Menu</c>
    /// (BonfireMenuPrefabBuilder, спрайты атласов Art/UI/Atlas); пока его нет, меню строится кодом (<see cref="BuildDefault"/>).
    /// </summary>
    public sealed class BonfireView : MonoBehaviour
    {
        public const string Resource = "UI/BonfireMenu";

        [SerializeField] private RectTransform rowsRoot;
        [Tooltip("Строка-образец (выключена): Name (Text), Level (Text), Tier1..Tier3 (BonfireCell).")]
        [SerializeField] private GameObject rowTemplate;
        [SerializeField] private TMP_Text experience;
        [SerializeField] private TMP_Text description;
        [SerializeField] private TMP_Text message;
        [SerializeField] private TMP_Text help;
        [SerializeField] private float rowHeight = 130f;

        [SerializeField] private Color ownedColor = new Color(0.32f, 0.55f, 0.36f, 0.95f);
        [SerializeField] private Color availableColor = new Color(0.36f, 0.36f, 0.41f, 0.95f);
        [SerializeField] private Color expensiveColor = new Color(0.25f, 0.25f, 0.28f, 0.95f);
        [SerializeField] private Color lockedColor = new Color(0.17f, 0.17f, 0.19f, 0.95f);

        private BonfireScreenViewModel vm;
        private GameInput input;
        private InputGlyphs glyphs;
        private PromptLine helpLine;
        private Palette palette;
        private readonly List<BonfireCell> cells = new List<BonfireCell>();
        private Vector2 navHeld;
        private float navRepeat;
        private CanvasGroup fadeGroup;
        private float fadeSeconds;
        private PromptLine descriptionLine;
        private RectTransform descriptionBox;

        /// <summary>Создать меню из префаба (null — построить кодом) и привязать к модели.</summary>
        public static GameObject Create(BonfireView prefab, Transform parent, BonfireScreenViewModel vm, IResolver resolver)
        {
            BonfireView view;
            if (prefab != null)
            {
                view = Instantiate(prefab, parent, false);
            }
            else
            {
                view = BuildDefault();
                view.transform.SetParent(parent, false);
            }

            view.name = "BonfireMenu";
            // Подложка — общая для окон поверх игры (цвет и проявление как у инвентаря и паузы).
            ScreenDim.Apply(view.transform);
            view.Bind(vm, resolver);
            return view.gameObject;
        }

        private void Bind(BonfireScreenViewModel model, IResolver resolver)
        {
            vm = model;
            input = resolver.Resolve<GameInput>();
            glyphs = resolver.Resolve<InputGlyphs>();
            palette = resolver.Resolve<Palette>();
            rowTemplate.SetActive(false);
            // Меню проявляется, а не появляется резко (DayNight.json bonfireMenuFadeSeconds).
            fadeSeconds = model.FadeIn && resolver.TryResolve<DayNightConfig>(out var dayNight) ? dayNight.BonfireMenuFadeSeconds : 0f;
            fadeGroup = GetComponent<CanvasGroup>();
            if (fadeGroup == null)
                fadeGroup = gameObject.AddComponent<CanvasGroup>();
            fadeGroup.alpha = fadeSeconds > 0f ? 0f : 1f;

            for (int r = 0; r < vm.Rows.Count; r++)
            {
                var row = vm.Rows[r];
                var go = Instantiate(rowTemplate, rowsRoot, false);
                go.name = "Row_" + row.ItemId;
                go.SetActive(true);
                var rect = (RectTransform)go.transform;
                rect.anchoredPosition = new Vector2(0f, -r * rowHeight);
                var title = go.transform.Find("Name")?.GetComponent<TMP_Text>();
                if (title != null)
                {
                    title.text = row.Name;
                    title.color = Color.Lerp(palette.Get(row.Color), Color.white, 0.35f);
                }

                // Иконка оружия строки (есть в префабе из атласа): спрайт из ItemIcons HUD.
                var icon = go.transform.Find("Icon")?.GetComponent<UnityEngine.UI.Image>();
                if (icon != null)
                {
                    var hud = FindAnyObjectByType<Hud>();
                    var sprite = hud != null && hud.Icons != null ? hud.Icons.Find(row.ItemId) : null;
                    icon.sprite = sprite;
                    icon.enabled = sprite != null;
                    icon.preserveAspect = true;
                }

                foreach (var cell in go.GetComponentsInChildren<BonfireCell>(true))
                {
                    cell.Init(this, new UpgradeCell(r, cell.Tier), glyphs);
                    cells.Add(cell);
                }
            }

            vm.Revision.Subscribe(_ => RefreshAll()).DisposeWith(gameObject);
            vm.Cursor.Subscribe(_ => RefreshAll()).DisposeWith(gameObject);
            vm.Cursor.Subscribe(_ => GameAudio.Play("ui.menu_hover"), false).DisposeWith(gameObject);
            // Описание — строкой подсказки: кнопки в нём ({action:attack}, {action:block} из Upgrades.json) рисуются
            // глифами текущего устройства (ЛКМ/ПКМ или RT/LT) и перерисовываются при смене устройства.
            // Ряды — по переносам строки в тексте (переноса по ширине у строки подсказки нет: описания короткие).
            // Строка подсказки растёт вокруг своего pivot: прижата к левому краю рамки описания и по центру по высоте;
            // если рядов больше, чем помещается, ужимается целиком (FitDescription).
            description.alignment = TextAlignmentOptions.Left;
            descriptionBox = description.rectTransform;
            descriptionLine = PromptLine.Replace(description, glyphs);
            var lineRect = (RectTransform)descriptionLine.transform;
            var box = descriptionBox.rect;
            lineRect.anchorMin = lineRect.anchorMax = descriptionBox.anchorMin + (descriptionBox.anchorMax - descriptionBox.anchorMin) * 0.5f;
            lineRect.pivot = new Vector2(0f, 0.5f);
            lineRect.anchoredPosition = descriptionBox.anchoredPosition + new Vector2(-box.width * 0.5f, 0f);
            vm.Description.Subscribe(t => descriptionLine.SetText(t)).DisposeWith(gameObject);
            // Опыт, ресурсы и сообщения — строками подсказки: опыт и ресурсы в них значками ({icon:xp}, {icon:metal}).
            // Цена ступени в панели описания не пишется: она есть на карточке, а свои запасы видны наверху.
            var messageLine = PromptLine.Replace(message, glyphs);
            vm.Message.Subscribe(t => messageLine.SetText(t)).DisposeWith(gameObject);
            var experienceLine = PromptLine.Replace(experience, glyphs);
            vm.Experience.Subscribe(xp => experienceLine.SetText($"{BonfireScreenViewModel.ExperienceIcon} {xp}")).DisposeWith(gameObject);
            var resourcesLine = CreateResourcesLine();
            vm.Revision.Subscribe(_ => resourcesLine.SetText(vm.OwnedResources())).DisposeWith(gameObject);
        }

        /// <summary>
        /// Ресурсы прокачки (только те, что есть) — слева от плашки опыта, тем же шрифтом; плашка ресурсов не рисуется,
        /// когда их нет.
        /// </summary>
        private PromptLine CreateResourcesLine()
        {
            var plate = experience.transform.parent as RectTransform;
            var anchorTo = plate != null && plate != rowsRoot.parent ? plate : experience.rectTransform;
            var style = PromptStyle.From(experience);
            style.Alignment = TextAnchor.MiddleRight;
            var line = PromptLine.Create(anchorTo.parent, "Resources", Vector2.zero, style, glyphs);
            var rect = (RectTransform)line.transform;
            rect.anchorMin = rect.anchorMax = anchorTo.anchorMin;
            rect.pivot = new Vector2(1f, 0.5f);
            // Правый край строки — левый край плашки опыта с отступом.
            var left = anchorTo.anchoredPosition.x - anchorTo.pivot.x * anchorTo.rect.width;
            var middle = anchorTo.anchoredPosition.y + (0.5f - anchorTo.pivot.y) * anchorTo.rect.height;
            rect.anchoredPosition = new Vector2(left - 24f, middle);
            return line;
        }

        private void RefreshAll()
        {
            if (vm == null || vm.IsDisposed)
                return;
            foreach (var cell in cells)
            {
                var tier = vm.TierConfig(cell.Cell);
                var status = vm.Status(cell.Cell);
                Color color;
                string state;
                switch (status)
                {
                    case UpgradeTierStatus.Owned: color = ownedColor; state = "изучено"; break;
                    case UpgradeTierStatus.Available: color = availableColor; state = vm.Price(cell.Cell); break;
                    case UpgradeTierStatus.TooExpensive: color = expensiveColor; state = vm.Price(cell.Cell); break;
                    default: color = lockedColor; state = "закрыто"; break;
                }

                cell.Show($"{cell.Tier}. {tier?.Name}", state, color, status == UpgradeTierStatus.Owned || status == UpgradeTierStatus.Available,
                    vm.Cursor.Value.Equals(cell.Cell), status == UpgradeTierStatus.Locked, vm.IsRevealed(cell.Cell),
                    status == UpgradeTierStatus.Available, status == UpgradeTierStatus.TooExpensive);
            }
        }

        /// <summary>Описание не выходит из своей рамки: строка подсказки ужимается целиком, если не помещается.</summary>
        private void LateUpdate()
        {
            if (descriptionLine == null || descriptionBox == null)
                return;
            var line = (RectTransform)descriptionLine.transform;
            var size = line.rect.size;
            var box = descriptionBox.rect.size;
            var scale = 1f;
            if (size.x > 0f && size.y > 0f)
                scale = Mathf.Min(1f, box.x / size.x, box.y * 0.95f / size.y); // по высоте — с небольшим запасом
            line.localScale = new Vector3(scale, scale, 1f);
        }

        private void Update()
        {
            if (fadeGroup != null && fadeGroup.alpha < 1f)
                fadeGroup.alpha = Mathf.MoveTowards(fadeGroup.alpha, 1f, Time.unscaledDeltaTime / Mathf.Max(0.01f, fadeSeconds));
            if (vm == null || vm.IsDisposed)
                return;

            if (helpLine == null && help != null && glyphs != null)
                helpLine = PromptLine.Replace(help, glyphs);
            var helpText = glyphs.Strings.Get(input.UsingGamepad ? "bonfire.help.gamepad" : "bonfire.help.keyboard");
            // Вкладка «Путешествие» — когда есть куда (зажжён другой костёр).
            if (vm.CanTravel)
                helpText += "   ·   " + glyphs.Strings.Get("bonfire.help.travel");
            helpLine?.SetText(helpText);

            var nav = input.NavigateVector;
            var dir = new Vector2(Mathf.Abs(nav.x) > 0.5f ? Mathf.Sign(nav.x) : 0f, Mathf.Abs(nav.y) > 0.5f ? Mathf.Sign(nav.y) : 0f);
            if (dir != Vector2.zero)
            {
                if (dir != navHeld)
                {
                    navHeld = dir;
                    navRepeat = 0.35f;
                    vm.Navigate((int)dir.x, -(int)dir.y);
                }
                else if ((navRepeat -= Time.unscaledDeltaTime) <= 0f)
                {
                    navRepeat = 0.12f;
                    vm.Navigate((int)dir.x, -(int)dir.y);
                }
            }
            else
            {
                navHeld = Vector2.zero;
            }

            if (vm.CanTravel && (input.Pressed(GameAction.TabLeft) || input.Pressed(GameAction.TabRight)))
            {
                GameAudio.Play("ui.menu_hover");
                vm.OpenTravel();
                return;
            }

            if (input.Pressed(GameAction.Submit))
                BuySound(vm.Confirm());
            else if (input.Pressed(GameAction.Cancel))
            {
                GameAudio.Play("ui.menu_back");
                vm.Cancel();
            }
        }

        internal void OnHover(UpgradeCell cell) => vm?.Hover(cell);

        internal void OnClick(UpgradeCell cell)
        {
            if (vm != null)
                BuySound(vm.Select(cell));
        }

        /// <summary>Куплено — звук покупки и следом апгрейда; нельзя — «назад».</summary>
        private static void BuySound(bool bought)
        {
            if (bought)
            {
                GameAudio.Play("ui.bonfire_buy");
                GameAudio.Play("ui.bonfire_upgrade");
            }
            else
            {
                GameAudio.Play("ui.menu_back");
            }
        }

        // ------------------------------------------------------------------ раскладка кодом

        /// <summary>
        /// Меню целиком из кода: Canvas (Screen Space Overlay) + CanvasScaler (Scale With Screen Size, 1920×1080) +
        /// GraphicRaycaster, затемнение, панель, заголовок, опыт, список строк, описание, подсказки.
        /// Используется сборщиком префаба в редакторе и как запасной вариант, если префаба нет.
        /// </summary>
        public static BonfireView BuildDefault()
        {
            var go = new GameObject("BonfireMenu", typeof(RectTransform));
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 20;
            var scaler = go.AddComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<UnityEngine.UI.GraphicRaycaster>();

            var dim = UiFactory.Image(go.transform, "Dim", new Color(0.05f, 0.03f, 0.02f, 0.55f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            UiFactory.Stretch(dim.rectTransform);
            dim.raycastTarget = true; // мышь не кликает сквозь меню

            var panel = UiFactory.Image(go.transform, "Panel", UiFactory.PanelColor, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1240, 760)).rectTransform;
            var content = UiFactory.Rect(panel, "Content", new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, Vector2.zero);

            var title = UiFactory.Text(content, "Title", "Костёр", 40, TextAnchor.UpperLeft, new Color(1f, 0.7f, 0.35f));
            Place(title.rectTransform, new Vector2(40, -24));

            var view = go.AddComponent<BonfireView>();
            view.experience = UiFactory.Text(content, "Experience", "0", 28, TextAnchor.UpperRight, UiFactory.TextColor);
            view.experience.rectTransform.anchorMin = view.experience.rectTransform.anchorMax = new Vector2(0, 1);
            view.experience.rectTransform.pivot = new Vector2(1, 1);
            view.experience.rectTransform.anchoredPosition = new Vector2(1200, -30);

            view.rowsRoot = UiFactory.Rect(content, "Rows", new Vector2(0, 1), new Vector2(0, 1), new Vector2(40, -130), new Vector2(1160, 400));
            view.rowTemplate = BuildRow(view.rowsRoot);

            view.description = UiFactory.Text(content, "Description", "", 24, TextAnchor.UpperLeft, UiFactory.TextColor);
            Place(view.description.rectTransform, new Vector2(40, -540));
            view.message = UiFactory.Text(content, "Message", "", 24, TextAnchor.UpperLeft, new Color(1f, 0.75f, 0.4f));
            Place(view.message.rectTransform, new Vector2(40, -650));
            view.help = UiFactory.Text(content, "Help", "", 20, TextAnchor.UpperLeft, UiFactory.MutedText);
            Place(view.help.rectTransform, new Vector2(40, -700));
            return view;
        }

        private static GameObject BuildRow(RectTransform parent)
        {
            var row = UiFactory.Rect(parent, "RowTemplate", new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, new Vector2(1160, 116));
            var name = UiFactory.Text(row, "Name", "Оружие", 28, TextAnchor.MiddleLeft, UiFactory.TextColor);
            name.rectTransform.anchorMin = name.rectTransform.anchorMax = new Vector2(0, 0.5f);
            name.rectTransform.pivot = new Vector2(0, 0.5f);
            name.rectTransform.anchoredPosition = new Vector2(0, 0);
            for (int t = 1; t <= WeaponUpgrades.MaxTier; t++)
            {
                var bg = UiFactory.Image(row, "Tier" + t, new Color(0.3f, 0.3f, 0.34f, 0.95f), new Vector2(0, 1), new Vector2(0, 1),
                    new Vector2(220 + (t - 1) * 315, 0), new Vector2(300, 116));
                bg.raycastTarget = true;
                var outline = bg.gameObject.AddComponent<UnityEngine.UI.Outline>();
                outline.effectColor = new Color(1f, 0.75f, 0.35f, 1f);
                outline.effectDistance = new Vector2(4, -4);
                var label = UiFactory.Text(bg.transform, "Label", "", 21, TextAnchor.UpperLeft, UiFactory.TextColor);
                label.textWrappingMode = TextWrappingModes.Normal;
                UiFactory.Stretch(label.rectTransform, 12f);
                var state = UiFactory.Text(bg.transform, "State", "", 19, TextAnchor.LowerRight, UiFactory.MutedText);
                UiFactory.Stretch(state.rectTransform, 12f);
                var cell = bg.gameObject.AddComponent<BonfireCell>();
                cell.Setup(t, bg, label, state, outline);
            }

            row.gameObject.SetActive(false);
            return row.gameObject;
        }

        private static void Place(RectTransform rect, Vector2 position)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = position;
        }
    }
}
