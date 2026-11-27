# RustServer.PluginCatalog — storage и перенос данных

**Статус:** архитектурная коррекция этапа 8. PostgreSQL metadata mapping и Local Filesystem adapter выбираются через configuration/DI. Catalog release artifact сам содержит раздельные provisioning tools; S3 adapter и инструмент переноса пока не реализуются.

## 1. Разделение хранения

Первая реализация будет разделять два вида данных:

| Данные | Первое хранилище | Что сохраняется |
| --- | --- | --- |
| Каталожные метаданные | PostgreSQL | Plugin, PluginSource, PluginMedia, стабильные UUID, подписи, порядок, `StorageKey` или `ExternalUrl` |
| Бинарные медиа | Local Filesystem | Оригиналы изображений/GIF и будущие производные варианты, например thumbnail |

Бинарные изображения и GIF **не хранятся BLOB в БД**. В БД не помещаются абсолютный путь, URL локального файла и прямой физический URL S3.

## 2. StorageKey и Local Filesystem

`StorageKey` — переносимый относительный логический ключ. Он определяет местоположение внутри выбранного media storage, но не знает его root и provider. Пример целевого расположения первого adapter:

```text
/var/lib/rustserver/plugin-catalog/media/
  {pluginId}/
    {mediaId}/
      original.png
      thumbnail.webp
```

В Stage 05 `StorageKey` всегда соответствует части `{pluginId}/{mediaId}/original.{extension}` (то есть **не** включает префикс `media/`); конкретное расширение определяется подтверждённым форматом. `thumbnail.webp` — детерминированный sibling и не имеет отдельного primary key. Путь выше — постоянные данные **вне release-каталога** приложения. Его нельзя выводить из current release, working directory, develop checkout или физического URL.

HTTP API строит URL доступа из идентификаторов и сервисной конфигурации. Он не передаёт клиенту `StorageKey` как разрешение на чтение произвольного файла.

Для внешнего видео/preview `PluginMedia.ExternalUrl` хранит абсолютный HTTP(S) URL, а `StorageKey` остаётся `null`. Для локально загруженного файла наоборот: `StorageKey` задан, `ExternalUrl` отсутствует. External URL не скачивается, не проксируется и не используется для server-side fetch. Thumbnail располагается рядом с оригиналом и не требует отдельного ключа/модели.

`MediaStorage:RootPath` — явная конфигурация adapter. Поставляемый Catalog `media` provisioning создаёт production root `/var/lib/rustserver/plugin-catalog/media/`; Development задаёт отдельный локальный root. Оба пути вне release/checkouts. Adapter не вычисляет root от assembly, release или checkout. Перед каждым чтением/записью он проверяет provider/options и доступность каталога, безопасно соединяет только validated portable key, отвергает `..`, absolute paths, backslash и любые existing symlink/reparse-point components. Root намеренно не создаётся при API startup или `/health`; `/health/ready` проверяет уже provisioned root без сохранения данных.

Upload сначала копируется с лимитом во временный файл под root. После magic-byte whitelist и полной decode-проверки PNG/JPEG/WebP/GIF adapter генерирует static WebP thumbnail (для GIF — из первого кадра) во временный файл и атомарно перемещает оба артефакта в final directory. Original не перекодируется. The Local adapter exposes this image check through the narrow `IPluginMediaContentValidator` port as well, so transfer preview validates the same supported signatures, full decode, 25,000,000 decoded-pixel, and 300-frame limits without a storage write or thumbnail generation. Лимиты по умолчанию: upload 10 MiB, суммарно 25,000,000 decoded pixels и 300 frames; HTTP multipart/body limits согласованы с upload limit. Эти лимиты защищают от неограниченного чтения и decompression bomb, но не являются заменой auth/authz boundary.

## 3. Резервирование и жизненный цикл

PostgreSQL, media root и конфигурация должны резервироваться независимо друг от друга, а также независимо от release-артефактов приложения и игровых snapshots. Резервная копия считается полезной только при возможности согласованно восстановить метаданные и файлы с теми же стабильными ID и `StorageKey`.

Catalog first-install hook содержит независимые операции `host`, `database` и `media`. `host` готовит Linux service account, config, systemd и Admin-gated Nginx. `database` устанавливает и запускает PostgreSQL, создаёт выделенную login role с правом `CREATEDB` или выдаёт это право существующей роли. `media` создаёт persistent storage root и systemd write access. **Provision не создаёт прикладную БД, таблицы или схему**; за них отвечает EF Core при старте API.

Повторная установка не удаляет роли, существующие БД/схему или файлы. Приложение на каждом старте вызывает `EnsureCreatedAsync()`, не изменяет существующие таблицы и не удаляет данные. Platform/Updater не знают Catalog provider или connection string.

Initial release installation follows a strict order: Platform Bootstrap →
Updater `Prepare` → explicit Catalog `host`/`database`/`media` → Updater
`Install`. Prepare verifies/stages the artifact and uses the generic root
Executor to re-verify and hand off a link-free copy into the root-owned,
non-group/world-writable `/opt/rustserver/plugin-catalog/prepared/<tag>/`
area. The handoff does not activate the release or run provisioning; Catalog
root commands reject mutable staging and run only from this prepared copy.
Update and Rollback do not run provisioning. The initial install configures PostgreSQL and the peer-authenticated service role with `CREATEDB`, but never creates the application database. EF Core Code First initializes it on API startup with `EnsureCreatedAsync()`. The `media` operation writes Catalog-managed systemd `ReadWritePaths` from the configured
Local root; changing that explicit root requires rerunning `media`, preserves
the former files and never relies on the default `/var/lib` path. `media` must
also run before first activation when an existing Local root needs no creation,
because that independent operation owns the systemd sandbox exception. A host created by the earlier
Platform-managed Catalog integration is migrated conservatively: Catalog host
provisioning accepts only the known legacy unit, saves a root-owned timestamped
backup and preserves its database, role and media values in Catalog-owned
configuration; an unknown unit stops for manual review. No database/media
state is deleted, reset or migrated automatically.

Upload выполняется в порядке `storage → DB metadata`; при неудаче записи metadata handler пытается удалить только что опубликованные original/thumbnail и логирует неудачный cleanup. Delete сначала commits DB metadata (одновременно снимая selected icon), затем удаляет files. Поэтому DB никогда не указывает на уже удалённые bytes; при filesystem error допустим orphan directory. Его можно безопасно повторно удалить тем же StorageKey через операционную процедуру; автоматический scan/job отсутствует на этом этапе.

Original и thumbnail immutable по media UUID. Endpoint content отдаёт `Cache-Control: public, max-age=31536000, immutable`; новый файл требует нового media ID, поэтому CDN/browser не видит старую версию как замену. Отдельный CDN или background worker не нужен.

## EF Core Code First — создание схемы при старте

`PluginCatalogDbContext` и его entity configurations — единственный источник схемы.
При каждом старте API вызывает `Database.EnsureCreatedAsync()`: с ролью
`LOGIN CREATEDB` EF Core создаёт отсутствующую отдельную базу данных, затем
таблицы, индексы и связи из модели. Миграции и SQL-генерация не запускаются из API или Provision.

`EnsureCreatedAsync()` не обновляет существующие таблицы, а при наличии
каких-либо пользовательских таблиц вообще не создаёт остальные. На disposable
Development стенде при изменении модели можно **вручную** пересоздать выделенную
БД. Автоматический drop/wipe запрещён; production data никогда не удаляются.

### Будущий EF Core Migrations flow — сохранён, но не активен

В репозитории остаются **ровно одна** `InitialCreate` migration,
`PluginCatalogDbContextModelSnapshot`, EF Core Design tools,
`IDesignTimeDbContextFactory` и отдельный Development-only `DevSchema`
(`MigrateAsync()`) runner. Они не вызываются при обычном API startup,
Updater Install/Update/Rollback или Provision. Текущая работа идёт в
Code First `EnsureCreatedAsync()` на пересоздаваемых Dev базах.

При переходе к migrations пересоздать baseline `InitialCreate` из
окончательной модели, подготовить **чистую БД** и применить её явным
инструментом миграций: тогда EF создаст `__EFMigrationsHistory`.
После этого следующие изменения схемы оформлять следующими миграциями.
На БД, уже созданной `EnsureCreatedAsync()`, нельзя просто вызвать
`MigrateAsync()`: таблицы существуют, но истории миграций нет. Нужен
новый чистый DB либо отдельное согласованное безопасное baselining.
Production migration activation откладывается до отдельного решения.


`plugins.last_checked_date` — PostgreSQL `date`, default `0001-01-01`.
Запуск API требует доступного PostgreSQL. Сам запрос `GET /health` не делает
DB IO, а `GET /health/ready` проверяет уже созданную схему без её изменения.

## 5. Выбор provider и будущие adapters

Бизнес-логика зависит от port для persistence метаданных и port для media storage, а не от PostgreSQL или Local Filesystem напрямую. Composition root выбирает implementation только по обязательным `Database:Provider` и `MediaStorage:Provider`; missing/unsupported value is a startup/provisioning error and never falls back to a default. Сейчас точные supported values — `PostgreSql` and `Local` respectively.

| Граница | Первая реализация | Будущее, которое остаётся возможным |
| --- | --- | --- |
| Persistence | PostgreSQL | PostgreSQL → MS SQL Server или отдельный database API/service adapter |
| Media storage | Local Filesystem | Local Filesystem → S3 или отдельный Storage API/service adapter |

Сейчас не создаются дополнительные микросервисы и не пишутся adapters для MS SQL/S3. Их существование в таблице не является обязательством преждевременной реализации.

## 6. Catalog Transfer data format (Stages 3-4 export and preview)

Catalog Transfer will move a logical catalog with media rather than use `pg_dump`. Its portable document is a single `catalog.json` whose top-level arrays are the actual tables `plugins`, `plugin_sources`, `plugin_media`, `sites`, `tags`, `folders`, `plugin_tags`, and `plugin_folders`. Record fields use the mapped PostgreSQL snake_case column names. Stable UUIDs and the explicit foreign-key columns retain relationships across supported providers; provider-specific IDs are never introduced.

ZIP export and restore use only this layout:

```text
catalog.zip
├── catalog.json
└── media/
    └── {storage_key}
```

There is no manifest, checksum file, or schema version for ordinary metadata evolution. For a local original, the ZIP entry is exactly `media/{storage_key}`; the logical key does not include `media/` itself. The current Local adapter therefore writes entries such as `media/{pluginId}/{mediaId}/original.png`. Thumbnails are deterministic storage derivatives and are not separate primary archive items. `external_url` remains metadata only, so no external content is fetched or embedded.

Stage 4 implements the shared normalization and validation pipeline for preview. It consumes both a standalone JSON document and `catalog.json` from a ZIP through the same `CatalogContentDocument` representation. ZIP restore preserves input UUIDs. JSON import has no local bytes and may generate document-local UUIDs for records that omit their own IDs while resolving explicit document relationships. Missing metadata has documented safe defaults where the current model needs a value: plugin slug derives from name, `last_checked_date` is `0001-01-01`, timestamps use the Unix epoch or a valid supplied counterpart in order, tag color is `#808080`, and media sort order is `0`. Explicit malformed metadata remains a blocking diagnostic rather than being defaulted. Unknown fields are warnings and are not guaranteed persistence or lossless round-trip. Broken foreign-key relationships, violated current domain/database constraints, a Local ownership key that is not `{plugin_id}/{media_id}/original.{extension}`, an unreadable ZIP original that is present, or a ZIP original that fails the Local signature/full-decode/image-limit validation or conflicts with its key extension or supplied content type block preview and commit. Preview produces `OK`, `Warning`, or `Error` per plugin and retains global diagnostics for unassociated records.

Commit supports a nonempty destination with insert-only semantics. Existing sites, tags and folders are unchanged when their UUIDs already exist. Existing plugins (by UUID or slug) are skipped entirely, including all their sources, media and tag/folder links; absent plugins are inserted with their valid original relationships. Local media without corresponding ZIP originals is omitted; standalone JSON does not import local media, and any selected missing icon is cleared. External URL media is retained. No implicit delete, automatic migration, Switch or Rollback. Provider migrations (PostgreSQL → MS SQL Server or Local → S3) remain separate future work that can consume this provider-neutral logical format.

Stage 3 implements `GET /api/export`. Its dedicated PostgreSQL reader uses a `REPEATABLE READ` transaction and no-tracking EF queries so all eight collections form one logical snapshot. The export handler writes a complete ZIP to a bounded temporary file before returning it, then the HTTP response owns cleanup of that file. It reads each local original through `IPluginMediaStorage`, validates every `media/{storage_key}` entry name, rejects duplicates and fails the whole request if an original cannot be read or exceeds the transfer limit. It does not read thumbnails or external URLs.

Stage 4 implements `POST /api/restore/preview` only. It reads a bounded request of at most 68 MiB and never writes to the database, media storage, or arbitrary filesystem paths. A ZIP allows exactly one `catalog.json` and media originals; it rejects unsafe, duplicate, or unexpected entries before any future restore work. Missing local image originals are omitted from the prepared catalog instead of causing an error. The shared export/preview limits are 68 MiB for the completed archive/request, 4 MiB for catalog JSON, 1,000 entries, 10 MiB per local media entry, and 64 MiB for total expanded data. Preview reads each decompressed media stream to its end into a bounded in-memory buffer, checks actual as well as declared limits, and passes it to the Local image-validation port; the ZIP is not extracted and validation creates neither originals nor thumbnails. It retains record-level unreadable and invalid-media diagnostics when the ZIP API provides one. Commit and media restoration are implemented as independent operations.

EF Core Code First model включает tags, folders и таблицы связей.

Site BaseUrl в текущей модели допускает null.

The legacy Import, Export, and Restore implementation has been removed. Its prior ZIP format is not supported. The replacement Stages 3-4 format above supports ZIP export and read-only preview; restore commit now performs insert-only imports with per-plugin transaction boundaries.

## First-install diagnostic contract

When `RUSTSERVER_PROVISIONING_DIAGNOSTIC` is supplied by the Updater Executor, the Catalog install hook writes a bounded version 1 JSON record containing fixed non-secret stage, category and reason identifiers on failure. Host, database and media are distinct stages. PostgreSQL and other external command errors are classified by Catalog without embedding their output or configuration in that JSON record. The hook and its subprocesses retain their normal stdout/stderr; the Updater captures bounded output separately and exposes it through its operation API under the existing Emergency access boundary. Standalone provisioning and the protected artifact boundary are unchanged.

Provisioning checks PostgreSQL service and role permissions only. Startup performs EF Core EnsureCreatedAsync without deleting existing data.


`CatalogContent` объединяет Export/Import; папка `Wipe` зарезервирована только под TODO. Этот рефакторинг не меняет физическое хранилище, схему БД или существующие операции удаления.


Incremental import does not run first-install provisioning, schema migrations, or database wipe. All media originals included in a ZIP are validated; only originals for newly imported plugins are restored through the configured `IPluginMediaStorage` provider (which also creates thumbnails for Local). If storage save fails, no plugin metadata should be committed for that unit; on DB rollback, clean up media written for the unsuccessful plugin. Earlier successfully inserted plugin units are unaffected.


The Import pipeline is split into application orchestration and adapters. `CatalogImportOrchestrator` owns the incremental sequence, insert-if-absent policy and file compensation. `ICatalogImportStore` owns provider-neutral reads and writes, `ICatalogImportUnit` is the commit/rollback transaction boundary; `IPluginMediaStorage` continues to own media bytes. PostgreSQL has no catalog import workflow decisions. Application-level unit tests directly exercise this policy with fake ports. Existing three HTTP endpoints, archive layout and provider configuration stay unchanged.

## Catalog Wipe: media and abandoned

The explicit `POST /api/wipe` empties the configured Local `MediaStorage:RootPath` and its sibling `abandoned` under the same data parent, together with the eight mapped Catalog data tables. Table cleanup uses EF Core `ExecuteDeleteAsync()` in a single database transaction; the operation does not use a database provisioning phase or rebuild the EF schema. Only those two data directories are cleared; their parent/root paths and PostgreSQL schema remain. The storage adapter refuses symlinks/reparse points and unsafe directory roots.

Wipe validates both directory trees before database mutation, commits the DB wipe, then removes file contents. A file cleanup failure returns `503` and can be retried; it may leave orphaned files but not dangling DB references. Wipe does not invoke provisioning or create the sibling `abandoned` directory. An absent sibling is treated as empty; an existing sibling is checked for safe path and write access before clearing the database. Deployment filesystem permissions are an independent host concern, not part of EF Core. Do not run Wipe concurrently with Catalog mutations.


## ScriptName — resettable Code First schema

The `plugins.script_name` column is nullable PostgreSQL `citext`, with a unique index for case-insensitive identity. `EnsureCreatedAsync()` creates this schema only for a fresh database. The single existing `InitialCreate` and its model snapshot reflect the same schema. No additive migration, backfill or automatic database wipe is introduced; the operator explicitly recreates the development database. Existing import/export behavior is extended with `script_name` while preserving UUIDs and insert-only Skip on identity conflicts.
