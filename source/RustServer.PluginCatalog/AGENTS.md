# RustServer.PluginCatalog — правила для агентов

Перед любым кодингом прочитайте полностью:

1. [`owner-view/PROJECT_PLAN.md`](owner-view/PROJECT_PLAN.md) — цель, девять этапов и границы работ;
2. [`docs/architecture.md`](docs/architecture.md) — технические правила;
3. для затронутой области также `docs/data-model.md`, `docs/api-contract.md` и `docs/storage-and-migration.md`.

Документация и текущий этап определяют объём работы. Сначала обновляйте согласованное решение в документации, затем код. Не реализуйте возможности следующего этапа без отдельного задания.

## Архитектура

- Используйте **Feature-Based Architecture + Command Handlers + Orchestration + Ports & Adapters**.
- У каждой функциональной области есть собственный корень. Внутри неё размещаются `Commands`, `Queries`, `Domain` и нужные `Ports`; технологические адаптеры находятся в `Infrastructure`. Не создавайте плоский `Services/` с несвязанными классами.
- `Program.cs` — минимальная точка композиции: создать builder, вызвать DI-модули, настроить pipeline, зарегистрировать endpoints и запустить приложение. В нём запрещены inline routes, handler-, SQL- и файловая логика.
- Endpoints/Controllers остаются тонкими: транспортное преобразование → handler. Handler оркестрирует сценарий; ports выражают требуемый IO; adapters реализуют доступ к PostgreSQL, Local Filesystem и внешним системам.
- Не вводите интерфейсы, общие слои и папки «на будущее» без реальной границы или сценария. Не превращайте архитектуру в глобальное разделение `Domain/Application/Infrastructure/Api`.


## C# Code Style

- **Один класс — один файл.** Каждый класс размещается в отдельном `.cs` файле с соответствующим именем. Не объявляйте несколько классов в одном файле.
- **Primary Constructors разрешены.** Все зависимости, полученные через Primary Constructor, сохраняйте в явно объявленных `private readonly` полях. В методах класса используйте поля, а не параметры Primary Constructor напрямую.
- **Имена private fields:** используйте префикс `_camelCase` (например, `_mediaStorage`).
- **Локальные переменные:** используйте `var` везде, где это допускает синтаксис C#.

Пример:

```csharp
public sealed class ExportHandler(IPluginMediaStorage mediaStorage)
{
    private readonly IPluginMediaStorage _mediaStorage = mediaStorage;
}
```

## Данные и инфраструктура

- PostgreSQL и Local Filesystem — первые адаптеры. MS SQL Server, S3 и удалённые database/storage-сервисы — будущие варианты; доменная логика не должна зависеть от конкретного provider.
- Идентификаторы и `StorageKey` должны быть переносимыми. Бинарные медиа не хранятся как BLOB в БД; абсолютные пути и физические S3 URL не являются доменными данными.
- `RustServer.PluginCatalog` владеет host setup и зависимостями: PostgreSQL service/login role, media directory и systemd/Nginx configuration. `RustServer.Platform` и Updater не знают PostgreSQL, EF Core или путей хранения.
- Catalog-owned `provision.sh install` выполняется только проверенным generic Updater first-install hook; host, database-prerequisites и media остаются диагностическими самостоятельными операциями. Ни одна из них не создаёт прикладную БД, таблицы или схему. При каждом старте API EF Core проверяет и при необходимости создаёт БД/таблицы через `EnsureCreatedAsync()`.
- PostgreSQL системный установщик выдаёт роли приложения `LOGIN CREATEDB` (без `SUPERUSER`). Service user и PostgreSQL role совпадают для peer authentication; `ConnectionStrings:PluginCatalog` определяет имя отдельной прикладной БД. Provisioner не запускает SQL-схему и не использует миграции. Повторные установки не удаляют данные, медиа или схему.
- Схема PostgreSQL описана EF Core Code First model. API при каждом запуске выполняет `EnsureCreatedAsync()`; если БД отсутствует, PostgreSQL роль с `CREATEDB` создаёт БД, а EF создаёт таблицы, связи и индексы. Миграции не применяются автоматически; после `EnsureCreatedAsync()` проверять требуемые таблицы через существующий database readiness probe. Инфраструктуру EF migrations **сохранить**: один `InitialCreate`, snapshot, design-time factory, EF Design package, `dotnet-ef`, Development-only explicit runner. Не удалять этот flow и не создавать дополнительные миграции в текущем resettable Development этапе. Для будущего перехода на `MigrateAsync()` использовать новую чистую БД либо отдельное согласованное baselining, потому что `EnsureCreatedAsync()` не пишет `__EFMigrationsHistory`. На одноразовом Development-стенде изменение модели может требовать ручного пересоздания БД; автоматического удаления данных нет.
- Provisioning существующих ролей, БД, схем и media files должен быть идемпотентным и консервативным: не удалять, не пересоздавать и не автоматически мигрировать существующие данные. Не меняйте `RustServer.Platform`, Updater, `RustServer.Web`, `RustServer.Plugins` или `RustServer.Versions` без отдельного задания.

## Контракт, тесты и дисциплина

- `docs/api-contract.md` на этапе 1 — черновик, а не опубликованный OpenAPI-контракт. При реализации HTTP API сначала согласуйте контракт, затем синхронно обновляйте реализацию, OpenAPI и документацию в соответствующем этапе.
- Для каждой реализованной функциональности добавляйте только небольшой репрезентативный happy-path/smoke тест. Не создавайте матрицы negative/boundary/combinatorial тестов, сложные фикстуры, snapshots или обещания 100% coverage без прямого запроса. Для документационных изменений тесты не нужны.
- Фиксируйте существенные продуктовые, архитектурные и контрактные решения в changelog, когда в репозитории определён порядок его ведения. Не создавайте changelog-шум для форматирования и внутренних рефакторингов.
- Не меняйте `RustServer.Web`, `RustServer.Plugins`, `RustServer.Versions` или `RustServer.Platform` в рамках задач этого репозитория, если отдельный этап явно не расширил scope.

Историческое ограничение этапа 1 больше не применяется к уже реализованным последующим этапам. Новые изменения по-прежнему должны оставаться в согласованном scope текущего задания.
