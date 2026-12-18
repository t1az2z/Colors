# ChromaQube — промпт для ChatGPT: концепт-арты всех локаций

**Как пользоваться.** Прикрепите к сообщению 8 скриншотов из `Docs/ConceptRefs` (список ниже), вставьте всё между линиями «НАЧАЛО ПРОМПТА» и «КОНЕЦ ПРОМПТА» и отправьте в ChatGPT одним сообщением (модель с генерацией картинок, лучше GPT-4o / GPT-5 с включёнными изображениями и Python). Дальше он сам по очереди сделает превью для каждой локации и соберёт из них PDF-документ.

- **Какие скриншоты прикрепить (именно в этом порядке, по ним и ссылается промпт):**
  1. `08_border_revealed_vs_closed.jpg` — граница раскрытого и серого мира
  2. `10_revealed_bonfire_close.jpg` — костёр крупно
  3. `05_closed_breakable_crates.jpg` — синие ящики в сером мире
  4. `12_revealed_breakable_crates.jpg` — те же ящики после раскрытия
  5. `04_closed_drawbridge_raised.jpg` — поднятый мост в сером мире
  6. `14_revealed_drawbridge_lowered.jpg` — опущенный мост после раскрытия
  7. `17_revealed_castle_yard.jpg` — раскрытые руины замка
  8. `21_revealed_world_wide.jpg` — общий план острова
  Если ChatGPT не примет 8 картинок за раз, оставьте 1, 2, 4, 6 и 7.
- Промпт на английском: генератор картинок понимает его точнее. Названия локаций оставлены как в игре.
- ChatGPT рисует только одну картинку за ответ, поэтому работа идёт раундами. Первый ответ — Tutor. Дальше на каждое ваше `next` он рисует следующую локацию (всего 11 картинок), а после последней собирает PDF, где на обложке сетка-превью из всех картинок. Писать описания заново не нужно, только `next`.
- Если какая-то картинка не понравилась, напишите, например, `Redo #5 Cemetery: darker, more crypts`, а потом `Rebuild the PDF`.
- Источники: скриншоты Docs/ConceptRefs, GDD.html (сюжет, стиль, камера), Docs/WorldMap.html (локации, оружие, проходы), Docs/WorldOrganic.html (форма и высоты), решения по раскрытию мира и замковым моделям.

---------------------------------------- НАЧАЛО ПРОМПТА ----------------------------------------

```
You are the concept artist and art director for "ChromaQube", an isometric action-RPG / metroidvania. Your job in this conversation: generate one concept preview image for EACH location listed below, one after another, with no questions to me, and then assemble all of them into a single illustrated PDF document ("ChromaQube — Location Concepts"). Do not ask me to approve intermediate steps. Do not ask clarifying questions; if something is open, make a tasteful choice that fits the style bible and note it in the PDF.

=====================================================================
0. ATTACHED REFERENCE SCREENSHOTS — the real in-game look (read first)
=====================================================================
I attached in-engine screenshots of our current vertical slice. They show the ACTUAL art style, materials, lighting and camera of the game. Your concepts must look like the same game: same materials, same proportions, same colour temperature, same camera. Treat them as the source of truth for LOOK; the briefs below are the source of truth for LAYOUT and CONTENT (the slice is a small test island in the sea, the real world is different — see section 4).
- Ref 1 (border): the grey layer vs the revealed layer side by side, with the ragged edge between them.
- Ref 2 (campfire): the save-point campfire close up.
- Ref 3 + Ref 4 (crates): blue breakable crate stacks in the grey world and after colour returns.
- Ref 5 + Ref 6 (drawbridge): a raised drawbridge in the grey world and the same kind of bridge lowered after reveal.
- Ref 7 (castle yard): revealed ruins — walls, slabs, grass, barrels, ivy.
- Ref 8 (overview): the whole slice island from far away.
What to copy from the refs:
- Grey layer: cool lavender-grey / off-white blocks with thin grid seams on every 1 m block, soft grime streaks running down from the top edges of walls, light chips; white fences and props as plain grey shapes; water stays bright turquoise with white foam highlights.
- Revealed layer: large warm pinkish-beige stone floor slabs (one slab per block, irregular cracked shapes) scattered with small grey pebbles; walls of dark slate-blue / purple-grey brick masonry with bevelled edges; tall, lush, bright yellow-green stylised grass in clumps; small red flowers and pale mushrooms; wooden barrels with moss lids; autumn-orange and red trees and ivy; patches of brown earth.
- The ragged reveal edge: colour does not fade softly — it ends in a torn, irregular outline over the grey blocks, like paint or burnt paper.
- Lighting: soft warm sun from the upper left, saturated but gentle colours, slightly bloomy, subtle depth-of-field blur in the far distance, purple-tinted shadows.
- Gameplay objects stay readable in both layers: blue crates are open slatted crate stacks; the drawbridge has a wooden plank deck, dark wooden posts and red chains with red cogwheels (the red parts stay red even in the grey world).
- IGNORE the small orange and green cubes in the refs (temporary enemy placeholders) and the island-in-the-sea layout.

=====================================================================
1. WORKFLOW (follow exactly)
=====================================================================
Step 1. Study the attached reference screenshots (section 0) and read the whole brief. Internally lock the STYLE BIBLE (section 3) so every image looks like the same game as the refs.
Step 2. IMPORTANT: the image tool makes only ONE image per reply. So work in rounds; I will answer every round with just "next".
  Order (one image per round, 3:2 landscape, 1536x1024): #1 Tutor, #2 Hub (White Tower), #3 River, #4 Old castle, #5 Cemetery, #6 Colliseum, #7 Church, #8 Bell Tower, #9 New castle, #10 Secret location (The Sorting Station), #11 World overview.
  Every image must match the style of #1 exactly (same camera, light, hero, block scale).
  End EVERY round with exactly one line: "#N <Name> done. Type next for #N+1 <Name>." Write nothing else, ask nothing.
  When I type "next", immediately generate the next image. Keep the style locked across all rounds.
  After the last image, go straight to Step 3 in the same or the next round (if I type "next" again, build the PDF).
Step 3. When all 11 images exist, use Python to build ONE PDF (A4 landscape or 16:9 pages):
  - Cover page: title "ChromaQube — Location Concepts", subtitle "Isometric cubic world · colour is the key", a 4x3 contact sheet of all 11 images built by Python (thumbnails with numbers 1–11 and names under them).
  - One page per location: the image large (top ~70% of the page), below it the location name, its role in the game, mood, key landmarks, colour gates, and 1–2 lines "Artist notes" (choices you made).
  - A "Visual style" page right after the cover: a short illustrated summary of the style bible (camera, cubic geometry, light, the returning-colour wave, colour gates, campfire, what to avoid), using crops from your images as examples.
  - A palette page: swatches with hex codes from section 3.4 and the weapon colour wheel (section 3.5).
  - Last page: the World overview image with a simple labelled legend of where each location sits.
  Give me the PDF as a downloadable file named ChromaQube_Location_Concepts.pdf. Also offer the images as a ZIP.
Step 4. In the final message list any location where you deviated from the brief.

=====================================================================
2. THE GAME IN SHORT (context for mood)
=====================================================================
- A fictional world where every character is a geometric shape. It is a quiet dystopia: a villain drains colour (and with it, life) out of the world, leaving it pale grey-white. Only the villain's servants and his castle still have colour. Shapes live in a strict hierarchy; cubes are at the bottom.
- The hero is an ordinary small grey cube that fell out of a giant "sorting station" (like a children's wooden shape-sorter puzzle: grey shapes fall in from above, each drops into its slot and flies off through pipes; rejects go to a dump). Where the hero lands, a circle of colour blooms.
- The hero travels through locations and gives colour back to them. The villain is a GOLDEN cube on a throne in New castle.
- Storytelling is sparse and mysterious, like a melancholic dark-fantasy game: ruins, silence, a few strange NPCs. Mood overall: calm, lonely, beautiful, a bit sad, with bursts of saturated colour.

=====================================================================
3. STYLE BIBLE (identical in every image)
=====================================================================
3.1 Camera
- Classic isometric view: camera pitched ~35° down, rotated 45° to the grid, very low perspective (telephoto, near-orthographic). No fisheye, no low angles, no first-person, no top-down map.
- The frame shows a playable chunk of the location, roughly 30–40 blocks across, like a beautiful in-game screenshot / diorama. Show ground, walls, ledges and paths clearly enough to read where the player could walk and jump.

3.2 World geometry
- The world has TWO layers.
  (a) Grey layer (the drained world): the TERRAIN is built from 1x1x1 m blocks on a strict grid — terraces, cliffs, steps, ramps, walls. Clean, smooth, matte, not Minecraft. Natural shapes (riverbanks, cliffs, hills) are organic silhouettes made of stacked blocks — ragged edges, no perfect rectangles. Anything that will later become a prop (tree, rock, fence) is a plain grey block placeholder or a bare grey trunk here.
  (b) Revealed layer (colour returned): the terrain keeps its block-grid shape, but block tops get painted surfaces (grass, dirt, stone slabs, cobble) and sides get stone/earth. On top of it appear stylised LOW-POLY models that are NOT cubes and NOT voxels: trees with faceted low-poly crowns, bushes, dense low-poly grass tufts 0.25–0.6 m tall, flowers, faceted rocks and boulders, fences, barrels, ivy and moss. Built architecture (castles, church, crypts, tower) is low-poly chunky block masonry with soft bevels, chips and stone texture, roughly aligned to the grid.
  Do NOT make trees, grass or rocks out of little cubes.
- Base material of the grey layer: matte off-white with a faint cool lavender-grey tint and 1 m grid seams, exactly like the refs. No logos, no text, no UI.
- Soft warm directional sunlight from the upper left, clear readable purple-tinted shadows and gentle ambient occlusion, so every step and ledge reads even without colour. Light haze and slight blur toward the distance (as in the refs).

3.3 "Colour returning" — the key visual idea of every image
- Each location image shows the moment colour is coming back: around a small campfire (save point) a soft circular wave of colour spreads over the blocks. Inside the wave: the revealed layer from 3.2(b), as in the refs — pinkish-beige stone slabs, dark slate brick walls, lush yellow-green grass, red flowers, autumn-orange trees and ivy, warm wood. Outside the wave: the grey layer from 3.2(a), pale grey-white blocks with subtle worn "test-panel" seams and streaks, no plants.
- Roughly 40–60% of the frame coloured, the rest still grey-white. The border of the wave is a torn, ragged outline like in Ref 1.
- Exception: New castle is fully, richly coloured from the start (see #9).

3.4 Palette
- Grey layer (sample the refs; approx.): off-white #E9E8EE, lavender grey #C9C7D6, shadow #9C99B0.
- Revealed layer (sample the refs; approx.): stone slabs #C9A08E, brick walls #4A4A63, grass #9CC83C, earth #9A5A32, autumn foliage #E07A1F, wood #6B4A30, water #3FB4D8.
- Weapon / gate colours (pure, saturated, flat, no gradients): Blue #2F6BFF, Yellow #FFD21F, Green #2FBF5A, Violet/lilac #9B6BFF, Orange #FF8A1F, Red #E8333A. Villain gold #E6B84A with a metallic sheen.
- Colour gates (barriers) are solid objects painted in one pure gate colour (like the blue crates and red chains in the refs) and stay coloured in both layers, so they always read as gameplay.

3.5 Weapons and the colour wheel (colour = key + damage)
- Sword & Shield — blue (melee). Opens BLUE wooden crates stacked in passages.
- Daggers — yellow, poison (melee). Let the hero climb sheer walls along marked YELLOW climbing tracks / notches.
- Shuanggou (twin hook-swords) — green (mid range). The hero swings across chasms on hanging GREEN rings.
- Staff (long pole) — violet (mid range). Used as a pole for a VIOLET-marked raft at a wooden pier.
- Censer — orange fire on a chain (semi-ranged). Burns ORANGE thorny bramble and lights dark zones.
- Shotgun — red (semi-ranged). Snaps the chains of raised RED drawbridges.
- Opposite colours on the wheel deal the most damage: blue↔orange, green↔red, yellow↔violet.
- Weapons lie on small stone pedestals, glowing in their colour.

3.6 Characters (always tiny, for scale)
- Hero: a 1x1x1 m soft-cornered light-grey cube with NO arms, NO legs, NO head and no face (just a cube; the weapon floats/is held at its side), holding a small coloured weapon; standing slightly bent as if mid-step. Include the hero in every location image, small, near the campfire or on the main path, so the scale (1 cube = 1 block) is obvious.
- NO enemies in these images. Enemy designs are not decided yet and will be made separately; keep the locations empty of monsters (the only living things are the hero and, in the Hub, NPCs).
- NPCs (Hub, the Colliseum merchant, the Old castle blacksmith): pale geometric shapes with a single coloured accessory (apron, hood, lantern).

3.7 Campfires (save points)
- As in Ref 2: a ring of dark grey stone cubes with a chunky, blocky yellow-orange flame made of small cubes and rising orange ember-cubes; around it a scorched orange earth patch inside a circle of tall bright grass and a few red flowers. One per image.

3.8 Do NOT
- No text, letters, numbers, UI, HUD, watermarks, logos in the images.
- No realistic humans or animals, no faces on the world, no gore.
- No glossy plastic look, no neon cyberpunk, no lens flares, no heavy depth of field, no painterly blur. Clean, crisp, stylised, slightly toy-like but melancholic.
- Do not copy the look of any existing game, film or franchise.

=====================================================================
4. WORLD LAYOUT (for consistency and for image #11)
=====================================================================
- The Hub is in the centre: a round plateau with the White Tower, visible from everywhere. Locations wrap around the Hub like orange slices, separated by terrain (cliffs, water, gorges), not by walls.
- Height rises from south-west (low) to north-east (high): River in the lowland (height ~3 blocks) → Church on a small hill behind the river (~8) → Tutor slightly below the Hub (~10–12) → Hub (~14) → Old castle on a hill (16–22) → Cemetery on a high plateau (22–26) → Colliseum on a cliff above it (~30) → Bell Tower (to ~40) → New castle, the summit of the world (throne ~48, spire much higher).
- Directions: Tutor west of the Hub; River curls like a horseshoe around the Hub's south-west corner; Church west, across the river; Cemetery north; Colliseum on the north-west cliff edge of the Cemetery; Bell Tower in the dark north-east corner of the Cemetery; Old castle east; New castle north-east, beyond a gorge, reached by a red drawbridge.
- The two landmarks you can see from almost anywhere: the White Tower (Hub) and the Bell Tower. The spire of New castle glints gold on the horizon.

=====================================================================
5. LOCATIONS (one image each)
=====================================================================

#1 TUTOR — the landing place
- Role: first location; the hero falls here from the sorting machine and finds the Sword & Shield.
- Mood: quiet, empty, morning light, a fresh start; slightly lower than the Hub.
- Landmarks: a small crater/landing spot with a perfect CIRCLE of restored colour around it (grass, flowers) in an otherwise grey-white field of blocks; a low stone pedestal with the blue sword and shield; faint engraved pictograms on the white floor (simple arrows/ shapes, no letters).
- Colour gates: a stack of BLUE wooden crates blocking the exit path up to the Hub; high on a cliff, a row of GREEN rings that cannot be reached yet (a secret beyond them).
- Show: the hero next to the landing circle, the campfire nearby.

#2 HUB — the White Tower
- Role: central safe area; NPCs the hero rescues appear here (Alchemist first: she raises max health and energy).
- Mood: calm, open, windy plateau with wide views; sanctuary in a bleached world.
- Landmarks: a round plateau with cliff edges; in the centre a tall slender WHITE TOWER (the main landmark of the whole game); a little alchemist's stall with glass flasks; a campfire at the tower's foot; distant views of the castle hill to the east and the river lowland to the south-west.
- Colour gates: BLUE crates at the path down to the river (south); a heavy iron-bound door with a lock to the north (Cemetery); a raised RED drawbridge visible on the north-east; an open gateway east toward the Old castle courtyard.

#3 RIVER — the lowland horseshoe
- Role: the Daggers lie deep in this river gorge.
- Mood: cool, damp, quiet water sounds, mist over the water; lowest point of the world.
- Landmarks: a river curving in a horseshoe through a gorge of stepped block cliffs; a long ramp descending from the Hub; a rocky path along the cliff; a waterfall; on the far (west) bank the hill with the Church; a small wooden pier with a raft; reeds and wet stones.
- Colour gates: a row of GREEN rings hanging over the water toward the Church bank; a VIOLET-marked raft at the pier (needs the staff pole); an ORANGE thorny bramble blocking a side passage in the shortcut back up to the Hub; a yellow-glowing pedestal with the Daggers on a ledge.

#4 OLD CASTLE — the ruined castle hill
- Role: blacksmith (weapon upgrades), the key to the Cemetery, view of the red bridge to New castle.
- Mood: abandoned grandeur, warm afternoon light, moss and autumn ivy on chunky stone.
- Landmarks: a sloping courtyard open from the Hub; massive bevelled block walls, arches, columns, stairs, a gallery, a keep and a bridgehead tower at the top; a blacksmith's forge with a glowing anvil behind the wall; barrels and crates.
- Colour gates: a sheer inner wall with YELLOW climbing tracks (daggers); a huge raised RED drawbridge on chains across a gorge toward the distant gold-tinted New castle; a ledge with GREEN rings seen from below.
- Stone colour: neutral warm grey (not pink or purple).

#5 CEMETERY — the terraced plateau
- Role: the Shuanggou (green hook-swords) are here; the far part is dark and overgrown.
- Mood: still, foggy, silent, cool light, eerie but beautiful.
- Landmarks: an iron gate, then terraces of crypt alleys of stone tombs and small mausoleums, a square with an ossuary, a small chapel at the top; leaning gravestones; dead trees; the Bell Tower rising in the dark corner in the background.
- Colour gates: a wall of ORANGE thorny bramble and a zone of deep darkness toward the Bell Tower; a raised RED drawbridge leading to a secret; YELLOW climbing tracks up the cliff toward the Colliseum; the green Shuanggou on a pedestal.

#6 COLLISEUM — the arena on the cliff
- Role: optional location; the arena prize is the Staff; a merchant opens here.
- Mood: dramatic, sunny and wind-swept, ancient and grand, a little ominous.
- Landmarks: an oval arena of stepped stone tiers on top of a cliff high above the Cemetery; broken columns; sand-coloured floor blocks; a merchant's tent with cloth awnings at the entrance; an elevator platform going down to the Cemetery.
- Colour gates: the VIOLET staff on a pedestal in the middle of the arena; empty stone stands around the arena.

#7 CHURCH — across the river
- Role: the Censer (orange fire on a chain) and a boss.
- Mood: solemn, hushed, shafts of light through high windows, sacred and decayed.
- Landmarks: a small hill beyond the river with a path climbing from a pier to a stone church of bevelled blocks with a tall nave and broken stained-glass windows (abstract colour shapes, no figures); a waterfall path behind the church leading down to the river; candles.
- Colour gates: GREEN rings arriving from the river side; the raft landing at the pier; a wall of ORANGE thorny bramble at the back exit; the orange Censer glowing on an altar-like pedestal.

#8 BELL TOWER — the dark corner
- Role: the Shotgun (red) lies here; reachable only with the Censer's light.
- Mood: DARK. Night-like pocket of the world; the only light comes from the hero's orange censer flame and a few embers; silhouettes, deep shadows, cold blue moonlight edges.
- Landmarks: a tall stone bell tower rising to the top of the frame, a huge bell visible in its open belfry; burned remains of bramble; a long viaduct with ramps descending toward the Hub; a balcony with green rings leading toward the Old castle.
- Colour gates: a raised RED drawbridge at the foot of the tower; the red Shotgun on a pedestal glowing faintly.

#9 NEW CASTLE — the summit, the villain's seat
- Role: final location, final boss: the GOLDEN cube on his throne.
- Mood: the ONLY place that is fully, almost aggressively colourful from the start (the villain hoarded all the colour). Rich saturated banners and tiles in all six wheel colours, accented with gold; grand, cold, oppressive beauty.
- Landmarks: the lowered red drawbridge arriving from the Old castle across a deep gorge; a courtyard; a serpentine climb up a mountain of block walls; at the top a throne hall with a golden throne and a very tall golden spire piercing the clouds; colourful banners and statues of geometric shapes.
- Colour gates: the red bridge behind the hero; no grey zone here — instead show the contrast with the pale grey world far below.

#10 SECRET LOCATION — The Sorting Station
- Role: hidden ending. Three secret keys are hidden in the Tutor (beyond green rings), on the River (reached by raft) and in the Cemetery (beyond a red bridge). With them, a secret passage in New castle leads to a hidden boss: the giant Sorting Station that pulls colour out of the world and out of the shapes it sorts.
- Mood: industrial, uncanny, enormous; dim interior light, grey shapes raining down.
- Landmarks: a colossal machine that looks like a children's wooden shape-sorter puzzle — a frame with slots for circle, triangle, square, oval, pentagon, star, cross, flower; grey shapes falling from above into slots and flying away through big pipes; one huge pipe leading to a dump of rejected grey shapes; thin streams of colour being sucked from the shapes into the machine's core.
- Show the tiny hero cube in the foreground facing it.

#11 WORLD OVERVIEW
- One isometric diorama of the whole world as an island of stepped block terrain, following section 4 (Hub with White Tower in the centre, river horseshoe south-west, church hill west, tutor west, cemetery plateau north with colliseum and bell tower, old castle hill east, new castle summit north-east beyond a gorge with a red drawbridge). The world is mostly pale grey-white with a few patches of restored colour; New castle is colourful and golden. No labels inside the image (the legend goes in the PDF).

=====================================================================
6. QUALITY CHECK before each image
=====================================================================
- Same camera angle, same light direction, same hero cube, same 1-block grid scale in every image.
- The colour gates of that location are visible and clearly read as solid single-colour gameplay objects, as in the refs.
- There is a campfire like Ref 2 and a visible wave of returning colour with a ragged edge (except New castle).
- Materials and colours match the attached refs.
- No text in the image.

Start now with #1 Tutor.
```

----------------------------------------- КОНЕЦ ПРОМПТА -----------------------------------------
