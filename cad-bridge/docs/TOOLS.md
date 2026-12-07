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
- [Вес линий и SOLID-заливка](#styles)
- [Текущее выделение объектов](#selection)
- [Текст, стили и выбранные свойства](#text)
- [Чтение и переписывание текста](#text-rewrite)
- [Выноски](#leaders)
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

## Вес линий и SOLID-заливка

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

Заливка использует только паттерн SOLID, без островов. Граница должна находиться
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
Position, прочий supported DBText …19680 tokens truncated…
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
