Переписал документ с учётом всех уточнений. Главное изменение: Manual Update теперь описывает полный цикл от подготовки Rust до тестирования, установки Oxide и публикации Release. Также добавлены повторное использование версии Rust с другим Oxide, состояния интерфейса, свободное удаление релизов и правила работы с временными папками.

# RustServer.Control — архитектура управления версиями Rust и Oxide

**Статус:** согласованная функциональная концепция.

**Назначение:** источник истины для дальнейшего проектирования архитектуры, Command Handlers, Use Cases и Web UI.

---

## 1. Общие принципы

`RustServer.Control` отвечает за установку, обновление, подготовку, применение и публикацию версий Rust Dedicated Server и Oxide.

Основные правила:

- Rust и Oxide хранятся как отдельные чистые архивы.
- Архивы публикуются через GitHub Releases.
- Один Release фиксирует конкретную пару Rust + Oxide.
- Одна версия Rust может использоваться в нескольких Release с разными версиями Oxide.
- Одна версия Oxide может использоваться в нескольких Release.
- Подготовка Release возможна на любом экземпляре Control, включая Production.
- Отдельных состояний Staging/Production для Control нет.
- `RustServer.Plugins` продолжает независимо управлять плагинами и своими Environment.
- Активный сервер никогда не используется как источник файлов для формирования чистого архива Rust.
- Оператор самостоятельно решает, какую версию устанавливать, тестировать, публиковать или удалять.

## 2. Разделы интерфейса Server

Предусмотрены три раздела.

### 2.1. Direct Update

Существующий механизм прямого обновления Rust Dedicated Server через SteamCMD.

Поведение:

- SteamCMD обновляет непосредственно установленный сервер.
- Дополнительная подготовка Release не выполняется.
- Архив автоматически не создаётся.
- Манифест опубликованного Release не применяется.
- После прямого обновления статус Release сбрасывается в `No release applied`.

Дополнительных предупреждений, ограничений или специальных проверок для Direct Update не предусматривается.

В дальнейшем эта функциональность может быть удалена.

### 2.2. Release Apply

Предназначен для установки уже опубликованных и ранее подготовленных сборок.

Возможности:

- Просмотр GitHub Releases.
- Выбор Release.
- Скачивание необходимых архивов.
- Распаковка в чистую временную папку.
- Применение Rust.
- Установка выбранного Oxide с отображением совместимости.
- Отображение прогресса и ошибок.
- Переход между опубликованными версиями.

Создание Draft в этом разделе не предусмотрено.

### 2.3. Manual Update

Предназначен для подготовки и тестирования новых сборок Rust и Oxide с последующей публикацией Release.

Возможности:

- Работа на основе выбранного исходного Release.
- Восстановление чистой рабочей папки.
- Обновление через SteamCMD.
- Создание Draft-архива Rust.
- Применение Rust к активному серверу.
- Выбор и установка Oxide.
- Создание Draft-архива Oxide.
- Тестирование сервера.
- Публикация проверенной пары версий.

Дополнительно Manual Update поддерживает создание нового Release **без обновления Rust**, когда меняется только версия Oxide.

---

## 3. Организация файлов

Разделяем четыре сущности.

### 3.1. Runtime

Активная файловая система игрового сервера.

Содержит:

- Установленный Rust.
- Установленный Oxide.
- Плагины.
- Конфигурации.
- Данные сервера.

Runtime используется для запуска и проверки сервера.

Runtime не является источником чистых архивов.

### 3.2. Workspace

Временная директория с распакованными файлами Rust или Oxide.

Назначение:

- Подготовка версии.
- SteamCMD Update.
- Распаковка архива.
- Применение файлов к Runtime.

Workspace не считается заведомо чистым только потому, что существует.

Перед повторным использованием его содержимое очищается и восстанавливается из соответствующего архива.

### 3.3. Current Archive

Локальный архив исходной версии Rust, выбранной оператором.

Он необходим для восстановления чистого начального состояния перед Manual Update.

Если архив отсутствует локально, Control скачивает его из GitHub Releases.

### 3.4. Draft Archive

Локальный неопубликованный архив новой сборки.

Создаётся автоматически после успешной подготовки файлов.

Draft сохраняется до публикации или отказа от подготовленной версии.

При необходимости Draft содержит отдельные архивы Rust и Oxide.

В обычном цикле предполагается хранить локально исходный Current Archive и подготовленный Draft, не накапливая неограниченное количество архивов.

---

## 4. Use Case: Apply Release

**Цель:** установить на активный сервер опубликованную версию Rust.

### Последовательность

1. Оператор открывает Release Apply.
2. Control загружает список GitHub Releases.
3. Оператор выбирает нужный Release.
4. Control проверяет наличие архива в локальном кэше.
5. Если архив отсутствует или не проходит проверку целостности, скачивает его из GitHub.
6. Полностью очищает временный Workspace.
7. Распаковывает выбранный архив Rust.
8. Применяет подготовленные файлы Rust к Runtime.
9. Фиксирует установленный Rust Build ID.
10. Отображает связанную с Release версию Oxide.
11. Оператор применяет Oxide отдельной операцией.
12. После установки Oxide можно перейти к Apply Plugins и запуску сервера.

**Apply Release не создаёт Draft и не публикует новые архивы.**

Повторное применение существующего Release разрешено.

### Интерфейс

Для установки используется одна основная кнопка с последовательными действиями:

- `Download` — получить архив.
- `Extract` — распаковать архив.
- `Apply` — применить Rust к Runtime.

Название кнопки меняется в зависимости от текущего этапа.

Рядом отображаются состояния:

- Selected.
- Downloaded.
- Extracted.
- Applied.

Скачивание и распаковка отображаются через progress bar.

При ошибке интерфейс возвращается в начальное состояние операции и показывает сообщение об ошибке.

Возврат интерфейса в начальное состояние сам по себе не означает откат уже изменённых файлов Runtime.

Draft и индикатор состояния Manual Workspace в Release Apply не отображаются.

---

## 5. Use Case: Manual Update

**Цель:** обновить чистую сборку Rust, протестировать её на активном сервере и подготовить Release.

### Предусловия

- Оператор выбрал исходный опубликованный Release.
- Известна версия Rust, от которой начинается обновление.
- Доступен соответствующий архив Rust локально или через GitHub.
- Активный сервер доступен для последующего применения сборки.

Manual Update не определяет исходную версию самостоятельно и не использует Runtime как основу обновления.

### Этап 1. Подготовка Workspace

1. Оператор открывает Manual Update.
2. Выбирает исходный Release.
3. Нажимает Update.
4. Control полностью очищает существующий Rust Workspace.
5. Распаковывает архив Rust выбранной исходной версии.
6. Workspace теперь содержит исходную чистую сборку Rust.

Даже если нужная версия уже распакована, восстановление выполняется заново: файлы могли измениться после предыдущих операций.

### Этап 2. SteamCMD Update

1. Control запускает SteamCMD для подготовленного Workspace.
2. SteamCMD обновляет файлы Rust в этой директории.
3. Активный Runtime не используется и не изменяется этой операцией.
4. После завершения Control определяет полученный Build ID.
5. Подготавливает манифест новой чистой сборки.

Новая сборка не содержит Oxide и пользовательских данных.

### Этап 3. Создание Draft

1. Control создаёт архив обновлённого Workspace.
2. Формирует контрольные суммы и метаданные.
3. Сохраняет архив локально как Draft.
4. Workspace **не удаляется**, поскольку его содержимое необходимо для применения к активному серверу.

На этом этапе Draft ещё не опубликован.

### Этап 4. Применение Rust

1. Control использует уже подготовленный Workspace.
2. Применяет файлы Rust к активному Runtime.
3. Целевые каталоги Rust заменяются целиком согласно правилам Apply Rust Files.
4. Файлы Oxide из прежней установки могут быть перезаписаны или удалены.
5. Плагины и пользовательские данные остаются на месте.
6. Control фиксирует установленный Rust Build ID.

После операции Runtime содержит обновлённый Rust, но корректная установка Oxide ещё не подтверждена.

### Этап 5. Выбор Oxide

После применения Rust появляется возможность `Update Oxide`.

1. Оператор открывает окно выбора версии Oxide.
2. Control получает доступные версии из репозитория Oxide.
3. Для каждой версии отображаются:
   - Идентификатор версии Oxide.
   - Дата выпуска.
   - Поддерживаемая версия или диапазон версий Rust, если эта информация опубликована.
4. Совместимые с текущим Rust варианты визуально выделяются.
5. Оператор может выбрать рекомендуемую либо другую доступную версию.
6. Нажимает Apply.

Информация о совместимости берётся из данных релизов и конфигурации источника Oxide, а не определяется по предположениям Control.

Если совместимость неизвестна, это должно быть видно в интерфейсе.

### Этап 6. Применение Oxide

1. Control получает архив выбранной версии Oxide.
2. Распаковывает его в отдельный чистый Oxide Workspace.
3. Применяет файлы Oxide поверх установленного Rust в Runtime.
4. Фиксирует установленную версию Oxide.
5. Сохраняет исходный архив Oxide как часть подготовленного Draft, если он ещё не доступен локально.
6. Запоминает выбранную пару Rust + Oxide.

При этом оригинальный архив Rust не изменяется.

### Этап 7. Тестирование

1. Оператор при необходимости обновляет плагины через `RustServer.Plugins`.
2. Запускает сервер.
3. Проверяет работу Rust, Oxide и плагинов.
4. Изучает ошибки и результаты запуска.
5. При успешной проверке решает опубликовать Release.

Во время тестирования Draft-архивы остаются локально.

### Этап 8. Публикация

1. Оператор нажимает `Create Release`.
2. Control использует подготовленные Draft-архивы Rust и Oxide.
3. Создаёт манифест проверенной пары.
4. Публикует GitHub Release.
5. Проверяет успешность публикации и доступность файлов.
6. Фиксирует опубликованный Release как применённый к Runtime.
7. Очищает временные Workspace.
8. Завершает Manual Update и выходит из состояния редактирования Draft.

**Результат:** на активном сервере уже установлена и протестирована та же пара Rust + Oxide, которая опубликована в GitHub Releases.

### Неудачное обновление

Отдельный Rollback внутри Manual Update не предусматривается.

Если результат не подходит, оператор переходит в Release Apply, устанавливает нужную опубликованную версию и при необходимости начинает новый цикл Manual Update.

Неопубликованный Draft можно удалить, отказавшись от подготовленной версии.

---

## 6. Use Case: Create Release with Different Oxide

**Цель:** опубликовать новую проверенную пару Rust + Oxide без обновления самой сборки Rust.

Пример:

- Существующий Release: Rust `3.3.3` + Oxide `7.7.7`.
- Новый Release: Rust `3.3.3` + Oxide `7.7.8`.

### Последовательность

1. Оператор через Release Apply устанавливает нужную версию Rust.
2. Переходит в Manual Update.
3. Выбирает сценарий без SteamCMD Update.
4. Control использует чистый архив уже выбранной версии Rust.
5. Оператор открывает список Oxide.
6. Выбирает другую версию Oxide.
7. Control применяет выбранный Oxide к Runtime.
8. Оператор запускает и тестирует сервер.
9. Нажимает Create Release.
10. Control публикует новую пару Rust + Oxide.

При этом Rust Build ID остаётся прежним.

Новый Release получает собственную идентичность, поскольку отличается версия Oxide.

Исходный чистый архив Rust используется повторно. Повторное скачивание SteamCMD и формирование новой сборки Rust не требуются.

---

## 7. Use Case: Apply Rust Files

**Цель:** заменить файлы Rust на активном сервере без вычисления diff между версиями.

### Правило

Источником является чистая подготовленная папка Rust.

Control определяет каталоги верхнего уровня, присутствующие в этой папке, и использует их как перечень каталогов для полной замены.

### Последовательность

1. Control получает путь к чистому Rust Workspace.
2. Определяет каталоги Rust, находящиеся непосредственно в его корне.
3. Для каждого такого каталога находит соответствующий путь в Runtime.
4. Удаляет целевой каталог целиком, если он существует.
5. Копирует на его место каталог из Workspace.
6. Корневые файлы Rust копирует с заменой совпадающих файлов.
7. Посторонние корневые файлы не удаляет.
8. Каталоги, отсутствующие в чистой сборке, не трогает.
9. Фиксирует новую установленную версию Rust.

### Принципиальные ограничения

- Diff между старым и новым манифестом не используется.
- Старый манифест для применения файлов не требуется.
- Удаляются только каталоги верхнего уровня, присутствующие в чистой исходной сборке.
- Существующие сторонние каталоги сохраняются.
- Файлы Oxide применяются отдельно после Rust.
- Плагины и пользовательское состояние сервера должны находиться вне заменяемых каталогов.

Список целевых каталогов строится автоматически по чистому Workspace, а не поддерживается оператором вручную.

**Важное условие реализации:** структура Runtime должна гарантировать, что пользовательские данные не находятся внутри каталогов, подлежащих полной замене. Иначе замена каталога удалит их вместе с ним. Эту границу необходимо проверить по фактической структуре сервера до реализации операции.

Для корневых файлов применяется замена по совпадающим именам. Неизвестные файлы в корне остаются.

Логи в будущем должны сохраняться вне заменяемых каталогов Rust.

---

## 8. Use Case: Apply Oxide

**Цель:** установить выбранный Oxide поверх текущей сборки Rust.

### Источник версий

Control получает сведения о доступных версиях Oxide из соответствующего репозитория и конфигурации релизов.

Для каждой версии желательно иметь:

- Идентификатор Oxide.
- Дату выпуска Oxide.
- Поддерживаемую версию Rust.
- Ссылку на архив.
- Контрольную сумму архива.

### Применение

1. Оператор выбирает версию Oxide.
2. Control получает архив.
3. Очищает временный Oxide Workspace.
4. Распаковывает архив.
5. Копирует файлы Oxide в Runtime поверх Rust.
6. Фиксирует установленную версию.
7. Отображает текущую пару Rust + Oxide.

Оператор может выбрать версию с неизвестной или неподтверждённой совместимостью.

Control обязан показывать имеющуюся информацию о совместимости, но не подменяет решение оператора.

Чистые архивы Rust и Oxide остаются независимыми.

---

## 9. Use Case: Publish Release

**Цель:** сохранить на GitHub проверенную пару Rust + Oxide.

### Предусловия

- Известна установленная версия Rust.
- Известна выбранная и применённая версия Oxide.
- Доступны чистые архивы обеих сборок.
- Оператор выполнил необходимые проверки.
- Оператор явно инициировал публикацию.

### Структура GitHub Release

```
Release: rust-25908376-oxide-XXXX-20261028
│
├── rust.zip
├── oxide.zip
└── manifest.json
```

Название условное. Окончательная схема именования должна быть единой и исключать конфликт Release при одинаковом Rust Build ID, но разных версиях Oxide.

### Манифест

Манифест содержит:

**Rust:**

- Steam AppID.
- Build ID.
- Дату выпуска сборки Rust.
- Имя архива.
- Размер.
- SHA-256.
- Список файлов чистой сборки.

**Oxide:**

- Версию или Build ID Oxide.
- Дату выпуска Oxide.
- Сведения о совместимой версии Rust.
- Имя архива.
- Размер.
- SHA-256.

**Release:**

- Уникальный идентификатор.
- Имя и тег.
- Дату публикации Release.
- Зафиксированную пару Rust + Oxide.

Даты Rust и Oxide независимы от даты публикации нашего Release.

### Получение даты Rust

Приоритет:

1. Метаданные версии Rust Dedicated Server.
2. Данные о релизе соответствующего Steam Build ID.
3. Если достоверную дату определить невозможно, оператор вводит её вручную.

Дата ручного ввода должна быть обозначена как введённая оператором, а не автоматически подтверждённая.

### Получение даты Oxide

Берётся из метаданных соответствующего релиза Oxide.

Если источник не предоставляет дату, её можно указать вручную с соответствующей отметкой.

### Публикация

1. Control формирует Release и манифест.
2. Загружает архивы и манифест в GitHub Releases.
3. Проверяет успешность загрузки.
4. Сохраняет связь Release с установленной парой Rust + Oxide.
5. Очищает временные рабочие папки.
6. Завершает состояние Manual Update.

Версия, опубликованная оператором, уже находится на Runtime и не требует повторной установки только ради публикации.

---

## 10. Use Case: Delete Release

**Цель:** удалить любой ненужный GitHub Release.

### Правила

- Оператор может выбрать любой Release.
- Запретов по статусу Current, Previous или Candidate не вводится.
- Допускается удаление ошибочно созданного или неработающего Release.
- Удаление выполняется явно оператором.
- Удаляется GitHub Release вместе с прикреплёнными архивами Rust и Oxide.
- Связанный тег также удаляется, если он принадлежит удаляемому Release и не используется отдельно.
- Удаление не изменяет уже установленные файлы Runtime.

### Последовательность

1. Оператор открывает список релизов.
2. Выбирает один или несколько Release.
3. Нажимает Delete.
4. Подтверждает операцию.
5. Control удаляет выбранные Release и их Assets.
6. Обновляет список.

Никаких обязательных защит от удаления текущего или последнего релиза не предусматривается.

### Резервное хранение

Предполагается, что для опубликованных архивов будет предусмотрено независимое резервное хранилище.

Механизм такого резервирования в этой концепции ещё не определён.

Удаление из GitHub Releases не должно автоматически означать удаление резервной копии в независимом хранилище.

---

## 11. Состояния и UX

### 11.1. Release Apply

Основной интерфейс максимально простой.

Отображаются:

- Выбранный Release.
- Установленный Rust Build ID.
- Применённый Release.
- Версия Oxide.
- Состояние скачивания.
- Состояние распаковки.
- Состояние применения.
- Ошибки операции.

Основная кнопка выполняет следующий этап:

```
Select Release
      ↓
    Download
      ↓
    Extract
      ↓
     Apply
      ↓
   Completed
```

Download и Extract показывают progress bar.

При ошибке показывается причина, а состояние интерфейса операции возвращается к исходному. Фактическое состояние Runtime должно отражаться отдельно.

Draft не отображается.

Наличие или отсутствие временного Workspace не является самостоятельной пользовательской функцией этого раздела.

### 11.2. Manual Update

Отображаются:

- Исходный Release.
- Исходный Rust Build ID.
- Доступность Current Archive.
- Состояние Rust Workspace.
- Полученный после SteamCMD Build ID.
- Состояние Rust Draft Archive.
- Выбранная версия Oxide.
- Совместимость Oxide с Rust.
- Состояние Oxide Draft Archive.
- Применённая пара Rust + Oxide.
- Возможность Create Release.

Для Workspace используются понятные состояния:

- Not prepared.
- Ready.
- Updating.
- Updated.
- Applied.
- Error.

После публикации Release рабочие временные папки очищаются, а Manual Update выходит из состояния подготовки.

### 11.3. Installed State

Control хранит фактическую информацию об установленном сервере отдельно от состояния интерфейса:

- Rust Build ID.
- Rust Release ID, если применён.
- Oxide Version.
- Идентификатор опубликованной пары, если она существует.
- Происхождение установки: Direct Update, Release Apply или Manual Update.

После Direct Update отображается `No release applied`.

После публикации протестированного Manual Draft соответствующий Release считается применённым без повторного Apply.

---

## 12. Основные пользовательские потоки

### Flow A. Установка готового релиза

```
Select Release
      ↓
Download Rust Archive (if needed)
      ↓
Extract Rust
      ↓
Apply Rust
      ↓
Select / Confirm Oxide
      ↓
Apply Oxide
      ↓
Apply Plugins (if needed)
      ↓
Start Server
```

Используется для установки и переключения между опубликованными версиями.

### Flow B. Создание новой версии Rust

```
Select Source Release
      ↓
Clean Workspace
      ↓
Extract Source Rust Archive
      ↓
SteamCMD Update
      ↓
Create Rust Draft Archive
      ↓
Apply Rust from Workspace
      ↓
Select Oxide
      ↓
Extract and Apply Oxide
      ↓
Keep Oxide Draft Archive
      ↓
Apply / Update Plugins
      ↓
Start and Test Server
      ↓
Create Release
      ↓
Publish to GitHub
      ↓
Clean Workspaces
      ↓
Finish Manual Update
```

### Flow C. Создание нового релиза с прежним Rust и новым Oxide

```
Apply Existing Rust Release
      ↓
Open Manual Update
      ↓
Keep Rust Build ID
      ↓
Select Different Oxide Version
      ↓
Apply Oxide
      ↓
Start and Test Server
      ↓
Create Release
      ↓
Publish New Rust + Oxide Pair
```

SteamCMD Update не выполняется.

### Flow D. Неудачный Manual Update

```
Manual Update
      ↓
Apply / Test
      ↓
Result rejected
      ↓
Open Release Apply
      ↓
Select Known Working Release
      ↓
Apply Rust
      ↓
Apply Oxide
      ↓
Continue with another Manual Update
```

Отдельного автоматического Rollback внутри Manual Update нет.

### Flow E. Удаление Release

```
Open Releases
      ↓
Select Releases
      ↓
Delete
      ↓
Confirm
      ↓
Delete GitHub Releases + Assets
      ↓
Refresh List
```

---

## 13. Архитектурные ограничения

1. Control не имеет отдельного переключателя Staging/Production.
2. Direct Update сохраняется как отдельная существующая функция.
3. Manual Update всегда начинается от выбранного исходного Release.
4. SteamCMD в Manual Update работает только с чистым Workspace.
5. Workspace перед подготовкой исходной версии очищается и восстанавливается из архива.
6. Rust Draft Archive создаётся сразу после успешного SteamCMD Update.
7. Rust Workspace сохраняется после создания Draft для применения к Runtime.
8. Архив Rust никогда не создаётся из Runtime.
9. Apply Rust заменяет целиком только каталоги, присутствующие в чистой сборке, с учётом безопасной структуры Runtime.
10. Для Apply Rust не нужен diff двух манифестов.
11. Oxide устанавливается отдельно поверх Rust.
12. Оператор видит информацию о совместимости Oxide и выбирает нужную версию самостоятельно.
13. Одна версия Rust может участвовать в нескольких Release с разными версиями Oxide.
14. Одна версия Oxide может повторно использоваться в разных Release.
15. Manual Update включает тестирование до публикации.
16. Release публикуется только по явному действию оператора.
17. После публикации временные Workspace очищаются.
18. Release Apply не показывает Draft.
19. Любой опубликованный Release может быть удалён оператором.
20. Удаление Release не изменяет Runtime.
21. Все архивы GitHub Release имеют проверяемые контрольные суммы.
22. Манифест содержит отдельные версии и даты Rust и Oxide.
23. Сведения об установленной версии сохраняются независимо от временного Workspace.
24. `RustServer.Plugins` остаётся отдельным сервисом и не объединяет своё Environment с Control.

---

## 14. Вопросы, оставленные для технического проектирования

Эти вопросы не изменяют согласованную функциональную модель.

**1. Структура Runtime**

Нужно проверить реальные каталоги Rust и убедиться, что полная замена каталогов не затронет пользовательские данные, настройки и плагины.

**2. Ошибки во время Apply**

Нужно определить, как Control восстанавливает согласованное состояние после частичного копирования или ошибки удаления. Сброс UI не является восстановлением файлов.

**3. Источник версий Oxide**

Нужно зафиксировать конкретный репозиторий, структуру метаданных и способ получения сведений о совместимости с Rust.

**4. Исторические версии SteamCMD**

Нужно определить, какие версии можно получить через SteamCMD и как отображать доступность исторических сборок оператору.

**5. Резервное хранилище GitHub Releases**

Нужно выбрать способ независимого сохранения архивов, чтобы свободное удаление GitHub Release не приводило к окончательной потере бинарных сборок.

**6. Повторное использование архивов**

Нужно решить, будет ли публикация нескольких Release с одинаковым Rust или Oxide физически дублировать архивы или использовать отдельный механизм переиспользования. Функционально повторное использование версий разрешено.

---

## 15. Итоговая модель

`Release Apply` — переключение между уже опубликованными сборками Rust и Oxide.

`Manual Update` — подготовка, применение, тестирование и публикация новой проверенной пары Rust + Oxide.

`Direct Update` — отдельный механизм прямого обновления сервера без Release.

**Ключевой принцип:** чистые архивы Rust и Oxide остаются независимыми, а GitHub Release связывает их в проверенную оператором пару. Активный сервер служит местом применения и тестирования, но никогда не является источником чистых бинарных архивов.

Отдельно выделю два момента, которые принципиальны для будущей реализации.

Первый: при Manual Update временная папка Rust сохраняется до применения на Runtime. Мы не распаковываем уже созданный Draft повторно без необходимости.

Второй: один и тот же Rust Build ID может иметь несколько разных Release с разными Oxide. Поэтому уникальность GitHub Release определяется парой версий, а не только Build ID Rust.

Документ теперь фиксирует все пять потоков A–E и может служить основой для будущих Use Cases и Command Handlers.

---

## 16. Manual Update — согласованный API / Operations / Workflow (2026-11-03)

**Status:** approved design; not an implementation claim. Applies to `RustServer.Control`. This section takes precedence over earlier source-selection wording in §§2.3, 5 and 13.3: Manual Update **checks the already applied published Release**; selection/application happens only in Release Apply. The UI workflow remains the five explicit stages from `rust-server-update-management-ui-spec.md`.

```yaml
manual_update:
  stages: [Source, UpdateRust, ApplyRust, Oxide, CreateRelease]
  progression: explicit_operator_navigation
  state_owner: backend
  source: applied_published_release_only
  operation_transport:
    write_long_running: "202 Accepted + operationId"
    poll: "GET /api/operations/{id}"
    operation:
      fields: [operationId, workflowId, type, status, step, description, progress, logs, error, result]
      status: [Queued, Running, Completed, Failed, Interrupted]
      step: operation_specific
      durable: true
    on_restart: "restore persisted state; do not blindly rerun Runtime mutations or GitHub publication"

  api:
    - {method: GET, path: "/api/releases/management/state", action: ReadWorkflow, effect: read_only}
    - {method: POST, path: "/api/releases/management/source/check", action: CheckSource, operation: CheckSource}
    - {method: POST, path: "/api/releases/management/rust/prepare", action: PrepareRust, operation: PrepareRust, modes: [SteamCMD, KeepCurrent]}
    - {method: POST, path: "/api/releases/management/rust/apply", action: ApplyRust, operation: ApplyRust}
    - {method: GET, path: "/api/releases/management/oxide/versions", action: LoadVersions, effect: read_only, parameters: none, on_explicit_request_only: true}
    - {method: POST, path: "/api/releases/management/oxide/apply", action: ApplyOxide, operation: ApplyOxide, input: oxideVersionId}
    - {method: POST, path: "/api/releases/management/publish", action: CreateRelease, operation: PublishRelease}
    - {method: POST, path: "/api/releases/management/discard", action: DiscardDraft, effect: invalidate_pending_draft}
  operations:
    CheckSource: [ValidatingAppliedRelease, CheckingCleanArchive]
    PrepareRust: [Validating, RestoringWorkspace, "UpdatingWithSteamCMD|ReusingCurrentRust", CreatingRustDraft, Verifying]
    ApplyRust: [ValidatingStoppedRuntime, ApplyingWorkspaceToRuntime, VerifyingBuild]
    ApplyOxide: [Validating, Downloading, Extracting, ApplyingToRuntime, VerifyingAndRetainingArchive]
    PublishRelease: [ValidatingPairAndDrafts, PreparingManifest, CreatingGitHubRelease, UploadingAssets, VerifyingPublication]
  workflow:
    id: workflowId
    type: ManualUpdateWorkflow
    durable_fields: [workflowId, status, currentStage, stageResults, operationHistory, sourceRelease, rustBuildId, oxideVersion, draftRefs, lastError]
    status: [Idle, RunningOperation, WaitingForOperator, Interrupted, Failed, Completed]
    execution: "one active mutating operation at a time; each stage owns a distinct operation type"
    lifecycle:
      - "CheckSource validates the already applied Release; no Runtime changes"
      - "PrepareRust updates a clean workspace via SteamCMD and makes Rust Draft; KeepCurrent skips SteamCMD"
      - "ApplyRust uses prepared workspace; neither SteamCMD nor Rust Draft creation here"
      - "LoadVersions is a read, not a tracked long-running operation"
      - "ApplyOxide retains a clean Oxide archive and records selected pair"
      - "Operator tests server before explicitly invoking PublishRelease; no TestPassed flag"
      - "PublishRelease uploads separate rust.zip, oxide.zip, manifest.json; cleanup only after verified success"
      - "Successful Release Apply (even same release) invalidates unfinished Manual workflow; tab switches do not"
    recovery:
      - "Persist stage results, progress, operation IDs, errors and artifact references"
      - "After crash/restart, expose Interrupted state and reconcile actual Runtime/GitHub side effects"
      - "Do not automatically retry file mutation or publication; operator explicitly retries after reconciliation"
      - "Failed publication must not discard valid Drafts or automatically repeat SteamCMD"
  architectural_style: "Feature-Based + Command Handlers/Orchestration + Ports & Adapters"
```

Implementation contracts (exact DTO shape, retry endpoint/command and recovery mechanics) remain subject to technical design; no new stage-specific status endpoint is required. Read full workflow via `management/state`; read an individual operation via `/api/operations/{id}`.
