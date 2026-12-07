# Складова информационна система (WarehouseErp)

Настолно приложение за управление на складове за малки и средни организации.
Технологии: C#, .NET 10, WPF, MVVM (CommunityToolkit.Mvvm), Entity Framework Core 10, SQLite, xUnit v3,
Microsoft.Extensions.DependencyInjection / Logging / Configuration, Serilog (файлов дневник).

Проектният документ [docs/stage-1-analysis-and-design.md](docs/stage-1-analysis-and-design.md) (Етап 1) описва изискванията, архитектурата, модела на базата и бизнес правилата.

## Текущо състояние: Етап 2 – решение и базова инфраструктура

| Готово | Предстои |
| --- | --- |
| Solution с 5 проекта и Clean Architecture | Домейн модел и пълна схема на базата (Етап 3) |
| Generic Host, DI, конфигурация от `appsettings.json` | Складови операции (Етап 4) |
| Структурирано логване във файл (Serilog), централна обработка на грешки | Екрани на модулите (Етап 5) |
| Навигация ViewModel-first, основно меню, светла и тъмна тема | Справки, импорт и експорт (Етап 6) |
| EF Core + SQLite (WAL, foreign keys, busy timeout), начална миграция | Потребители, права, журнал, архиви (Етап 7) |
| Безопасно създаване на базата и контролирано прилагане на миграции | |
| 22 автоматизирани теста | |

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

* При първо стартиране базата се създава автоматично с всички миграции и стандартните настройки.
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

## Как да проверите Етап 2

1. `dotnet build WarehouseErp.sln` – 0 грешки, 0 предупреждения (предупрежденията се третират като грешки).
2. `dotnet test --solution WarehouseErp.sln` – 22 успешни теста.
3. `dotnet run --project src/Warehouse.Desktop` под Windows:
   * отваря се основният прозорец с меню от 14 точки; наличните модули са „Начало“, „Настройки“ и „Помощ“,
     останалите са неактивни и подсказват в кой етап се добавят;
   * в `%ProgramData%\WarehouseErp\Data` е създаден `warehouse.db`;
   * Ctrl+T сменя темата; изборът се запазва след рестарт;
   * в `%LocalAppData%\WarehouseErp\Logs` има файл `warehouse-ГГГГММДД.log`.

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
