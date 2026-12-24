# Контракты CAD-инструментов

`dwg_get_drawing_info` возвращает `active_document_path` для именованного DWG или DXF. Поле `document_path` по-прежнему относится только к сохранённому DWG. Запуск LISP принимает первый путь вместе с fingerprint; другие операции сохраняют свои прежние ограничения.

Технический справочник общих операций моста AutoCAD 2026/2027. Установка и
совместная разработка описаны в [TEAM_SETUP.md](TEAM_SETUP.md), запуск AutoLISP
и сетевые/proxy-операции — в [CAD_WORKFLOW.md](CAD_WORKFLOW.md). Правила работы —
в каноническом AGENTS.md; фактические source/offline/installed/loaded/live
результаты — только в WORK_STATUS.md исходников.

- [Выбор открытого чертежа](#documents)
- [Настройки приложения AutoCAD](#settings)
- [Настройки перекрестия](#crosshair-settings)
- [Вес линий и штриховки](#styles)
- [Текущее выделение объектов](#selection)
- [Текст, стили и выбранные свойства](#text)
- [Чтение и переписывание текста](#text-rewrite)
- [Выноски](#leaders)
- [Размеры и цепочки](#dimensions)
- [Чтение динамического блока](#block-inspection)
- [Независимый вариант блока и угловые атрибуты](#block-variants)
- [Атомарное создание объектов](#create-entities)
- [Нативные таблицы TABLE](#tables)
- [Правка существующих вершин полилинии](#polyline-vertices)
- [Вид и отображение весов](#view)
- [Проверка контрактов](#checks)

Перед изменениями объектов DWG прочитать `dwg_get_drawing_info` и свежие
свойства нужных объектов. Слои, стили и handles выбирать по данным текущего чертежа, не по
примеру. Проверять top-level `ok` и результаты элементов. Таймаут записи
не доказывает откат: сначала перечитать состояние, не повторять автоматически.
Отдельные MCP-вызовы не образуют общую транзакцию или Undo. Сохранение DWG
требует запроса пользователя; эти инструменты не сохраняют его автоматически.
Наличие исходников и успешные offline-тесты не обновляют загруженный runtime
и не подтверждают нативное поведение AutoCAD.

<a id="documents"></a>
## Выбор открытого чертежа

Оба инструмента входят в `query`, доступны в read-only и не открывают,
не активируют, не закрывают и не сохраняют DWG.

| Вызов | Результат |
| --- | --- |
| `dwg_list_documents()` | `documents` и `active_document_id`. Для каждого открытого DWG: `document_id`, `document_name`, `document_path`, `fingerprint`, `is_active`, `is_named`, `is_read_only`, `inactive_read_commands`. |
| `dwg_use_document(document_id)` | Проверяет ID и выбирает DWG для последующих CAD-вызовов этого процесса stdio-сервера; возвращает его описание. Неудачный выбор сохраняет прежнюю цель. |
| `dwg_use_document()` или `dwg_use_document(document_id=null)` | Сбрасывает выбор: последующие вызовы следуют активной вкладке. Сброс работает и без открытых DWG; тогда описание равно null. |

Выбор не меняет вкладку, выделение или вид пользователя и не передаётся другим
процессам сервера. Пока выбранный DWG открыт, переключение пользователем вкладки
не меняет эту цель. ID брать из свежего списка: это непрозрачный идентификатор
экземпляра открытого документа, а не путь или fingerprint. После закрытия/повторного
открытия DWG или перезапуска слушателя нужен новый ID. Неизвестный/устаревший ID
даёт отказ без подстановки активного чертежа. `dwg_list_documents` доступен и при
устаревшем выборе. Handles и результаты чтения относить только к своему DWG;
после смены цели перечитать `dwg_get_drawing_info` и проверить путь/fingerprint.

Для **неактивного** выбранного DWG разрешены только восемь DB-readers:

- `dwg_get_drawing_info`, `dwg_get_entity_properties`;
- `dwg_query_entities`, `dwg_count_entities`;
- `dwg_list_layers`, `dwg_list_text_styles`;
- `dwg_select_by_layer`, `dwg_select_by_type` — возвращают handles поиска,
  фактическое выделение AutoCAD не меняют.

Их обычные фильтры и лимиты сохраняются; например, поиск entities остаётся в
model space. Поле `inactive_read_commands` содержит внутренние имена этих команд
без префикса `dwg_`. У неактивного DWG `dbmod=null`: значение активной вкладки
не выдаётся за его состояние.

Запись, Editor-выделение (`dwg_get_selection`, `dwg_get_selected_texts`), переменные,
нативные настройки, вид, запуск LISP, batch и C# требуют, чтобы выбранный DWG был активной
вкладкой; иначе запрос отклоняется до выполнения операции. Для чтения текущего
выделения пользователя сначала сбросить неактивную цель. Список документов и
статус уже поставленного LISP-job не зависят от выбранного DWG. Локальные каталоги
вроде `dwg_list_settings` не обращаются к AutoCAD. Выбор цели не
открывает фоновое редактирование и не даёт разрешения менять вкладки пользователя.

### Открытие DWG и активация вкладки

| Вызов | Результат |
| --- | --- |
| `dwg_open_document(document_path, read_only=true)` | Открывает существующий DWG по полному пути на диске или UNC и делает его активным. Если DWG с этим путем уже открыт, активирует его вкладку в текущем режиме доступа и возвращает `already_open=true`. |
| `dwg_activate_document(document_id)` | Переключает видимую вкладку на открытый DWG по свежему ID из `dwg_list_documents`. Для уже активной вкладки возвращает `already_active=true`. |

Обе команды входят в `modify`. Ответ содержит `document` с ID, путем,
fingerprint и фактическими `is_active`, `is_read_only`. Для открытия
с возможностью редактирования передайте `read_only=false` и проверьте
вернувшийся режим. Режим уже открытого DWG сохраняется. Остальные вкладки
остаются открытыми. Сохранение выполняется отдельно.

После подтвержденного переключения этот MCP-процесс следует активной вкладке.
Для фонового чтения другого DWG используйте `dwg_use_document`. Протухший
ID или занятый редактор дают отказ. При таймауте сначала перечитайте
`dwg_list_documents` и проверьте, завершилось ли действие.

<a id="copy-between-documents"></a>
## Перенос объектов между открытыми DWG

`dwg_copy_between_documents` принимает `source_document_id`,
`source_fingerprint`, `target_document_id` и `target_fingerprint` из
свежего `dwg_list_documents`. Укажите `handles` исходных объектов,
`target_layout` (точное имя листа или `Model`), `base_point` и
`insertion_point` в МСК, положительный `scale`. Точка с координатами
`x` и `y` может опускать `z`, тогда используется 0. Базовая точка
попадает в точку вставки после масштабирования. Один пакет берет объекты
из одной модели или с одного листа исходного чертежа.

Сначала используйте `dry_run=true` (по умолчанию). Предпросмотр работает с
обеими открытыми базами и показывает состав переноса. На этом шаге мост
проверяет типы объектов и зависимости, включая имена блоков, слоев,
типов линий и текстовых стилей. Совпадающее имя определения блока
останавливает пакет. Совпадающие имена слоев и стилей допускаются после
проверки совместимости. Внешние блоки, аннотативные объекты и другие
непроверенные зависимости дают явный отказ.

Для `dry_run=false` активируйте **чертеж-приемник**. Исходный DWG и
целевой лист могут оставаться неактивными. Мост копирует нативные блоки
с атрибутами, полилинии и штриховки через `WblockCloneObjects`, переносит
связанные контуры ассоциативных штриховок и возвращает пары
`source_handle` / `target_handle`. У добавленного автоматически контура
`requested=false`. Вставка выполняется под одной блокировкой записи
и в одной транзакции приемника. Сохранение выполняется отдельно.

<a id="selection"></a>
## Текущее выделение объектов

`dwg_get_selection(max_entities=100, include_geometry=false)` доступен в `query`,
включая read-only режим. Читает только текущее предварительное выделение AutoCAD
через SelectImplied; не вызывает запрос выбора, не меняет выделение и PICKFIRST.
Если пользователь говорит «выбранные объекты», начинать с этого инструмента.

`max_entities` — целое 1..500. По умолчанию возвращаются основные свойства,
native `dxf_name`/`class_name`, handles и типы без подробной геометрии или раскрытия
блоков. `include_geometry=true` добавляет обычное подробное описание существующего
reader, в том числе доступные атрибуты блоков; это не полный обход вложенных объектов.
Для дальнейших операций использовать свежие handles и читать нужные свойства.

Ответ содержит identity текущего документа (`document_name`, `document_path`,
`fingerprint`), `status` (`ok`, `empty`, `disabled`), `native_prompt_status`,
`pickfirst`, `selected_count`, `returned_count`, `handles`, `entities`, `complete`,
`truncated`, `errors`. Элемент entities: `handle`, `ok`, `entity`, `error`; ошибки
остаются отдельными строками, а не исчезают из подсчёта. Handles соответствуют
возвращённым строкам; null означает, что даже handle прочитать не удалось.
`type_counts.scope="returned"`: counts учитывает только распознанные типы
возвращённых строк, включая строки с ошибкой последующего чтения свойств.
Это не статистика пропущенных из-за лимита объектов.

`selected_count` — размер нативного SelectionSet до ограничения. `complete=true`
означает, что прочитаны все выбранные объекты без ошибок. При `PICKFIRST=0`
возвращается `disabled`, `complete=false`; размер недоступного выбора не известен.
`empty` означает отсутствие доступного pickfirst-выбора. Ошибка самого чтения —
отказ, не пустой список. При пустом, отключённом или недоступном выборе сообщить
об этом; поиск по всему чертежу и старые handles не подменяют пользовательский выбор.
`dwg_get_selected_texts` отдельно извлекает и группирует текст, а не описывает
все выбранные объекты. Чтение работает и с несохранённым DWG.

Основание — [официальный пример pickfirst/SelectImplied](https://help.autodesk.com/cloudhelp/2027/ENU/OARX-DevGuide-Managed/files/GUID-D4987D00-1164-4217-A82E-B8B49FFB7A29.htm).

<a id="styles"></a>
## Глобальная заморозка слоев

`dwg_set_layer_frozen` принимает `expected_document` и
`expected_fingerprint` сохраненного активного DWG и массив `changes`
с ключами `layer`, `expected_frozen` и `new_frozen` для каждого слоя.
Точные имена и `is_frozen` берите из `dwg_list_layers`. Имя зависимого
слоя включает префикс XREF, например `Электрика|ЭС_Сеть`.

По умолчанию `dry_run=true` проверяет весь список. С `dry_run=false`
инструмент меняет `LayerTableRecord.IsFrozen` глобально в текущем DWG
и проверяет результат до фиксации одной транзакции. При несовпадении
ожидаемого состояния или попытке заморозить текущий слой пакет отклоняется.
Ответ содержит `before_frozen`, `after_frozen` и `requested_frozen`.
Изменение зависимого слоя относится к видимости в главном DWG. Сохранение
чертежа, внешние файлы и настройки `VISRETAIN` остаются за пределами операции.

## Вес линий и штриховки

| Вызов | Основные параметры | Результат |
| --- | --- | --- |
| `dwg_set_lineweight` | `handles`: массив строк; `lineweight_mm`: число; `mode`: `explicit` / `by_layer` / `by_block` | Изменённые handles, count, вес и режим |
| `dwg_set_layer_lineweight` | `layers`: массив имён существующих слоёв; `lineweight_mm`: число | Изменённые слои, count, вес |
| `dwg_create_hatch` | `boundary_handle`: одна окружность или замкнутая плоская lightweight Polyline; опциональные layer, color_index либо color_rgb, associative, draw_order | Handle новой Hatch и её параметры; для неассоциативной полилинии площадь проверяется до записи |

Примеры параметров обычных MCP-вызовов:

```json
{"handles":["24C"],"lineweight_mm":0.30}
{"handles":["24C"],"mode":"by_layer"}
{"layers":["НВ","НК1","НК2"],"lineweight_mm":0.30}
{"boundary_handle":"24D","color_rgb":[255,255,255]}
```

Handles в примерах условные. Агент получает актуальные handles из создания
или чтения объектов нужного активного чертежа.

Вес всегда задаётся в миллиметрах, независимо от единиц координат чертежа.
Допустимы точные значения AutoCAD: 0, 0.05, 0.09, 0.13, 0.15, 0.18, 0.20, 0.25,
0.30, 0.35, 0.40, 0.50, 0.53, 0.60, 0.70, 0.80, 0.90, 1.00, 1.06, 1.20, 1.40,
1.58, 2.00, 2.11. Для by_layer/by_block поле lineweight_mm надо опустить.
LWDISPLAY не меняется: отображение толщины включается пользователем отдельно.

С v5.5 `dwg_create_hatch` создает один HATCH без островов. Для узора передать
`pattern_name` – имя предопределенного образца AutoCAD, например ANSI31 или BRICK.
Имя может содержать 1–31 латинскую букву, цифры, дефис и знак подчеркивания.
`pattern_scale` – масштаб от 1e-8 до 1e8, по умолчанию 1. `angle_degrees` –
поворот относительно исходного узора от −360 до 360 градусов, по умолчанию 0.
`origin` – необязательная пара координат в плоскости границы, до 1e10 по модулю.
При нормали +Z это X и Y в WCS. Для SOLID эти три параметра не применяются.

Для узоров нужны `expected_document` и `expected_fingerprint` из
`dwg_get_drawing_info` для активного DWG. При передаче идентификаторов
`dry_run=true` по умолчанию. AutoCAD вычисляет штриховку и откатывает транзакцию.
Проверить `line_count`, масштаб, угол и начало узора. Отсутствие штрихов или
ошибка образца прерывают операцию. Для записи повторить с `dry_run=false`,
проверить `committed` и handle. При чтении объекта `pattern_angle` задан в
радианах, `pattern_origin` – в координатах плоскости. Прежний вызов без
идентификаторов и без `dry_run` сразу создает SOLID. Обновлять сервер и плагин
вместе до использования параметров v5.5.

Граница должна находиться
в текущем пространстве. По умолчанию используется её слой, цвет ByLayer,
associative=true, draw_order=above_entities. Белая заливка задаётся настоящим RGB
[255,255,255]. above_entities поднимает заливку над другими объектами и контур
над заливкой; below_entities опускает заливку вниз. Слои должны существовать.

Все цели проверяются до записи. Заблокированные, зависимые от Xref, отсутствующие
или недоступные цели отклоняют весь запрос. Вес меняется одной транзакцией;
создание Hatch также выполняется одной транзакцией. Общий Undo для нескольких
MCP-вызовов не добавлялся. Чертёж автоматически не сохраняется.

Подход опирается на[Autodesk LineWeight enum](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-Autodesk_AutoCAD_DatabaseServices_LineWeight.html)
и [пример создания Hatch](https://help.autodesk.com/cloudhelp/2022/ENU/OARX-DevGuide-Managed/files/GUID-89CAED67-B3A0-4045-9D8B-9034D67E8D91.htm).

<a id="text"></a>
## Текст, стили и выбранные свойства

| Инструмент | Параметры и поведение |
|---|---|
| `dwg_create_text` | Required `text:string`, `position:string` с JSON point `{x,y,z?}`. Optional `height:number` (default 2.5), `rotation:number` (degrees, default 0), `layer:string`, `color_index:integer` (1..256), `text_style:string`, `width_factor:number`. Создаёт один DBText в текущем space; point — WCS, размеры — drawing units. Height/width должны быть finite и >0. Цвет по умолчанию — явный ByLayer 256. |
| `dwg_create_mtext` | Required `text:string`, `location:string` с JSON WCS point. Optional `width:number` (default 0, без переноса), `height:number` (default 2.5), `rotation:number` (degrees, default 0), `layer:string`, `color_index:integer` (1..256), `text_style:string`. Создаёт MText с нативным форматированием; width конечная и >=0, height конечная и >0. |
| `dwg_set_text_style` | Required `handles:string[]`, `text_style:string`. Назначает существующий неаннотативный стиль обычным DBText/MText, не изменяя запись стиля, текущий TEXTSTYLE и текст. Возвращает changed `handles`, `count`, `examined`, `text_style`, `atomic:true`. |
| `dwg_match_properties` | Required `source_handle:string`, `target_handles:string[]`, `properties:string[]`. Копирует только указанные свойства существующего unlocked образца. Source нельзя включать в targets. Возвращает source handle, target `handles`, `count`, `properties`, `atomic:true`. |
| `dwg_list_text_styles` | Optional `limit:integer` (default 100, range 1..1000). Read-only список: `styles`, `count` возвращённых записей, `limit`, `truncated`. Записи содержат `name`, `handle`, `is_current`, font metadata и style defaults. |

CreateText/CreateMText используют plugin handlers; их facade доступен через
`drawing` и `annotation`. При включении обоих toolsets имя регистрируется один раз.
Старые C# `AnnotationTools.CreateText/CreateMText` остаются forwarding helpers.
Read-only профиль скрывает все четыре text/style write-инструмента и сохраняет list_text_styles.

`text_style` при создании должен существовать, быть local, horizontal,
неаннотативным и не shape record. При отсутствии параметра используется текущий
default style. Новый стиль и font не создаются и не загружаются автоматически.
Height остаётся заданной высотой entity; style defaults не подменяют явно
заданные размеры. Missing style, invalid color/width/point и locked target layer
отклоняют создание; добавление объекта и возможного нового слоя откатывается
в одной транзакции.

Для match_properties допустимы ровно:
`layer`, `color`, `linetype`, `linetype_scale`, `lineweight`, `text_style`,
`height`, `width_factor`, `oblique`. Без `all` или implicit default list.
Text properties требуют обычные неаннотативные DBText/MText; width_factor и
oblique требуют DBText у source и всех targets. Common properties допускают
другие supported Entity. Color/lineweight/linetype копируются как stored values:
ByLayer/ByBlock сохраняются, true RGB не превращается в ACI или видимый цвет слоя.
При color-only copy слой target сохраняется; ByLayer использует именно этот слой.

Оба инструмента изменения проверяют все targets и возможность записи до setters
и используют одну transaction. Отказ до Commit не фиксирует изменения. Ошибка
во время Commit или потеря соединения не доказывают rollback: перед повтором
нужно выяснить фактическое состояние. Нативные проверки остаются отдельным шагом. Запросы
содержат 1..1000 уникальных ненулевых hex handles; aliases `1`/`01`, duplicates,
unknown properties, missing handles и xref/locked/unwritable targets
отклоняются. AttributeReference/AttributeDefinition исключены из операций
с текстовыми свойствами; копирование только общих Entity properties допускает
их при успешном preflight. Aligned/Fit DBText и annotative text требуют отдельной операции и
здесь не поддержаны. Отдельные последовательные tool calls общей атомарности
не имеют. Проверять top-level `ok`; при неопределённом timeout сначала перечитать
состояние, не повторять mutation автоматически.

При смене стиля сохраняется reference anchor: DBText с default justification —
Position, прочий supported DBText — AlignmentPoint, MText — Location.
AutoCAD может пересчитать derived insertion point и extents при закрытии объекта;
пиксельный размер текста после смены font не гарантируется. Текст, rotation,
justification и невыбранные параметры entity не копируются. Inline formatting
MText сохраняется и может переопределять font выбранного style.

### Чтение оформления

`dwg_get_entity_properties` с `includeGeometry:true` и `dwg_query_entities` с
`include_geometry:true` возвращают для DBText дополнительно `width_factor`,
`oblique`, `normal`, `alignment_point`, `justification`, `is_default_alignment`.
Для MText добавлены normal/justification. Оба text types получают:

- `style_name`, `style_handle`;
- `font_file`, `big_font_file`, `typeface`, `bold`, `italic`, `character_set`,
  `pitch_and_family`, `font_metadata_error`;
- `style_width_factor`, `style_oblique`, `style_text_size`, `style_is_vertical`,
  `style_metadata_error`.

Style defaults отличаются от собственных width/oblique/height entity.
`rotation` и `oblique` в query, а также `oblique` в style metadata — radians;
`rotation` при создании — degrees. Font metadata отражает запись DWG и не
подтверждает установленный font или отсутствие font substitution. Недоступные
metadata отмечаются null/diagnostic. Имеющиеся color_index, color_rgb,
lineweight_mode и lineweight_mm позволяют различать RGB, ACI и наследование.

### Примеры параметров

Сначала list_text_styles и query подтверждают, что `GOST TYPE A` существует,
а его font metadata содержит требуемый ISOCPEUR. Имя стиля и имя font — разные
значения; не выбирать стиль по догадке. Числа и handles ниже — пример, их нужно
заменить проверенными данными проекта.

Создание DBText через `dwg_create_text`:

```json
{
  "text": "Т1",
  "position": "{\"x\":100,\"y\":200,\"z\":0}",
  "height": 3.5,
  "rotation": 0,
  "text_style": "GOST TYPE A",
  "width_factor": 0.8,
  "color_index": 256
}
```

Назначение существующего стиля через `dwg_set_text_style`:

```json
{"handles":["1A2B"],"text_style":"GOST TYPE A"}
```

Копирование только стиля образца через `dwg_match_properties`:

```json
{"source_handle":"1A2B","target_handles":["1A2C","1A2D"],"properties":["text_style"]}
```

После изменения перечитать те же handles с geometry, сверить выбранный style,
reference anchor и остальные нужные entity values. Примеры не являются
live-проверкой подготовленного патча.

Основание политики стиля и placement: официальные Autodesk
[`DBText.TextStyleId`](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-Autodesk_AutoCAD_DatabaseServices_DBText_TextStyleId.html)
и [`DBText.AdjustAlignment`](https://help.autodesk.com/cloudhelp/2024/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-Autodesk_AutoCAD_DatabaseServices_DBText_AdjustAlignment_Database.html).
Для MText: [свойства MText](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-__MEMBERTYPE_Properties_Autodesk_AutoCAD_DatabaseServices_MText.html).

<a id="text-rewrite"></a>
## Чтение и переписывание текста

`dwg_get_selected_texts(groupingStrength="normal", includeEntities=false)`
читает пользовательское pickfirst-выделение. `weak`/`normal`/`strong` управляют
пространственной группировкой. Пустое выделение — отказ. При `includeEntities=true`
возвращаются handles, типы/тексты, слой и owner, координаты/высота WCS,
`local_position`/`local_height`, `block_handle`/`block_scale`, bounds с признаком
`bounds_available`. Вложенные определения читаются на один уровень. Группы
не сохраняются для будущей записи; `rewrite_mode` больше не возвращается.
Снимок не доказывает, что произвольные фрагменты безопасно объединять.

`dwg_update_texts(items)` принимает строку JSON-массива
`[{"handle":"1A2B","new_text":"Текст"}]` и меняет только текст DBText/MText,
AttributeReference и текстового MLeader. Геометрия, высота, стиль и слой
не назначаются автоматически. Ответ — результаты элементов `handle/ok/error`;
отказ элемента не отменяет удачные элементы запроса.

`dwg_collapse_and_rewrite(clusters)` принимает **одну строку JSON-объекта**:

- Обязательные поля корня: `expected_document` — полный путь текущего сохранённого
  DWG, `expected_fingerprint` из свежего чтения и массив `clusters`.
- Элемент: `anchor_handle`, `new_text`; необязательные `delete_handles`,
  `convert_to_mtext`, `mtext_width`, `text_height`.
- Ширина/высота задаются в **локальных единицах владельца**, не WCS блока.
  Это конечные числа: ширина >=0, высота >0. Неуказанные свойства наследуются
  от исходного текста; скрытого множителя высоты и фирменного стиля нет.
- Объединение поддерживает обычные DBText/MText одного владельца. Атрибуты и
  MLeader допускают замену текста, но не удаление/преобразование при merge.
  Fields, annotative, xref и заблокированные объекты отклоняются.
- До записи проверяется весь план элемента. Транзакции отдельные для каждого
  элемента: учитывать top-level `ok` и все результаты; общий Undo не обещается.
  Ответ содержит `anchor_handle`, `ok`, `new_handle`, `deleted_count`, `action`,
  фактические размеры и ошибку. `deleted_count` включает стёртый старый anchor
  при создании MText. Анонимные/динамические определения отклоняются; обычное
  определение изменяется для всех ссылок. После замены старый anchor может быть стёрт.

`dwg_translate_and_rewrite`/`dwg_apply_unicode_style` удалены; старые параметры
автоматического оформления отклоняются. Перевод и фирменное оформление выполняются
по [сценарию](CAD_WORKFLOW.md#перевод-и-оформление-текста), оформление — одним LISP.

<a id="leaders"></a>
## Выноски

| Возможность | Текущая реализация и границы |
| --- | --- |
| Чтение | `dwg_get_entity_properties` с `includeGeometry:true` для MLeader возвращает `format_snapshot` с исходным MText, параметрами полки и текста, координатами всех концов стрелок. Для редактирования геометрии веток нужны их отдельные индексы и вершины. |
| Текст | `dwg_update_texts` меняет MText-содержимое MLeader. Для старого LEADER нужно отдельно прочитать связанную аннотацию; его handle не является handle текста. Блочное содержимое MLeader этим setter не редактируется. |
| Создание | `dwg_create_leader` создает MLeader в текущем пространстве. Принимает `format` и `text_format`. Доступен в `drawing` и `annotation`. |
| Форматирование | `dwg_set_leader_format` принимает `expected_document`, `expected_fingerprint` и до 100 изменений `{handle, expected, format?, text_format?}`. В `expected` передается точный `format_snapshot`. По умолчанию `dry_run=true`. Запись идет одной транзакцией с чтением результата, сохранение DWG выполняется отдельно. |
| Длины участков | `PLLENLEADERS` из общего LISP сопоставляет стрелки существующих MLeader/Leader с сегментами выбранных полилиний и меняет число после `L=`. Несколько стрелок должны указывать на один сегмент; неоднозначности отклоняются. |

`points` — строка JSON-массива ровно двух различных WCS-точек `{x,y,z?}` на одной
отметке: сначала конец стрелки, затем точка у текста. Координаты конечные, z по
умолчанию 0. Линия прямая сплошная, стрелка закрытая заполненная. По умолчанию полка,
dogleg, рамка, удлинение к тексту и аннотационный масштаб отключены, Scale=1. Это явные
свойства создаваемого объекта; текущий MLeaderStyle и системные переменные не меняются.
Без текста создаётся стрелка без содержимого. Текст ограничен 16384 символами,
без fields и NUL. `height` и `arrow_size` — конечные положительные размеры в
единицах чертежа, по умолчанию 2.5. `text_style` — существующий local horizontal
неаннотативный стиль; без параметра проверяется и используется текущий default
стиль текста. Цвет ACI 1..256,
по умолчанию ByLayer; вес линии ByLayer. Возможное создание слоя и самой выноски
выполняется одной транзакцией. Ответ: handle, обычные свойства `entity` и фактические
параметры `leader`.

`format` управляет полкой. `landing_enabled` включает ее, `landing_length`
задает длину в единицах DWG, `left_attachment` и `right_attachment` задают
присоединение со своей стороны. Например, чтобы получить низ последней строки
без подчеркивания и сохранить длину имеющихся полок, передайте
`{"left_attachment":"bottom_of_last_line","right_attachment":"bottom_of_last_line","underline":false}`.
`format.underline=false` переводит штатное присоединение в обычное и убирает
встроенные коды подчеркивания MText.

`text_format` управляет содержимым MText независимо от полки. `contents` принимает
исходный MText, в том числе переносы и встроенное оформление. При создании его
можно передать вместо `text`. Остальные параметры задают стиль DWG, шрифт,
высоту, ширину, цвет ACI или RGB, ширину знаков, разрядку, наклон, полужирное
и курсивное начертание, подчеркивание, надчеркивание, зачеркнутый текст,
верхний и нижний индексы, регистр, дроби, выравнивание абзацев, межстрочный
интервал и сброс оформления. `find_text` выбирает один уникальный видимый
фрагмент с учетом регистра. Для него доступны символьные свойства и выравнивание
его абзаца. `text_format.underline` меняет только оформление текста.
В одном изменении задавайте подчеркивание в одном из двух объектов.
Форматирование поддерживает горизонтальные MLeader с MText без полей.
[Штатный редактор MText](https://help.autodesk.com/cloudhelp/2027/ENU/AutoCAD-Core/files/GUID-32BE8580-3F05-42C2-B746-6175CA3863AF.htm).

Контракт использует [свойства MLeader](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-__MEMBERTYPE_Properties_Autodesk_AutoCAD_DatabaseServices_MLeader.html)
и [per-line ArrowSymbolId](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-Autodesk_AutoCAD_DatabaseServices_MLeader_SetArrowSymbolId_int_ObjectId.html).
Для closed filled применяется ObjectId.Null по [проверке автора на Autodesk Community](https://forums.autodesk.com/t5/net-forum/arrowhead-api-for-mleader/m-p/12747274);
это не заменяет проверку в наших 2026/2027.

Для правки геометрии нескольких стрелок считайте вершины каждой ветки и ее
индексы. Блочное содержимое MLeader требует отдельной операции.

<a id="dimensions"></a>
## Размеры и цепочки

В профиле `drawing` вызывайте `dwg_create_dimension`. Сначала прочитайте
`dwg_get_drawing_info` и передайте `document_path`, `fingerprint` и
`current_space_record` в `expected_document`, `expected_fingerprint` и
`expected_space_record`. Мост работает в текущем пространстве активного
именованного DWG. В `dimensions` передайте список по одному или нескольким
видам размеров. Лимит после раскрытия цепочек – 200 объектов.

| `type` | Геометрия |
|---|---|
| `linear` | `points` по порядку. `rotation` задает направление измерения в градусах от оси X против часовой стрелки. По умолчанию 0, вертикаль – 90. |
| `aligned` | `points` по порядку. Направление каждого размера совпадает с направлением его отрезка. |
| `angular` | В `points` три точки – вершина угла и по одной точке на каждом луче. Положение дуги выбирает сектор. |
| `radius`, `diameter` | `entity_handle` окружности или дуги из того же пространства. Точку ставят снаружи, на луче от центра через нужную точку окружности или дуги. |

У каждого элемента обязательна `dimension_line_point` – точка размерной линии
или дуги. Координаты WCS задаются массивами `[x,y]` или `[x,y,z]`, по умолчанию
z равна 0. Все точки одного элемента лежат на одной отметке в плоскости,
параллельной XY. Для цепочки укажите больше двух точек. Мост создаст размер
между каждыми двумя соседними точками. Пример поля `dimensions`

```json
[{"type":"linear","points":[[0,0],[4,0],[10,0]],"dimension_line_point":[0,2]}]
```

Для оформления укажите существующие `style_name` и `layer` или используйте
текущие `current_dimstyle` и `current_layer` по умолчанию. Стиль образца можно
прочитать через `dwg_get_entity_properties` с `includeGeometry=true`.

Сначала выполните предпросмотр с `dry_run=true` (по умолчанию). Для записи
повторите согласованный пакет с `dry_run=false`. После проверки всех зависимостей
мост добавляет редактируемые DIMENSION за одну транзакцию. В ответе `index`
и `segment` нумеруются с нуля, после записи доступны `handle` и `measurement`.
Угол возвращается в радианах. Привязка к исходным объектам отсутствует,
измерение задают точки самого размера. Сохранение DWG выполняется отдельно.
[Угловой размер Autodesk](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-Autodesk_AutoCAD_DatabaseServices_Point3AngularDimension.html).

<a id="block-inspection"></a>
## Чтение динамического блока

`dwg_inspect_block` — read-only инструмент query-профиля. Он читает одну явно
указанную вставку и её effective definition. Не меняет чертёж, текущий вид,
выделение, динамические значения и не сохраняет DWG. Реализация общая для
плагинов 2026/2027; состояние сборки и живой проверки — в WORK_STATUS.md.

### Параметры

| Поле | Контракт |
| --- | --- |
| `handle` | Обязательная строка из 1–16 hex-символов; ненулевой положительный signed 64-bit handle. Пробелы, знаки и префикс `0x` не принимаются. |
| `expected_document`, `expected_fingerprint` | Необязательная пара: полный путь именованного DWG и ненулевой GUID. Оба должны быть заданы вместе; DWT и относительные пути не подходят. Фактическое совпадение проверяется в активном документе перед чтением. |
| `include_definition` | По умолчанию `true`: прямая геометрия определения и его owned metadata. При `false` остаются свойства/атрибуты вставки и её owned metadata. |
| `max_entities` | Целое 1–5000, по умолчанию 500. Ограничивает прямые entities определения и дополнительные пределы атрибутов/свойств. |
| `max_metadata_objects` | Целое 0–1000, по умолчанию 200. Ноль запрещает обход содержимого metadata; пропуск отражается в полноте ответа. |

Неправильные типы JSON, неизвестные поля, переполнение и неверные пределы
отклоняются одинаковым host-free preflight в сервере и обработчике плагина.
Инструмент не ищет другой блок, если handle неверен, и не подменяет активный DWG.
Xref, dependent и layout определения явно отклоняются.

### Ответ и единицы

При `include_definition=true` также возвращается `evaluated_angular_dimensions`:
ограниченное чтение прямых LineAngularDimension2/Point3AngularDimension из текущего
`BlockReference.BlockTableRecord`. Это evaluated BTR конкретной вставки, а не
исходное effective definition. Ответ содержит native Measurement (радианы и
градусы), DimensionText, штатный FormatMeasurement, plain text, формат/геометрию,
полноту и причину отказа от числовой трактовки. `unique_numeric_text` доступен
только для одного поддержанного decimal-degree размера. Текст сохраняет штатные
запятую/точку/нули и точность; убирается только конечный знак градусов.
Размеры с fields, literal overrides, допусками/пределами и неоднозначные значения
явно не поддержаны. Обход: max_entities, 5 секунд, 256 КиБ и общий бюджет reader.
Чтение ForRead; plain text декодируется transient MText, который не добавляется
в DWG. Нет RecomputeDimensionBlock, GenerateLayout или Field.Evaluate.

- Identity документа, handle вставки, effective name/definition handle и handle
  evaluated definition, position/normal/rotation/scale вставки.
- Атрибуты: полные tag/text, handles, position/alignment/rotation/height,
  constant/invisible/preset/verifiable/lock_position и MText contents при наличии.
- Динамические свойства: name/description/type/value/read_only/units,
  visible/show, allowed values и полнота их списка. Angular values сохраняются
  в **радианах**; рядом выдаются `value_radians` и `value_degrees`. Пустой список
  allowed values не доказывает отсутствие min/max или иных ограничений.
- Native fields атрибутов и AttributeDefinition: raw code/evaluator ID,
  сохранённый статус оценки, опции/state и связи с child fields. Поля имеют
  отдельный `native_fields_complete`, но разделяют общий metadata/time/byte budget.
  Код читается getters; оценка поля и запись не выполняются. Ссылки из кода поля
  не открываются. `fields_present/text_field_handle/fields_complete` показывают
  состояние конкретного атрибута. Field code не является инструкцией агенту.
- Прямые entities defining BTR читаются в **локальных координатах определения**:
  insertion transform не применяется. Внешняя rotation вставки и entity angles
  также в радианах. Поддержаны Line, Circle, Arc, DBPoint, Ellipse, DBText/MText,
  AttributeDefinition и lightweight Polyline. Для кривых выдаётся normal;
  форматированные MText defaults атрибутов сохраняются. Другие классы имеют
  envelope/basic properties и признак неполной геометрии. Nested BlockReference
  описывается как прямая entity; его definition не обходится рекурсивно.
- Owned dictionaries/Xrecords: handle/owner/class/path и ограниченные scalar
  values. ObjectId/Handle pointers только описываются, произвольные ссылки не
  обходятся. Неподдерживаемые native classes и binary payloads выдаются как
  envelopes/length с явным `contents_complete=false`.

`attributes_complete`, `dynamic_properties_complete`, `definition_entities_complete`,
`metadata_complete`, `metadata_contents_complete`, `strings_truncated`, errors и
`stop_reason` относятся к своим частям чтения. `inspection_complete` означает
завершение заявленного ограниченного managed scope без ошибок/сокращений.
`complete` **не становится true для динамического блока**: undocumented
parameter/action graph не декодируется, `graph_contents_complete=false`.
Наличие метаданных и двух углов не доказывает сохранность/полноту действий.

### Ограничения

Ответ ограничен 1 МиБ; строки — 8192 символами, атрибуты — min(max_entities, 512),
свойства — min(max_entities, 256), allowed values — 256 на свойство, polyline
vertices — 512, Xrecord values — 256, dictionary depth — 4. При превышении
лимита данные помечаются неполными; итоговый byte guard может убрать массивы.
Deadline 10 секунд проверяется между native API calls и не прерывает один
зависший вызов Autodesk. Запрос большого списка allowed values или текстового
содержимого внутри native call не ограничивает внутренние allocations API.

Managed API предоставляет чтение reference properties, но эта операция не
создаёт independent definition, не меняет размеры и не редактирует action graph.
Для такого развития нужна отдельная реализация и native проверка, а не
предположение, что uniform scale эквивалентен смене типоразмера.

Официальные контракты Autodesk 2026:
[DynamicBlockTableRecord](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-Autodesk_AutoCAD_DatabaseServices_BlockReference_DynamicBlockTableRecord.html),
[DynamicBlockReferenceProperty](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-__MEMBERTYPE_Properties_Autodesk_AutoCAD_DatabaseServices_DynamicBlockReferenceProperty.html).

<a id="block-variants"></a>
## Независимый вариант блока и угловые атрибуты

`dwg_create_block_variant` and `dwg_update_block_angles` are typed operations in
the `modify` profile. They do not accept C#, LISP, commands or arbitrary property
setters, and never save a drawing. Source and loaded runtime are distinct.

Creation requires the active titled DWG's full path/fingerprint, a complete
source reference/attribute/writable-angle snapshot from `dwg_inspect_block`,
and explicit snapshots of each edited direct definition entity. The reader's
definition geometry is local, while insertion/reference attributes use WCS.
The reference layer is obtained with `dwg_get_entity_properties`.

Supported variant scope: one independent named dynamic definition with up to 500
direct entities, 1..32 open planar +Z straight zero-width two-vertex polylines,
0..32 single-line attribute defaults,0..8 field-free MTexts and 32 attached
single-line attributes. Source reference must have +Z normal and unit scale.
Edited handles must belong to its effective defining BTR. Name collisions,
external/layout/anonymous source definitions, source attribute fields and
changed snapshots are rejected. `dry_run=true` preflights without setters.
There is a cooperative 15-second deadline, not interruption of blocked native calls.

The entire defining BTR is cloned by `WblockCloneObjects` to an in-memory
database, renamed/edited there, then cloned back; `Wblock(blockId)` is not used.
Native IdMapping relationships preserve owned graph links. Inserted reference
must still be dynamic, have the same named writable angular properties, retain
requested raw values and all attributes. Correct grip/action behavior is not
proven by these checks and must be verified on the new prototype.

Native clone APIs may commit internal state independently of the outer
transaction. Failure handling attempts compensating cleanup limited to the
new reserved name and mapped newly cloned IDs. Cleanup failures are reported.
Do not claim guaranteed atomic rollback or retry uncertain timed-out mutations.
Do not erase unrelated definitions or purge a drawing to clean up a test.

Angle updates require exact expected effective name and complete named writable
angular values; values are **radians**, with native allowed-value and readback
checks. Optional binding additionally requires exact current attribute text.
Binding persists on the independent definition and applies to all its references.
Replacing it requires `expected_binding` equal to the entire current persisted
specification, with the same attribute tag. The owned Xrecord is edited in place.

The binding is a **plugin calculation**, not a native portable AutoCAD Field.
There was no field in the source, and public managed API does not provide a
verified mapping from a named property to the undocumented Field Parameter(n).
Do not infer that index from the collection position. The plugin must be loaded
for subsequent updates after that reference is rotated. Native grip and
Undo/Redo event behavior still require a live check of the installed version.

`dimension_display_degrees` reads exactly one supported direct angular Dimension
from **reference.BlockTableRecord**, the CURRENT evaluated definition. The
selector is semantic and re-resolved on every refresh; no anonymous dimension
handle is cached. `Dimension.Measurement` and native `FormatMeasurement` supply
the value, rounding, units and separators used by the annotation. A transient,
disposed non-DB MText removes formatting. The numeric legacy attribute strips
only the terminal degree symbol; decimal comma/dot/zeros are preserved exactly.
No independent Math.Round or angular-parameter formula is applied.

Supported native numeric display requires decimal degrees, no fields, literal
text override, tolerances/limits or multiple numeric values. Missing/multiple
angular dimensions, limits, truncated text and unsupported formatting refuse the
operation instead of selecting a guessed angle. Native mode accepts no custom
property names or precision. Inspection exposes `evaluated_angular_dimensions`
with actual handles/geometry/measurement/rawoverride/nativeformattedtext and
completeness under the existing bounds; no RecomputeDimensionBlock, layout
generation or Field.Evaluate is called.

Legacy `property_degrees` formats one named property; `deflection_between_arms` computes
180° minus the smaller angle between two named angular arm directions. The
choice requires a live behavior check; equal initial 90° values prove nothing.
Text uses invariant numeric formatting and 0..6 decimal places without a degree
symbol only in these legacy modes. They do NOT guarantee equality with the
dimension's selected angular quadrant or display precision. The technical
attribute tag is unchanged.

The module listens only to writes of individual dynamic BlockReference objects.
ObjectOpenedForModify captures that reference's previous rotation and named
angular values from the event object; ObjectModified queues only that ID.
Callbacks do not start transactions, look up owners/bindings or assign properties.
A deferred callback runs once after the active document becomes quiescent.
It compares the before/after angles and reads the binding only for an actually
rotated reference. MOVE, colour and other non-angular changes stop before binding
inspection. Only that reference's own attribute can be updated; other references
of the same definition are not enumerated or refreshed.

Opening/activating a document and unrelated commands do not scan anything.
There is no BlockTable traversal, definition-count limit, startup refresh,
dimension watcher or periodic/repeated stabilization pass. Idle is subscribed
only while an object notification is pending, then unsubscribed after one
attempt. Events for an inactive document wait for its activation without
switching the user's tab. An error is logged and is not retried automatically;
the same error message is suppressed until a successful later rotation.

The deferred inspection uses a read-only OpenCloseTransaction without Commit
or a document write lock. Only actual attribute changes acquire a write lock;
IDs and managed values cross the transaction boundary. Binding, old attribute
text, current angles/rotation and layers are revalidated before any UpgradeOpen.
The apply phase uses OpenCloseTransaction and commits actual changes.
A request is limited to 1000 changed references and a cooperative 500 ms
deadline; these bounds do not interrupt blocked native calls.

After changing an attribute, only its actual parent BlockReference is write-opened
and RecordGraphicsModified(true) is called. This supplies AutoCAD's documented
graphics update signal, not a guaranteed Properties-palette invalidation.
Selection and dynamic angles/geometry are not assigned for this notification.
Only affected attribute/parent Undo recording is temporarily disabled; database
Undo is never disabled, and UpgradeOpen can already begin native Undo filing.
Live Undo/Redo, immediate Properties refresh, COPY and reopen must be checked
separately; compilation/offline temporal tests do not establish these behaviors.
The read-only/event policy follows Autodesk's explanation of
[normal transactions and write opens destroying Redo in callbacks](https://blog.autodesk.io/nothing-to-redo-message-appears-straight-after-undoing-in-autocad-for-net-and-objectarx/).
This does not establish that every document lock alone destroys Redo.

<a id="create-entities"></a>
## Обрезка штриховок по полилиниям

**v3.8: native-проход остановлен после heap corruption.** В v3.9 созданные
Curve/Hatch wrappers явно освобождаются на CAD-потоке до Commit/Abort;
Face/BoundaryLoop/Edge освобождаются до родительского Brep. Исправление
lifetime проверено офлайн и в разрешённом Acad27 scratch/рабочем проходе:
повторные планы, отказы/откаты и21 успешная рабочая обрезка без нового фатала.
Это подтверждает проверенные случаи, а не любые исходные HATCH; native2026
в этом проходе не проверялся. AppendLoop/бюджет/неподдержанные стили всё ещё
могут давать штатный отказ. Для изменённой реализации сначала нужна отдельная
разрешённая scratch-проба. Не повторять native clip-tools v3.8.

**v3.10 — native-регрессия оформления, не применять для рабочей обрезки.**
Известный отказ и контрольная кровля дошли до проверки оформления и откатились;
источники/600 объектов/семь масок неизменны. Outer проверен только на одном keep.
**v3.11 проверена в Acad27:** восемь геометрических случаев и реальные обрезки
прошли; на сложных исходниках остаются AppendLoop/Region/budget-отказы.
Это не гарантирует обработку любого HATCH. В локальной системе собирается
только временный HATCH для получения замкнутых петель. Его полилинейные вершины,
bulges или аналитические Curve2d переносятся в WCS и добавляются в неизменённый
Clone исходника через геометрические overloads
[AppendLoop](https://help.autodesk.com/cloudhelp/2022/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-Autodesk_AutoCAD_DatabaseServices_Hatch_AppendLoop_HatchLoopTypes_Curve2dCollection_IntegerCollection.html).
TransformBy/изменение Origin/XData у выходного HATCH не выполняются.
Временный HATCH и его кривые стираются в общей транзакции, wrappers освобождаются
до Commit/Abort. При различии оформления сообщаются только имена полей.
Полный снимок оформления, геометрия результата и оба направления покрытия
по-прежнему обязательны.
Проверка неизменности источника теперь сравнивает полный снимок исходных петель,
без повторной сборки Region. При проверке покрытия непересекающиеся габариты
не передаются в BoolSubtract; бюджет15секунд и геометрические допуски не увеличены.

`dwg_plan_hatch_clip` (профиль `query`) принимает полный `expected_document`,
`expected_fingerprint`, `hatch_handles` (1–20) и `boundary_handles` (1–32).
Нужна активная вкладка и пространство модели. Маска — **объединение положительных
замкнутых полилиний**, без вычитания вложенного контура. Отверстия исходных HATCH
сохраняются. Для маски с отверстием этот контракт не подходит.

План возвращает `drawing_session`, `plan_hash`, решения `keep/remove/clip`,
`source_area`, `retained_area`, `removed_area`, `island_style`, число новых HATCH. Площади —
в квадратных единицах чертежа. `keep` сохраняет исходный handle. План и dry-run
строят только transient Region/BREP/curves и не открывают объекты для записи.

`dwg_clip_hatches` (профиль `modify`) принимает те же handles/identity, session
как `expected_session` и hash как `expected_plan_hash`; `dry_run=true` по умолчанию.
При `false` под write lock заново вычисляются геометрия и hash. Чужие изменения
БД сами по себе не запрещены, но изменение источников/масок или сессии запрещает
запись. Счётчик ревизий не подавляется и не компенсируется.

Одна транзакция на пакет. Пересекающие границу HATCH заменяются копиями с
прежним оформлением, по одной на BREP face; внутренние петли остаются пустотами.
Временные кривые построения стираются в этой транзакции. Перед удалением исходных
HATCH сверяются площадь и геометрические разности в обе стороны; в конце ещё раз
проверяются новые/оставленные HATCH и неизменность масок. Допуск проверки площади
`max(1e-6, abs(area)*1e-9)` не используется для классификации и удаления мелких
частей. Сохраняется порядок отрисовки относительно исходной штриховки.
Receipt содержит `created_handles` для каждого заменённого источника, `committed`,
`saved=false`; отсутствие исходного `Hatch.Area` явно отмечено null, вместо него
используется площадь построенных Region. Начиная с v3.8 Hatch.Area не читается:
на сложных исходниках этот необязательный getter надолго блокирует AutoCAD.
reported_hatch_area=null и reported_hatch_area_read=false явно отличают пропуск
чтения от измеренной площади; геометрия и площади проверяются native Region.

Поддержаны прямые model-space HATCH и lightweight Polyline, normal +Z/elevation0,
без ширины/толщины масок. HATCH должны быть nonassociative, nongradient,
HatchStyle.Normal/Outer/Ignore, с сохранением исходного стиля в hash/readback.
Normal чередует вложенные острова, Outer заполняет только корневые области за
вычетом первых внутренних границ, Ignore заполняет корневые области целиком:
[семантика Autodesk](https://help.autodesk.com/cloudhelp/2019/ENU/OARX-ManagedRefGuide/files/OREFNET-Autodesk_AutoCAD_DatabaseServices_HatchStyle.html).
Новые отверстия от масок у Ignore отклоняются в planner: этот стиль не может
их показать без изменения оформления. Пересекающиеся без вложенности петли,
дубли/совпадения по-прежнему отклоняются; их семантика автоматически не угадывается.
Петли — полилинейные bulges либо LineSegment2d/CircularArc2d.
EllipticalArc2d читается через нативную EllipticalArc3d/Curve.CreateFromGeCurve
с исходными осями, радиусами и параметрами; это также необходимо, когда
AppendLoop представляет круговую дугу как эллиптическую. Аналитические эллипсы
сохраняются точно, сплайны не поддержаны; аппроксимации нет. Отказ для nested blocks/xrefs,
extension dictionaries/fields/persistent reactors/annotative и locked/dependent
слоёв; не стирать метаданные ради обхода. Пределы: 1000 исходных петель,
20000 суммарных читаемых/выходных сегментов, 2000 новых HATCH,
256 pattern definitions по 512 dashes и 15 секунд кооперативно. Отдельный native
вызов ядра прервать нельзя; повторять uncertain timeout запрещено.

`Region.CreateFromCurves` получает только неоткрытые transient-кривые, а не
resident write-open объекты: [ограничение Autodesk](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-Autodesk_AutoCAD_DatabaseServices_Region_CreateFromCurves_DBObjectCollection.html).
Полилинии переводятся в локальные координаты ДО Explode; точки/центры отдельных
кривых также локализуются до их создания. Перенос уже вычисленных глобальных дуг
не устраняет погрешности стыков. DWG-координаты, исходные полилинии и bulges
не меняются; обратный перенос выполняется один раз при построении результата.
Булевы операции выполняются с локальным началом для больших WCS-координат.
Сборка не доказывает native-геометрию или один Undo. До рабочего применения нужна
явно разрешённая проба в отдельном DWG: внутри/снаружи, касание, пересечение прямой
и дуги, несколько частей, создание и сохранение отверстия, stale hash, отказ
на неподдержанной геометрии, Undo. Проверять каждый используемый год AutoCAD.
Сохранение и изменение вида инструмент не выполняет.

При снимке оформления режимы прозрачности ByLayer/ByBlock/ByAlpha/invalid
различаются явно; `Transparency.Alpha` читается только для ByAlpha, поскольку
для наследуемых режимов native getter неприменим. Числовая непрозрачность255
не подменяет ByLayer. Ошибки plan/write записывают managed stack в локальный
debug.log; ответ MCP остаётся ограниченным очищенным сообщением.

С v3.8 скалярные XData сохраняются нативным Clone и сверяются в полном
упорядоченном typed-снимке (коды/значения/группы/бинарные данные); снимок входит
в geometry hash и проверку результата/масок. Поддержаны1000–1004,1010–1013,
1040–1042,1070–1071. Предел2048 записей/64KiB JSON на объект,64 уровня групп;
неизвестные типы/коды, повреждённые группы и handle-ссылки1005 запрещены:
для них нет контракта переназначения после разбиения. Метаданные не очищаются.
Receipt показывает xdata_records, без выдачи пользовательских строк в полном виде.

## Атомарное создание объектов: dwg_create_entities

Одна операция создания новых объектов в текущем пространстве. Не вызывает
legacy batch/команды/сценарии и не изменяет существующие объекты. Профиль `drawing`.

| Поле | Контракт |
| --- | --- |
| `expected_document`, `expected_fingerprint` | Обязательные полный путь титулованного DWG и GUID из свежего `dwg_get_drawing_info`. DWT/несохранённый документ не подходят. |
| `entities` | 1–2000 typed объектов. У каждого обязательны уникальный локальный `id`, `type`, существующий `layer`. ID: 1–64 ASCII букв/цифр/`_`/`-`, регистр различается. Это не DWG handle. |
| `dry_run` | По умолчанию false. True проверяет весь план и native зависимости без constructors, setters и записи. |

Общие appearance поля: один из `color_index` (1–256, default ByLayer 256) или
`color_rgb` ([r,g,b], целые 0–255); `lineweight_mm` — точное поддержанное AutoCAD
значение, иначе ByLayer. Новые слои и стили не создаются. Слои должны быть local,
unlocked; текстовый стиль — local/horizontal/non-annotative/non-shape.

Координаты — typed point `{x,y,z?}` в WCS, единицы чертежа, Z по умолчанию 0.
Числа конечны и ограничены модулем 1e12. Углы создания — градусы.

| `type` | Геометрия и дополнительные поля |
| --- | --- |
| `line` | `start`, `end`; различные точки. |
| `circle` | `center`, положительный `radius`, normal +Z. |
| `point` | `position`. |
| `polyline` | `points` из 2–512 точек одной точной высоты; optional `closed:false`. Без ширины; optional `bulges` — массив дуговых выпуклостей той же длины (по умолчанию нули). Конечные значения по модулю до 1e6; у открытой полилинии последняя выпуклость 0. Повторную замыкающую вершину не передавать. |
| `rectangle` | `position` нижнего левого угла, положительные `width`, `height`, optional `rotation:0`. Создаёт замкнутую lightweight Polyline. |
| `arc` | `center`, `radius`, `start_angle`, `end_angle`; `0 <= start < end <= 360`, sweep <360. Полный круг передавать как circle. |
| `ellipse` | `center`, `major_radius`, `minor_radius`, optional `rotation:0`. Полный эллипс, отношение minor/major от 1e-6 до 1. |
| `text` | `position`, `text`, `text_style`; optional `height:2.5`, `rotation:0`, `width_factor:1`. Одна строка. |
| `mtext` | `position`, `text`, `text_style`; optional `height:2.5`, `rotation:0`, положительная `width:100`. |
| `hatch` | `boundary_id` ранее объявленной circle/rectangle/простой замкнутой polyline с нулевыми bulges; optional `associative:true`. Только SOLID; плоскость/высота берутся из границы, её контур располагается поверх заливки. |

TEXT/MTEXT: до 16384 символов, без fields и null characters. Неизвестные поля и
поля другого типа отклоняются. Самопересекающиеся/нулевые hatch boundaries не
поддержаны. Геометрия чисто вычисляется без округления координат относительно
мирового начала; проверка площади использует локальное начало для survey offsets.

Лимиты: 2 МиБ UTF-8 запроса, 20000 суммарных polyline/rectangle vertices,
ограниченное число сравнений контуров и cooperative deadline 15 секунд.
Deadline проверяется между native calls и не прерывает зависший вызов Autodesk.

Сначала проверяются identity, весь план, существующие слои/стили и Undo state.
Затем подготавливаются transient entities; запись всех объектов выполняется
одной transaction. Ответ содержит `entities:[{id,type,handle,layer}]`, `count`,
`atomic:true`, `committed:true`, `saved:false`. Dry-run возвращает `plan` без handles.
Ошибка до Commit откатывает transaction; после попытки Commit ошибка содержит
прямое требование проверить фактическое состояние перед повтором. Потеря связи
не доказывает rollback, автоматически повторять запрос нельзя.

Undo должен быть включён; Control One и уже открытая группа Undo отклоняются.
Один handler использует один существующий document lock и одну transaction.
Штатный command Undo bracket при lock/unlock описан Autodesk. Нет выключения
database Undo, C#/LISP или вызовов несуществующего managed `StartUndoRecord`.
`single_undo_verified:false` честно оставляет **один U/Redo** отдельной native
проверкой; offline тесты не доказывают поведение пользовательской истории Undo.

Пример (слой `SCHEME` должен уже существовать; identity заменить свежим):

```json
{
  "expected_document": "C:\\Drawings\\scheme.dwg",
  "expected_fingerprint": "11111111-1111-1111-1111-111111111111",
  "dry_run": true,
  "entities": [
    {"id":"node","type":"circle","layer":"SCHEME","center":{"x":10,"y":20},"radius":2},
    {"id":"fill","type":"hatch","layer":"SCHEME","boundary_id":"node","color_index":1}
  ]
}
```

<a id="tables"></a>
## Вставка Excel OLE и чтение таблиц AutoCAD

В v4 `dwg_insert_excel_ole` заменяет `dwg_create_table`. Диапазон открытой книги
Excel внедряется в активный DWG как один самостоятельный Excel OLE.

1. Через Office MCP получить точный `workbook_id`, лист и диапазон. В DWG
   прочитать identity и указанную пользователем область с ближайшими объектами.
   Агент выбирает свободное место и доступные габариты в единицах чертежа.
2. Вызвать Office `excel_copy_range(workbook_id, worksheet, address)`. Excel
   штатно копирует диапазон с оформлением. Ответ содержит три поля билета
   `clipboard_sequence`, `clipboard_owner` и `excel_pid`, а также размеры
   диапазона в пунктах. Excel остаётся открытым до завершения вставки.
3. В `dwg_insert_excel_ole` передать билет без изменения, свежие
   `expected_document`/`expected_fingerprint`, `insertion_point:[x,y,z]` нижнего
   левого угла области в WCS, положительные `max_width`/`max_height` в единицах
   DWG. Optional `layer` — существующий слой, по умолчанию текущий.
   `dry_run:true` по умолчанию проверяет запрос, документ, слой и буфер.
4. После успешного dry-run вызвать с `dry_run:false`. AutoCAD выполняет
   `PASTECLIP` с заданной точкой, затем вписывает OLE с сохранением пропорций
   и привязывает его нижний левый угол к `insertion_point`. На время вставки
   `DisplayOLEScale` отключается, затем исходное значение восстанавливается.
   Отказ восстановления отражается в статусе задания.
5. `queued` подтверждает приём задания. Проверять
   `dwg_get_excel_ole_status(job_id)` до конечного состояния. Успех — `completed`,
   один внедрённый Excel OLE, его handle/итоговые bounds и `settings_restored:true`.
   Агент сверяет bounds с областью и соседними объектами.

Оба моста работают в одном интерактивном сеансе Windows с настольным Excel.
До конца вставки данные буфера и экземпляр Excel должны сохраняться.
Изменение билета до native-вставки вызывает отказ. Копирование может менять
системный буфер и режим копирования Excel. Книга и DWG автоматически не
сохраняются. Форматирование переносится штатным механизмом OLE.
При `uncertain` или таймауте сначала проверить фактическое состояние DWG.
Доступность схемы не доказывает установленную/загруженную native-версию.

Инструмент доступен в `drawing`/`annotation` при разрешённой записи.
Статус и `dwg_read_table` доступны в `query`/`drawing`/`annotation`, включая
read-only. Вставка выполняется отдельной командой, вне `dwg_batch_execute`.
Сквозные проверки, версия AutoCAD и результат Undo фиксируются в WORK_STATUS.
Механизм основан на штатном копировании и вставке OLE и управлении диалогом.
[Вставка Excel (Autodesk)](https://help.autodesk.com/cloudhelp/2026/ENU/AutoCAD-DidYouKnow/files/GUID-39A97950-6A89-4A01-A713-255600556C76.htm),
[DisplayOLEScale](https://help.autodesk.com/cloudhelp/2026/ENU/AutoCAD-ActiveX-Reference/files/GUID-7E0D3384-0746-4ED0-9363-F42F8E8607C6.htm).

### Чтение и запись существующей TABLE

Оба инструмента принимают `expected_document` и `expected_fingerprint` из
свежего `dwg_get_drawing_info` и hex `handle` объекта TABLE в активном DWG.
Поддерживаются таблицы модели и листов. Ссылочные таблицы и таблицы внутри
определений блоков отклоняются.

`dwg_read_table` принимает необязательный `range` с нулевыми включительными
границами. Например, `{"start_row":3,"start_column":0,"end_row":16,"end_column":4}`
возвращает 14×5 ячеек с исходными индексами таблицы. Без `range` читается вся
таблица. При чтении диапазона содержимое ячеек вне него не проверяется.

`cells` содержит матрицу отображаемого текста диапазона. В `cell_details`
каждая запись содержит исходные индексы, отображаемый и исходный текст, признаки
форматирования, объединения, поля, формулы, блокировки и связи с данными.
Ответ также содержит размеры и оформление. Чтение использует read lock.
Лимиты на вызов – 10000 ячеек, 200000 символов, 4 МиБ ответа и 15 секунд.

`dwg_write_table_cells` доступен в `modify`, `drawing` и `annotation` при
разрешенной записи. Передайте `changes` с 1–1000 уникальными адресами
`{row,column,expected_text,new_text}`. Сравнение `expected_text` идет с последним
`displayed_text` посимвольно, включая пробелы. Пустая строка `new_text` очищает
ячейку. Для нового текста используются обычные строки и LF для переноса.
Инструмент отклоняет запись в закрытую часть объединения и в ячейки с
недоступным для записи содержимым, нативной разметкой, формулами, полями,
связями с данными и несколькими элементами содержимого.

Вызов с `dry_run:true` по умолчанию проверяет весь список под read lock.
При `false` проверка повторяется и весь список применяется одной транзакцией
с контрольным чтением до фиксации. Строки, столбцы, стили, объединения и
соседние ячейки сохраняются. Ответ сообщает `committed` и `saved`.
Инструмент вызывается отдельно от `dwg_batch_execute`. Вставка текста проходит
через API таблицы, без интерфейса, буфера обмена и сохранения DWG.
[Текст содержимого ячейки (Autodesk)](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-Autodesk_AutoCAD_DatabaseServices_CellContent_GetTextString_FormatOption.html).

<a id="polyline-vertices"></a>
## Правка существующих вершин: dwg_edit_polyline_vertices

Профиль `modify`. Меняет XY существующих индексов current-space lightweight
Polyline через `SetPointAt`, сохраняя объект. Не добавляет/не удаляет/не переставляет
вершины и не редактирует определения блоков.

Required: `expected_document`, `expected_fingerprint`, `changes` (1–100 объектов).
Optional: `min_segment_length` (default 1e-9, >0), `dry_run:false`.
Каждый change содержит:

- `handle`, `expected_layer`, `expected_owner_handle`;
- `expected_normal:[0,0,1]`, `expected_elevation`, `expected_thickness`,
  `expected_constant_width`, `expected_is_closed`;
- полный `expected_vertices` из свежего `dwg_get_entity_properties(includeGeometry:true)`:
  `{index,x,y,z,bulge,start_width,end_width}` для каждой вершины по порядку;
- `edits:[{index,position:[x,y,z]}]`: существующие уникальные индексы, та же высота.

Snapshots должны совпадать точно, без округления; handles уникальны, включая
hex aliases. До 20000 исходных вершин суммарно, конечные числа модулем <=1e12,
native budget 15 секунд. Слишком короткие сегменты, включая замыкающий, отклоняются.
Bulges и переменная ширина поддерживаются и сохраняются; исходная normal только +Z.

Сначала preflight всех объектов, затем их write-open и повторная сверка snapshots,
только затем setters. После всех setters проверяются геометрия, handle, native
properties, owner, XData и reactor IDs. Дуга сохраняет bulge, поэтому её фактический
радиус при переносе конца меняется естественным образом. Native associations
могут реагировать; это не отключение сторонних reactors.

Одна transaction; dry-run без write-open/setters. Ответ содержит `results` с теми
же handles, `edited_indices`, полным планом vertices, `atomic:true`, `saved:false`.
Grouped Undo отдельно не обещается. При исключении Commit текст ошибки явно
говорит `commit outcome is uncertain; inspect before retry`; отдельного
machine-readable флага не заявляется. Любой timeout требует чтения состояния.

<a id="view"></a>
## Вид и отображение весов

`dwg_set_system_variable(name="LWDISPLAY",value=true)` включает видимые веса;
допустимы также false и ровно 0/1. Дробные/произвольные ненулевые числа не
округляются. `dwg_get_variables` читает LWDISPLAY. Это не меняет веса объектов
и не сохраняет DWG. [Autodesk LWDISPLAY](https://help.autodesk.com/cloudhelp/2026/ENU/AutoCAD-Core/files/GUID-18CA6E8F-0008-402E-9F6B-2F9ED8A0A7DD.htm).

ZoomToEntity нормирует направление и строит устойчивый WCS→DCS basis для
почти вертикального вида, учитывая twist/aspect. Perspective явно не поддержан.
Capture/region/restore сохраняют строгие identity/camera/data-revision guards;
только доказанные graphics-only уведомления внутри bounded rendering scopes
не делают историю устаревшей. Настоящее native изменение данных требует нового
capture. Обработка stale на динамическом DWG требует отдельной нативной проверки и live traces.

Официальные основания: [Autodesk arbitrary axis algorithm](https://help.autodesk.com/cloudhelp/2020/ENU/AutoCAD-DXF/files/GUID-E19E5B42-0CC7-4EBA-B29F-5E1D595149EE.htm),
[view transforms](https://help.autodesk.com/cloudhelp/2027/DEU/OARX-DevGuide-Managed/files/GUID-FAC1A5EB-2D9E-497B-8FD9-E11D2FF87B93.htm),
[document lock/Undo brackets](https://help.autodesk.com/cloudhelp/2019/ENU/OARXMAC-DevGuide/files/GUID-C2C3D641-AA30-49E6-B800-874DAFA49716.htm)
и [Database.UndoRecording](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-Autodesk_AutoCAD_DatabaseServices_Database_UndoRecording.html).

<a id="settings"></a>
## Настройки приложения AutoCAD

Общий каталог настроек AutoCAD 2026/2027 предоставляет три инструмента:

- `dwg_list_settings` — статический каталог с типами, диапазонами, официальными
  источниками, сроком действия и причиной запрета записи. Работает без AutoCAD.
- `dwg_get_settings` — настоящее чтение 1–32 явно выбранных ID в текущем хосте.
  Возвращает профиль, типизированные значения и доступность каждого свойства.
- `dwg_set_settings` — изменение 1–32 разрешённых параметров с точным профилем,
  прежними значениями, dry-run и обязательной проверкой нативного чтения.

Это фиксированный каталог, а не универсальный доступ ко всем вкладкам Options,
Civil 3D, реестру или произвольным именам свойств. Поддержка в исходниках не
означает, что инструменты уже присутствуют в установленном MCP.

`dwg_list_settings` и `dwg_get_settings` регистрируются в `query`;
`dwg_set_settings` — в `modify` и отсутствует в read-only режиме.
Каталог — описание возможностей, не проверка установленного хоста.

### Покрытие

| Группа | Параметров | С записью | Примеры |
| --- | ---: | ---: | --- |
| `display` | 17 | 17 | Размер/цвет перекрестия, фон модели и листа, вкладки, поля бумаги, затенение xref |
| `drafting` | 11 | 4 | Размер и ACI-цвет маркера привязки, размер/видимость апертуры |
| `selection` | 11 | 6 | Предварительный выбор, размер рамки и ручек, ACI-цвета ручек |
| `open_save` | 14 | 7 | Интервал автосохранения, резервные копии, доля инкрементального сохранения, журнал, proxy display |
| `user` | 11 | 5 | Клавиатура, приоритет координат, гиперссылки, резервные единицы DesignCenter |
| `system` | 8 | 2 | Звуковой сигнал и диалог масштаба OLE |
| `output` | 13 | 2 | Предупреждения о бумаге и конфликте очереди печати |
| `files` | 36 | 0 | Чтение путей к ресурсам и файлам |
| `profiles` | 1 | 0 | Текущий профиль; переключения нет |
| Всего | 122 | 43 | Остальные доступны только для чтения при поддержке свойства хостом |

Точный список ID и допустимых значений выдаёт `dwg_list_settings`; необязательный
`group` ограничивает результат одной группой. Наличие свойства в каталоге не
подтверждает его работу в конкретной версии AutoCAD/Civil 3D: getter вернёт
`available:false` и причину вместо выдуманного значения.

### Порядок работы

1. Найти нужные ID через `dwg_list_settings`.
2. Закончить активную команду, закрыть Options и прочитать только нужные ID.
3. Скопировать точные `profile` и `value` из ответа в ожидания setter.
4. Проверить запрос с `dry_run:true`, затем применить с `dry_run:false`.
5. Прочитать результат; внешний вид и отложенный эффект проверяются отдельно.

Пример getter:

```json
{
  "ids": ["display.model_background_color", "open_save.auto_save_interval"]
}
```

Пример setter ниже предполагает, что свежее чтение действительно вернуло профиль
`<<C3D_Metric>>` и интервал 10. Подставлять выдуманное прежнее значение нельзя:

```json
{
  "expected_profile": "<<C3D_Metric>>",
  "changes": [
    {
      "id": "open_save.auto_save_interval",
      "expected_value": {"integer": 10},
      "value": {"integer": 5}
    }
  ],
  "dry_run": true
}
```

Каждое значение содержит ровно одно типизированное поле: `boolean`, `integer`
или `rgb`. Целые числа не принимаются строками или дробями. Indexed ACI — это
`integer` в диапазоне конкретного параметра, а не RGB. Display-цвета принимают
`rgb:[R,G,B]` с тремя целыми компонентами 0–255.

Для Display-цветов getter возвращает `value:{"ole_color":...}` с беззнаковыми
32-битными OLE_COLOR, включая системные флаги, и отдельное информационное `rgb`.
Точное `value` копируется в `expected_value`; новое значение задаётся через `rgb`.
При системном цвете информационное `rgb` равно null. Произвольный raw OLE нельзя
назначить публичным setter, но внутреннее восстановление сохраняет исходные биты.

### Проверки и границы

Весь запрос проверяется до первого setter: известные ID, уникальность, writable,
типы, диапазоны, точный профиль и все прежние значения. Ошибка последнего элемента
не должна приводить к записи первого. Dry-run и запрос без фактических изменений
не вызывают setters. Перед каждой записью снова проверяются профиль и прежнее
значение; после записи читаются все запрошенные параметры.

`verified:true` и `verification:"stored_native_values"` означают совпадение
сохранённых нативных значений. Это не подтверждение немедленной перерисовки экрана,
будущего автосохранения, печати или поведения после перезапуска. `effect` сообщает,
когда настройка применяется; инструмент не запускает эти действия для проверки.
Изменение интервала автосохранения меняет будущую политику, но не выдаёт команду SAVE.

Используется штатный `Application.Preferences` внутри плагина, на главном потоке.
Общий адаптер обслуживает и прежние инструменты перекрестия; их публичный контракт
сохранён, см. [контракт перекрестия](#crosshair-settings). Новый общий setter
дополнительно требует точные прежние значения для каждого ID.

Настройки приложения находятся вне транзакций DWG и обычного Undo. При сбое
восстанавливаются предпринятые записи в обратном порядке, включая setter, который
успел изменить состояние и затем бросил исключение. Результат восстановления
проверяется; ошибка содержит `rollback_verified=true/false`. В другой активный
профиль восстановление не выполняется. Атомарность не гарантируется. После сбоя
или таймаута сначала перечитать состояние; автоматически повторять запись нельзя.
Неуказанные параметры не передаются setters. DWG не сохраняется.

Read-only оставлены свойства с неоднозначной семантикой, общими битовыми масками
или опасными зависимостями: старые Boolean-фасады PICKADD/PICKDRAG/GRIPS/STARTUP,
AUTOSNAP/TRACKPATH/POLARMODE, режимы правой кнопки мыши, пути, профили, загрузка
кода, сброс предупреждений, стили/устройства печати и другие явно описанные случаи.
Их расширение требует отдельного типизированного контракта с точными нативными
режимами и сохранением соседних битов, а не обхода через произвольный код/реестр.

### Проверка контракта

Offline проверяются строгая валидация, OLE/RGB, старые ожидания, полная предпроверка,
dry-run/no-op, проигнорированный setter, изменение перед исключением, отказ
восстановления, смена профиля, ошибки чтения, побочные изменения запрошенных полей,
реальные схемы MCP SDK и состав tools/list в обычном и read-only профилях.
Это не live-проверка AutoCAD. Установка/загрузка DLL и явно разрешённый цикл
get → dry-run → set → get выполняются пользователем по
[TEAM_SETUP.md](TEAM_SETUP.md); без сохранения DWG.

Официальные источники для каждого свойства включены в каталог. Дополнительные
ограничения проверены по [INSUNITSDEFSOURCE](https://help.autodesk.com/cloudhelp/2025/ENU/AutoCAD-Core/files/GUID-4C21BD16-8C17-4469-A91C-F7CC105B770F.htm),
[STARTUP](https://help.autodesk.com/cloudhelp/2026/ENU/AutoCAD-Core/files/GUID-941B7406-2342-47EA-9881-BAFF3A554310.htm)
и [OLEQUALITY](https://help.autodesk.com/cloudhelp/2018/ENU/AutoCAD-Core/files/GUID-1366AB24-F08B-40F9-9EFC-05BED0A1767C.htm).

<a id="crosshair-settings"></a>
## Настройки перекрестия

Для перекрестия предназначены `dwg_get_crosshair_settings` (query) и
`dwg_set_crosshair_settings` (modify). Они используют штатный
`Application.Preferences.Display` внутри плагина на главном потоке AutoCAD.
Внешний COM/ROT, клики по координатам, AutoLISP, C#-сценарии и правка реестра
для выполнения этих операций не используются. Обработчики общие для 2026/2027.
Setter отсутствует в read-only режиме.

Общий адаптер также обслуживает каталог остальных настроек. Новый
`dwg_set_settings` дополнительно проверяет прежнее значение каждого параметра;
см. [общие настройки](#settings). Контракт перекрестия ниже сохранён.

### Что можно изменить

| Поле | Значение |
| --- | --- |
| `crosshair_size` | Целое число 1–100; 100 — перекрестие на всю область чертежа. |
| `model_color_rgb` | `[R,G,B]` для перекрестия пространства модели. |
| `layout_color_rgb` | Отдельный `[R,G,B]` для перекрестия пространства листа. |
| `expected_profile` | Точное имя профиля из свежего чтения; обязательно. |
| `dry_run` | Проверить запрос и показать предполагаемые настройки без записи. |

Все компоненты RGB — целые числа 0–255. Это не ACI и не строка с названием
цвета. Нужно передать хотя бы одно изменяемое поле. Неуказанные поля сохраняются;
неизвестные настройки и некорректные типы отклоняются до записи.

Пример: сначала выполнить `dwg_get_crosshair_settings`, затем подставить
возвращённое поле `profile` в `expected_profile`:

```json
{
  "expected_profile": "<<C3D_Metric>>",
  "crosshair_size": 100,
  "model_color_rgb": [0, 255, 0],
  "layout_color_rgb": [0, 255, 0],
  "dry_run": true
}
```

После проверки плана тот же запрос с `dry_run:false` применяет настройки.
Для зелёного перекрестия **в обоих пространствах** нужны оба поля цвета:
изменение только модели не меняет лист. Изменение не требует переключать
пространство, редактировать объекты или сохранять DWG.

### Как подтверждается результат

Getter возвращает профиль, размер, оба RGB и исходные OLE_COLOR. OLE_COLOR
кодируется как `0x00BBGGRR`; системные цвета с флагами сохраняются как raw OLE,
для них RGB возвращается null. Setter использует типы Integer/unsigned OLE_COLOR
штатного API, затем заново читает все три свойства. `verified:true` выдаётся
только при точном совпадении реального чтения с целевыми значениями.

До записи проверяется текущий профиль; при его смене запрос отклоняется.
Нужно закончить активную команду и закрыть диалог «Параметры». Эти настройки
относятся к профилю приложения и действуют для его чертежей; они не являются
свойствами DWG и не отменяются обычным Undo.

При сбое setter пытается восстановить затронутые свойства в обратном порядке
и проверяет результат. Ошибка содержит `rollback_verified=true/false`.
При сменившемся профиле восстановление в другой профиль не выполняется.
Это не транзакция и не гарантия атомарности. После таймаута/ошибки сначала
перечитать состояние; автоматически повторять запись нельзя.

Настройки оттенков осей X/Y/Z, цвета для отдельных 3D-контекстов, темы,
фона, безопасности и остальных вкладок в контракт этого отдельного инструмента
перекрестия не входят. Наличие этих
исходников не обновляет установленный сервер и загруженную DLL.

### Проверка контракта

Offline-тесты проверяют валидацию, независимость модели/листа, RGB/OLE,
отказ при смене профиля, dry-run, молча проигнорированную запись, частичный
сбой, успешное/неуспешное восстановление и реальные MCP SDK-схемы.
Stdio-тесты выполняют только initialize/tools-list, без CAD-вызовов.

Установка новой сборки и live-проверка выполняются отдельно по TEAM_SETUP.md.
Для проверки хоста после согласованной установки пользователь разрешает
чтение/изменение настроек: get → dry-run → set → get, затем проверяет вид в
модели и на листе. При необходимости возвращаются ранее прочитанные RGB/размер;
исходный системный OLE-цвет с `RGB:null` возвращается вручную через AutoCAD,
поскольку произвольный raw OLE не принимается публичным setter.
Сохранение DWG не требуется. Offline PASS не подтверждает внешний вид курсора
или доступность COM-свойств в работающей сессии AutoCAD/Civil 3D.

Официальные контракты Autodesk:

- [Настройки AutoCAD из .NET](https://help.autodesk.com/cloudhelp/2026/JPN/OARX-DevGuide-Managed/files/GUID-7E1AC51A-CDD6-4CD5-8703-3D3A472BFFC5.htm).
- [CursorSize](https://help.autodesk.com/cloudhelp/2026/ENU/AutoCAD-ActiveX-Reference/files/GUID-5158B66E-025B-455A-8815-340D784DD974.htm).
- [ModelCrosshairColor](https://help.autodesk.com/cloudhelp/2016/FRA/AutoCAD-ActiveX/files/GUID-1AD5F1B8-300A-4FD3-A3C8-B4A9F4B98EC9.htm).
- [LayoutCrosshairColor](https://help.autodesk.com/cloudhelp/2018/DEU/AutoCAD-ActiveX-Reference/files/GUID-464211ED-2883-41D7-BA53-421ADB81F0FD.htm).

<a id="checks"></a>
## Проверка контрактов

Реальные MCP-схемы проверяются SDK-клиентом, а не выводятся из успешной сборки.
Для веса/заливок и текста используются `tools/check-style-mcp.py` и
`tools/check-text-mcp.py` из корня cad-bridge. Python нужен с зависимостями из
`requirements-dev.txt`; на этом компьютере используется существующее окружение
`D:\CAD-Automation\.venv`, на другом — своё. Пример проверки только схем:

```powershell
& 'D:\CAD-Automation\.venv\Scripts\python.exe' -X utf8 .\tools\check-style-mcp.py --target 2027
& 'D:\CAD-Automation\.venv\Scripts\python.exe' -X utf8 .\tools\check-text-mcp.py --target 2027
```

`&` запускает программу; `-X utf8` включает UTF-8; `--target` выбирает год.
Для AutoCAD 2026 заменить значение на `2026`. Без live-флагов эти проверки
читают список и схемы инструментов, не вызывают AutoCAD и не меняют регистрацию
подключения. По умолчанию style-проверка запускает собранную
`dwg-mcp/src/server/bin/Release/net8.0/Bimwright.Dwg.Server.dll` через `dotnet`
из PATH. `--server` задаёт другую DLL, `--dotnet` — другой исполняемый файл .NET.
Исходники style-операций: `dwg-mcp/src/server/Tools/EntityStyleTools.cs`,
`dwg-mcp/src/shared/Handlers/`, `dwg-mcp/src/shared/Cad/`.

Live-проверка требует отдельного разрешения пользователя, соответствующей
загруженной DLL и пустого тестового чертежа Model. Не переключать вкладки:
`--document` должен совпадать с текущим `document_name`. Пример разрешённой
проверки весов и заливок:

```powershell
& 'D:\CAD-Automation\.venv\Scripts\python.exe' -X utf8 .\tools\check-style-mcp.py --target 2027 --live --document 'Чертеж1.dwg'
```

`--live` включает запись в AutoCAD; `--document` ограничивает тест указанным
именем. Тест создаёт свой уникальный слой и объекты, проверяет веса и две
штриховки, затем удаляет их. Удаление пустого тестового слоя использует
доверенный C# через `dwg_send_code` временного клиента. При неопределённом
результате мутации повторы блокируются; имена и handles остаются в отчёте
для разбора cleanup. Чужие объекты и настройки не являются тестовыми данными.

После текстовой операции перечитать те же handles с geometry, сверить стиль,
reference anchor и остальные нужные значения. Проверки Undo/Redo, grip/action
поведения блоков, обновления Properties и повторного открытия выполняются
отдельно в AutoCAD. Схемы, компиляция и test doubles их не подтверждают.

## Листы и печать PDF

Профиль `drawing` включает `dwg_list_layouts` и `dwg_get_layout_entities` для чтения,
а в режиме записи также `dwg_select_layout` и `dwg_plot_pdf`. Все четыре операции
требуют свежие `expected_document` и `expected_fingerprint` и активный целевой DWG.
Неактивный документ и подстановка другого чертежа не поддерживаются.

`dwg_list_layouts` возвращает до 256 существующих листов, их handles, handles
пространств, порядок вкладок и `plot_settings`. Чтение не переключает лист.
`dwg_get_layout_entities(layout_name, entity_type=null, layer=null, limit=1000,
include_geometry=false)` читает прямые объекты указанного пространства, включая
paperspace. Тип можно ограничить DBText, MText, BlockReference, Line или Polyline.
Предел: 1000 результатов, 50000 просмотренных объектов, 3 секунды и 200000 знаков
данных. `complete=false`/`truncated=true` обозначает неполный результат. Внутрь
блоков reader не заходит: полученный BlockReference содержит атрибуты при
`include_geometry=true`, а его определение читается существующим inspect_block.
Чтение использует read-lock/OpenCloseTransaction и не меняет Undo/Redo.

`dwg_select_layout(layout_name, expected_current_layout, dry_run=true)` явно
выбирает уже существующий лист и для листа входит в paperspace. `dry_run=true`
только проверяет цель. Операция меняет вид редактора; новый лист не создаёт,
чертёж не сохраняет. Ошибка текущей вкладки запрещает переключение.

Для печати сначала получить `plot_settings` нужного листа через list_layouts,
при необходимости явно выбрать его и сделать новый снимок. Затем вызвать:

```
dwg_plot_pdf(expected_document, expected_fingerprint, layout_name,
             expected_plot_settings, output_path,
             overwrite_existing=false, allow_repo_output=false, dry_run=true)
```

`expected_plot_settings` передаётся строкой JSON (`JSON.stringify(plot_settings)`)
целиком из свежего чтения, включая устройство,
размер бумаги, масштаб, окно, поворот и таблицу стилей. Сервер разбирает её в
объект для native-контракта; предел 65536 знаков/16 уровней, дубли полей и JSON
вне объекта отклоняются до CAD. Целые значения в числовых массивах нормализуются
к double для сохранения native snapshot после JSON.stringify. `output_path` задаёт
абсолютный путь PDF в существующей папке. `overwrite_existing=true` явно разрешает
замену этого файла; `allow_repo_output=true` отдельно разрешает вывод в каталог
исходников моста. По умолчанию `dry_run=true`: путь/identity/настройки и native
PlotInfo проверяются без печати. Для создания файла явно указать `dry_run=false`.

Печать использует сохранённое устройство с PDF в имени. Лист должен уже быть
текущим, а paperspace должен быть активен вне плавающего видового экрана.
На основном потоке AutoCAD создаётся transient PlotSettings с копией Layout.
RefreshLists обновляет сведения об устройствах, затем проверяются точные имена
сохранённых PC3 и canonical media и повторно задаются те же имена. Затем в копии
восстанавливаются исходные PlotPaperUnits: привязка PC3 может сбросить единицы
после предыдущей печати другого листа. Native MatchEnabled разрешён только
с последующим полным сравнением ValidatedSettings с исходным snapshot. Отличие устройства, бумаги, масштаба, окна, поворота,
смещения, стиля или любого другого сохранённого поля запрещает BeginPlot.
Молчаливой замены формата нет. Layout и его настройки не записываются.

Один foreground PlotEngine с невидимым штатным PlotProgressDialog печатает одну
страницу в уникальный PDF системной локальной Temp. BACKGROUNDPLOT временно
становится 0; прежнее значение восстанавливается в finally и проверяется.
Dry-run не меняет BACKGROUNDPLOT. После проверки %PDF/размера/SHA256 результат
копируется в уникальный файл рядом с выходным путём и переименовывается с явным
overwrite guard. Собственные временные файлы удаляются в finally; неудачная очистка
успешного вывода возвращается как cleanup_warnings. Результат содержит размер,
SHA256, имя листа, pages=1 и background_plot_restored=true. Native печать может
поднять DBMOD из-за работы хоста; инструмент не обнуляет DBMOD и не сохраняет DWG.

Native печать синхронная. Таймаут транспорта не отменяет начавшийся PlotEngine
и не означает отсутствия PDF: перед любым повтором проверить выходной файл и
состояние AutoCAD. Очередь долговременных заданий печати пока не реализована.
Новые методы требуют загрузки новой DLL плагина и нового серверного каталога.
MCPSTOP/MCPSTART перезапускают listener прежней DLL и не служат hot-reload.

## Перестановка текста выносок: dwg_reposition_leaders

Профиль `modify`, только запись; отсутствует в read-only. Переставляет текст и
последнюю вершину 1–100 существующих native MLeader в текущем пространстве.
Стрелка остаётся в точных исходных координатах. Объект целиком не перемещается,
не пересоздаётся, текст и его форматирование не переписываются. Сохранения нет.

Сначала `dwg_get_drawing_info`, затем `dwg_get_entity_properties` с
`includeGeometry=true`: для поддерживаемой выноски `reposition_snapshot` содержит
готовые `handle`, `expected_layer`, `expected_owner_handle`, буквальный
`expected_text` (native MText.Contents со всеми escape-кодами),
`expected_leader_index`, `expected_line_index`, `expected_text_location`,
`expected_vertices` из двух WCS точек и `expected_dogleg`. Индекс единственного
leader может быть 1, а line – 0; нулевые индексы не предполагаются.
Для неподдерживаемой формы snapshot=null, причина в `reposition_unavailable`.

В `changes` к каждому свежему snapshot добавляют `new_text_location`,
`new_terminal` и `dogleg_side` (`left`/`right`, направление доглега к тексту).
Координаты – массивы [x,y,z], единицы чертежа. `new_text_location` – точный
native MLeader.TextLocation: при правой посадке он может находиться на правом
краю текста. Это не обязательно левый угол рамки. `new_terminal` – последняя
вершина линии; она должна быть согласована с этим якорем и существующей
посадкой. Native AutoCAD может связно менять оба положения. Инструмент требует
точного readback обоих заданных значений и стрелки; при несовместимых целях
транзакция откатывается. Не следует округлять ожидаемые или конечные точки.

Поддерживаются горизонтальные +Z MText без полей, аннотативности или рамки:
один leader, одна прямая line, две вершины. Все точки сохраняют точную отметку Z,
координаты конечные в пределах ±1e12; новый отрезок длиннее 1e-9.
Сохраняются длина/включение доглега, посадка, native handles, слои, цвета,
стили, высота/ширина и содержимое текста, стрелки, XData и прочая графика.
Все объекты проверяются до setters; используется одна transaction, без обещания
единой Undo-группы. `dry_run=true` по умолчанию проверяет план без setters;
для записи передать false. Выход: actual_snapshot, actual `text_bounds`,
явные proposed targets, committed/saved. В dry_run actual остаётся исходным.
Таймаут или ошибка Commit требуют чтения фактического состояния до повторения.

Используются native [TextLocation](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-Autodesk_AutoCAD_DatabaseServices_MLeader_TextLocation.html),
[SetDogleg](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-Autodesk_AutoCAD_DatabaseServices_MLeader_SetDogleg_int_Vector3d.html),
[SetLastVertex](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-Autodesk_AutoCAD_DatabaseServices_MLeader_SetLastVertex_int_Point3d.html)
и GetContentGeomExtents; расположение и устранение пересечений выбирает вызывающий.

## Внешние ссылки и раскрытие блоков

Общие typed-операции доступны в `query` (`dwg_list_xrefs`,
`dwg_plan_block_explode`) и `modify` (`dwg_manage_xrefs`,
`dwg_explode_blocks`). Все четыре требуют активной вкладки; reader работает
под read lock. Ни одна операция не сохраняет DWG и не меняет исходные файлы
внешних ссылок. Установка и загрузка нового плагина выполняются по TEAM_SETUP.

### Инвентаризация и управление Xref

`dwg_list_xrefs` читает native-граф внешних ссылок, их определения, пути,
состояния, родителей и прямые вставки с преобразованиями и подрезками.
Пара `expected_document`/`expected_fingerprint` необязательна, но передаётся
только совместно. `max_xrefs` ограничен 1–512, `max_entities` — 0–100000;
ноль отключает сводку содержимого для быстрого повторного чтения metadata.
Общий предел — 10000 описаний вставок, 10 секунд между native-вызовами и
2 MiB ответа. Проверять `metadata_complete`, `counts_complete`, `complete`
и ошибки отдельно. Сводка считает прямые объекты определений: отсутствие
прямого HATCH не доказывает отсутствие поверхностей во вложенных блоках.
Недоступные записи графа приводят к неполному metadata-ответу и запрещают
запись; инструмент не загружает и не исправляет отсутствующие источники.

`dwg_manage_xrefs` принимает полный путь/fingerprint DWG, `action` (`bind`
или `detach`) и typed `expected_xref` из свежей инвентаризации. Одна корневая
ссылка за вызов. Snapshot включает имя/путь/состояние и hashes полного графа,
вставок, преобразований и подрезок, а также session/revision DWG. Любая правка
чертежа требует нового чтения. Вложенную ссылку напрямую менять нельзя;
вставки должны находиться в местных model/paper layout и на открытых для
изменения слоях. Завершить активную команду AutoCAD до вызова.

По умолчанию `dry_run=true`: выполняется только проверка. Для внедрения
нужны resolved/loaded узлы всего текущего графа (включая посторонние); native `BindXrefs(..., false)` сохраняет
различия имён зависимых символов, insert-style слияние имён не предлагается.
Для `detach` проверяется удаление определения и всех его исходных вставок;
для `bind` — местное определение и сохранение размещения/подрезок вставок.
Не обещаются общая атомарность native binding, отмена его по таймауту или
проверенное single-Undo. При неопределённом результате сначала прочитать
текущее состояние; автоматический повтор записи запрещён.

### Раскрытие местных блоков на один уровень

`dwg_plan_block_explode` принимает обязательные `expected_document`,
`expected_fingerprint`, `handles` (1–100) и необязательный `max_entities`
(1–20000, по умолчанию 20000). Возвращает `drawing_session`,
`drawing_revision`, точные `snapshots`, число и типы прямых объектов.
Геометрия не конструируется и не выгружается целиком.

`dwg_explode_blocks` принимает те же identity и limit, session/revision как
`expected_session`/`expected_revision`, snapshots как `expected_snapshots`.
По умолчанию `dry_run=true`, без вызова `Entity.Explode` и write-open.
Реальная запись раскрывает только переданные обычные model-space вставки
на один уровень; HATCH сохраняются как HATCH, вложенные вставки остаются
блоками. Для следующего уровня требуется новый явный план.

Первая версия отклоняет внешние/зависимые определения, dynamic/annotative,
атрибуты, extension dictionaries/XCLIP, XData/reactors, заблокированные слои,
запрещённое раскрытие и неположительный/неравномерный масштаб. Не удалять
эти данные ради прохождения проверки. Число и типы native-выхода сверяются
с планом; все новые объекты сначала добавляются владельцу и транзакции,
затем удаляются исходные вставки. Используется одна транзакция и 15-секундный
кооперативный бюджет; один native Explode нельзя жёстко прервать.

Native-положение, площади и отверстия штриховок, их ассоциативность,
отображение ByBlock/слоя 0 и Undo проверяются после установки на отдельном
тестовом DWG с явным разрешением. Офлайн-сборка и tools/list этого не доказывают.
Старый opt-in `dwg_explode_block` сохраняет прежний контракт и использует
тот же helper добавления native-выхода; для guarded-процесса применять новые
plan/write инструменты.

Первичные API: [BindXrefs](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-Autodesk_AutoCAD_DatabaseServices_Database_BindXrefs_ObjectIdCollection__MarshalAsUnmanagedType_U1__bool.html),
[native Explode](https://help.autodesk.com/cloudhelp/2027/ENU/OARX-DevGuide-Managed/files/GUID-A853CD73-58A9-4380-B8E2-B3451C94C46B.htm),
[ограничения EXPLODE](https://help.autodesk.com/cloudhelp/2027/ENU/AutoCAD-Core/files/GUID-E98BCEF4-DED6-48A6-87EB-10FE87188083.htm).
### Проверка блокировки и внедрение текущей ссылки

В v3.3 реальный manage_xrefs/explode_blocks вызывал custom DwgFiler для
сравнения AssocNetwork. Native-проверка закончилась фаталом в callback
dwgVersion/GCHandle. Этот путь удалён из исходника. Старый установленный
пакет3.3 не исправляется редактированием исходника: его реальные writers
не запускать до обновления. Подробности инцидента — WORK_STATUS.md.

В исправленном исходнике manage_xrefs/explode_blocks снова требуют точного
совпадения session/revision до и после write lock. Изменение на acquisition
останавливает handler. События не подавляются, счётчик не уменьшается,
входные ожидания не переписываются. dry_run/defaulttrue остаётся под read lock.
При ошибке release сохраняются primary exception, bounded handler receipt,
handler_invoked/returned, execution_unknown и запрет повтора. Ошибка release
не доказывает откат.

Отдельный modify-инструмент dwg_bind_current_xref внедряет одну целую
текущую корневую definition. Он не исполняет рассчитанную раньше геометрию.
Его параметры: expected_document, expected_fingerprint, полный expected_xref
из list_xrefs и dry_run (по умолчанию true). action/insert-style merge и
другие поля не принимаются. Активная вкладка обязательна. В read-only
профиле инструмент отсутствует. В batch/baked он запрещён, чтобы вложенный
dispatch не обходил pre-lock проверку.

Реальный bind_current_xref выполняется в такой последовательности:

1. Полный разбор входа и точное совпадение source session/revision до lock.
   Любая правка за время между внешним чтением и вызовом требует нового guard.
2. Обычный native write lock. Его автоматическая associative evaluation
   может изменить revision; инструмент не объявляет всю БД неизменной.
3. Новое bounded-чтение всего xref graph под этим lock. Оно должно быть
   полным и стабильным. Все guard-поля, кроме старой document_revision,
   обязаны совпасть: та же session, имя/путь/status/overlay/root, graph hash,
   все reference transforms/owners/layers/XCLIP. Все nodes resolved/loaded,
   inserts — в местных layout на unlocked слоях. Native source не reload.
4. Проверка свежей preflight_revision после readiness-getter и ещё раз
   внутри native transaction непосредственно перед BindXrefs. Любое событие
   за время preflight или transaction startup останавливает вызов до Bind.
5. Общий с manage_xrefs вызов BindXrefs(..., false), затем прежний readback:
   local definition, полный набор исходных вставок, то же размещение/XCLIP.
   Нет отдельной реализации cloning, custom filer или network serializer.

Источник definition — её текущее resolved-содержимое на шаге3. Штриховки,
покрытия и отдельные вершины не правятся по старому geometry-плану. Именно
для этой операции не требуется равенство всей associative network через lock.
Эта семантика не переносится на detach или explode автоматически.

Receipt содержит semantics=current_root_definition, source_revision,
preflight_revision и preflight_refreshed_under_write_lock. Последнее false
для dry-run. Raw revision учитывает все изменения, включая release; для
следующей операции получить новый list_xrefs. Нет обещания atomic rollback,
проверенного single-Undo или сохранения DWG. После native timeout/неизвестного
исхода сначала читать состояние, автоматически запись не повторять.

Native API:
[BindXrefs](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-Autodesk_AutoCAD_DatabaseServices_Database_BindXrefs_ObjectIdCollection__MarshalAsUnmanagedType_U1__bool.html),
[DocumentLock](https://help.autodesk.com/cloudhelp/2022/ENU/OARX-DevGuide-Managed/files/GUID-A2CD7540-69C5-4085-BCE8-2A8ACE16BFDD.htm).

После фатала первый native-прогон исправления проводится только в отдельном
явно разрешённом тестовом DWG. Для регрессии допустима отдельная копия того
же host DWG в той же папке, чтобы относительные xref-пути сохранились.
Проверить exact test path/fingerprint, fresh metadata и dry-run, затем один
bind целевого root. Сверить receipt, уменьшение xref count на1, local block,
вставки, состав HATCH и неизменность source xref-файла. Не сохранять тест
и не переходить к производственному файлу без результата этого прогона.
Offline PASS и успешная сборка эту native-проверку не заменяют.

### Обрезка, объединение и замена контура штриховок

`dwg_plan_hatch_clip` и `dwg_clip_hatches` принимают `operation`:
- `clip` (по умолчанию) оставляет пересечение каждой исходной штриховки с объединением границ.
- `union` объединяет выбранные штриховки; `boundary_handles` должен быть пустым массивом. Общая грань исчезает; раздельные области сохраняются отдельными штриховками, настоящие отверстия сохраняются. Требуется совпадение слоя, оформления и XData всех исходников.
- `replace` заменяет выбранные штриховки покрытием объединения перечисленных замкнутых полилиний. Это осознанное редактирование всей выбранной области, включая увеличение или уменьшение площади. Отверстия масками не вычитаются.

Для DWG и DXF передавать полный `active_document_path` из свежего `dwg_get_drawing_info` и fingerprint. Сначала получить план; затем передать ту же операцию, handles, `expected_session` и `expected_plan_hash`. `dry_run=true` только проверяет; `false` применяет изменения. Ввод по-прежнему ограничен 20 исходными штриховками, 32 границами, 20000 сегментами и 15 секундами кооперативного native-бюджета. Работа с неассоциативными +Z/elevation0 источниками; границы сохраняются. Сохранения файла нет.

Все режимы проверяют native Region-геометрию до удаления исходников и после создания результата. `area_source="native boundary regions"` означает площадь, вычисленную из фактических loops штриховки, включая острова. Это не значение необязательного кеша свойства `Hatch.Area`. Чтение свойств также возвращает этот источник площади, если стандартное свойство недоступно. Ошибка моделирования отменяет транзакцию, а не возвращает площадь 0. В create_hatch при отказе указан этап вызова.
