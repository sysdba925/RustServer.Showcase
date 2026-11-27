# RustServer.PluginCatalog — техническая архитектура

**Статус:** этап 8 готовит Host, PostgreSQL role/permissions и Media через Catalog-owned first-install hook. EF Core Code First создаёт БД и схему при старте API. HTTP API выбирает PostgreSQL и Local Filesystem через configuration/DI; MS SQL Server и S3 пока намеренно не реализованы. Infrastructure refresh версии использует подключаемые через DI providers; реализованы Codefling, uMod, RustHQ и RogueDepot adapters. CatalogContent provides ZIP export, unified JSON/ZIP preview/commit and an explicitly confirmed Catalog-only Wipe.
**Назначение:** независимый сервис каталога плагинов Rust: метаданные, известные версии, источники и медиа. Он не определяет, какие плагины установлены на конкретном игровом сервере.

Перед кодингом вместе с этим документом нужно прочитать [`../owner-view/PROJECT_PLAN.md`](../owner-view/PROJECT_PLAN.md) и [`../AGENTS.md`](../AGENTS.md).

## 1. Границы сервиса

| Компонент | Ответственность | Не является ответственностью PluginCatalog |
| --- | --- | --- |
| `RustServer.PluginCatalog` | Каталог, известные версии, описания, источники, метаданные и медиа | Файлы реальных плагинов, Git, Release, Deploy и жизненный цикл Rust |
| `RustServer.Plugins` | Git-управляемые файлы, Staging/Production, Release и Deploy | Универсальный каталог плагинов и галерея |
| `RustServer.Versions` | Версии Rust/Oxide и его собственная область проверки версий | Запись и хранение каталожных данных |
| `RustServer.Web` | Операторский интерфейс | Владение данными каталога |
| `RustServer.Platform` / Updater | Общий lifecycle release package и audited opt-in install hook | Выбор Catalog provider, роль/БД/schema, media root, systemd/Nginx шаблоны и provider-specific команды |

Сервис не делает автоматический обход сайтов, загрузку обновлений, сканирование игрового сервера или Deploy. Эти возможности не подразумеваются только потому, что в записи есть URL либо известная версия.

`RustServer.Plugins` по-прежнему не предоставляет API каталога. Catalog release не становится частью Plugins deployment, Git или runtime workflow. Даже если generic Platform/Updater позже устанавливает package, он не имеет знания о PostgreSQL/MS SQL Server или Local Filesystem/S3.

## 2. Выбранный стиль

Используется **Feature-Based Architecture + Command Handlers + Orchestration + Ports & Adapters** в одном ASP.NET Core приложении. Фича — целостная операторская возможность, а не один endpoint, контроллер или таблица.

- **Command** описывает изменяющее намерение; его handler владеет порядком шагов сценария.
- **Query** получает данные без изменений; не нужно искусственно оборачивать её в command.
- **Orchestration** находится в handler: он проверяет предметные условия, вызывает нужные ports и формирует результат. Это не отдельный workflow engine.
- **Port** выражает необходимую операции хранения или доступа к внешней системе. **Adapter** — конкретная реализация этого port.
- Домен не получает знания о PostgreSQL, пути к файлу, S3 URL или HTTP transport.

Не создавать глобальные слои `Domain`, `Application`, `Infrastructure`, `Api` как отдельные проекты и не вводить mediator-библиотеку без отдельного решения. Единый проект на первых этапах достаточно изолирует фичи и не добавляет искусственных границ.

## 3. Целевая структура

На этапе 5 feature получает команды, запросы, transport и persistence port, необходимые для Plugin, PluginSource и media. Media использует отдельный storage port; handler не знает local path, ImageMagick или конкретный provider.

```text
src/RustServer.PluginCatalog.Api/
  Program.cs
  CompositionRoot/
    DependencyInjection.cs
    EndpointRegistration.cs
  Features/
    PluginCatalog/
      PluginCatalogFeatureRegistration.cs
      PluginCatalogEndpoints.cs
      CatalogResult.cs
      Transport/
        CatalogHttpResults.cs
      Plugins/
        Commands/
        Queries/
        Domain/
          Plugin.cs
          PluginSource.cs
          PluginMedia.cs
          PluginMediaKind.cs
        Transport/
      Sources/
        Commands/
        Queries/
        Transport/
      Media/
        Commands/
        Queries/
        Transport/
      Versions/
        Commands/
        Domain/
        Ports/
        Transport/
      CatalogContent/
        Domain/                     # CatalogContentDocument/Record, Preview DTO и лимиты
        Ports/
          ICatalogExportReader.cs
        Export/
          ExportCatalogHandler.cs
          ExportEndpoints.cs
          CatalogExportArchive.cs
        Import/
          RestorePreviewHandler.cs
          RestorePreviewEndpoints.cs
          CatalogContentPreviewInputReader.cs
          CatalogContentNormalizer.cs
          CatalogContentRelationshipValidator.cs
          CatalogContentMediaValidator.cs
        Wipe/
          WipeCatalogHandler.cs
          WipeCatalogEndpoints.cs
      Ports/
        IPluginCatalogStore.cs
        IPluginMediaStorage.cs
  Infrastructure/
    Persistence/
      PostgreSql/
        PluginCatalogDbContext.cs
        PostgreSqlCatalogExportReader.cs
        Migrations/20261022000000_InitialCreate.cs   # сохранён для будущего migration flow
        Migrations/PluginCatalogDbContextModelSnapshot.cs
        *Configuration.cs
        PostgreSqlPluginCatalogStore.cs
        DependencyInjection.cs
    MediaStorage/
      Local/
        LocalPluginMediaStorage.cs
        DependencyInjection.cs
  Properties/
    launchSettings.json               # только локальный Development profile
  appsettings.json                    # стандартная ASP.NET Core конфигурация
provisioning/
  provision.sh                         # install (host → database → media) и независимые host | database | media
  host/                                # config, systemd и Nginx templates
  # database prerequisites prepare only PostgreSQL role/CREATEDB; no schema SQL
tests/RustServer.PluginCatalog.Api.Tests/
  HealthEndpointTests.cs
  PersistenceModelTests.cs
tools/RustServer.PluginCatalog.DevSchema/
  Program.cs                           # explicit Development MigrateAsync runner, not API startup
```

`PluginCatalog` — корень фичи. `Plugins/Domain` владеет связанными типами `Plugin`, `PluginSource` и `PluginMedia`; это не HTTP DTO и не EF-модели. `Plugins`, `Sources` и `Media` имеют собственные Commands, Queries и Transport. Общий `Ports/IPluginCatalogStore` выражает реальные потребности metadata-сценариев, не выдаёт `IQueryable` и реализован PostgreSQL adapter. `IPluginMediaStorage` выражает сохранение, чтение и удаление binary media и реализован Local Filesystem adapter.

`PluginCatalogFeatureRegistration` — feature entry point для handlers и version-provider factory. `CompositionRoot/CatalogInfrastructureDependencyInjection.cs` выбирает concrete database/storage adapter по `Database:Provider` и `MediaStorage:Provider`. `Program.cs` не импортирует PostgreSQL или Local Filesystem. `EndpointRegistration.cs` регистрирует инфраструктурные и feature endpoints. Это сохраняет `Program.cs` коротким и не делает CompositionRoot местом бизнес-логики.

`PluginCatalogEndpoints` — плоский каталог HTTP-возможностей feature: он напрямую вызывает каждый feature endpoint mapper. Mapper не вызывает другой mapper. Каждый `*Endpoints` объявляет полный route prefix через собственный `MapGroup`, поэтому маршрут можно найти без обхода вложенных callback'ов; разделение файлов определяется функциональной областью, а не вложенностью URL.

`Infrastructure/Persistence/PostgreSql` содержит `PluginCatalogDbContext`, EF-конфигурации и DI-регистрацию Npgsql. Он не является местом для фичевых command handlers или HTTP DTO. `Infrastructure/MediaStorage/Local` не создан до этапа 5.

`Versions` — самостоятельная функциональная область refresh известных metadata версии. Её handler получает Plugin и упорядоченные по UUID Sources через persistence port, выбирает первый Source и передаёт в `IVersionProvider` имя Plugin и source URL. Factory выбирает зарегистрированный provider по canonical host URL. Provider не знает БД или уже сохранённую версию. При пустом registry API продолжает стартовать, а URL без зарегистрированного provider получает контролируемый `422`. Если внешний provider должен отличить отсутствие ресурса от сбоя внешней системы, он возвращает существующий `CatalogFailure` через `VersionProviderOperationException`; handler преобразует его в свой `CatalogResult`, не завися от concrete adapter.

`CatalogContent` — одна feature управления **содержимым каталога**: внутренние операции `Export` и `Import`, общий `CatalogContentDocument` (восемь коллекций, поля PostgreSQL в snake_case), и `Wipe/TODO.md` без реализации. Никаких отдельных feature `Transfer` или `Shared`. Существующие HTTP endpoints: `GET /api/export` и `POST /api/restore/preview`; Wipe не зарегистрирован.

Экспорт читает восемь наборов данных через `ICatalogExportReader` / PostgreSQL adapter под `REPEATABLE READ` и локальные originals через существующий `IPluginMediaStorage`. Архив создаётся из `CatalogContentDocument` непосредственно, без отдельного `CatalogExportSnapshot`. `System.IO.Compression.ZipArchive` пишет ZIP в temp-файл, а размеры считаются в цикле копирования; собственных наследников `Stream` нет.

Preview разбирает JSON или ZIP через `CatalogContentPreviewInputReader`, затем `CatalogContentNormalizer`, `CatalogContentMediaValidator` и `CatalogContentRelationshipValidator`. Ошибки и предупреждения возвращаются как `CatalogRestorePreviewIssue`; дополнительной параллельной модели `CatalogContentFieldDiagnostic` больше нет. ZIP originals проходят общий `IPluginMediaContentValidator` с обычным Upload; Preview читает существующие записи для прогноза Add/Skip, но не пишет БД и медиа. Лимиты Export и Preview согласованы: 68 MiB ZIP, 64 MiB распакованных данных, 4 MiB catalog.json, 10 MiB original, максимум 1000 ZIP записей. JSON/ZIP ошибки и model defaults остаются согласно `docs/api-contract.md`.

Первый concrete adapter находится в `Infrastructure/ExternalVersions/Codefling`. `CodeflingVersionProvider` принимает URL `https?://codefling.com/{kind}/{slug}` (также с `www`), где `kind` — строго `plugins` или `extensions`. Он обращается исключительно к [официальному Codefling Public Database API](https://codefling.com/db/) категории по адресу `https://codefling.com/db/?category={categoryId}&title={encodedPluginName}` (`2` для `plugins`, `19` для `extensions`), не загружает source URL и не парсит HTML. API `title` — точный фильтр, поэтому handler передаёт сохранённый `Plugin.Name`; adapter дополнительно подтверждает identity точным сравнением title и returned canonical `url`. Он не использует fuzzy matching, fallback или category-wide download. Поле API `updated` (Unix seconds) используется как дата последнего обновления плагина (`Last Update`): адаптер преобразует timestamp в UTC `DateOnly` и возвращает его как `PublishedDate` для существующей модели каталога. Если `updated` отсутствует или выходит за допустимый диапазон, дата остаётся неизвестной (`null`), а ранее сохранённая дата сохраняется. Корректный пустой/несовпавший ответ даёт контролируемый `422 codefling_plugin_not_found`; network/timeout/non-success HTTP/invalid JSON или некорректные данные — логируемый `503 codefling_unavailable`. `LastCheckedDate` сохраняет текущую UTC дату только при успешной проверке (в том числе `unchanged`). При ошибке он сбрасывается в `0001-01-01` (`Never`); Version и LastPublishedDate меняются только при успешной проверке. The Codefling connection details are configured under `ExternalVersions:Codefling`: `BaseUrl`, `DatabasePath`, `Categories` (source path to Codefling category ID mapping), and `TimeoutSeconds` (1-300 seconds, 15 by default). The typed HttpClient and the full JSON retrieval use the configured timeout. The Codefling adapter organizes source identity validation, lookup URL construction, HTTP request/response handling, JSON parsing, exact resource matching and version mapping as named operations, parallel to uMod. The response handling reports the upstream HTTP status, reason phrase and a bounded, control-character-sanitized excerpt of the response body in the existing Problem Details detail field. Non-success Codefling API HTTP responses continue to map to 503 codefling_unavailable; a successful lookup with no exact matching plugin continues to map to 422 codefling_plugin_not_found. Other lookup and single-source semantics remain unchanged.
The second adapter lives in `Infrastructure/ExternalVersions/Umod/UmodVersionProvider`. The uMod service URL, plugin and extension path settings, and HTTP timeout are configured under `ExternalVersions:Umod` (`BaseUrl`, `SourcePathPrefix`, `LatestVersionPathTemplate`, `ExtensionSourcePathPrefix`, `ExtensionLatestVersionPathTemplate`, `TimeoutSeconds`) rather than embedded in the provider. `TimeoutSeconds` is validated on startup (1-300 seconds), defaulting to 15 seconds in the application settings. It is applied to the typed `HttpClient` and to a linked cancellation token for the whole lookup, including reading the response body. It accepts plugin and extension page URLs under the configured host and matching paths (also `www`), extracts only a validated slug, and requests the corresponding configured latest JSON path against the configured base URL. Extension URLs use the analogous `/extensions/{slug}/latest.json` convention; upstream accessibility has not been verified live. JSON `version` and the UTC calendar date from release `created_at_atom` map to the existing `PluginVersionInfo`. `created_at_atom` is the release publication timestamp; `updated_at_atom` can change when the existing release record is edited and must not be used as publication date. A missing or invalid release creation date remains null, preserving the previously recorded date; do not fall back to `updated_at_atom`. Upstream HTTP errors retain the existing catalog status mapping: HTTP 404 -> `422 umod_plugin_not_found`; other non-success responses, including 429, -> `503 umod_unavailable`. For any upstream HTTP failure, the Problem Details `detail` contains the upstream HTTP status, reason phrase and a bounded, control-character-sanitized excerpt of the actual response body, so operator clients can diagnose refusals without reading server logs. Timeouts, network failures and invalid JSON are reported as `503`. The provider does not parse HTML, download plugin code or follow redirects; the shared handler, DTOs, storage and first-source-only behavior remain unchanged.
The RustHQ adapter lives in `Infrastructure/ExternalVersions/RustHq` and accepts source URLs `https?://rusthq.com/product/{slug}` (also `www`). It validates the slug and sends exactly one anonymous JSON GET per explicit refresh to `https://data.rusthq.com/v1/product/{slug}.json`, using the configured `ExternalVersions:RustHq` (`BaseUrl`, `ProductPathPrefix`, `ManifestBaseUrl`, `ProductManifestPathTemplate`, `TimeoutSeconds`). It never sends a request to an arbitrary Source URL. `RustHqProductClient` handles bounded HTTP/timeout processing and directly reads the JSON fields `slug`, canonical `url`, `version` and `updated_at` using `System.Text.Json.JsonDocument`, without restricting the RustHQ product category (plugins and standalone applications are both valid sources); no separate parser class is registered. It returns the version and UTC calendar date from `updated_at`. The latter is the product update date, not necessarily release publication time; an absent/invalid timestamp yields null and preserves the saved date. Product endpoint HTTP 404 maps to `422 rusthq_plugin_not_found`; invalid JSON/identity/version or other HTTP/network/timeout errors map to `503 rusthq_unavailable`. The existing refresh handler, first-source-only behavior, database and DTOs remain unchanged. No HTML scraping, category manifests, ETag cache, API key, retries, redirects, or background jobs are introduced.

The RogueDepot adapter lives in `Infrastructure/ExternalVersions/RogueDepot` and accepts public listing source URLs `https?://roguedepot.com/listing/{creator}/{slug}` (also `www`). It validates both URL segments and derives a title-cased lookup name from the source slug (`auto-farm` → `Auto Farm`), avoiding dependence on the Catalog Plugin display name. A single anonymous request goes exclusively to configured `https://roguedepot.com/api/v1/listings?name={encodedName}`; the source URL is never fetched. This endpoint is a product detail response, not a search results list: `plugin.currentVersion`, `plugin.slug`, `plugin.creator.username`, and `plugin.versions[]` are read. The `RogueDepotListingClient` reads the JSON directly with short private methods (no separate parser class): it verifies exact creator and slug (case-insensitive) before updating any data; it matches the `currentVersion` value to the same version in `versions[]` and uses that entry's UTC `publishedAt` as the release date. It does not use `plugin.updatedAt`, which can change without a release; no matching or valid release date means `PublishedDate = null`, preserving the catalog's previously saved date. HTTP 404 / an absent or different product gives `422 rogue_depot_plugin_not_found` (HTTP errors show the exact anonymous GET URL in Problem Details); network, timeout, 429/other upstream HTTP responses, missing version, and invalid JSON yield `503 rogue_depot_unavailable`. Client response size and timeout are bounded via `ExternalVersions:RogueDepot` (`BaseUrl`, `ListingPathPrefix`, `LookupPath`, `TimeoutSeconds`). No credentials, HTML scraping, cache, category search or additional database/API schema are required. Since the anonymous name lookup is derived from a slug, listings whose slug does not correspond to their display name may require a future explicit identifier-based lookup; fail safely rather than returning a mismatched product.

## 4. Поток сценариев

Общий путь выглядит так:

```text
HTTP endpoint
  → transport mapping и поверхностная валидация
  → Command/Query handler
  → domain checks и orchestration
  → Port
  → PostgreSQL / Local Filesystem adapter
  → DTO или контролируемая ошибка HTTP
```

Изменение описания или slug использует тот же фактический путь:

```text
PUT /api/plugins/{pluginId}
  → UpdatePlugin handler
  → загрузить Plugin через порт каталога
  → проверить и применить допустимые изменения доменной записи
  → сохранить через порт
  → вернуть Plugin DTO
```

Загрузка media выполняет следующий согласованный сценарий:

```text
POST /api/plugins/{pluginId}/media
  → UploadMedia handler
  → проверить существование Plugin и допустимость metadata
  → Media Storage port копирует upload во временный файл, проверяет magic bytes и декодируемость
  → Local adapter генерирует StorageKey и атомарно публикует original + thumbnail
  → Catalog persistence port сохраняет PluginMedia metadata
  → при ошибке DB handler пытается удалить новые файлы и логирует неудачный cleanup
  → вернуть Media DTO с URL доступа
```

Удаление сначала в одной EF Core `SaveChanges`-транзакции очищает `Plugin.IconMediaId` (если выбрана удаляемая иконка) и удаляет metadata; лишь после подтверждённого DB commit handler удаляет local original/thumbnail. Ошибка физического удаления оставляет допустимый orphan file, логируется и может быть устранена повторным безопасным удалением; она не возвращает ссылку DB на отсутствующие bytes. Автоматический orphan-cleanup job не является частью этапа 5.

Refresh версии выполняется без HTTP или EF Core типов в handler:

```text
POST /api/plugins/{pluginId}/version/refresh
  → RefreshPluginVersionHandler
  → tracked Plugin + Sources ordered by UUID
  → IVersionProviderFactory.Create(source.Url) → registered IVersionProvider
  → provider.GetLatestAsync(plugin.Name, source.Url)
  → validate provider result and update only version metadata when changed
  → persistence port SaveChanges only when changed
  → refresh DTO or controlled Problem Details
```

Handler не пытается следующий Source, не сравнивает SemVer и не передаёт provider старую версию. Если provider не возвратил дату, сохраняется известная `LastPublishedDate`; неудача не меняет Version или LastPublishedDate, но сохраняет `LastCheckedDate` (UTC date).

## 5. Порты и adapters

Порты определяются там, где они нужны сценарию, а не заранее ради каждой сущности. `IPluginCatalogStore` необходим Commands/Queries Plugin, Source и Media: он выражает загрузку, фильтрацию/pagination в БД, проверку slug, сохранение, ownership media и контролируемое удаление Plugin. PostgreSQL adapter владеет `DbContext` и не передаёт его handler. `IPluginMediaStorage` принимает поток upload, возвращает подтверждённые content type/StorageKey, выдаёт original или thumbnail и безопасно удаляет оба файла.

| Нужда фичи | Port | Первый adapter | Будущие варианты |
| --- | --- | --- | --- |
| Чтение и запись каталожных метаданных | persistence port каталога | PostgreSQL | MS SQL Server, отдельный service adapter |
| Сохранение, чтение и удаление байтов медиа | media storage port | Local Filesystem | S3, отдельный Storage API |
| Выбор и получение latest version внешнего Source | `IVersionProviderFactory`, `IVersionProvider` | Codefling, uMod, RustHQ and RogueDepot JSON adapters | GitHub provider |

Конкретные интерфейсы создаются только вместе с первым handler, который действительно использует эту границу. Не нужны интерфейсы для простых внутридоменных операций и не нужно заранее создавать MS SQL/S3 adapters.

## 6. HTTP и composition root

`Program.cs` содержит создание `WebApplicationBuilder`, DI, вызов `CatalogDatabaseInitialization.EnsureCreatedAsync()`, middleware pipeline, mapping endpoints и `RunAsync`. В нём запрещены inline endpoints, SQL, доступ к файлам и handler-логика.

Endpoint остаётся тонким: переводит HTTP request в команду/запрос, передаёт cancellation и отображает результат в черновой HTTP contract. Handler не должен зависеть от ASP.NET типов; adapter не должен возвращать HTTP response.

`WebApplication.CreateBuilder` использует стандартные providers `appsettings.json`, environment variables и command-line arguments. `Database:Provider` и `MediaStorage:Provider` обязательны: composition root выбирает registered adapter строго по этим значениям и сразу выдаёт понятную ошибку для отсутствующего или неподдерживаемого provider; fallback нет. PostgreSQL использует `ConnectionStrings:PluginCatalog`; Local Filesystem использует explicit `MediaStorage:RootPath` и limits. Root не создаётся и не проверяется до media operation. Сам запуск API требует PostgreSQL для Code First; отдельный запрос `GET /health` не выполняет дополнительных database или media I/O. Отдельный `GET /health/ready` зависит только от provider-neutral readiness ports: выбранный database adapter проверяет требуемые metadata, выбранный storage adapter — уже provisioned storage. Он не создаёт schema, root или Catalog data. `EndpointRegistration.cs` публикует health, Development-only `GET /openapi/v1.json` и feature routes. Swagger UI не подключён. Development OpenAPI включает `ProblemDetails.code` как string extension.

## 7. Эволюция без преждевременной реализации

Контрактные DTO отделены от моделей persistence и не содержат физический путь, connection string или provider-specific URL. Поэтому в будущем доменная часть может быть вынесена в отдельный сервис или заменён adapter без переписывания уже опубликованного HTTP контракта. Такое выделение не запланировано сейчас и не оправдывает дополнительные проекты или сетевые вызовы на этапе 4.

Для инфраструктуры обязательны постоянные каталоги вне release-артефактов и Catalog-owned explicit provisioning как единственный путь подготовки Catalog dependencies. Generic release lifecycle может установить готовый artifact, но не знает его providers. Production запускается из зафиксированных артефактов и не зависит от develop-ветки или исходного checkout.

## 8. Открытые технические решения

Следующие пункты ограничивают Stage 05 и не являются обещанием последующей реализации:

- Authentication/authorization не реализованы и не предполагаются по аналогии с соседними сервисами; до отдельной интеграции API не production-secure.
- На этапе 4 зафиксированы mutable slug с trim + lowercase invariant, адресный `slug_conflict`, page `1…100000`, pageSize `1…100`, DB-side filtering и детерминированная сортировка `name`, затем ID.
- Local Media Storage в первой версии принимает только PNG, JPEG, WebP и GIF. Adapter проверяет сигнатуру и полную декодируемость, ограничивает размер upload, общее число pixels и GIF frames, сохраняет original без преобразования и создаёт static WebP thumbnail из первого GIF frame. Magick.NET Q8 выбран потому, что поставляется как Apache-2.0 NuGet package с Windows/Linux-native binaries; используется только для обработки безопасно подтверждённых image formats.
- `StorageKey` всегда не содержит префикс `media/`: `{pluginId}/{mediaId}/original.{confirmed-extension}`. Root задаётся конфигурацией Local adapter (production соглашение `/var/lib/rustserver/plugin-catalog/media/`; Development default — игнорируемый `.local/plugin-catalog/media/`). Adapter запрещает absolute/traversal/backslash keys и reparse-point/symlink path components.
- Content URL строится только из PluginId и MediaId. UUID media делает URL immutable: original и thumbnail получают долгий `Cache-Control: public, max-age=31536000, immutable`; replacement original отсутствует, поэтому stale cache не возникает. Thumbnail доступен вариантом `?variant=thumbnail`; `accessUrl` всегда остаётся URL original.
- External media добавляется отдельным JSON endpoint только как HTTP(S) `Video` или `Preview`, без скачивания, проксирования или SSRF. Оно не имеет storage key/thumbnail/content endpoint.
- Release artifact содержит Catalog-owned `provision.sh` и templates. `host`, `database` (только PostgreSQL service/role `CREATEDB`) и `media` выполняются при первом Install через verified Updater hook и могут запускаться отдельно для диагностики. Никаких SQL-команд создания прикладной БД или схемы в Provision нет. После активации API выполняет EF Core `EnsureCreatedAsync()` на каждом старте: создаёт БД, таблицы, индексы и FK из модели, если они отсутствуют. Миграции не выполняются при запуске, существующие таблицы не обновляются. Исходная миграция `InitialCreate`, snapshot и EF tooling остаются в репозитории для будущего явного перехода на migration-based deployment. Updater/Platform не знают Database/Media provider. Linux-пользователь и PostgreSQL role совпадают для peer authentication. Nginx Admin-gated snippet и storage sandbox принадлежат Catalog.
- Стратегия сопоставления с реально установленными плагинами и межсервисный API для этого пока отсутствуют. `PluginId`, `Slug` и известная версия сами по себе не дают права считать запись установленной.
- Refresh версии — явная одиночная HTTP-операция без background job, retries, bulk refresh, version history или Source priority. `IVersionProviderFactory` получает зарегистрированные scoped providers через `IEnumerable<IVersionProvider>` и выбирает их по URL; отсутствие concrete providers является допустимой конфигурацией приложения. Site не хранит parser/provider kind и не участвует в выборе provider. Codefling provider регистрируется как scoped `IVersionProvider` вместе с typed `HttpClient`; timeout задаётся в DI, automatic redirects отключены. Его единственный внешний request всегда направлен на фиксированный Codefling DB endpoint с exact `title` и категорией, определённой по проверенному source path (`2` / `19`), поэтому Source URL никогда не становится адресом server-side HTTP request.

The legacy Import, Export, and Restore implementation has been removed. Stages 3-4 introduced independent ZIP export and restore preview, now followed by additive Restore Commit; they do not restore legacy code. Restore Commit inserts missing records only. Matching plugins (UUID or slug), sites, tags and folders are left unchanged.



### CatalogContent — подготовленные данные для Import

`CatalogContentNormalizer` читает и валидирует каждое поле один раз. В `CatalogContentNormalizationResult` остаются состояния записей и структурированные issues для Preview, а `PreparedCatalog` содержит готовые доменные `Plugin`, `PluginSource`, `PluginMedia`, `Site`, `Tag`, `Folder` и пары идентификаторов двух коллекций связей. Отдельно сохраняются все импортируемые поля, включая необязательные metadata; неиспользованные значения не отбрасываются. Подготовленные записи создаются только при локально допустимых полях. Проверки ссылок и ZIP-медиа остаются следующими шагами существующего Preview pipeline. `PreparedCatalog` нельзя сохранять, если Preview содержит какие-либо ошибки; нормализация сама по себе не разрешает запись. Endpoints, JSON/ZIP контракт и поведение read-only Preview не меняются. Commit использует подготовленные данные после проверки.


### CatalogContent — Import Commit (insert missing only)

`POST /api/restore/commit` accepts standalone JSON or ZIP containing `catalog.json` and optional local image originals. Missing IDs in JSON records may be generated during normalization; supplied UUIDs are preserved. The import visits Sites → Tags → Folders → Plugins. Sites, tags (catalog filters) and folders are created if their UUID is absent; existing records are not modified. `plugin_tags` and `plugin_folders` attach the appropriate filters/folders to **new** plugins using source UUIDs; links on existing plugins are never changed. Source and classification records are imported together with each new plugin.

A plugin is inserted with all its source records, external media, available local media, and filter/folder relationships only when neither its UUID nor unique slug exists in the destination. If a plugin already exists, the entire plugin is skipped: no field updates, no source/media append, no additional tag/folder links, and no icon replacement. A second import of the same document is a no-op for those records.

For local media, `storage_key` is written only when the ZIP contains the referenced original. Missing ZIP entries and all local media entries in standalone JSON are omitted from the prepared document; if such a media record was selected as the plugin icon, `icon_media_id` is cleared before validation and persistence. External media using `external_url` is imported as metadata without a ZIP file. Present but corrupt/unsupported media remain validation errors. ZIP entry traversal, size limits and relationship validation remain in place.

The Application orchestrator owns insert-if-absent decisions and per-plugin rollback/cleanup, through `ICatalogImportStore`, `ICatalogImportUnit` and `IPluginMediaStorage`. PostgreSQL remains a provider-specific adapter rather than an import policy owner. Repeated imports never rewrite existing catalog data. No Wipe, provider migration or schema changes occur.


**Preview/Commit parity (insert-only):** `CatalogImportOrchestrator.ProcessAsync` is the one shared sequence of Site → Tag → Folder → Plugin existence checks. Preview invokes it without writes and returns predicted insert counts plus per-plugin Add/Skip. Commit invokes the same sequence with persistence enabled. The preview is a point-in-time prediction, not a reservation: Commit checks current DB state again. No separate planner or merging of existing rows.

### Lone.Design JSON provider — real feed and daily cache

`LoneDesignVersionProvider` handles `https://lone.design/product/{slug}/` Source URLs and calls the vendor's `GET https://api.lone.design/plugins.json` rather than loading product HTML. The user-supplied real JSON snapshot contains 826 products, including fields `name`, `version`, `filename`, `url`, `date_created`, and `date_modified`. The exact canonical **product URL** identifies the record (allow www, ignore trailing slash and query). Do **not** match by filename: 186 records have `filename = unknown`. Duplicate URL or invalid version yields `503`; no matching URL yields `422 lone_design_plugin_not_found`.

Only the `version` field is used for `PluginVersionInfo(version, null)`. The `date_modified` field denotes product-page metadata editing, not an actual software release date. The existing stored `PublishedDate` is retained.

The JSON feed is shared across all refreshes of a running API process and is cached for **24 hours after a successful fetch**, using a single asynchronous lock to coalesce parallel requests. After expiry, the next explicit refresh reloads once; failures are not cached and do not silently reuse stale data. Restart clears the cache. No background jobs or separate endpoint are introduced. Reuse IHttpClientFactory for actual refresh requests.

**API freshness caveat:** this supplied snapshot has Skinner at `3.1.8`, although the browser changelog shows `3.2.1` dated 12 October 2026. A successful cache refresh does not guarantee the version is current on the seller's website. The existing generic handler can overwrite a higher saved version with a lower API version; the version downgrade/rollback policy is not changed in this adapter-specific PR.

### Consistent provider diagnostics

All six version adapters (Codefling, uMod, RustHQ, RogueDepot, Lone.Design, OnlyPlugins) report the exact **outgoing** GET URL with an upstream HTTP status and content type whenever an upstream HTTP response is unusable. On HTTP errors and successful responses carrying unexpected HTML/non-JSON instead of JSON, include a short, sanitized, bounded preview of the upstream document and, where available, its HTML title. Do not confuse an HTTP 200 challenge page with a usable plugin result. Network/timeout/invalid-JSON errors include the outgoing URL and the concrete failure reason. The existing provider-specific `422` / `503` error codes, identity matching, version/date rules, and one-lookup-per-refresh policy are unchanged. Response previews are bounded and transient (no raw-body persistence/cache), and external response text is not trusted as instructions.


### OnlyPlugins JSON version adapter

`OnlyPluginsVersionProvider` handles exact OnlyPlugins product view URLs of the form `https://onlyplugins.lol/?page=view&id={guid}`. It parses a nonempty UUID from the Source URL, makes **one anonymous GET** to `https://onlyplugins.lol/?action=api_plugin&id={guid}` (regardless of catalog plugin display name), and accepts the `version` from the single returned plugin when `status=ok`, `count=1`, exactly one `plugins` element exists, and its `id` matches the requested UUID. `updated_at` is a record update timestamp, not an independently verified version publication date: return `PluginVersionInfo(version, null)` so the previously saved publication date is preserved. No fuzzy name or slug matching, secondary product HTML fetch, database/model change, or background polling. `ExternalVersions:OnlyPlugins` configures base host and request timeout.

API `not_found`, HTTP 404 or mismatched returned ID produce `422 onlyplugins_plugin_not_found`. Malformed/non-JSON responses, missing/invalid version, inconsistent success response shape or status, transport errors, timeouts and other non-success HTTP responses produce `503 onlyplugins_unavailable`. Use existing bounded HTTP error diagnostics with exact outgoing URL, status, media type, and sanitized preview. For the supplied GrowTrees ID `700c121c-1830-46d5-8c81-91a272151361`, the example API response contains version `1.1.6` and `updated_at=2026-08-11T07:24:33+00:00` (not necessarily a release timestamp). Site API documentation: `https://onlyplugins.lol/?page=api`.


## Catalog Refresh All — operator workflow

`RefreshCatalogPlanHandler` reads catalog plugins and their first sources to construct a read-only plan grouped by canonical site host. The operator selects a `bulk`, `single`, or `skip` strategy per site in one request. `RefreshCatalogHandler` orchestrates attempts without spawning unrelated service update operations. Individual attempts delegate to the existing `RefreshPluginVersionHandler`; bulk attempts use the `IBulkVersionLookup` port and the fixed-host `CatalogBulkVersionLookup` adapter.

The bulk adapter only uses provider-published JSON metadata. Matching is strict by URL or UUID (and title on Codefling). The site modes are intentionally selectable so an operator can revert to the existing individual providers when bulk feeds are incomplete. No automatic downloads, plugin installation or cross-service coupling are introduced. The new API contract is in `docs/api-contract.md`.
