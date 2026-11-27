# RustServer.PluginCatalog — REST API каталога

**Статус:** архитектурная коррекция этапа 8. Этот документ синхронизирован с Development OpenAPI `GET /openapi/v1.json`; Swagger UI не подключён.

## 1. Границы и общие правила

- API описывает записи **каталога**, а не установленный, загруженный или запущенный Rust-плагин. Git, Deploy, игровые файлы, Web UI, S3, MS SQL и DataMigration не входят в контракт.
- Базовый префикс — `/api`. Идентификаторы передаются как UUID. Все timestamps — ISO 8601 с offset (`date-time`) и представляют UTC-время, записанное backend.
- Успешные JSON-ответы используют camelCase. Ошибки имеют media type `application/problem+json` и machine-readable поле `code`.
- API не раскрывает `StorageKey`, physical path, connection string или provider-specific URL. `accessUrl` строится из стабильных API UUID; внешний URL возвращается только как `accessUrl` соответствующей external media.
- Аутентификация и авторизация пока не реализованы. Upload и управление каталогом **нельзя** публиковать как production-ready public API до согласованной надёжной authn/authz boundary.
- The legacy Import and its two routes are removed permanently. Catalog Transfer Stages 3-4 register `GET /api/export` and `POST /api/restore/preview`. `POST /api/restore/commit` is now registered as an additive import operation.

## 2. Health

| Endpoint | Meaning | Response |
| --- | --- | --- |
| `GET /health` | Liveness only; no PostgreSQL or media-root I/O. | `200` while the process is alive. |
| `GET /health/ready` | Deployment readiness. It calls provider-neutral readiness probes for the configured Catalog database and media storage. PostgreSQL currently reads required tables; Local Filesystem checks an existing root with an auto-deleted probe file. | `200` when configured dependencies are usable; `503` otherwise. It never creates schema, media root, or Catalog data. |

`/health/ready` is an operational readiness endpoint, not a CRUD capability. It neither provisions nor migrates dependencies, and must not be used to trigger provisioning.

## CatalogContent (Export, Preview, Commit)

The replacement feature has exactly three routes. Импорт повторно использует имеющийся тег при совпадении имени (trim, без учёта регистра), сохраняя его UUID, имя и цвет. Ссылки `plugin_tags` импортируемых плагинов переназначаются на канонический UUID; одноимённые теги внутри архива также объединяются. `tagsAdded` считает только новые имена. Ранее возникшие дубли в целевой БД не удаляются автоматически. `GET /api/export` is available and returns `200 application/zip` with the download filename `catalog.zip`. `POST /api/restore/preview` is available and accepts either an `application/json` catalog document or an `application/zip` containing `catalog.json` and local media. `POST /api/restore/commit` is registered and accepts the same JSON/ZIP inputs for additive import. There is intentionally no `/api/import/*` route.

`catalog.json` has top-level arrays named `plugins`, `plugin_sources`, `plugin_media`, `sites`, `tags`, `folders`, `plugin_tags`, and `plugin_folders`. Every known field uses its PostgreSQL snake_case column name, not the API DTO camelCase name. It has no `manifest.json` companion and no schema version for ordinary metadata evolution. The ZIP layout is exactly:

```text
catalog.zip
├── catalog.json
└── media/
    └── {storage_key}
```

Each local `plugin_media.storage_key` maps to exactly `media/{storage_key}`. It is a logical portable key, never an absolute path or provider URL. ZIP export includes local original bytes only; the current thumbnail is a deterministic derivative and has no independent key. External media stays as `external_url` metadata and is not downloaded.

The export serializes every mapped field, including optional fields whose value is `null`. This is one complete representative `catalog.json` payload; it has a local selected icon, an external media record, a source linked to a site, and both classification relationships:

```json
{
  "plugins": [
    {
      "id": "11111111-1111-1111-1111-111111111111",
      "name": "Example Plugin",
      "slug": "example-plugin",
      "description": "Representative catalog entry.",
      "author": "Example Author",
      "notes": "Operator note.",
      "source_description": "Source metadata in Markdown.",
      "price": 12.5,
      "currency": "USD",
      "current_known_version": "1.2.3",
      "last_published_date": "2026-10-20",
      "last_checked_date": "2026-10-21",
      "icon_media_id": "22222222-2222-2222-2222-222222222222",
      "created_at": "2026-10-01T10:00:00+00:00",
      "updated_at": "2026-10-22T12:30:00+00:00"
    }
  ],
  "plugin_sources": [
    {
      "id": "33333333-3333-3333-3333-333333333333",
      "plugin_id": "11111111-1111-1111-1111-111111111111",
      "site_id": "44444444-4444-4444-4444-444444444444",
      "url": "https://example.test/plugins/example-plugin",
      "label": "Listing"
    }
  ],
  "plugin_media": [
    {
      "id": "22222222-2222-2222-2222-222222222222",
      "plugin_id": "11111111-1111-1111-1111-111111111111",
      "kind": "Icon",
      "caption": "Primary icon",
      "sort_order": 0,
      "storage_key": "11111111-1111-1111-1111-111111111111/22222222-2222-2222-2222-222222222222/original.png",
      "external_url": null,
      "content_type": "image/png"
    },
    {
      "id": "55555555-5555-5555-5555-555555555555",
      "plugin_id": "11111111-1111-1111-1111-111111111111",
      "kind": "Video",
      "caption": "External preview",
      "sort_order": 1,
      "storage_key": null,
      "external_url": "https://video.example.test/watch/example-plugin",
      "content_type": null
    }
  ],
  "sites": [
    {
      "id": "44444444-4444-4444-4444-444444444444",
      "name": "Example Site",
      "base_url": "https://example.test/"
    }
  ],
  "tags": [
    {
      "id": "66666666-6666-6666-6666-666666666666",
      "name": "Featured",
      "color": "#336699"
    }
  ],
  "folders": [
    {
      "id": "77777777-7777-7777-7777-777777777777",
      "name": "Examples"
    }
  ],
  "plugin_tags": [
    {
      "plugin_id": "11111111-1111-1111-1111-111111111111",
      "tag_id": "66666666-6666-6666-6666-666666666666"
    }
  ],
  "plugin_folders": [
    {
      "plugin_id": "11111111-1111-1111-1111-111111111111",
      "folder_id": "77777777-7777-7777-7777-777777777777"
    }
  ]
}
```

ZIP restore preserves UUIDs and relationships. JSON import has no local media bytes and can generate document-local identifiers for records that omit their own `id`, including a plugin skeleton containing only `name`; relationships still require a resolvable explicit ID. Both inputs use the same normalization and validation. Missing metadata with a safe domain value is normalized: `slug` derives from `name`, `last_checked_date` becomes `0001-01-01`, missing timestamps use the Unix epoch or their valid counterpart without reversing their order, tag `color` becomes `#808080`, and media `sort_order` becomes `0`. These defaults apply only when the field is absent or `null`; a supplied malformed value is an error. Unknown fields create `UnmappedField` warnings rather than invalidating the whole document, but are not guaranteed to persist or round-trip. Broken references, required identity/ownership fields, current domain/EF constraints, unreadable ZIP originals that are present, an unsupported or invalid decoded image, a detected format that conflicts with `storage_key` or supplied `content_type`, and a Local `storage_key` that does not match `{plugin_id}/{media_id}/original.{extension}` are blocking errors.

Local media records without a corresponding original in the ZIP (or in standalone JSON) are skipped rather than persisted with a broken `storage_key`. Selected `icon_media_id` is set to null if its local original was skipped. External URL media is retained as metadata. Missing image bytes do not prevent importing the plugin and its tags, folders or sources. Present but corrupt images still fail validation.

`POST /api/restore/preview` returns `200 application/json` when the input can be read, even if individual records are invalid. It returns `400` for unreadable JSON or invalid ZIP structure, `413` for a request or ZIP resource limit, and `415` for another content type. Export and preview share a 68 MiB completed ZIP/request limit, a 4 MiB `catalog.json` limit, at most 1,000 entries, a 10 MiB original limit per media entry, and 64 MiB total uncompressed data. These limits match the current Local upload default for one original and bound both the export temporary file and preview input; an archive returned by export is therefore not rejected by preview solely for size. Preview reads every media stream completely into a bounded in-memory buffer, never extracts the ZIP, and validates it through the same Local image signature, complete decode, frame, and decoded-pixel limits as upload. It reports damaged, unreadable, unsupported, invalid, or metadata-inconsistent contents as `InvalidMedia` where it can associate the entry with a `plugin_media` record. The response format is:

```json
{
  "summary": {
    "status": "Warning",
    "totalPlugins": 1,
    "okPlugins": 0,
    "warningPlugins": 1,
    "errorPlugins": 0,
    "globalIssueCount": 0
  },
  "plugins": [
    {
      "pluginId": "11111111-1111-1111-1111-111111111111",
      "name": "Example Plugin",
      "status": "Warning",
      "issues": [
        {
          "category": "UnmappedField",
          "path": "plugins[0].future_field",
          "message": "The field is not mapped by the current catalog model."
        }
      ]
    }
  ],
  "globalIssues": []
}
```

Each issue has `category`, `path`, and `message`. Current categories are `InvalidField`, `UnmappedField`, `MissingRequiredField`, `InvalidRelationship`, `MissingMedia`, `InvalidMedia`, and `DuplicateIdentifier`. A plugin status is `Error` if it has an error issue, `Warning` if it has only warnings, and `OK` otherwise. Global issues represent records that cannot be attributed to a valid plugin; they also affect `summary.status`. Preview is read-only: it does not write the database, create media, generate thumbnails, or alter catalog records. For a JSON plugin record without an explicit `id`, Preview returns `pluginId: null` instead of exposing a temporary generated UUID; Commit generates the persistent UUID separately. The Add/Skip action is still predicted using the normalized plugin identity and slug. Existing destination IDs and slugs are not Preview errors; Commit skips matching records without modifying them.

Commit inserts missing catalog records only. Existing Sites, Tags, Folders and Plugins (matched by ID or slug) are skipped without modification; repeating the same archive is a no-op.

## 2. DTO

### PluginSummaryDto

| Поле | Тип | Значение |
| --- | --- | --- |
| `id` | UUID | Стабильный ID Plugin. |
| `name` | string | Отображаемое имя. |
| `slug` | string | Нормализованный lowercase идентификатор. |
| `shortDescription` | string | Краткое описание, обрезанное до 240 символов; пустая строка при отсутствии. |
| `description`, `author`, `notes`, `sourceDescription`, `currency` | string \| null | Необязательные поля карточки; `sourceDescription` — Markdown. |
| `price` | decimal \| null | Неотрицательная цена; наличие цены не означает покупку. |
| `currentKnownVersion` | string \| null | Известная в каталоге версия, не версия установленного Rust-плагина. |
| `lastPublishedDate` | date \| null | Календарная дата публикации `YYYY-MM-DD`. |
| `lastCheckedDate` | date | Последняя попытка проверки версии, UTC `YYYY-MM-DD`; `0001-01-01` означает «never checked». Non-null for all catalog records. |
| `updatedAt` | date-time | Время изменения записи каталога. |
| `icon` | `PluginIconDto` \| null | Выбранная иконка или `null`. Список получает её одним paged DB query, без N+1. |

List summaries include `sources` as `PluginSourceDto[]`, ordered by UUID. Sources are loaded in bounded page-level queries without N+1 requests.

All plugin summaries and details additionally expose `scriptName: string`, the Oxide script file basename without `.cs`. It is an operator-managed match hint, not runtime installation metadata.

### PluginDetailsDto

Содержит все поля `PluginSummaryDto`, а также:

| Поле | Тип | Значение |
| --- | --- | --- |
| `description` | string \| null | Краткое описание. |
| `createdAt` | date-time | Время создания записи каталога. |
| `sources` | `PluginSourceDto[]` | Sources ordered by UUID. |
| `iconMediaId` | UUID \| null | Selected icon ID или `null`. |
| `media` | `PluginMediaDto[]` | Вся галерея, упорядоченная по `sortOrder`, затем UUID. |

### PluginIconDto

| Поле | Тип | Значение |
| --- | --- | --- |
| `id` | UUID | ID media с kind `Icon`. |
| `accessUrl` | string | Relative API URL original. |
| `thumbnailAccessUrl` | string | Relative API URL static WebP thumbnail. |
| `contentType` | string | Content type подтверждённого original. |

### PluginMediaDto

| Поле | Тип | Значение |
| --- | --- | --- |
| `id` | UUID | Стабильный ID media. |
| `kind` | string enum | `Icon`, `Screenshot`, `AnimatedImage`, `Video`, `Preview`, `Technical`. |
| `caption` | string \| null | Подпись оператора. |
| `sortOrder` | integer | Неотрицательный порядок в галерее. |
| `contentType` | string \| null | Подтверждённый тип local original; у external link — `null`. |
| `accessUrl` | string | Для local media — URL original; для external media — сохранённый absolute HTTP(S) URL. |
| `thumbnailAccessUrl` | string \| null | URL local static WebP thumbnail; external media не имеет thumbnail. |

### PluginSourceDto и PagedResultDto

`PluginSourceDto` contains `id`, optional `siteId`, `url` and optional `label`. `PagedResultDto<T>` contains `items`, `page`, `pageSize`, `totalItems`, `totalPages`.

## 3. Plugin и Source requests

`CreatePluginRequest` и `UpdatePluginRequest` содержат `name`, `author`, `description`, `sourceDescription`, `notes`, `price`, `currency`, `currentKnownVersion`, `lastPublishedDate`, `sources`, `tagIds`, `folderIds`. Единственное обязательное поле — непустое `name` (до 200 символов). `scriptName` is optional: missing, null or blank on Create generates a suggestion from `name` by removing whitespace. PUT with missing/null `scriptName` preserves the existing value; an explicit value replaces it without normalization. Maximum 200 characters, no file paths, control characters, or `.cs`/`.disabled` suffix. Unique case-insensitive values are enforced by PostgreSQL `citext`; a collision returns 409 `script_name_conflict`. `author` ограничен 200, `description` — 8000, `currentKnownVersion` — 100 символами; `notes` и Markdown `sourceDescription` не имеют заданного прикладного лимита. Цена и валюта задаются вместе: цена неотрицательная, не более двух знаков после запятой и 9999999999999999.99; валюта — три латинские буквы, сохраняется uppercase. `lastPublishedDate` — календарная дата `YYYY-MM-DD`. Каждый элемент `sources` содержит обязательный URL и необязательные `siteId` и `label`; все переданные ID должны существовать. Массивы заменяют соответствующие коллекции, отсутствие или null означает пустую коллекцию. PUT заменяет все поля, null очищает необязательные значения. Поля и связи сохраняются одним commit БД. Slug создаёт сервер из имени; при редактировании он остаётся стабильным.

Пример POST или PUT:

```json
{
  "name": "Example",
  "author": "Author",
  "currentKnownVersion": "1.2.3",
  "lastPublishedDate": "2026-10-18",
  "sources": [{ "url": "https://example.org/plugin", "siteId": null, "label": "Home" }],
  "tagIds": [],
  "folderIds": []
}
```

`CreateSourceRequest` and `UpdateSourceRequest` contain optional `siteId`, required absolute HTTP(S) `url` up to 2048 characters and optional `label` up to 200 characters.

`GET /api/plugins` accepts `page`, `pageSize`, `search`, and optional `siteId`. Search matches name, slug, description, or author case-insensitively. Filtering, total, deterministic sorting (`name ASC`, `id ASC`) and pagination execute in DB; the site filter uses existence and does not duplicate plugins.

`GET /api/sites`, `GET /api/sites/{id}`, `POST /api/sites`, `PUT /api/sites/{id}` and `DELETE /api/sites/{id}` manage sites. Requests contain required `name` and optional `baseUrl`; responses also include `id`. Unknown sites return `404 site_not_found`, including when referenced by a source. Deletion clears source references and preserves sources.

### Version refresh

`POST /api/plugins/{pluginId}/version/refresh` has no request body. A successful refresh of an existing plugin records `lastCheckedDate` (current UTC calendar date), including when the version is unchanged; this date is independent of `updatedAt`. A failed refresh (missing source, unsupported provider, invalid result, or provider error) resets `lastCheckedDate` to `0001-01-01` (`Never`) in persistence, preserving the known version and publication date. A missing plugin remains `404` without a write. It reads the first PluginSource ordered by UUID and asks `IVersionProviderFactory` to select a registered `IVersionProvider` from the canonical host of source `url`. A provider receives the stored Plugin name and source `url`, and returns a latest version with an optional publication date. Site metadata does not participate in provider selection. The endpoint never parses versions as SemVer, does not try another Source and does not call an unregistered provider.

For Codefling `/{kind}/{slug}` URLs (`kind` strictly `plugins` or `extensions`), the provider uses the official [Codefling Database API](https://codefling.com/db/) at `https://codefling.com/db/?category={categoryId}&title={encodedPluginName}` with category `2` for plugins and `19` for extensions, and confirms both exact returned `title` and canonical `url`; it never downloads the full category or uses fuzzy matching. Codefling `updated` (Unix seconds) is converted to a UTC calendar date and exposed as `publishedDate` for the catalog's `Last Update` field. Missing or invalid timestamps do not supply a date; the handler retains the existing date in that case. A valid Codefling response with no exact title-and-URL match returns `422 codefling_plugin_not_found` with detail `Plugin was not found on Codefling. Check the plugin name and source URL.` A network, timeout, non-success HTTP response or invalid API JSON returns `503 codefling_unavailable`; neither outcome changes known version or publication date, but both reset `lastCheckedDate` to `0001-01-01` (`Never`). Codefling connection settings are loaded from `ExternalVersions:Codefling`: `BaseUrl`, `DatabasePath`, `Categories` mapping `plugins` to `2` and `extensions` to `19`, and `TimeoutSeconds` (1-300, default 15). Lookup semantics remain unchanged. For non-success Codefling upstream HTTP responses, `503 codefling_unavailable` now exposes upstream status, reason phrase and a sanitized excerpt of up to 512 characters from the upstream body in Problem Details `detail` (as in uMod). Network/timeout/invalid JSON errors include a brief diagnostic. The successful response without an exact resource match still returns `422 codefling_plugin_not_found`; its message uses English.
For uMod, `ExternalVersions:Umod` configures `BaseUrl`, `SourcePathPrefix`, `LatestVersionPathTemplate`, `ExtensionSourcePathPrefix`, `ExtensionLatestVersionPathTemplate`, and `TimeoutSeconds` (1-300 seconds; appsettings default 15). Plugin sources such as `https://umod.org/plugins/backpacks` resolve to `https://umod.org/plugins/backpacks/latest.json`; extension sources such as `https://umod.org/extensions/discord` resolve to `https://umod.org/extensions/discord/latest.json` using the analogous release-JSON route. The extension JSON endpoint is not yet verified against the live upstream; an unsupported or invalid response is reported through existing provider failure diagnostics rather than as an unregistered provider. The JSON `version` and UTC date of release `created_at_atom` populate catalog metadata. The `updated_at_atom` field represents changes to the release record and is never used to infer publication date. If `created_at_atom` is absent or invalid, no publication date is supplied and the saved date is retained. On HTTP 404 the endpoint returns `422 umod_plugin_not_found`, and for other non-success upstream statuses it returns `503 umod_unavailable`. In either case, Problem Details `detail` includes the upstream status, reason phrase and a sanitized, max-512-character response-body excerpt; it is not just a status code. Network/timeout/invalid JSON failures return `503 umod_unavailable` with a brief diagnostic. Only successful refreshes record the current `lastCheckedDate`; failures reset it to `Never`. The operation inspects only the first Source.
For RustHQ, `ExternalVersions:RustHq` configures `BaseUrl`, `ProductPathPrefix`, `ManifestBaseUrl`, `ProductManifestPathTemplate`, and `TimeoutSeconds` (1-300 seconds, default 15). With source `https://rusthq.com/product/alphaloot`, one anonymous GET requests `https://data.rusthq.com/v1/product/alphaloot.json`; no category manifest is downloaded. The provider validates the returned product `slug` and canonical `url` (without restricting product category, so Applications as well as Plugins are accepted) before mapping `version` and the UTC date from `updated_at` (product last-update timestamp). Missing/invalid timestamps return no date, preserving the last known catalog date. HTTP 404 returns `422 rusthq_plugin_not_found`; invalid JSON, mismatched product identity, missing version, other HTTP failures and timeouts return `503 rusthq_unavailable`. Failed lookups reset only `lastCheckedDate` to `Never`. No HTML parsing, ETag/cache, API key, redirects, retries or background schedule is involved.

For RogueDepot, `ExternalVersions:RogueDepot` configures `BaseUrl`, `ListingPathPrefix`, `LookupPath`, and `TimeoutSeconds` (1-300 seconds, default 15). For source `https://roguedepot.com/listing/Razor/auto-farm`, the adapter issues one anonymous `GET https://roguedepot.com/api/v1/listings?name=Auto%20Farm`. The `name` query value is derived from the validated source slug by replacing separators and title-casing, not from the potentially different saved Plugin name; no second attempt is made. The JSON response is `{ "plugin": { ... } }` rather than `{ "results": [...] }`. The adapter validates `plugin.slug` and `plugin.creator.username` against the source. `plugin.currentVersion` supplies the version; the matching entry in `plugin.versions[]` supplies the UTC publication date from `publishedAt`, NOT `plugin.updatedAt`. A missing/malformed or nonmatching release timestamp supplies no date; the last known date is retained. HTTP 404 or no correctly identified product gives `422 rogue_depot_plugin_not_found`; upstream HTTP/network/timeout failure detail includes the exact generated anonymous GET URL (no credentials or private parameters) so the operator can reproduce the request; invalid JSON, absent current version, HTTP 429/other HTTP failures, timeout and transport failures give `503 rogue_depot_unavailable`. This is an explicit single-source refresh with no API key, caching, HTML parsing, bulk updates or new endpoints. Names not derivable from slug may not resolve; a mismatch never silently updates another product.

Success is `200`:

```json
{
  "pluginId": "uuid",
  "sourceId": "uuid",
  "previousVersion": "1.2.0",
  "latestVersion": "1.3.0",
  "publishedDate": "2026-10-21",
  "lastCheckedDate": "2026-10-22",
  "status": "updated"
}
```

The successful refresh response additionally includes non-null `lastCheckedDate` (UTC date). Failures retain the existing Problem Details schema; the persisted `lastCheckedDate` becomes `0001-01-01` (`Never`) and the Web catalog shows it immediately. `previousVersion` and `publishedDate` may be `null`. `publishedDate` is the resulting catalog date: a provider without a date preserves the previously known date. `status` is `updated` only when version metadata changed, otherwise `unchanged`; unchanged refreshes still record `lastCheckedDate` without changing the catalog's `updatedAt`.

## 4. Media requests, upload и content

### Multipart `POST /api/plugins/{pluginId}/media`

`multipart/form-data` содержит один обязательный part `file`, обязательный `kind`, optional `caption` и required `sortOrder` (integer `>= 0`). Local upload разрешает kind `Icon`, `Screenshot`, `AnimatedImage`, `Preview` и `Technical` и только PNG, JPEG, WebP или GIF. Client filename, extension и declared `Content-Type` не являются источником истины.

Backend применяет согласованный 10 MiB multipart/request limit; format определяет magic-byte whitelist и полная decode-проверка. Также разрешены не более 25,000,000 decoded pixels и 300 frames. `original` сохраняется без изменений, а рядом генерируется static `thumbnail.webp` (для GIF — первый frame). Успешный ответ — `201 PluginMediaDto`.

### JSON external media

`POST /api/plugins/{pluginId}/media/external` принимает JSON:

```json
{
  "kind": "Video",
  "externalUrl": "https://example.test/preview",
  "caption": "Optional label",
  "sortOrder": 0
}
```

Разрешены только kind `Video`, `Preview` или `Technical`, non-empty absolute HTTP(S) `externalUrl`, caption до 500 символов и non-negative `sortOrder`. Endpoint не скачивает, не проверяет доступность, не проксирует и не запрашивает этот URL server-side. Успех — `201 PluginMediaDto` с external `accessUrl` и null `contentType`/`thumbnailAccessUrl`.

### Metadata, icon и bytes

`PUT /api/plugins/{pluginId}/media/{mediaId}` принимает JSON `{ "caption": string|null, "sortOrder": integer }`; он меняет только metadata, не заменяет bytes и ID. `PUT /api/plugins/{pluginId}/icon` принимает `{ "mediaId": UUID|null }`: null снимает selection, иначе media обязано принадлежать route plugin и иметь kind `Icon`.

`GET /api/plugins/{pluginId}/media/{mediaId}/content` отдаёт original local bytes с сохранённым `Content-Type`. Optional exact query `variant=thumbnail` отдаёт `image/webp`; любые другие значения — `400`. External media не имеет content endpoint и возвращает `409`. Original и thumbnail immutable по UUID и содержат `Cache-Control: public, max-age=31536000, immutable`.

## 5. Маршруты

| Метод и маршрут | Успех | Ошибки |
| --- | --- | --- |
| `POST /api/wipe` | `204 No Content` | `400 validation_failed`, `503 catalog_wipe_failed` |
| `GET /api/export` | `200 application/zip`, filename `catalog.zip` | `500` when the export cannot assemble a complete archive |
| `POST /api/restore/preview` | `200 RestorePreviewResponse` | `400 invalid_transfer_input`, `413 transfer_input_too_large`, `415 unsupported_transfer_media_type` |
| `GET /api/plugins` | `200 PagedResultDto<PluginSummaryDto>` | `400 validation_failed` |
| `POST /api/plugins/resolve` | `200 ResolvePluginsResponse` | `400 validation_failed` |
| `POST /api/plugins` | `201 PluginDetailsDto` | `400 validation_failed`, `409 slug_conflict` |
| `GET /api/plugins/{pluginId}` | `200 PluginDetailsDto` | `404 plugin_not_found` |
| `PUT /api/plugins/{pluginId}` | `200 PluginDetailsDto` | `400 validation_failed`, `404 plugin_not_found`, `409 slug_conflict` |
| `DELETE /api/plugins/{pluginId}` | `204` | `404 plugin_not_found` |
| `POST /api/plugins/{pluginId}/version/refresh` | `200 RefreshPluginVersionResponse` | `404 plugin_not_found`, `422 plugin_has_no_sources` / `version_provider_not_supported` / `version_provider_returned_no_usable_version` / `codefling_plugin_not_found` / `umod_plugin_not_found` / `rusthq_plugin_not_found` / `rogue_depot_plugin_not_found`, `503 codefling_unavailable` / `umod_unavailable` / `rusthq_unavailable` / `rogue_depot_unavailable` |
| `GET`, `POST /api/plugins/{pluginId}/sources` | `200 PluginSourceDto[]` / `201 PluginSourceDto` | `400 validation_failed`, `404 plugin_not_found` |
| `PUT`, `DELETE /api/plugins/{pluginId}/sources/{sourceId}` | `200 PluginSourceDto` / `204` | `400 validation_failed`, `404 source_not_found` |
| `GET /api/plugins/{pluginId}/media` | `200 PluginMediaDto[]` | `404 plugin_not_found` |
| `POST /api/plugins/{pluginId}/media` | `201 PluginMediaDto` | `400 validation_failed`, `404 plugin_not_found`, `413 upload_too_large`, `415 unsupported_media_type`, `503 media_storage_unavailable` |
| `POST /api/plugins/{pluginId}/media/external` | `201 PluginMediaDto` | `400 validation_failed`, `404 plugin_not_found` |
| `PUT /api/plugins/{pluginId}/media/{mediaId}` | `200 PluginMediaDto` | `400 validation_failed`, `404 media_not_found` |
| `DELETE /api/plugins/{pluginId}/media/{mediaId}` | `204` | `404 media_not_found` |
| `PUT /api/plugins/{pluginId}/icon` | `200 PluginDetailsDto` | `400 validation_failed`, `404 plugin_not_found`/`media_not_found`, `409 media_is_not_icon` |
| `GET /api/plugins/{pluginId}/media/{mediaId}/content` | bytes original/thumbnail | `400 validation_failed`, `404 media_not_found`, `409 external_media_has_no_content`, `503 media_content_unavailable` |

Ownership is always checked. Deleting selected icon clears its selection before media metadata deletion. `DELETE Plugin` removes its sources, associations and media metadata in a database transaction, then removes local media files. Cleanup failures are logged as orphaned files; the successful deletion is not rolled back. Rust runtime files are not touched.

## 6. Errors

Every error is RFC 9457 Problem Details with `code`. Published codes are `validation_failed`, `plugin_not_found`, `source_not_found`, `media_not_found`, `slug_conflict`, `media_is_not_icon`, `external_media_has_no_content`, `upload_too_large`, `unsupported_media_type`, `media_storage_unavailable`, `media_content_unavailable`, `invalid_transfer_input`, `transfer_input_too_large`, `unsupported_transfer_media_type`, `plugin_has_no_sources`, `version_provider_not_supported`, `version_provider_returned_no_usable_version`, `codefling_plugin_not_found`, `codefling_unavailable`, `umod_plugin_not_found`, `umod_unavailable`, `tag_not_found`, `folder_not_found`, `invalid_json`, `catalog_import_validation_failed` and `internal_error`. Version-refresh precondition/resource errors use HTTP `422`; `codefling_unavailable` and `umod_unavailable` use `503`. Development OpenAPI explicitly models the string `code` extension. SQL exception text, constraint names, connection strings and local paths are never exposed.

## Tags и Folders

`GET/POST /api/tags` и `GET/PUT/DELETE /api/tags/{id}` управляют метками `{id,name,color}`; аналогичные маршруты `/api/folders` управляют папками `{id,name}`. Name после trim обязателен, до 200 символов; color обязателен в формате `#RRGGBB`. При создании или переименовании имя должно быть уникальным без учёта регистра и окружающих пробелов; иначе `409 tag_name_conflict`. Удаление удаляет связи, но не плагины. POST возвращает 201 с DTO и Location, GET/PUT — 200 с DTO, DELETE — 204; назначение и снятие связи возвращают 204. Списки сортируются по имени и UUID. Повторное назначение и удаление отсутствующей связи идемпотентны. `PUT/DELETE /api/plugins/{pluginId}/tags/{id}` и `/folders/{id}` назначают и снимают связь; отсутствующий plugin или объект возвращает 404. List и Details содержат массивы `tags` и `folders`. `GET /api/plugins` принимает необязательные UUID `tagId` и `folderId`; оба фильтра совместно с остальными имеют семантику AND и применяются до подсчёта и пагинации. Цена не создаёт метку покупки.


## CatalogContent Wipe

`POST /api/wipe` clears all eight Catalog data tables (`plugins`, `plugin_sources`, `plugin_media`, `sites`, `tags`, `folders`, `plugin_tags`, `plugin_folders`) and the contents of the Local media root and its sibling `abandoned` directory. It requires the exact `X-Catalog-Wipe-Confirm: delete-all-catalog-data` request header, with no request body. Missing/incorrect confirmation returns `400 validation_failed` with no mutations. Successful wipe returns `204 No Content`; failures return `503 catalog_wipe_failed`.

The PostgreSQL adapter uses EF Core `ExecuteDeleteAsync()` for the eight mapped Catalog data tables, with an `ExecuteUpdateAsync()` to clear selected icon references before removing media. All changes run in one EF-managed transaction; no raw SQL, `TRUNCATE`, migrations or provisioning are invoked by Wipe. The schema, `__EFMigrationsHistory`, other tables, provider configuration, PostgreSQL role and database are preserved. The Local storage adapter validates the configured media root and its sibling `abandoned` for unsafe paths, symlinks and reparse points before changes. It empties (but does not remove) the two owned directories, never their parent or unrelated paths. A missing `abandoned` directory is treated as empty. Existing storage directories are checked for writable access before starting the database reset. Wipe does not create directories or run provisioning.

Ordering is: validate storage → commit database reset → delete storage contents. There is no atomic transaction across PostgreSQL and the filesystem. File cleanup failures can leave orphaned files; `503` indicates an incomplete Wipe and retry is safe. Wipe is an operator maintenance action: pause other Catalog writes/imports while invoking it. Production reverse-proxy Admin authentication remains mandatory; the confirmation header is **not** an authentication mechanism.

## CatalogContent Import Commit

`POST /api/restore/commit` accepts `application/json` or `application/zip` with the same limits and structural/media validation as Preview. Both Preview and Commit return `413 transfer_input_too_large` for HTTP request bodies exceeding the route limit. Invalid input returns 422 without writes. For valid input it visits Sites → Tags → Folders → Plugins. Missing sites, tags (filters) and folders are inserted with their UUIDs; existing records are never changed. A plugin is inserted with its sources, tags, folders and available media only if neither its ID, unique slug nor script_name exists in the destination; otherwise that plugin is skipped entirely, without merging any fields, sources, media or associations. The two join tables `plugin_tags` and `plugin_folders` preserve links to new plugins. Local `plugin_media` and related `icon_media_id` are omitted when the corresponding ZIP original is missing, including all local media from standalone JSON; external media URLs need no original. Per-plugin database transactions and media compensation handle failures. Reimporting the same document returns `200` with zero new records.

`200 CatalogImportOutcome` returns `sitesAdded`, `tagsAdded`, `foldersAdded`, `pluginsAdded`, `sitesUpdated` and `pluginsUpdated`. The updated counts are retained for response compatibility and are always zero in insert-only mode. Database uniqueness constraints continue to apply; concurrency or inconsistent cross-plugin UUID reuse can still cause persistence errors, but a pre-existing matching record alone is not a conflict. Preview remains read-only and does not reject an otherwise valid archive simply because the destination already contains it.


**Restore Preview predicted outcome:** After input validation succeeds, Preview runs the same insert-or-skip existence checks as Commit in read-only mode. Response includes `plannedChanges` with the existing `CatalogImportOutcome` counter shape and a per-plugin `importAction` of `Add` or `Skip`. For invalid input `plannedChanges` is null and actions are unspecified. This reports the database state **at the moment Preview was requested**; Commit repeats the checks because another request may modify the catalog in between. No separate merge plan, secondary policy layer or database/media writes are performed by Preview. `sitesUpdated` and `pluginsUpdated` are always zero under insert-only rules.

For Lone.Design, `https://lone.design/product/{slug}/` selects `LoneDesignVersionProvider` and one anonymous `GET https://api.lone.design/plugins.json` at most every 24 hours after a successful fetch. A process-wide async lock coalesces simultaneous refreshes. The real feed includes a `url` field: matching uses exact normalized **product URL**, not the plugin name or filename. This is necessary because 186/826 products have an unknown filename. A single matching entry returns `PluginVersionInfo(version, null)`; any stored release date is preserved. Feed `date_modified` is product-page modification time, not release publication, so it is not saved as `PublishedDate`. No match -> `422 lone_design_plugin_not_found`; upstream/JSON/duplicate URL/invalid version -> `503 lone_design_unavailable`. Failed loads are not cached. Configuration remains `BaseUrl`, `ApiBaseUrl`, `PluginsPath`, `TimeoutSeconds`. No HTML parsing, DB change, background task or API route.

The supplied JSON snapshot lists Skinner `3.1.8` while the screenshot shows `3.2.1`; cache freshness is independent of vendor feed currency. Global downgrade semantics are not changed by this provider update.

Across all six external version providers, unsuccessful upstream responses and HTTP-success unexpected content are diagnosed consistently: the existing Problem Details `detail` includes the exact outgoing GET URL, upstream HTTP status, media type, and a sanitized bounded response preview (HTML title when present). Transport/timeout/invalid-JSON failures include the outgoing URL and reason. The error `code`, status mapping, and saved metadata behavior remain provider-specific and unchanged. The preview is only diagnostic; no raw body is stored or returned in full.


OnlyPlugins version refresh: the first Source must have an OnlyPlugins product link like `https://onlyplugins.lol/?page=view&id=700c121c-1830-46d5-8c81-91a272151361`. `OnlyPluginsVersionProvider` calls `GET https://onlyplugins.lol/?action=api_plugin&id=700c121c-1830-46d5-8c81-91a272151361` (exact UUID, no search by name), checks `status: ok`, `count: 1`, one `plugins` entry, identical returned `id`, and nonblank `version`. Returns `PluginVersionInfo(version, null)`; `updated_at` is not used as a software release date. HTTP 404, `not_found` status, or mismatched ID maps to `422 onlyplugins_plugin_not_found`; invalid response, bot challenge/non-JSON, 403/429, timeout or network failure maps to `503 onlyplugins_unavailable` with outgoing URL and diagnostics. One HTTP request per refresh; no cache, schema, or API route changes. `ExternalVersions:OnlyPlugins` supplies `BaseUrl` and `TimeoutSeconds`. The supplied GrowTrees sample has version `1.1.6`; no live API smoke verification was available from the research web requester.

## Script identity resolution

`POST /api/plugins/resolve` accepts `{"scriptNames":["ZoneManager","Kits","UnknownPlugin"]}` with 1–200 non-empty names (max 200 characters each). The read-only response is `{"matches":{"ZoneManager":"<catalog-uuid>","Kits":"<catalog-uuid>"}}`. Unmatched names are omitted. Lookup is exact except for case, with no fuzzy matching, source parsing, runtime access or changes to stored records. Web can retrieve full plugin metadata by the returned UUID. This endpoint makes no attempt to compare installed versions.

Portable `catalog.json` exports `plugins[].script_name` as snake_case. Import treats a missing, null or blank `script_name` like Create, generating from `name` without slugification. Explicit names are saved as given. Existing records that collide by UUID, slug or case-insensitive script_name are skipped with their children and are never overwritten. Duplicate script_name values within the same document are invalid in Preview. Reimport remains insert-only.

This change updates only the one resettable EF Core `InitialCreate` baseline and model snapshot. The operator wipes the development database and re-creates it; there is no incremental schema upgrade, startup migration, Bootstrap change or Updater change.


## Catalog version refresh (bulk + individual)

The existing `POST /api/plugins/{pluginId}/version/refresh` continues unchanged.

- `GET /api/catalog/refresh/preview` (200): `{ "totalPlugins": number, "sites": [{ "siteKey": string, "supportsBulk": boolean, "plugins": [{ "pluginId": uuid, "name": string, "currentKnownVersion": string|null, "lastCheckedDate": date, "sourceId": uuid|null, "sourceUrl": string|null, "supported": boolean, "bulkSupported": boolean }] }] }`.
- `POST /api/catalog/refresh` (200): accepts one configuration for all sites: `{ "sites": [{ "siteKey": string, "mode": "bulk"|"single"|"skip", "intervalMs": number }] }`.
- Response: `{ "total": number, "updated": number, "unchanged": number, "failed": number, "skipped": number, "results": [{ "pluginId": uuid, "name": string, "siteKey": string, "status": "updated"|"unchanged"|"failed"|"skipped", "detail": string|null }] }`.
- 409 Problem Details if another Catalog refresh is running.
- 400 Problem Details when sites/modes conflict with the latest preview, duplicate keys are present, or `intervalMs` is outside 0-60000.
- Only first source ordered by UUID is considered, like the individual operation. Unsupported sources are previewed and skipped.
- Bulk support: Codefling, uMod, RustHQ, OnlyPlugins. RogueDepot, lone.design and unknown providers: single only when a registered individual provider supports that source.
- `intervalMs` applies **between individual requests for the same site**, not bulk. uMod bulk pagination has its own conservative 500 ms pacing between pages.
- Bulk and single strategies both update only Catalog `CurrentKnownVersion`, `LastPublishedDate`, `LastCheckedDate`. Failure of an attempted plugin sets `LastCheckedDate = DateOnly.MinValue` (Never). Unsupported/skipped items are not attempted, so their date is unchanged.
- A successful bulk match requires an exact upstream identity; missing products are failures, never inferred or silently updated from similarly named entries.
- POST is synchronous in this initial implementation: progress and partial results are not published. The operator should keep the request open until completion. A canceled request may leave successfully processed records updated.
- Installed/deployed/running Rust plugin state, package downloads and filesystem writes are not part of these endpoints.
