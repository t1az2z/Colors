using System;
using System.Collections.Generic;
using ColorsAction.UI;
using GameCore.DI;
using GameCore.Unity;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Главное меню (префаб Resources/UI/MainMenu со своим Canvas 1920×1080) слева на экране, справа — сидящий персонаж
    /// (<see cref="MainMenuStage"/>). Страница кнопок: «Начать игру»/«Продолжить», «Настройки», «Выход»; страница
    /// настроек — строки со значениями ‹ ›. Клавиатура/геймпад: стрелки/D-pad/стик — выбор и значение, Enter/A —
    /// выбрать, Esc/B — назад. Мышь: наведение, щелчок, стрелки у значения. Логика — <see cref="MainMenuScreenViewModel"/>.
    /// <para>Раскладка — <see cref="Build"/>: префаб из спрайтов атласа Art/UI/Atlas собирает
    /// <c>ColorsAction → UI → Rebuild Main Menu</c> (Editor/MainMenuPrefabBuilder); без префаба меню строится кодом без спрайтов.</para>
    /// </summary>
    public sealed class MainMenuView : MonoBehaviour
    {
        public const string Resource = "UI/MainMenu";

        public static readonly Color TitleColor = new Color(1f, 0.72f, 0.38f, 1f);
        public static readonly Color SoftText = new Color(0.9f, 0.84f, 0.88f, 1f);

        [SerializeField] private CanvasGroup group;
        [Tooltip("Затемнение мира — только в меню паузы.")]
        [SerializeField] private GameObject dim;
        [SerializeField] private RectTransform helpPlate;
        [SerializeField] private GameObject mainPage;
        [SerializeField] private GameObject settingsPage;
        [SerializeField] private TMP_Text title;
        [SerializeField] private TMP_Text settingsTitle;
        [SerializeField] private RectTransform buttonsRoot;
        [SerializeField] private MenuButton buttonTemplate;
        [SerializeField] private float buttonStep = 112f;
        [SerializeField] private RectTransform rowsRoot;
        [SerializeField] private MenuButton rowTemplate;
        [SerializeField] private float rowStep = 82f;
        [SerializeField] private TMP_Text help;
        [Tooltip("Схема управления справа — только в меню паузы.")]
        [SerializeField] private ControlsScheme controls;
        [SerializeField] private float fadeIn = 0.6f;

        private MainMenuScreenViewModel vm;
        private GameInput input;
        private InputGlyphs glyphs;
        private Palette palette;
        private PromptLine helpLine;
        private readonly List<MenuButton> buttons = new List<MenuButton>();
        private readonly List<MenuButton> rows = new List<MenuButton>();
        private readonly List<MenuButton> barButtons = new List<MenuButton>();
        private Vector2 navHeld;
        private float navRepeat;
        private float shown;
        private int openedFrame;

        public MainMenuScreenViewModel Model => vm;

        /// <summary>Создать меню из префаба (null — построить кодом без спрайтов) и привязать к модели.</summary>
        public static GameObject Create(MainMenuView prefab, Transform parent, MainMenuScreenViewModel vm, IResolver resolver, float fadeSeconds)
        {
            MainMenuView view;
            if (prefab != null)
            {
                view = Instantiate(prefab, parent, false);
            }
            else
            {
                view = Build(_ => null);
                view.transform.SetParent(parent, false);
            }

            view.name = "MainMenu";
            view.fadeIn = fadeSeconds;
            view.Bind(vm, resolver);
            return view.gameObject;
        }

        private void Bind(MainMenuScreenViewModel model, IResolver resolver)
        {
            vm = model;
            input = resolver.Resolve<GameInput>();
            glyphs = resolver.Resolve<InputGlyphs>();
            palette = resolver.Resolve<Palette>();
            title.richText = true;
            title.text = TitleText();
            openedFrame = Time.frameCount;
            if (dim != null)
            {
                ScreenDim.Apply(dim.GetComponent<Image>());
                dim.SetActive(vm.IsPause);
            }
            if (controls != null)
                controls.gameObject.SetActive(vm.IsPause);
            if (vm.IsPause)
            {
                // Пауза: кнопки у левого края, вся правая часть — схема управления (клавиатура/геймпад).
                ToLeftEdge((RectTransform)mainPage.transform);
                ToLeftEdge((RectTransform)settingsPage.transform);
                if (helpPlate != null)
                {
                    helpPlate.anchorMin = helpPlate.anchorMax = helpPlate.pivot = new Vector2(0.5f, 0f);
                    helpPlate.anchoredPosition = new Vector2(0f, helpPlate.anchoredPosition.y);
                }
            }

            // Схема управления: в паузе — справа от кнопок; в настройках (и в главном меню) — превью схемы геймпада
            // справа от окна на вкладке «Игра».
            if (controls != null)
                controls.Init(glyphs, resolver.Resolve<ColorsAction.Localization.Strings>());
            settingsTitle.text = vm.Text("menu.settings");

            buttonTemplate.gameObject.SetActive(false);
            for (int i = 0; i < vm.Items.Count; i++)
                buttons.Add(Spawn(buttonTemplate, buttonsRoot, i, buttonStep));
            rowTemplate.gameObject.SetActive(false);
            WidenSettings();
            BuildTabs();
            // Строк — сколько на самой длинной вкладке (без кнопок, они в нижней панели); лишние на короткой прячутся.
            for (int i = 0; i < MainMenuScreenViewModel.MaxRows - MainMenuScreenViewModel.ButtonBar.Length; i++)
                rows.Add(Spawn(rowTemplate, rowsRoot, i, rowStep));
            FitSettingsPage();
            BuildButtonBar();

            vm.Page.Subscribe(_ => Refresh()).DisposeWith(gameObject);
            vm.Cursor.Subscribe(_ => Refresh()).DisposeWith(gameObject);
            vm.SettingsCursor.Subscribe(_ => Refresh()).DisposeWith(gameObject);
            vm.Tab.Subscribe(_ => Refresh()).DisposeWith(gameObject);
            vm.Revision.Subscribe(_ => Refresh()).DisposeWith(gameObject);
            vm.VibrationChanged += Buzz;
            vm.GameStarting += PlayStart;
            // Звуки меню: курсор и смена значения — «наведение»; пауза — открытие/закрытие; старт игры — свой звук.
            vm.Cursor.Subscribe(_ => GameAudio.Play("ui.menu_hover"), false).DisposeWith(gameObject);
            vm.SettingsCursor.Subscribe(_ => GameAudio.Play("ui.menu_hover"), false).DisposeWith(gameObject);
            vm.Revision.Subscribe(_ => GameAudio.Play("ui.menu_hover"), false).DisposeWith(gameObject);
            if (vm.IsPause)
                GameAudio.Play("ui.pause_open");
            if (group != null)
                group.alpha = fadeIn > 0f ? 0f : 1f;
        }

        /// <summary>Отступ окна паузы от левого края, px (у главного меню — 110, справа там персонаж).</summary>
        private const float PauseLeft = 60f;

        private static void ToLeftEdge(RectTransform rect)
        {
            rect.anchoredPosition = new Vector2(PauseLeft, rect.anchoredPosition.y);
        }

        private MenuButton Spawn(MenuButton template, RectTransform root, int index, float step)
        {
            var b = Instantiate(template, root, false);
            b.name = template.name.Replace("Template", "_" + index);
            b.gameObject.SetActive(true);
            ((RectTransform)b.transform).anchoredPosition = new Vector2(0f, -index * step);
            b.Init(this, index);
            return b;
        }

        private static void Buzz(ColorsAction.Settings.VibrationLevel level) => Rumble.Preview(level);

        /// <summary>«Продолжить» / «Новая игра» в главном меню: звук старта (доигрывает и после перезапуска мира).</summary>
        private static void PlayStart() => GameAudio.Play("ui.menu_start");

        private void OnDestroy()
        {
            if (vm != null)
            {
                vm.VibrationChanged -= Buzz;
                vm.GameStarting -= PlayStart;
                if (vm.IsPause)
                    GameAudio.Play("ui.pause_close");
            }
        }

        private int titleSize;

        /// <summary>Цвета букв логотипа — круг оружия по часовой от жёлтого (Combat.json <c>colorWheel</c>).</summary>
        private static readonly string[] LogoColors = { "yellow", "orange", "red", "lilac", "blue", "green" };

        /// <summary>Часть логотипа «Qube» — цвет куба главного героя (Art/Materials/PlayerBody, #A3A5AA).</summary>
        private static readonly Color LogoRest = new Color(0.639f, 0.647f, 0.667f, 1f);

        /// <summary>
        /// Заголовок окна. На главной странице главного меню — логотип игры (menu.title, «ChromaQube»): первые 6 букв
        /// («Chroma») окрашены цветами круга оружия, остальные («Qube») — белые. В паузе и на подтверждении — обычный текст.
        /// </summary>
        private string TitleText()
        {
            var text = vm.Title;
            if (vm.IsPause || vm.Page.Value != MainMenuPage.Main || string.IsNullOrEmpty(text))
                return text;
            var sb = new System.Text.StringBuilder();
            int letter = 0;
            foreach (var ch in text)
            {
                Color color;
                if (char.IsWhiteSpace(ch))
                {
                    sb.Append(ch);
                    continue;
                }

                color = letter < LogoColors.Length && palette != null ? palette.Get(LogoColors[letter]) : LogoRest;
                letter++;
                sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(color)).Append('>').Append(ch).Append("</color>");
            }

            return sb.ToString();
        }

        /// <summary>Отступ под последней кнопкой до низа окна, px.</summary>
        private const float ButtonsBottomPadding = 56f;

        /// <summary>
        /// Высота окна главной страницы — под число кнопок (с сохранением их 4, на подтверждении 2): от верха до первой
        /// кнопки, кнопки с шагом <see cref="buttonStep"/>, отступ снизу. Уголки и ромбы привязаны к краям окна и едут с ним.
        /// </summary>
        private void FitMainPage()
        {
            var page = (RectTransform)mainPage.transform;
            var top = -buttonsRoot.anchoredPosition.y;
            var height = top + vm.Items.Count * buttonStep + ButtonsBottomPadding;
            if (!Mathf.Approximately(page.sizeDelta.y, height))
                page.sizeDelta = new Vector2(page.sizeDelta.x, height);
        }

        /// <summary>
        /// Высота окна настроек — под строки вкладки (кнопки — в отдельной панели под окном): от верха до первой
        /// строки, строки с шагом <see cref="rowStep"/>, отступ снизу. Окно с панелью кнопок под ним — по центру по высоте.
        /// </summary>
        private void FitSettingsPage()
        {
            if (settingsPage == null || rowsRoot == null)
                return;
            var page = (RectTransform)settingsPage.transform;
            var height = -rowsRoot.anchoredPosition.y + rows.Count * rowStep + ButtonsBottomPadding;
            page.sizeDelta = new Vector2(page.sizeDelta.x, height);
            page.anchoredPosition = new Vector2(page.anchoredPosition.x, (BarGap + BarHeight) * 0.5f);
        }

        // ------------------------------------------------------------------ нижняя панель кнопок настроек

        private const float BarGap = 28f;
        private const float BarHeight = 72f;
        private const float BarButtonWidth = 220f;
        private const float BarButtonSpacing = 24f;
        private const float KeyWidth = 60f;
        private const float KeyGap = 12f;

        /// <summary>Ширина окна настроек и строк в нём (шире префаба: кнопки и подписи не налезают на края).</summary>
        private const float SettingsWidth = 960f;
        private const float SettingsRowWidth = 860f;

        /// <summary>Масштаб окна схемы управления рядом с настройками (уменьшено, чтобы встать справа от окна).</summary>
        private const float ControlsPreviewScale = 0.72f;

        /// <summary>
        /// Окно схемы управления: в паузе на главной странице — во весь рост; на вкладке «Игра» настроек (и в паузе, и в
        /// главном меню) — уменьшенное превью справа от окна, под текущее устройство (клавиатура или геймпад); у геймпада
        /// строка «Схема управления» сразу показывает выбранный тип (настройки на просмотре применяются к вводу до «Применить»).
        /// </summary>
        private void RefreshControls(bool settings)
        {
            if (controls == null)
                return;
            var preview = settings && vm.Tab.Value == SettingsTab.Game;
            var show = preview || (vm.IsPause && !settings);
            if (controls.gameObject.activeSelf != show)
                controls.gameObject.SetActive(show);
            controls.transform.localScale = Vector3.one * (preview ? ControlsPreviewScale : 1f);
        }

        /// <summary>
        /// Окно настроек шире префаба: окно, строки, заголовки вкладок. Ромбы выбора на краях строк (налезали на рамку;
        /// выбор виден по золотой рамке) и нижний ромб окна (под окном панель кнопок) убраны.
        /// </summary>
        private void WidenSettings()
        {
            if (settingsPage == null || rowsRoot == null || rowTemplate == null)
                return;
            var page = (RectTransform)settingsPage.transform;
            page.sizeDelta = new Vector2(SettingsWidth, page.sizeDelta.y);
            rowsRoot.sizeDelta = new Vector2(SettingsRowWidth, rowsRoot.sizeDelta.y);
            var template = (RectTransform)rowTemplate.transform;
            template.sizeDelta = new Vector2(SettingsRowWidth, template.sizeDelta.y);
            var marks = rowTemplate.transform.Find("SelectionMarks");
            if (marks != null)
                foreach (Transform mark in marks)
                    mark.gameObject.SetActive(false);
            var bottom = settingsPage.transform.Find("DiamondBottom");
            if (bottom != null)
                bottom.gameObject.SetActive(false);
        }

        /// <summary>Золотой отсвет рамки у выбранной кнопки панели.</summary>
        private static readonly Color BarGlow = new Color(1f, 0.78f, 0.36f, 1f);

        /// <summary>
        /// Кнопки «Назад» (слева), «По умолчанию» и «Применить» (справа) — отдельной панелью под окном настроек, не в
        /// списке строк. Плашка — рамка слота инвентаря (атлас Slot, 9-slice, срезанные углы), без ромбов; у выбранной
        /// под плашкой проступает золотая рамка (та же плашка чуть больше, окрашенная), подпись золотая. Кнопка
        /// геймпада / клавиша — рядом справа («Назад» — B / Esc, «Применить» — X / F). Края панели — по краям строк.
        /// Индексы — строки модели (<see cref="MainMenuScreenViewModel.SettingsRows"/>).
        /// </summary>
        private void BuildButtonBar()
        {
            if (settingsPage == null || barButtons.Count > 0)
                return;
            var slot = UiAtlas.Instance != null ? UiAtlas.Instance.Slot : null;
            var bar = UiFactory.Rect(settingsPage.transform, "ButtonBar", new Vector2(0.5f, 0f), new Vector2(0.5f, 1f), new Vector2(0f, -BarGap), new Vector2(SettingsRowWidth, BarHeight));
            var edge = SettingsRowWidth * 0.5f;
            var applyX = edge - KeyWidth - KeyGap - BarButtonWidth * 0.5f;
            foreach (var row in MainMenuScreenViewModel.ButtonBar)
            {
                var x = row == SettingsRow.Back ? -edge + BarButtonWidth * 0.5f
                    : row == SettingsRow.Apply ? applyX
                    : applyX - BarButtonWidth - BarButtonSpacing;
                // Корень — золотой отсвет (виден только у выбранной), поверх — сама плашка с отступом 4 px.
                var glow = UiFactory.Image(bar, "BarButton_" + row, Color.clear, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(x, 0f), new Vector2(BarButtonWidth, BarHeight - 4f));
                glow.sprite = slot;
                glow.type = Image.Type.Sliced;
                glow.pixelsPerUnitMultiplier = 1.6f;
                glow.raycastTarget = true;
                var face = UiFactory.Image(glow.transform, "Face", slot != null ? Color.white : UiFactory.PanelColor, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
                UiFactory.Stretch(face.rectTransform);
                face.rectTransform.offsetMin = new Vector2(4f, 4f);
                face.rectTransform.offsetMax = new Vector2(-4f, -4f);
                face.sprite = slot;
                face.type = Image.Type.Sliced;
                face.pixelsPerUnitMultiplier = 1.8f;
                face.raycastTarget = false;

                var label = UiFactory.Text(glow.transform, "Label", string.Empty, 30, TextAnchor.MiddleCenter, SoftText);
                UiFactory.Stretch(label.rectTransform);
                label.rectTransform.offsetMin = new Vector2(20f, 2f);
                label.rectTransform.offsetMax = new Vector2(-20f, 0f);
                label.fontStyle = FontStyles.Bold;
                label.enableAutoSizing = true;
                label.fontSizeMin = 20;
                label.fontSizeMax = 30;
                label.raycastTarget = false;
                UiFactory.Outline(label);

                var b = glow.gameObject.AddComponent<MenuButton>();
                b.Setup(glow, label, null, null, null, null, null, null, null, null, null, 1.04f);
                b.SetColors(Color.clear, BarGlow, SoftText, TitleColor);

                var key = row == SettingsRow.Back ? "{action:cancel}" : row == SettingsRow.Apply ? "{action:menuApply}" : null;
                if (key != null && glyphs != null)
                {
                    var keyText = UiFactory.Text(bar, "Key_" + row, string.Empty, 30, TextAnchor.MiddleCenter, SoftText);
                    Place(keyText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(x + BarButtonWidth * 0.5f + KeyGap + KeyWidth * 0.5f, 0f), new Vector2(KeyWidth, 48f));
                    keyText.raycastTarget = false;
                    PromptLine.Replace(keyText, glyphs).SetText(key);
                }

                glow.gameObject.AddComponent<CanvasGroup>();
                barButtons.Add(b);
            }
        }

        private void RefreshButtonBar()
        {
            for (int i = 0; i < barButtons.Count; i++)
            {
                var row = MainMenuScreenViewModel.ButtonBar[i];
                var index = -1;
                for (int r = 0; r < vm.SettingsRows.Count; r++)
                    if (vm.SettingsRows[r] == row)
                        index = r;
                var b = barButtons[i];
                b.Init(this, index);
                var selected = index >= 0 && index == vm.SettingsCursor.Value;
                b.Show(vm.Label(row), null, -1f, selected);
                // «Применить» без изменений — приглушена (нажать можно, просто нечего применять).
                if (b.TryGetComponent<CanvasGroup>(out var cg))
                    cg.alpha = row == SettingsRow.Apply && !vm.HasChanges && !selected ? 0.45f : 1f;
            }
        }

        // ------------------------------------------------------------------ вкладки настроек

        /// <summary>Отступ строк настроек под заголовками вкладок, px.</summary>
        private const float TabsHeight = 76f;

        private readonly List<TMP_Text> tabLabels = new List<TMP_Text>();
        private readonly List<Image> tabMarks = new List<Image>();

        /// <summary>
        /// Заголовки вкладок «Игра», «Видео», «Звук» под чертой окна настроек (строятся кодом поверх префаба):
        /// по краям — кнопки LB / RB (Q / E), выбранная вкладка — цветом заголовка и чертой снизу, щелчок мышью открывает вкладку.
        /// Строки сдвигаются ниже на <see cref="TabsHeight"/>.
        /// </summary>
        private void BuildTabs()
        {
            if (settingsPage == null || rowsRoot == null || tabLabels.Count > 0)
                return;
            var top = rowsRoot.anchoredPosition.y;
            var bar = UiFactory.Rect(settingsPage.transform, "Tabs", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, top), new Vector2(SettingsRowWidth, TabsHeight - 12f));
            rowsRoot.anchoredPosition = new Vector2(rowsRoot.anchoredPosition.x, top - TabsHeight);

            const float tabWidth = 220f;
            var tabs = MainMenuScreenViewModel.Tabs;
            for (int i = 0; i < tabs.Length; i++)
            {
                var tab = tabs[i];
                var x = (i - (tabs.Length - 1) * 0.5f) * tabWidth;
                var label = UiFactory.Text(bar, "Tab_" + tab, vm.Label(tab), 34, TextAnchor.MiddleCenter, SoftText);
                Place(label.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(x, 4f), new Vector2(tabWidth - 12f, TabsHeight - 20f));
                label.fontStyle = FontStyles.Bold;
                label.raycastTarget = true;
                UiFactory.Outline(label);
                var button = label.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                button.onClick.AddListener(() =>
                {
                    if (vm != null)
                        vm.SelectTab(tab);
                });
                tabLabels.Add(label);

                var mark = UiFactory.Image(bar, "TabMark_" + tab, TitleColor, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(x, -(TabsHeight - 12f) * 0.5f + 4f), new Vector2(tabWidth - 60f, 4f));
                mark.raycastTarget = false;
                tabMarks.Add(mark);
            }

            // Кнопки смены вкладки — глифы под устройство (LB / RB, Q / E).
            var span = tabs.Length * tabWidth * 0.5f + 40f;
            TabKey(bar, "TabLeftKey", "{action:tabLeft}", -span);
            TabKey(bar, "TabRightKey", "{action:tabRight}", span);
        }

        private void TabKey(RectTransform parent, string name, string markup, float x)
        {
            if (glyphs == null)
                return;
            var text = UiFactory.Text(parent, name, string.Empty, 28, TextAnchor.MiddleCenter, SoftText);
            Place(text.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(x, 4f), new Vector2(90f, 44f));
            PromptLine.Replace(text, glyphs).SetText(markup);
        }

        private void RefreshTabs()
        {
            for (int i = 0; i < tabLabels.Count; i++)
            {
                var selected = (int)vm.Tab.Value == i;
                tabLabels[i].color = selected ? TitleColor : new Color(SoftText.r, SoftText.g, SoftText.b, 0.55f);
                tabMarks[i].enabled = selected;
            }
        }

        private void Refresh()
        {
            if (vm == null || vm.IsDisposed)
                return;
            var settings = vm.Page.Value == MainMenuPage.Settings;
            mainPage.SetActive(!settings);
            settingsPage.SetActive(settings);
            // Тёмная подложка — на всех страницах, кроме главной страницы главного меню (там виден мир с персонажем).
            if (dim != null)
            {
                var dimmed = vm.IsPause || vm.Page.Value != MainMenuPage.Main;
                if (dim.activeSelf != dimmed)
                    dim.SetActive(dimmed);
            }
            RefreshControls(settings);
            // Подтверждение новой игры — та же страница с другими пунктами и вопросом вместо названия.
            if (buttons.Count != vm.Items.Count)
            {
                foreach (var b in buttons)
                    if (b != null)
                        Destroy(b.gameObject);
                buttons.Clear();
                for (int i = 0; i < vm.Items.Count; i++)
                    buttons.Add(Spawn(buttonTemplate, buttonsRoot, i, buttonStep));
            }

            FitMainPage();
            if (titleSize == 0)
                titleSize = Mathf.RoundToInt(title.fontSize);
            var confirm = vm.IsConfirmPage;
            title.text = TitleText();
            title.fontSize = confirm ? Mathf.RoundToInt(titleSize * 0.55f) : titleSize;
            for (int i = 0; i < buttons.Count; i++)
                buttons[i].Show(vm.Label(vm.Items[i]), null, -1f, i == vm.Cursor.Value);
            RefreshTabs();
            RefreshButtonBar();
            for (int i = 0; i < rows.Count; i++)
            {
                var visible = i < vm.SettingsRows.Count && !MainMenuScreenViewModel.IsButton(vm.SettingsRows[i]);
                if (rows[i].gameObject.activeSelf != visible)
                    rows[i].gameObject.SetActive(visible);
                if (!visible)
                    continue;
                var row = vm.SettingsRows[i];
                rows[i].Show(vm.Label(row), MainMenuScreenViewModel.HasValue(row) ? vm.Value(row) : null, vm.Fill(row), i == vm.SettingsCursor.Value, vm.IsDisabled(row));
            }
        }

        private void Update()
        {
            if (vm == null || vm.IsDisposed)
                return;
            if (group != null && group.alpha < 1f)
            {
                shown += Time.unscaledDeltaTime;
                group.alpha = Mathf.Clamp01(shown / Mathf.Max(0.01f, fadeIn));
            }

            if (helpLine == null && help != null && glyphs != null)
                helpLine = PromptLine.Replace(help, glyphs);
            var settingsPage = vm.Page.Value == MainMenuPage.Settings;
            string helpKey;
            if (settingsPage)
                helpKey = input.UsingGamepad ? "menu.settings.help.gamepad" : "menu.settings.help.keyboard";
            else if (vm.IsPause)
                helpKey = input.UsingGamepad ? "menu.pause.help.gamepad" : "menu.pause.help.keyboard";
            else
                helpKey = input.UsingGamepad ? "menu.help.gamepad" : "menu.help.keyboard";
            helpLine?.SetText(vm.Text(helpKey));

            // Кадр открытия: та же кнопка (Esc / Start), что открыла паузу, её не закрывает.
            if (Time.frameCount == openedFrame)
                return;

            var nav = input.NavigateVector;
            var dir = new Vector2(Mathf.Abs(nav.x) > 0.5f ? Mathf.Sign(nav.x) : 0f, Mathf.Abs(nav.y) > 0.5f ? Mathf.Sign(nav.y) : 0f);
            // Диагональ стика — только по вертикали, иначе вместе со сменой строки листалось бы значение.
            if (dir.y != 0f)
                dir.x = 0f;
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
                    navRepeat = 0.1f;
                    vm.Navigate((int)dir.x, -(int)dir.y);
                }
            }
            else
            {
                navHeld = Vector2.zero;
            }

            if (settingsPage && (input.Pressed(GameAction.TabLeft) || input.Pressed(GameAction.TabRight)))
            {
                vm.SwitchTab(input.Pressed(GameAction.TabLeft) ? -1 : 1);
            }
            else if (settingsPage && input.Pressed(GameAction.MenuApply))
            {
                GameAudio.Play("ui.menu_select");
                vm.Apply();
            }
            else if (input.Pressed(GameAction.Submit))
            {
                GameAudio.Play("ui.menu_select");
                vm.Confirm();
            }
            else if (input.Pressed(GameAction.Cancel) || (vm.IsPause && input.Pressed(GameAction.Pause)))
            {
                GameAudio.Play("ui.menu_back");
                vm.Cancel();
            }
        }

        internal void OnHover(int index) => vm?.Hover(index);

        internal void OnClick(int index)
        {
            if (vm == null)
                return;
            GameAudio.Play("ui.menu_select");
            vm.Click(index);
        }

        internal void OnArrow(int index, int direction)
        {
            if (vm == null || vm.Page.Value != MainMenuPage.Settings || index < 0 || index >= vm.SettingsRows.Count)
                return;
            vm.Hover(index);
            vm.Change(vm.SettingsRows[index], direction);
        }

        /// <summary>
        /// Раскладка правой части строки настроек по константам выше — та же, что строит <see cref="BuildRow"/>;
        /// применяется и к строкам префаба, собранного до этих чисел.
        /// </summary>
        internal static void LayoutValue(RectTransform bar, RectTransform fill, RectTransform plate, RectTransform left, RectTransform right)
        {
            if (bar != null)
            {
                bar.anchoredPosition = new Vector2(BarX, bar.anchoredPosition.y);
                bar.sizeDelta = new Vector2(BarWidth, bar.sizeDelta.y);
            }

            if (fill != null)
                fill.sizeDelta = new Vector2(BarWidth - BarFillInset, fill.sizeDelta.y);
            if (plate != null)
            {
                plate.anchoredPosition = new Vector2(PlateRight, plate.anchoredPosition.y);
                plate.sizeDelta = new Vector2(PlateWidth, plate.sizeDelta.y);
            }

            foreach (var (arrow, dir) in new[] { (left, -1f), (right, 1f) })
            {
                if (arrow == null)
                    continue;
                arrow.pivot = new Vector2(0.5f, 0.5f);
                arrow.anchoredPosition = new Vector2(dir * ArrowOffset, 0f);
                arrow.sizeDelta = ArrowSize;
                if (arrow.TryGetComponent<TMP_Text>(out var glyph))
                {
                    glyph.horizontalAlignment = HorizontalAlignmentOptions.Center;
                    glyph.verticalAlignment = VerticalAlignmentOptions.Geometry;
                    glyph.raycastTarget = true;
                }
            }
        }

        /// <summary>Мышь по полосе громкости строки: доля 0..1 (<see cref="MenuSlider"/>).</summary>
        internal void OnSlide(int index, float value)
        {
            if (vm == null || vm.Page.Value != MainMenuPage.Settings || index < 0 || index >= vm.SettingsRows.Count)
                return;
            vm.Hover(index);
            vm.SetVolume(vm.SettingsRows[index], value);
        }

        // ------------------------------------------------------------------ раскладка

        private const float ButtonWidth = 500f;
        private const float ButtonHeight = 92f;
        private const float RowWidth = 900f;
        private const float RowHeight = 64f;

        // Строка настроек: «подпись — полоса — ‹ плашка значения ›». Полоса кончается до зоны левой стрелки,
        // стрелки — с зазором от плашки и внутри строки (раньше левая стрелка лежала на конце полосы).
        private const float BarX = 316f;
        private const float BarWidth = 150f;
        private const float BarFillInset = 26f;
        private const float PlateRight = -64f;
        private const float PlateWidth = 260f;
        private const float ArrowOffset = 28f;
        private static readonly Vector2 ArrowSize = new Vector2(56f, 60f);

        /// <summary>
        /// Меню целиком: Canvas (Screen Space Overlay, порядок 30) + CanvasScaler 1920×1080 + GraphicRaycaster + CanvasGroup.
        /// <paramref name="sprite"/> — спрайт по имени: просто имя — атлас Art/UI/Atlas, с папкой (Icons/Sword) — от Art/UI;
        /// null — плашки просто красятся цветом.
        /// Сборщик префаба передаёт спрайты из AssetDatabase.
        /// </summary>
        public static MainMenuView Build(Func<string, Sprite> sprite)
        {
            var go = new GameObject("MainMenu", typeof(RectTransform));
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 30;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>();
            var view = go.AddComponent<MainMenuView>();
            view.group = go.AddComponent<CanvasGroup>();
            var dim = UiFactory.Image(go.transform, "Dim", ScreenDim.Color, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            UiFactory.Stretch(dim.rectTransform);
            dim.raycastTarget = true; // мышь не кликает сквозь меню паузы
            dim.gameObject.SetActive(false);
            view.dim = dim.gameObject;

            // ---------------- главная страница: окно слева с кубиками, названием и кнопками
            var main = Sliced(go.transform, "MainPage", sprite, "Panel", new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(110, 50), new Vector2(640, 720), 1.05f, UiFactory.PanelColor);
            view.mainPage = main.gameObject;
            Picture(main.transform, "DiamondTop", sprite, "DiamondLarge", new Vector2(0.5f, 1), new Vector2(0, -6), 0.62f);
            Picture(main.transform, "DiamondBottom", sprite, "DiamondLarge", new Vector2(0.5f, 0), new Vector2(0, 6), 0.62f);
            // Иконка игры — меч и щит из иконок предметов (Art/UI/Icons/Sword).
            Picture(main.transform, "Emblem", sprite, "Icons/Sword", new Vector2(0.5f, 1), new Vector2(0, -122), 0.56f);
            view.title = UiFactory.Text(main.transform, "Title", "ChromaQube", 72, TextAnchor.MiddleCenter, TitleColor);
            view.title.fontStyle = FontStyles.Bold;
            Place(view.title.rectTransform, new Vector2(0.5f, 1), new Vector2(0, -228), new Vector2(600, 84));
            UiFactory.Outline(view.title);
            Picture(main.transform, "Divider", sprite, "Divider", new Vector2(0.5f, 1), new Vector2(0, -284), 1f);

            view.buttonsRoot = UiFactory.Rect(main.transform, "Buttons", new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -330), new Vector2(ButtonWidth, 400));
            view.buttonTemplate = BuildButton(view.buttonsRoot, sprite);
            view.buttonStep = ButtonHeight + 22f;

            // ---------------- настройки: окно пошире, строки «подпись — полоса — ‹ значение ›»
            var settings = Sliced(go.transform, "SettingsPage", sprite, "Panel", new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(110, 50), new Vector2(1000, 800), 1.05f, UiFactory.PanelColor);
            view.settingsPage = settings.gameObject;
            Picture(settings.transform, "DiamondTop", sprite, "DiamondLarge", new Vector2(0.5f, 1), new Vector2(0, -6), 0.62f);
            Picture(settings.transform, "DiamondBottom", sprite, "DiamondLarge", new Vector2(0.5f, 0), new Vector2(0, 6), 0.62f);
            view.settingsTitle = UiFactory.Text(settings.transform, "Title", "Настройки", 60, TextAnchor.MiddleLeft, TitleColor);
            view.settingsTitle.fontStyle = FontStyles.Bold;
            Place(view.settingsTitle.rectTransform, new Vector2(0, 1), new Vector2(84, -40), new Vector2(700, 80), new Vector2(0, 1));
            UiFactory.Outline(view.settingsTitle);
            Picture(settings.transform, "Divider", sprite, "Divider", new Vector2(0.5f, 1), new Vector2(0, -132), 1f);
            view.rowsRoot = UiFactory.Rect(settings.transform, "Rows", new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -166), new Vector2(RowWidth, 640));
            view.rowTemplate = BuildRow(view.rowsRoot, sprite);
            view.rowStep = RowHeight + 10f;
            settings.gameObject.SetActive(false);

            // ---------------- пауза: схема управления справа
            var controlsPanel = Sliced(go.transform, "ControlsPage", sprite, "Panel", new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-40, 0), new Vector2(1100, 940), 1.05f, UiFactory.PanelColor);
            view.controls = ControlsScheme.Build(go.transform, sprite, controlsPanel);
            controlsPanel.gameObject.SetActive(false);

            // ---------------- подсказка управления внизу
            // Нижней плашки подсказок управления нет (пользователь: лишняя): help / helpPlate пустые.
            return view;
        }

        /// <summary>Кнопка главной страницы: плашка, подпись по центру, ромбы по бокам у выбранной.</summary>
        private static MenuButton BuildButton(RectTransform parent, Func<string, Sprite> sprite)
        {
            var bg = Sliced(parent, "ButtonTemplate", sprite, "TitlePlate", new Vector2(0.5f, 1), new Vector2(0.5f, 1), Vector2.zero,
                new Vector2(ButtonWidth, ButtonHeight), 1f, new Color(0.3f, 0.24f, 0.36f, 0.95f));
            bg.raycastTarget = true;
            var label = UiFactory.Text(bg.transform, "Label", "Кнопка", 38, TextAnchor.MiddleCenter, SoftText);
            label.fontStyle = FontStyles.Bold;
            UiFactory.Stretch(label.rectTransform);
            label.rectTransform.offsetMin = new Vector2(60, 2);
            label.rectTransform.offsetMax = new Vector2(-60, 0);
            UiFactory.Outline(label);

            var marks = UiFactory.Rect(bg.transform, "SelectionMarks", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            Picture(marks, "Left", sprite, "DiamondSmall", new Vector2(0.5f, 0.5f), new Vector2(-ButtonWidth * 0.5f - 34f, 0), 0.6f);
            Picture(marks, "Right", sprite, "DiamondSmall", new Vector2(0.5f, 0.5f), new Vector2(ButtonWidth * 0.5f + 34f, 0), 0.6f);

            var button = bg.gameObject.AddComponent<MenuButton>();
            button.Setup(bg, label, null, null, null, null, marks.gameObject, null, null, bg.sprite, null, 1.06f);
            return button;
        }

        /// <summary>Строка настроек: карточка (выбранная — в золотой рамке), подпись слева, полоса громкости, ‹ значение › справа.</summary>
        private static MenuButton BuildRow(RectTransform parent, Func<string, Sprite> sprite)
        {
            var bg = Sliced(parent, "RowTemplate", sprite, "BonfireCard", new Vector2(0.5f, 1), new Vector2(0.5f, 1), Vector2.zero,
                new Vector2(RowWidth, RowHeight), 2.2f, new Color(0.26f, 0.22f, 0.3f, 0.95f));
            bg.raycastTarget = true;
            var label = UiFactory.Text(bg.transform, "Label", "Настройка", 30, TextAnchor.MiddleLeft, SoftText);
            label.fontStyle = FontStyles.Bold;
            Place(label.rectTransform, new Vector2(0, 0.5f), new Vector2(34, 0), new Vector2(360, RowHeight), new Vector2(0, 0.5f));

            // Полоса громкости — между подписью и значением.
            var bar = UiFactory.Rect(bg.transform, "Bar", new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(BarX, 0), new Vector2(BarWidth, 34));
            var frame = Sliced(bar, "Frame", sprite, "StaminaFrame", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(BarWidth, 34), 1.6f, new Color(0.15f, 0.12f, 0.18f, 1f));
            UiFactory.Stretch(frame.rectTransform);
            var fill = UiFactory.Image(bar, "Fill", TitleColor, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(BarWidth - BarFillInset, 18));
            fill.sprite = sprite("StaminaFillWhite");
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = (int)Image.OriginHorizontal.Left;
            fill.fillAmount = 1f;
            fill.raycastTarget = false;

            var plate = Sliced(bg.transform, "ValuePlate", sprite, "CaptionPlate", new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(PlateRight, 0),
                new Vector2(PlateWidth, 52), 1.25f, new Color(0.2f, 0.16f, 0.24f, 1f));
            var value = UiFactory.Text(plate.transform, "Value", "", 26, TextAnchor.MiddleCenter, UiFactory.TextColor);
            UiFactory.Stretch(value.rectTransform);
            value.rectTransform.offsetMin = new Vector2(34, 2);
            value.rectTransform.offsetMax = new Vector2(-34, 0);
            // Стрелки — снаружи плашки (на её концах свои ромбы), с зазором; зона попадания крупная, глиф по центру
            // своей геометрии (MenuArrow).
            var left = Arrow(plate.transform, "Left", "‹", new Vector2(0, 0.5f), new Vector2(-ArrowOffset, 0f));
            var right = Arrow(plate.transform, "Right", "›", new Vector2(1, 0.5f), new Vector2(ArrowOffset, 0f));

            var marks = UiFactory.Rect(bg.transform, "SelectionMarks", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            Picture(marks, "Left", sprite, "DiamondTiny", new Vector2(0.5f, 0.5f), new Vector2(-RowWidth * 0.5f, 0), 0.5f);
            Picture(marks, "Right", sprite, "DiamondTiny", new Vector2(0.5f, 0.5f), new Vector2(RowWidth * 0.5f, 0), 0.5f);

            var row = bg.gameObject.AddComponent<MenuButton>();
            row.Setup(bg, label, value, plate.gameObject, bar.gameObject, fill, marks.gameObject, left, right,
                sprite("BonfireCard"), sprite("BonfireCardSelected"), 1.015f);
            return row;
        }

        private static MenuArrow Arrow(Transform parent, string name, string glyph, Vector2 anchor, Vector2 pos)
        {
            var text = UiFactory.Text(parent, name, glyph, 44, TextAnchor.MiddleCenter, TitleColor);
            text.fontStyle = FontStyles.Bold;
            text.raycastTarget = true;
            text.verticalAlignment = VerticalAlignmentOptions.Geometry;
            Place(text.rectTransform, anchor, pos, ArrowSize, new Vector2(0.5f, 0.5f));
            return text.gameObject.AddComponent<MenuArrow>();
        }

        /// <summary>Картинка в родном размере × scale, пивот по центру (без спрайта — не рисуется).</summary>
        private static Image Picture(Transform parent, string name, Func<string, Sprite> sprite, string spriteName, Vector2 anchor, Vector2 pos, float scale)
        {
            var s = sprite(spriteName);
            var size = s != null ? s.rect.size * scale : Vector2.one * 24f;
            var image = UiFactory.Image(parent, name, Color.white, anchor, new Vector2(0.5f, 0.5f), pos, size);
            image.sprite = s;
            image.raycastTarget = false;
            image.enabled = s != null;
            return image;
        }

        /// <summary>9-slice плашка; multiplier — во сколько раз уменьшить бордеры. Без спрайта — заливка цветом <paramref name="fallback"/>.</summary>
        private static Image Sliced(Transform parent, string name, Func<string, Sprite> sprite, string spriteName, Vector2 anchor, Vector2 pivot,
            Vector2 pos, Vector2 size, float multiplier, Color fallback)
        {
            var s = sprite(spriteName);
            var image = UiFactory.Image(parent, name, s != null ? Color.white : fallback, anchor, pivot, pos, size);
            image.sprite = s;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = multiplier;
            image.raycastTarget = false;
            return image;
        }

        private static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size, Vector2? pivot = null)
        {
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = pivot ?? new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }
    }
}
