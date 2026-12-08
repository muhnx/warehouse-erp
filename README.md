# Складова информационна система (WarehouseErp)

Настолно приложение за управление на складове за малки и средни организации.
Технологии: C#, .NET 10, WPF, MVVM (CommunityToolkit.Mvvm), Entity Framework Core 10, SQLite, xUnit v3,
Microsoft.Extensions.DependencyInjection / Logging / Configuration, Serilog (файлов дневник).

Проектният документ [docs/stage-1-analysis-and-design.md](docs/stage-1-analysis-and-design.md) (Етап 1) описва изискванията, архитектурата, модела на базата и бизнес правилата.

## Текущо състояние: Етап 4 – основни складови операции

| Готово | Предстои |
| --- | --- |
| Solution с 5 проекта и Clean Architecture, DI, логване, навигация, теми (Етап 2) | Екрани на модулите (Етап 5) |
| Домейн модел и база: 33 таблици, тригери, `Version`, PBKDF2 хеширане, начални данни (Етап 3) | Справки, импорт и експорт (Етап 6) |
| Услуги за артикули, мерни единици, категории, баркодове, цени, контрагенти, складове и места | Вход, управление на потребители, журнал, архиви в интерфейса (Етап 7) |
| Документи: доставка, разписка, връщания, продажба, вътрешно изписване и заприхождаване, трансфер, преместване, бракуване, корекция | |
| Потвърждаване с номериране, приключване в транзакция, защита от двойно приключване, сторниране | |
| Остойностяване по среднопретеглена цена или FIFO; партиди с FEFO/FIFO, срокове на годност, серийни номера | |
| Резервации и освобождаване, инвентаризация с автоматична корекция на разликите | |
| Права по операция и по склад, заключен период, журнал с верига от хешове | |
| 101 автоматизиран тест | |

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

## Как да проверите Етап 4

Етап 4 е слоят с бизнес логиката (`Warehouse.Application`). Екраните, които я използват, идват в Етап 5,
затова проверката е чрез тестовете.

1. `dotnet build WarehouseErp.sln` – 0 грешки, 0 предупреждения.
2. `dotnet test --solution WarehouseErp.sln` – 101 успешни теста. Новите са в `tests/Warehouse.Tests/Application/Stock`
   и всеки създава истинска SQLite база. Те покриват доставка, изписване, забранена и разрешена отрицателна
   наличност, трансфер, преместване между места, резервиране и освобождаване, FIFO, FEFO, среднопретеглена цена,
   партиди, изтекъл срок, серийни номера, двойно приключване, остаряла версия, сторниране, заключен период,
   инвентаризация с липси и излишъци, скрито броене, права по склад и роля, уникален код и баркод и връщане
   на цялата транзакция при грешка в ред.
3. Новата миграция `WarehouseOperations` добавя посока на реда за корекции (`StockDocumentLines.Direction`),
   сериен номер в резервациите и етап „Анулирана“ на инвентаризацията. При стартиране на приложението
   съществуваща база се мигрира автоматично след защитен архив.

### Основни правила на складовите операции

* **Жизнен цикъл на документ:** чернова → потвърден (получава номер) → приключен → сторниран.
  Анулира се само неприключен документ. Приключен документ се коригира само със сторно.
* **Приключване:** всички редове се записват в една транзакция. При грешка в който и да е ред не се записва нищо.
  Версията на документа се проверява преди промяна на наличността, затова два едновременни опита не могат
  да приключат документа два пъти.
* **Остойностяване** (настройка `Valuation.Method`): `WeightedAverage` или `Fifo`. Методът не може да се смени,
  след като има складови движения.
* **Отрицателна наличност:** разрешена е само ако настройката `Stock.AllowNegative` е `true` и потребителят има
  правото `Stock.AllowNegative` (или флага в профила си).
* **Партиди:** при изписване без избрана партида системата избира по FEFO (за артикули със срок) или по FIFO
  на датата на получаване. Изтекли партиди не се избират автоматично. Изрично избрана изтекла партида изисква
  правото `Stock.IssueExpired`; бракуване, корекция и преместване са разрешени винаги.
* **Резервации:** намаляват наличното за изписване. Продажба към същия клиент използва резервацията му.
* **Инвентаризация:** създаване → замразяване на отчетната наличност (документът получава номер) → броене →
  повторно броене при нужда → одобрение. При одобрението се създава и приключва корекция (KOR) за всички разлики.
  Докато трае броенето, движенията на артикулите от обхвата са блокирани. При скрито броене броячът не вижда
  отчетното количество.
* **Заключен период:** документи с дата до `Stock.LockedUntil` (формат `yyyy-MM-dd`) не могат да се приключват
  или сторнират.

### Отклонения от плана в Етап 1 (и защо)

* Вместо отделни `ICommandHandler`/`IQueryHandler` класове има по една услуга за модул (`IProductService`,
  `IDocumentService`, `IStockPostingService` и т.н.). Кодът е по-малко и по-лесен за следене при същото разделение
  на слоевете.
* Очакваните грешки се връщат като изключения (`DomainException`, `AccessDeniedException`,
  `ConcurrencyConflictException`) вместо като `Result` обект. Обработката им е на едно място в `ErrorHandler`
  на интерфейса, който ги показва като предупреждение, а не като срив.
* Проверките на данните са в домейн обектите (`Guard`), затова FluentValidation не е добавен. Ако в Етап 5
  формите имат нужда от проверка поле по поле, ще бъде добавен тогава.
* Генераторът на номера на документи е в `Warehouse.Application` и работи в транзакцията на документа,
  вместо като отделно хранилище в `Infrastructure`.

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
