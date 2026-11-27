# RustServer.PluginCatalog — модель данных

**Статус:** Plugin хранит необязательные author, краткое description, Markdown sourceDescription, notes и price/currency; имя — единственное обязательное пользовательское поле. UUID и slug назначает backend. Существующие версии, связи и media сохраняются. Единственная EF Core InitialCreate предназначена для пустой БД; изменения схемы в период разработки осуществляются путём ручного вайпа выделенного тестового стенда и перегенерации InitialCreate, без upgrade-цепочки.

Каталог описывает известный плагин как продуктовую запись. Он не утверждает, что этот плагин установлен на сервере, загружен в Rust или применён через `RustServer.Plugins`.

## 1. Сущности и связи

```text
Plugin 1 ─── * PluginSource
   │
   └──── * PluginMedia
             ▲
Plugin.IconMediaId ─────┘   (0..1, главная иконка того же Plugin)
```

`Plugin` — корень каталожной записи. `PluginSource` и `PluginMedia` принадлежат конкретному `Plugin`; они не являются глобальными каталогами ссылок или файлов.

## 2. Plugin

| Поле | Значение и правило |
| --- | --- |
| `Id` | Стабильный переносимый `Guid`; PostgreSQL отображает его как UUID. ID создаётся приложением, а не provider-специфичным sequence. |
| `Name` | Отображаемое имя плагина. |
| `ScriptName` | Oxide C# script basename without `.cs`. Suggested from `Name` by removing whitespace; operator may override. Unique case-insensitively via PostgreSQL `citext`. Not a runtime fact. |
| `Slug` | Backend генерирует lowercase ASCII slug из имени; при коллизии добавляет UUID. Стабилен при `PUT`; PostgreSQL обеспечивает уникальность индексом. |
| `Description` | Необязательное краткое описание плагина. |
| `Author` | Необязательное имя автора. |
| `SourceDescription` | Необязательный длинный Markdown-текст с сайта. |
| `Notes` | Необязательные личные заметки. |
| `Price`, `Currency` | Необязательная неотрицательная цена и трёхбуквенная валюта; указываются вместе и не означают покупку. |
| `CurrentKnownVersion` | Последняя известная версия **в каталоге**. Это не установленная и не запущенная версия на игровом сервере. Значение может быть неизвестно. |
| `LastCheckedDate` | Не nullable `DateOnly`, дата последней успешной проверки версии (UTC); `0001-01-01` означает `Never` (ещё не проверяли или последняя проверка завершилась ошибкой). При неудаче поле сбрасывается в `0001-01-01`, версия и дата публикации не меняются. |
| `LastPublishedDate` | Дата публикации или последнего обновления у автора, если она известна. Это не дата изменения нашей записи. |
| `IconMediaId` | Необязательная ссылка на `PluginMedia`, выбранное главной иконкой. При создании Plugin иконка не требуется. |
| `CreatedAt` | Время создания записи в каталоге. |
| `UpdatedAt` | Время последнего изменения записи в каталоге. |

`LastPublishedDate` is a calendar date (`DateOnly?`, PostgreSQL `date`); `CreatedAt` and `UpdatedAt` are UTC timestamps and `UpdatedAt` cannot precede `CreatedAt`.

## 3. Site and PluginSource

Site is a managed directory with UUID, required Name and optional BaseUrl. PluginSource has an optional SiteId, its own URL and optional label. Deleting a Site clears its references and preserves sources. There is no fixed source kind.

Один `Plugin` может иметь несколько внешних ссылок. Минимальная запись источника содержит:

| Поле | Значение |
| --- | --- |
| `Id` | Стабильный переносимый `Guid`/UUID. |
| `PluginId` | Идентификатор владельца. |
| `SiteId` | Optional reference to Site. |
| `Url` | Адрес внешнего ресурса. Он не означает, что сервис уже умеет его обходить или скачивать с него данные. |
| `Label` | Optional display label. |

При refresh выбирается первый Source Plugin по UUID. Его URL — единственный источник выбора provider: `IVersionProviderFactory` normalizes host и выбирает зарегистрированный adapter. Site и Source.SiteId остаются метаданными каталога и не участвуют в этом выборе. Один refresh не переключается на другой Source, не хранит историю и не подразумевает, что соответствующий provider уже реализован.

Source operations are scoped to the owning Plugin; a missing source returns `404`.

## 4. PluginMedia

`PluginMedia` описывает медиа, принадлежащее плагину. Байты не размещаются в БД.

| Поле | Значение |
| --- | --- |
| `Id` | Стабильный переносимый `Guid`/UUID. |
| `PluginId` | Идентификатор владельца. |
| `Kind` | Доменный enum, хранимый строкой: `Icon`, `Screenshot`, `AnimatedImage`, `Video`, `Preview` или `Technical`. Local upload разрешён для `Icon`, `Screenshot`, `AnimatedImage`, `Preview` и `Technical`; external URL — для `Video`, `Preview` и `Technical`. Старые значения сохраняются без преобразования. |
| `Caption` | Необязательная операторская подпись. |
| `SortOrder` | Явный порядок показа в галерее. |
| `StorageKey` | Необязательный относительный логический ключ оригинала в media storage. В Stage 05 имеет вид `{pluginId}/{mediaId}/original.{png|jpg|webp|gif}` **без** префикса `media/`; не является абсолютным путём, URL файловой системы или прямым S3 URL. |
| `ExternalUrl` | Необязательная абсолютная HTTP(S) ссылка на внешнее медиа, например видео или preview. Это не physical URL выбранного storage provider. |
| `ContentType` | Описывает сохранённый формат, когда в этапе 5 появится загрузка. |

Каждая `PluginMedia` имеет ровно один непустой источник: `StorageKey` **либо** `ExternalUrl`. PostgreSQL check constraint исключает пустое и двойное расположение. Варианты будущего original/thumbnail живут рядом в каталоге одного media; отдельная сущность или система трансформаций на этапе 3 не создаётся.

`IconMediaId`, если задан, связан составным FK `(Plugin.Id, IconMediaId) → (PluginMedia.PluginId, PluginMedia.Id)`: БД гарантирует принадлежность иконки тому же Plugin. Для этой ссылки установлен `Restrict`, а не cascade. Handler Stage 05 явно проверяет `Kind == Icon`; при удалении выбранной иконки сначала очищает `IconMediaId` в той же DB-транзакции, затем удаляет metadata. Обычным FK это правило выразить нельзя.

## 5. Намеренно отсутствующие данные

На этом этапе не создаются `PluginInstallations`, категории, авторы, история версий, журнал проверок версий или таблицы связей с сервером. Refresh обновляет `LastCheckedDate` только при успешном запросе, включая `unchanged`; при ошибке устанавливает `0001-01-01` (`Never`). Успешный refresh также может изменить `CurrentKnownVersion` и `LastPublishedDate`. Он не создаёт history/audit record. The Web client may match an installed script to the catalog by an exact case-insensitive ScriptName query, then use the stable catalog ID. ScriptName is operator-correctable, not authoritative runtime state; versions remain separate.

## 6. Реализованные ограничения persistence

PostgreSQL adapter задаёт обязательность и максимальные размеры: `Name` 200, `Slug` 160, `Description` 8000, известная версия 100, URL 2048, label 200, caption 500, `StorageKey` 1024 и content type 255 символов. Реальные индексы: уникальный `Slug`, `(Kind, PluginId)` для фильтра источника и `(PluginId, SortOrder)` для упорядоченной галереи. Связи Plugin → Source/Media — ownership cascade; связь главной иконки — `Restrict`.

## 7. Media варианты и границы persistence

PostgreSQL через EF Core 10/Npgsql сохраняет только metadata. Local Filesystem adapter сохраняет original и детерминированный `thumbnail.webp` рядом с ним, не добавляя отдельную таблицу или StorageKey для thumbnail. HTTP DTO никогда не раскрывают `StorageKey`, physical path или provider-specific детали: вместо них возвращаются стабильные API URLs, построенные по ID. Модель не содержит provider-specific идентификаторов, абсолютных путей и BLOB. Это оставляет возможность переноса PostgreSQL → MS SQL Server и Local Filesystem → S3 без смены идентичности Plugin/Media или публичного DTO.

`PluginMedia` не предусматривает замену original: ID и URL immutable. Поэтому cache original/thumbnail может быть долгим и не нуждается в cache-busting версии. External media не имеет bytes, thumbnail или local content endpoint; `ExternalUrl` возвращается лишь как `accessUrl` отображения.

Rollout использует чистую БД и current initial schema. Подробности описаны в [`storage-and-migration.md`](storage-and-migration.md).

## Tags и Folders

`Tag` (UUID, name до 200, color `#RRGGBB`) и `Folder` (UUID, name до 200) — пользовательские независимые сущности. `plugin_tags` и `plugin_folders` хранят уникальные пары UUID с каскадным удалением связей. Теги имеют уникальные имена после trim, без учёта регистра. POST/PUT отклоняют повторное имя (`409 tag_name_conflict`). При импорте тег с совпадающим именем переиспользуется, UUID импортируемого тега сопоставляется с UUID существующего, а связи импортируемых плагинов переназначаются без дублирования. При совпадении имён внутри архива также создаётся только один тег. Имя и цвет существующего тега не перезаписываются. Новые базы получают уникальный индекс `citext` по имени; `EnsureCreatedAsync` не обновляет схему уже созданных БД, поэтому существующие дубли и добавление индекса к старым базам требуют отдельной безопасной миграции. Удаление метки или папки не удаляет Plugin. Иерархии папок и фиксированных меток нет.

Site BaseUrl допускает null.

## Catalog Transfer data model (Stages 2-4)

The transfer document mirrors the EF Core model rather than the HTTP DTOs. It is a single `catalog.json` object with the following arrays. Field names are the PostgreSQL column names and use snake_case.

| Array | Fields represented by each record |
| --- | --- |
| `plugins` | `id`, `name`, `slug`, `description`, `author`, `notes`, `source_description`, `price`, `currency`, `current_known_version`, `last_published_date`, `last_checked_date`, `icon_media_id`, `created_at`, `updated_at` |
| `plugin_sources` | `id`, `plugin_id`, `site_id`, `url`, `label` |
| `plugin_media` | `id`, `plugin_id`, `kind`, `caption`, `sort_order`, `storage_key`, `external_url`, `content_type` |
| `sites` | `id`, `name`, `base_url` |
| `tags` | `id`, `name`, `color` |
| `folders` | `id`, `name` |
| `plugin_tags` | `plugin_id`, `tag_id` |
| `plugin_folders` | `plugin_id`, `folder_id` |

There is no separate representation for navigation properties: `plugin_id`, `site_id`, `icon_media_id`, `tag_id`, and `folder_id` are the explicit relationships. The model therefore carries the selected icon, ordering, media location metadata, price/currency, all version metadata, and both catalog timestamps without relying on API projections. `last_published_date` and `last_checked_date` are ISO calendar-date values; `created_at` and `updated_at` are ISO 8601 timestamps with offsets; `price` is a JSON number; and `kind` uses the mapped enum strings.

The Stage 2 C# representation uses named document collections and raw `JsonElement` field values rather than a positional record tied to every current column. Optional fields may be absent or `null`. Per-field conversion and domain/database validation are deferred to a future normalization pipeline. Additional document or record fields are retained for inspection and produce unmapped-field diagnostics; they do not make the complete document invalid and are not a promise of persistence or lossless round-tripping.

Stage 3 export writes every mapped field above, including `null` optional values, from a single database snapshot. It uses the document representation directly rather than public API DTOs. Its accompanying internal snapshot lists only local media `storage_key` values and content types needed to read originals; it does not add another serialized format.

The archive form is `catalog.zip` with `catalog.json` plus each local original at `media/{storage_key}`. The current logical key is `{plugin_id}/{media_id}/original.{extension}`, so the ZIP entry is, for example, `media/{plugin_id}/{media_id}/original.png`. Export rejects unsafe or duplicate entry names and fails instead of returning a partial archive if an original cannot be read. It excludes machine-specific paths and provider URLs. External media has no archive bytes. A thumbnail is a deterministic sibling, not a separately serialized metadata or archive entry.

Stage 4 consumes this raw document through one normalization and validation pipeline. ZIP restore requires the stable UUIDs exported by Stage 3 and preserves them. Standalone JSON can allocate document-local UUIDs for records that omit their own `id`, including a simple plugin record containing only `name`; relationships still require a resolvable explicit identifier. The pipeline accepts absent optional collections and fields, validates known fields against current domain/EF constraints, and reports unknown document or record fields as `UnmappedField` warnings. A missing `slug` is derived from its plugin name; absent `last_checked_date` becomes `0001-01-01`; absent timestamps receive the Unix epoch or their valid supplied counterpart while preserving `created_at <= updated_at`; absent tag `color` becomes `#808080`; and absent media `sort_order` becomes `0`. These defaults apply only to absent or `null` metadata. A present malformed value remains an error and is not replaced. ZIP identity and explicit relationships remain required. Invalid known values, missing required values, duplicate IDs, broken relationships, and invalid media remain structured errors rather than silently discarded values.

The preview response has `summary`, `plugins`, and `globalIssues`. Each plugin result has `pluginId` (the supplied UUID, or `null` if JSON omitted the ID), display `name`, one of `OK`, `Warning`, or `Error`, and structured `issues` with `category`, `path`, and `message`. Any missing UUID is generated by Commit, not reserved by Preview. `summary.status` becomes `Error` when any plugin or global issue is an error, otherwise `Warning` when a warning exists, and otherwise `OK`. Global issues hold records that cannot be attached to one valid plugin. ZIP local media requires exactly one safe `media/{storage_key}` entry whose complete decompressed stream can be read and validated as PNG, JPEG, WebP, or GIF using the same signature, complete decode, decoded-pixel, and frame-count rules as Local upload. Its detected format must match the Local `original.{extension}` key and any non-null `content_type` metadata; a mismatch is `InvalidMedia`. For the current Local adapter, preview also verifies `{plugin_id}/{media_id}/original.{extension}` against the record ownership; that adapter convention is validation logic, not an added portable document field. Standalone JSON has no bytes, so any local `storage_key` is a `MissingMedia` error. Commit uses insert-only rules: create missing records and skip existing Plugins, Sites, Tags and Folders without changing them or their children. Reimporting the same archive is a no-op.


Каталогизированные данные принадлежат единой feature `CatalogContent`; Export и Import используют общий документ из восьми коллекций. Wipe — только TODO, не часть действующего API.


**Import pipeline (подготовка без записи).** Normalizer после чтения всех полей предоставляет `PreparedCatalog` с полными типизированными значениями всех восьми коллекций (доменные объекты для шести основных и пары Guid для двух связей). Независимые validation issues продолжают учитываться при Preview. Если хоть одна ошибка возникает при чтении, проверке связей или медиа, результат нельзя использовать для Commit. Изменений схемы БД, JSON-формата или правил значений по умолчанию нет.


**Import rule:** Create only missing Sites, Tags, Folders and Plugins; if a Plugin matches an existing ID, slug or script_name, skip it and all of its child records. Do not change any existing row. Preserve existing media and use the imported relationships only when inserting a new Plugin.


Import policy is exercised by a provider-neutral orchestration component: Preview and Commit both check existing destination IDs/slugs using the same insert-only operations; Preview does not write, while Commit inserts missing entities in order. A plugin unit is held within a persistence transaction while the handler saves its original media through the media port. On failure, dispose/rollback the unit before removing newly created media. Provider-specific PostgreSQL atomicity requires integration verification when such testing is requested.


**Preview expected inserts:** Besides validation issues, a valid Preview response includes `plannedChanges` (counts for the missing Sites, Tags, Folders and Plugins) and each plugin has `importAction=Add|Skip`. These use the same read-only existence checks used by Commit; no actual insert or file storage occurs. Repeating the same archive after Commit predicts zero inserts. The prediction can change if database contents change before Commit.


## Script identity (development baseline)

`Plugin.ScriptName` is generated from `Name` by removing whitespace when Create/import does not provide a usable value, preserving case and punctuation. Imported `script_name` is preserved when explicitly given. Conflicting rows are skipped; existing metadata never changes. Only the existing `InitialCreate` and model snapshot are updated; reset the development database rather than applying a schema migration.
