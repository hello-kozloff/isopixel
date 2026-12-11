# Project Zomboid camera and visibility references (M7.5)

Reference research for the engine's CharacterVisibility and BuildingInteriors modules (see docs/ARCHITECTURE.md). Isopixel is an engine, not a Project Zomboid clone: these images document a genre convention, the art and rules of the engine stay original.

Research set behind docs/history/prototype/plans/M7.5-visibility-camera.md. The images belong to their authors (The Indie Stone, mod authors, players) and are NOT kept in git: `eng/fetch-pz-refs.sh` downloads them into `docs/research/pz-camera/img/` (ignored by git). Only this manifest is versioned.

Usage: `eng/fetch-pz-refs.sh` (skips files that already exist; i.redd.it may answer 429 when hit too often, rerun later).

Files are named `NN.<ext>` after the row number below.

## Situation mapping (PZ vs Isopixel before M7.5)

| Ситуация | PZ | Isopixel сейчас | Разрыв |
|---|---|---|---|
| Внутри, 1 этаж | Стены S/E между камерой и комнатой игрока (плюс видимые комнаты в 1.5 клетки впереди) срезаны до щиколотки, концы закруглены. Стена режется, если клетка до 3 диагоналей за ней принадлежит такой комнате | Одна замкнутая комната (радиус 24), фронт-стены дизерятся до 31% | Шум вместо среза; открытые и большие комнаты выключают фичу |
| За зданием | Collapse здания, чьи этажи накрывают проекцию игрока (+3,+3 на уровень): стены в огрызки, верх скрыт | Круг 160 px у груди | Видно только игрока |
| Улица | Соседние крыши на месте, режется только мешающее здание | Всё цельное плюс круг | Южные дома закрывают улицу |
| Верхний этаж | Верх скрыт только у своего здания, нижний уровень затемнён x0.85 | Глобальный cut: у всех зданий нет этажей выше игрока | Соседи обрезаны, глубины нет |
| Лестница | Верхний этаж появляется по прибытии | Целый Level, ок | Сохранить |
| NPC | LOS: canSee (конус 144 градуса, круг 3.5 клетки), seen-память, fade альфы | Снаружи все под крышей скрыты, pop без fade | Нельзя увидеть через дверь, нет конуса и тумана |
| Окна | Прозрачны для LOS; peek у окна срезает стену | Окон нет | Нет информации снаружи |
| Мелкие окклюдеры | Маленький stencil у игрока (+курсор при прицеливании), alpha 0.25..0.66 | Один большой круг на всё | Радиус и правило не те |
| Камера | Жёсткий follow с Y-сдвигом, aim-pan к курсору (dead zone min(w,h)/3) | Exp follow, integer zoom | Нет взгляда вперёд и к курсору |

## Images (35 URLs, all answered HTTP 200 during research)

Ситуации: 1 внутри 1 этаж; 2 за зданием (stencil); 3 верхний этаж; 4 улица / перед домом; 5 большое здание; 6 деревья; 7 LOS / конус / ночь; 8 окна и двери; 9 изменения B42. V = картинку смотрели, C = описание по подписи.
Скачивание: старые `/blog/wp-content/uploads/` редиректят на `/blog/content/uploads/`; imgur отдаёт картинку только curl/wget; pzfans .webp приходит как octet-stream; i.redd.it может отвечать 429 при частых запросах.

| # | URL | Сит. | Что показано | Источник |
|---|---|---|---|---|
|1|https://projectzomboid.com/blog/content/uploads/2017/07/cutaway.jpg|1|V. Концепт 2017: стена изгибается вниз до огрызка на уровне щиколотки|store.steampowered.com/news/app/108600/view/2564086801875117035|
|2|https://projectzomboid.com/blog/content/uploads/2017/06/Wall-Tile-Transitions.jpg|1|V. Схема стен W и N: целая, переходы t1/t2, срез|.../view/2564086801851574979|
|3|https://i.imgur.com/1y7g3qh.jpg|1|C. Первый шейдерный срез в движке (2018), стены до щиколотки|.../view/2416641943173574462|
|4|https://i.imgur.com/qxPRTU0.gif|1|C. WIP: передние стены до плинтуса, скруглённые углы поднимаются к полной высоте|.../view/2417771014049114514|
|5|https://i.ytimg.com/vi/QevqmPi_Jv8/maxresdefault.jpg|1|V. B40, дождь: крыша снята, передних стен нет, dither-кромка stencil на наружной стене|Nightzedding (видео)|
|6|https://i.ytimg.com/vi/2RLZrfTJ0bg/maxresdefault.jpg|1,7,9|V. B42: крыша скрыта, S/E стены срезаны до пола, полупрозрачная дверь, чёрные тени LOS от стен|.../view/5124582150157099395|
|7|https://raw.githubusercontent.com/armakupub/PeekAView/main/screenshots/3_stairs_collage.jpg|1,3|V. 42.21, половины OFF = ваниль: огрызки стен со скруглёнными концами, верхний этаж не рисуется во время подъёма|github.com/armakupub/PeekAView|
|8|https://pzfans.com/static/uploads/walls-fade/wall-fade-rule.webp|1,4|V. Снаружи крыша и все стены; в гостиной её S/E стены огрызки; в спальне падают её стены, стены гостиной возвращаются|pzfans.com/project-zomboid-walls-not-disappearing/|
|9|https://clan.akamai.steamstatic.com/images/4460946/c32100af5936a5236c5c7d00c682c88471d3ac4d.png|1,9|V. Одна гостиная со срезом: B41, B42 с лампой, B42 с лампами и светом|.../view/5742731639330713339|
|10|https://i.imgur.com/bXt79Qq.png|2|C. 2018 Sims-style срез С dither-кругом вокруг игрока|.../view/3244179105160441376|
|11|https://i.imgur.com/NBZ4x0m.png|2|C. Та же сцена БЕЗ круга|там же|
|12|https://i.ytimg.com/vi/0Jds8yeTvxs/maxresdefault.jpg|2,5|V. B40, склад у лестницы: прозрачная зона stencil вокруг игрока|Nightzedding (видео)|
|13|https://i.redd.it/gj0p0n8ls7gh1.png|2,4|V. 42.20: здание между камерой и игровой зоной с целой крышей, зомби наполовину закрыт|reddit.com/r/projectzomboid/comments/1va5ft0|
|14|https://projectzomboid.com/blog/content/uploads/2017/06/deffothisone.png|4|V. B38 улица: магазины и соседние крыши на месте, тёмные пятна невидимых зон|.../view/1904307386969986121|
|15|https://i.ytimg.com/vi/jvlOiAdgPE0/maxresdefault.jpg|4|V. B38.4 улица West Point: ближние крыши видны, вне видимости затемнено|House of Fuels (видео)|
|16|https://raw.githubusercontent.com/armakupub/PeekAView/main/screenshots/1_wall_comparison.jpg|4,6|V. 42.21 ваниль слева: игрок на улице, здания цельные с крышами, дерево у игрока с dither-кроной|github PeekAView|
|17|https://projectzomboid.com/blog/content/uploads/2017/11/a.jpg|4,8|V. 2017 тест culling с тротуара: тёмная плоская крыша, окна с пустыми интерьерами|.../view/2140760316591170030|
|18|https://projectzomboid.com/blog/content/uploads/2017/11/ChrisWafter.jpg|3|V. Игрок на верхнем этаже; нижний уровень нарисован и затемнён|.../view/2163281492520527858|
|19|https://images.steamusercontent.com/ugc/1840279622917893457/997A31A881135339C83D55675B5BC859A38513BD/|3,7|V. B41 ночь, 2 этаж склада: передние стены срезаны, остальное тёмно-синее|steamcommunity.com/app/108600/discussions/6/3198114775611781426/|
|20|https://i.redd.it/m368hepw4fih1.png|3,6|V. 42.20, 2 этаж магазина: передние стены срезаны, улица внизу видна, кроны dither-контуром|reddit .../comments/1vk246n|
|21|https://i.ytimg.com/vi/sagb4sDQzJU/maxresdefault.jpg|5,7,9|V. B42 ресторан: здание вскрыто целиком, все комнаты видны, лучи LOS из дверей|.../view/5124582150157099395|
|22|https://i.ytimg.com/vi/9_0TiPQ-JQA/maxresdefault.jpg|5,7,9|V. B42 коридор школы: боковые комнаты и невидимые зоны чёрные|.../view/4235074931848019501|
|23|https://i.imgur.com/Zvcen1x.jpeg|5,7|C. B41 полицейский участок: видно только текущее поле зрения|steamcommunity.com/app/108600/discussions/0/588433527532514874/|
|24|https://i.imgur.com/vkQcQRU.jpeg|5,9|C. B42 тот же участок: все посещённые комнаты остаются освещены|там же|
|25|https://i.redd.it/30fi2s0elh8e1.png|5,9|V. B42 ночь: все изученные комнаты дома видны ("x-ray"), передние стены срезаны|reddit .../comments/1hkayre|
|26|https://i.redd.it/5ps9btyflh8e1.png|5,7|V. Сравнение: видна только ванная с игроком, остальной дом чёрный|там же|
|27|https://raw.githubusercontent.com/armakupub/PeekAView/main/screenshots/2_tree_comparison.jpg|6|V. 42.21 вождение: ваниль срезает все крупные кроны на экране|github PeekAView|
|28|https://images.steamusercontent.com/ugc/13607881997666976382/89BFC0176385B43E7149EDA20977807A0C3AF7CF/|6|V. Мод TreeZ ViZibility: деревья убраны вокруг дороги и игрока, дальше тень LOS|steamcommunity.com/sharedfiles/filedetails/?id=3455053839|
|29|https://i.imgur.com/du8chff.jpeg|6,7|V. B41 в лесу: видимый конус, вне него затемнено|Steam-тред выше|
|30|https://i.ytimg.com/vi/hdklsRfi8zc/maxresdefault.jpg|7,9|V. Новый конус B42: вне конуса сплошной чёрный|.../view/5519792046249003364|
|31|https://i.imgur.com/lpUPnhk.jpeg|7,8|C. B41 взгляд из окна: снаружи затемнено вне LOS|Steam-тред выше|
|32|https://i.imgur.com/YsNzbjE.jpeg|8,9|C. B42 тот же вид: снаружи светло, изученные комнаты освещены|Steam-тред выше|
|33|https://images.steamusercontent.com/ugc/9816421351837722609/9B4F17BC88484648E0D65C8088C9E400CC191894/|7|V. Мод Fog of War Restored: невидимое чёрное, неизученные дома только тёмные крыши|.../filedetails/?id=3778210254|
|34|https://projectzomboid.com/blog/content/uploads/2026/07/blog-01-lighting.jpg|7,9|V. 42.20 ночь: патио в неоне, тёмное окружение|projectzomboid.com/blog/features-overview-build-42-20/|
|35|https://clan.akamai.steamstatic.com/images/4460946/3b14a77a54d6b7023d8116f54a2c20d82c3de889.png|7,9|V. B42 парк ночью: пятна света фонарей|.../view/5742731639330713339|


## How PZ does it (decompiled 41.78 / 42.20.2, pz-rs, PeekAView, Steam news)


Точные значения ниже взяты из кода. Пометка "неточно" значит, что источник не подтвердил.

Срез стен:
- Стены режутся до щиколотки, а не растворяются. Шейдер `CircleStencil` берёт маски из `media/wallcutaways.png`, клетка маски выбирается по cut-флагам квадрата и 4 соседей (форма углов и концов). Флаги на квадрат и на игрока: 1 = срезана N, 2 = срезана W. S-стена хранится как N клетки y+1, E-стена как W клетки x+1 (у нас так же).
- Внутри (`SetCutawayRoomsForPlayer`): квадраты в радиусе 1.5 от игрока на его уровне, видимые и впереди (forward·offset > 0), дают комнаты среза. Стена режется, если квадрат до 3 диагоналей за ней в такой комнате (B41: и он увиден; B42: маска видимых квадратов за каждым сегментом стены).
- Снаружи, collapse: квадрат игрока проецируется вверх по уровням (+3,+3 на уровень, около 14 клеток SE). Здание, чьи этажи накрывают проекцию, схлопывается: стены в его bounds+1 режутся, верхние уровни скрыты. B42 добавляет POI: растр 10x10 вокруг игрока, полоса |dy-dx|<4.5, без NW-квадранта; квадраты в LOS, снаружи или в здании игрока, тоже схлопывают здания перед собой. B41 ещё схлопывает здание, закрывающее ближайшего видимого зомби.
- Заборы: режутся, если видимая точка интереса за ними (6 клеток для игрока, 3 для прочих).
- Peek в окно: снаружи лицом к соседнему окну или двери с чистой линией: комната за ним становится комнатой среза, режется 2 клетки стены перед игроком.
- Альфы (B42): срезанная дверь или окно 0.4; окно по дистанции 0.75 рядом до 0.1 на 5 клетках; объект на срезанной стене 0.25 (0, если не виден); открытая дверь 0.6.
- Пересчёт (B41): при смене квадрата, полуквадрата, 8-way facing или повороте forward больше чем на 11 градусов.
- B42 42.3: интерьер срезанного здания чёрный, если игрок дальше 10 клеток. 42.13: стены не режутся при наведении прицела на здания.

Круг (stencil):
- B41: `mask_circledithernew.png`, dither-круг в центре экрана, влияет на стены и двери уровня игрока и на деревья. Размер неточно. B42: `mask_transparency_player.png` у игрока плюс `mask_transparency_cursor.png` у прицела, пока зажат aim.
- Мебель перед игроком (B42): до 3 диагоналей SE, пересечение с боксом игрока 64x128: альфа 0.66, подвесное 0.25, плавный возврат.

Этажи:
- B38+: "уровни выше игрока скрываются ТОЛЬКО для текущего здания". Старый глобальный режим остался только как low-spec опция с задержкой 60 кадров.
- B42: подвалы, z < 0 -> выше ничего; на верху лестницы показывается уровень выше; крыша на уровне игрока, закрывающая его, альфа 0.05.
- Уровни ниже игрока темнее: свет x0.85.

Деревья: SE от игрока (x >= px и y >= py), игрок снаружи, бокс пересекает stencil: внутри stencil альфа до 0.25 (B42: 0.15 снаружи, 0.05 изнутри), шаг 0.045 на кадр при 30 fps.

LOS и зрение:
- Нативная библиотека на своём потоке, 15 Гц, double-buffered. На квадрат и игрока 3 бита: seen = 1, canSee = 2, couldSee = 4. couldSee: линия 360 градусов. canSee: ещё и конус.
- Линия: шаги по главной оси от центра квадрата, матрица блокировки 3x3x3 соседей от стен. Закрытые окна прозрачны; закрытые двери блокируют (кроме стеклянных); шторы блокируют; диагональ требует обоих ортогональных проходов.
- Конус: B42 номинально 144 градуса, кламп 18..180, минус 126 x темнота; Eagle Eyed +36 x дневной свет; сглаживание lerp 0.033 за кадр. Радиус восприятия 360 градусов: B41 2 клетки, B42 3.5. Принудительно видимы до 10 квадратов в 2 клетках впереди.
- Отрисовка: B41 через затемнение света тайла; B42 visibility polygon (теневые треугольники вне конуса и тень 70 квадратов за стенами, half-res, blur), чтобы не инвалидировать кэш чанков. Никогда не виденное: чёрное; seen хранится.
- Персонаж скрыт (target alpha 0), если дальше дальности обзора или квадрат не canSee (couldSee в радиусе восприятия считается). Иначе порог по свету, углу и дистанции. Альфа плавно идёт к цели.

Камера:
- Жёсткий follow с Y-сдвигом -56 px на масштабе 2 (у нас 20 art px до груди). Aim-pan (опция PanCameraWhileAiming): смещение = мышь - центр, dead zone min(w,h)/3, рабочая полоса до min(w,h)/2, сглаживание около 1.4 с, возврат около 0.15 с.
- Zoom: 250, 225, 200, 175, 150, 125, 100, 75, 50 процентов, плавно 0.006 за кадр. Auto zoom внутри и при угрозе. У нас zoom только целыми шагами (pixel-perfect), это сохраняем.

Производительность:
- B41: пересчёт стеков и cutaway только по dirty-счётчику; `CullFullyOccludedSquares` при 500+ квадратах на верхних уровнях.
- B42: текстуры чанков 8x8 на уровень с запечённой глубиной, перезапись только при изменении света, cutaway или объектов; occlusion-сетка "самый высокий перекрывающий уровень на квадрат".
