# Складова информационна система (WarehouseErp)

Настолно приложение за управление на складове за малки и средни организации.
Технологии: C#, .NET 10, WPF, MVVM (CommunityToolkit.Mvvm), Entity Framework Core 10, SQLite, xUnit v3,
Microsoft.Extensions.DependencyInjection / Logging / Configuration, Serilog (файлов дневник).

Проектният документ [docs/stage-1-analysis-and-design.md](docs/stage-1-analysis-and-design.md) (Етап 1) описва изискванията, архитектурата, модела на базата и бизнес правилата.

## Текущо състояние: Етап 3 – домейн модел и база данни

| Готово | Предстои |
| --- | --- |
| Solution с 5 проекта и Clean Architecture, DI, логване, навигация, теми (Етап 2) | Складови операции (Етап 4) |
| Домейн модел: артикули, мерни единици, баркодове, цени, контрагенти, складове и места, партиди, серийни номера, наличности, движения, FIFO слоеве, резервации, документи, инвентаризация, потребители, роли, права, журнал | Екрани на модулите (Етап 5) |
| 33 таблици с ключове, индекси, CHECK ограничения и `Restrict` изтриване; схема в [docs/database.md](docs/database.md) | Справки, импорт и експорт (Етап 6) |
| Тригери, които пазят журнала, движенията, ценовата история и преброяванията от промяна и изтриване | Вход, управление на потребители, журнал, архиви в интерфейса (Етап 7) |
| Optimistic concurrency с колона `Version` и автоматични одитни полета | |
| Хеширане на пароли PBKDF2-HMAC-SHA256, 600 000 итерации, 16-байтова сол | |
| Начални данни: права, 4 системни роли, администратор, 10 мерни единици, ДДС групи, „Основен склад“, примерни категории | |
| 72 автоматизирани теста | |

## Изисквания

* Windows 10 (22H2) или Windows 11, x64 – за стартиране на приложението.
* .NET 10 SDK – за компилиране. Тестовете и компилирането работят и под Linux/macOS.

## Структура

```
WarehouseErp.sln
src/
  Warehouse.Domain/          бизнес обекти, правила, домейн изключения (без зависимости)
  Warehouse.Application/     интерфейси, услуги, бизнес процеси
  Warehouse.Infrastructure/  EF Core, SQLite, миграции, архиви, пътища
  Warehouse.Desktop/         WPF, MVVM, навигация, DI (composition root)
tests/
  Warehouse.Tests/           модулни, интеграционни и архитектурни тестове
```

## Команди

```powershell
dotnet tool restore                      # инструментът dotnet-ef (локален)
dotnet restore
dotnet build WarehouseErp.sln
dotnet test --solution WarehouseErp.sln
dotnet run --project src/Warehouse.Desktop
```

Self-contained публикуване за Windows x64 (не изисква инсталиран .NET):

```powershell
dotnet publish src/Warehouse.Desktop -c Release -r win-x64 --self-contained true -o artifacts/publish/win-x64
```

## Къде се пазят данните

| Съдържание | Път | Настройка в appsettings.json |
| --- | --- | --- |
| База данни | `%ProgramData%\WarehouseErp\Data\warehouse.db` | `Database:Path` |
| Архиви | `%ProgramData%\WarehouseErp\Backups` | `Storage:BackupsFolder` |
| Снимки | `%ProgramData%\WarehouseErp\Images` | `Storage:ImagesFolder` |
| Дневник (логове) | `%LocalAppData%\WarehouseErp\Logs` | `Storage:LogsFolder` |

Папките се създават автоматично. Данните никога не се записват в папката на програмата.
Ако базата е в мрежова папка, задайте `"JournalMode": "Delete"` – WAL режимът работи надеждно само на локален диск.

## Миграции на базата

* При първо стартиране базата се създава автоматично с всички миграции и началните данни.
* При съществуваща база с неприложени миграции приложението пита за потвърждение, прави защитен архив
  (`warehouse_ГГГГММДД_ччммсс_pre-migration.db`), прилага миграциите и проверява целостта.
* Нова миграция (разработчици):

```powershell
dotnet ef migrations add ИмеНаМиграцията --project src/Warehouse.Infrastructure --startup-project src/Warehouse.Infrastructure --output-dir Persistence/Migrations
```

* Контролирана процедура за продукционна база без стартиране на приложението:

```powershell
dotnet ef migrations script --idempotent --project src/Warehouse.Infrastructure --startup-project src/Warehouse.Infrastructure -o migrate.sql
```

## Начален вход

При създаване на нова база се създава потребител `admin` с временна парола от настройката
`Security:InitialAdminPassword` в `appsettings.json` (по подразбиране `Admin12345!`). Паролата се пази
само като осолен хеш. При първия вход системата ще изисква смяна (екранът за вход идва в Етап 7).
Сменете стойността в `appsettings.json` преди първото стартиране, ако не искате да използвате стандартната.

## Как да проверите Етап 3

1. `dotnet build WarehouseErp.sln` – 0 грешки, 0 предупреждения.
2. `dotnet test --solution WarehouseErp.sln` – 72 успешни теста. Освен домейн правилата тестовете
   създават истинска SQLite база с миграциите и проверяват началните данни, уникалните ключове,
   CHECK ограниченията, тригерите и конфликта при паралелна редакция.
3. Генериране на SQL скрипта на схемата: `dotnet ef migrations script --project src/Warehouse.Infrastructure --startup-project src/Warehouse.Infrastructure -o schema.sql`.
4. Под Windows: изтрийте `%ProgramData%\WarehouseErp\Data\warehouse.db` (ако има база от Етап 2, или я оставете,
   за да видите диалога за миграция със защитен архив) и стартирайте `dotnet run --project src/Warehouse.Desktop`.
   Отворете базата с DB Browser for SQLite: таблиците `Users`, `Roles`, `Permissions`, `UnitsOfMeasure`,
   `TaxGroups`, `Warehouses` и `ProductCategories` съдържат началните данни.

## Използвани библиотеки и лицензи

| Библиотека | Лиценз |
| --- | --- |
| Microsoft.EntityFrameworkCore.Sqlite, .Design | MIT |
| Microsoft.Extensions.Hosting / DependencyInjection / Logging / Configuration | MIT |
| CommunityToolkit.Mvvm | MIT |
| Serilog.Extensions.Hosting, Serilog.Sinks.File | Apache 2.0 |
| xunit.v3, xunit.runner.visualstudio | Apache 2.0 |
| Microsoft.NET.Test.Sdk, coverlet.collector | MIT |
| NetArchTest.eNhancedEdition | MIT |
| Microsoft.Extensions.TimeProvider.Testing | MIT |
