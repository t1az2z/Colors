# ChromaQube — промпт для ChatGPT: текстуры земли по локациям

**Зачем.** В игре сейчас стоят плейсхолдеры, которые я нарисовал кодом. Этот промпт делает настоящие текстуры им на замену.

**Проще всего — одним файлом:** `Docs/SurfacePrompts_ChatGPT.pdf`, тот же промпт со встроенными картинками, по странице на текстуру. Пересобрать после правки списка ниже: `python Tools/Art/make_surface_prompt_pdf.py`. Дальше — вариант вставкой текста.

**Как пользоваться**

1. Прикрепите к сообщению концепты нужных локаций из `Docs/LocationVisuals` (для прототипа — `02_Hub_White_Tower.jpg` и `05_Cemetery.jpg`).
2. Вставьте всё между линиями «НАЧАЛО ПРОМПТА» и «КОНЕЦ ПРОМПТА» одним сообщением. Промпт на английском: генератор картинок понимает его точнее.
3. ChatGPT рисует по одной текстуре за ответ. На каждое ваше `next` он переходит к следующей. Чтобы перерисовать текущую, напишите, например, `redo, smaller stones`.
4. Начните с первых девяти: они нужны прототипу Хаб ↔ Кладбище. Остальные восемь — для следующих этапов.
5. Сохраните PNG под именем из таблицы и пришлите мне или положите в `Assets/Game/Art/Textures`. Имя совпадает с плейсхолдером, поэтому настоящая текстура заменит его сама после упаковки (`python Tools/Art/make_surface_textures.py --pack`).

Карта высот отдельно не нужна: если в PNG нет прозрачности, высотой считается яркость. Поэтому в промпте швы и щели просятся темнее камня. Бесшовность генератор держит не всегда, стыки я проверю и поправлю при упаковке.

| № | Файл | Локация | Где лежит |
|---|---|---|---|
| 1 | `hub_slab.png` | Хаб | плиты (верх) |
| 2 | `hub_cobble.png` | Хаб | брусчатка (верх) |
| 3 | `hub_limestone.png` | Хаб | бока блоков |
| 4 | `hub_grass.png` | Хаб | земля под травой |
| 5 | `cem_slate.png` | Кладбище | плиты (верх) |
| 6 | `cem_cobble.png` | Кладбище | брусчатка (верх) |
| 7 | `cem_brick.png` | Кладбище | бока блоков |
| 8 | `cem_dirt.png` | Кладбище | земля (верх) |
| 9 | `cem_grass.png` | Кладбище | земля под травой |
| 10 | `river_slate.png` | Река | плиты (верх) |
| 11 | `river_path.png` | Река | тропа (верх) |
| 12 | `oldcastle_sandstone.png` | Старый замок | плиты (верх) |
| 13 | `colliseum_limestone.png` | Колизей | плиты (верх) |
| 14 | `colliseum_sand.png` | Колизей | песок арены (верх) |
| 15 | `red_brick.png` | Церковь, Колокольня | кирпич |
| 16 | `newcastle_marble.png` | Новый замок | мрамор (верх) |
| 17 | `tutor_terracotta.png` | Туториал | плитка (верх) |

---------- НАЧАЛО ПРОМПТА ----------

You are making a set of seamless ground textures for ChromaQube, a stylized isometric action RPG where the world is built from 1x1 cubes. The attached images are concept art of the locations: take the colours and mood from them, not the lighting.

Rules for EVERY texture:
- Square 1024x1024 PNG, fully opaque.
- Seamlessly tileable on all four sides. Slabs, bricks and joints must line up across opposite edges.
- Flat orthographic view, perpendicular to the surface. No perspective, no horizon.
- Albedo only: even, neutral light. No cast shadows, no sun direction, no highlights, no vignette, no fog. The game adds its own light.
- Stylized hand-painted look with clean readable shapes and soft edges, in the spirit of the concept art. Not photorealistic, no noise or grain.
- Joints, gaps and cracks are always DARKER than the stone around them, because brightness is used as height.
- Even density: no single eye-catching detail, because the texture repeats many times.
- Keep the average colour close to the listed palette. Do not make it greyer or more saturated.
- No text, no watermark, no border, no objects, no plants standing up.
- One tile covers an area of about 4x4 metres; the player character is a 1x1 metre cube, so keep the shapes large.

Work in rounds. Generate exactly ONE texture per reply, starting with number 1. Under the image write its file name and nothing else. When I write "next", make the next one. When I write "redo" with a comment, remake the current one. After each image check that the opposite edges match, and fix it if they do not.

The list:

1. hub_slab.png: large square pale pink stone slabs, 4 x 4 slabs across the tile, softly rounded worn edges, thin slightly darker rose joints, a few hairline cracks. Palette: #DE9290, #F0AEA8, joints #A8706C.
2. hub_cobble.png: rounded irregular cobblestones in dusty pink and salmon, packed tightly, darker rose gaps. Palette: #D48C82, #EDB0A2, gaps #A8706C.
3. hub_limestone.png: warm cream limestone masonry seen straight on, 4 rows of long blocks in running bond, chipped edges. Palette: #D9BC9E, #EED6BC.
4. hub_grass.png: dry golden autumn turf with short trampled blades and tiny fallen petals. Palette: #9A8A34, #C8A848, #E8C868.
5. cem_slate.png: dark blue-violet slate slabs, 4 x 4 slabs across the tile, deep dark joints, cracked corners, a little moss in the joints. Palette: #3C4060, #575C7C, joints #1E2030.
6. cem_cobble.png: old dark indigo cobblestones, uneven and rounded, very dark damp gaps. Palette: #363A54, #50567A, gaps #1E2030.
7. cem_brick.png: weathered purple-grey stone masonry seen straight on, 4 rows of long blocks in running bond, dark mortar, chipped edges. Palette: #4A4664, #6C6688.
8. cem_dirt.png: dark cold graveyard soil with small embedded pebbles and thin roots. Palette: #3A322E, #564A42, pebbles #6E665E.
9. cem_grass.png: dark olive, slightly bluish withered turf, short flattened blades. Palette: #3E4A34, #5E6A48, #7C8A5C.
10. river_slate.png: grey-green river slate slabs, 4 x 4 slabs across the tile, some slabs covered with bright moss. Palette: #5A6250, #7E8670, moss #6E8A3E.
11. river_path.png: warm golden sandy footpath with small smooth pebbles. Palette: #C89C58, #E6C082, #F2DCAE.
12. oldcastle_sandstone.png: sunlit ochre sandstone slabs, 4 x 4 slabs across the tile, cracked and worn. Palette: #C08C54, #E2B47C.
13. colliseum_limestone.png: pale lilac-white limestone slabs, 4 x 4 slabs across the tile, cracks and chips. Palette: #BEB2C8, #DCD2E0.
14. colliseum_sand.png: fine peach arena sand with soft raked ripples and tiny grains. Palette: #D88E68, #F2B894, #F8D0B0.
15. red_brick.png: dark red brick masonry, 8 rows of bricks in running bond, 4 bricks per row, dark mortar, slightly damp. Palette: #6E3428, #A05444.
16. newcastle_marble.png: polished black marble slabs, 2 x 2 slabs across the tile, thin gold veins. Palette: #1E1B1E, #34303A, veins #D8B25A.
17. tutor_terracotta.png: terracotta paving bricks in a 90-degree herringbone pattern aligned to the tile grid. Palette: #B06A48, #DC9A70.

Start with number 1.

---------- КОНЕЦ ПРОМПТА ----------
