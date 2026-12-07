# Складова ERP система – Етап 1: Анализ и проектиране

7 декември 2026 · Етап 1, одобрен преди Етап 2

## Резюме

Предлагам настолно WPF приложение за един или няколко склада, изградено по Clean Architecture в пет проекта, с локална SQLite база и възможност за бъдещ преход към SQL Server или PostgreSQL. Ядрото на системата е общ модел на складов документ: само приключен документ създава складови движения, а наличностите се изчисляват и поддържат единствено от тях.

Технологичен стек: C#, .NET 10 (LTS), WPF, MVVM (CommunityToolkit.Mvvm), EF Core 10 + SQLite, xUnit, Microsoft.Extensions.DependencyInjection / Logging / Configuration.

Този документ покрива само Етап 1. Преди Етап 2 е нужно потвърждение на допусканията (раздел „Допускания“) и на отворените въпроси в края.

## Допускания

Допусканията по-долу определят обхвата. Всяко от тях може да се промени преди Етап 2.

| № | Област | Допускане |
| --- | --- | --- |
| Д1 | Среда | Windows 10 (22H2) и Windows 11, x64. Приложението е настолно, без сървърна част и без уеб достъп. |
| Д2 | Потребители | До 5 едновременни потребители. Типичният случай е един компютър или споделена база в локална мрежа с 2–3 работни места. |
| Д3 | Обем | До 50 000 артикула, 200 000 документа годишно, до 2 милиона реда в StockMovements за 5 години. |
| Д4 | Валута | Една основна валута за цялата база (EUR по подразбиране след приемането на еврото в България от 1.1.2026), настройваема при първо стартиране. Многовалутност извън обхвата. |
| Д5 | Данъци | Данъчните групи са справочни (ставка в % на ред). Системата не издава фактури и не е касов или счетоводен софтуер. |
| Д6 | Точност | Количества: decimal(18,4). Цени: decimal(18,4). Стойности: decimal(18,2). Себестойност на единица: decimal(18,6). |
| Д7 | Закръгляне | MidpointRounding.AwayFromZero, закръгляне само на стойности на ред и само веднъж, при приключване. |
| Д8 | Час | Датите се пазят в UTC, показват се в локалната часова зона на Windows. Документната дата е календарна (DateOnly). |
| Д9 | Номерация | Отделна поредица за всеки тип документ и година, напр. DOS-2026-000001, без пропуски при приключени документи. |
| Д10 | Езици | UI на български. Кодът, имената на таблици и колони са на английски. |
| Д11 | Лицензи | Само безплатни библиотеки с MIT, Apache 2.0, BSD или MS-PL лиценз. Библиотеки с GPL или търговски лиценз не се използват. |
| Д12 | Баркод скенер | USB скенер в режим „клавиатура“ със суфикс Enter. Без специални драйвери. |
| Д13 | Печат | Печат чрез стандартния WPF механизъм (FlowDocument / FixedDocument) към всеки инсталиран Windows принтер. |
| Д14 | Удостоверяване | Само локални потребители в базата. Без Active Directory и без еднократен вход (SSO). |
| Д15 | Инсталиране | Self-contained публикуване за win-x64. База и архиви в %ProgramData%\\WarehouseErp (споделена за всички потребители на компютъра), логове в %LocalAppData%\\WarehouseErp\\Logs. |

## Функционални изисквания

Функционалността е разделена на 14 модула. Всеки модул съответства на точка от менюто или на общ механизъм.

| Код | Модул | Основни изисквания |
| --- | --- | --- |
| Ф01 | Потребители и права | Локални потребители; 4 системни роли (Администратор, Управител, Складов служител, Наблюдател) и потребителски роли; права по ресурс × операция (преглед, създаване, редактиране, приключване, анулиране, изтриване на чернова, експорт, преглед на доставни цени, преглед на продажни цени); достъп до складове по потребител; заключване след 5 неуспешни опита за 15 минути; задължителна смяна на първоначалната парола. |
| Ф02 | Артикули | Всички полета от заданието; уникален код и баркодове; допълнителни мерни единици с коефициенти; снимка; флагове за партида, сериен номер и срок; история на цените; деактивиране само без незавършени операции; логическо изтриване, ако има движения. |
| Ф03 | Категории | Йерархия с произволна дълбочина; проверка за цикъл при смяна на родител; деактивиране. |
| Ф04 | Мерни единици | 10 системни единици + потребителски; преобразуване основна ↔ допълнителна чрез коефициент на артикула. |
| Ф05 | Контрагенти | Общ модел за доставчик и клиент; физическо или юридическо лице; ЕИК, ДДС номер, контакти, банкови данни; проверка за уникален ЕИК. |
| Ф06 | Складове и места | Склад с разрешени потребители; йерархия зона → ред → стелаж → ниво → клетка; уникален код на място в рамките на склада. |
| Ф07 | Складови документи | Общ модел за 15 вида документи; статуси Чернова → Потвърден → Приключен, Анулиран, Сторниран; номерация по тип; редове с партида, сериен номер, срок, място и статус на стоката. |
| Ф08 | Наличности | Наличност по склад × място × артикул × партида × сериен номер × статус; резервации; FEFO и FIFO предложения при изписване; наличност към минала дата. |
| Ф09 | Остойностяване | Среднопретеглена цена и FIFO; входяща, изходяща, единична и остатъчна стойност за всяко движение; процедура за преизчисляване. |
| Ф10 | Инвентаризация | 10-те стъпки от заданието; скрито преброяване; повторно броене; одобрение; автоматични коригиращи документи. |
| Ф11 | Баркодове | Скенер като клавиатура; добавяне на ред и увеличаване на количество при повторно сканиране; генериране на Code128 и EAN-13; шаблони и печат на етикети. |
| Ф12 | Табло и справки | Табло с 11 показателя; 23 справки с период, филтри, сортиране, групиране, междинни и общи суми, печат, експорт в CSV, Excel и PDF. |
| Ф13 | Импорт и експорт | Импорт на артикули, категории, контрагенти, начални наличности, цени и баркодове от CSV и Excel; преглед, съпоставяне на колони, валидиране, отчет; всичко или нищо при критична грешка; експорт по активните филтри и видимите колони. |
| Ф14 | Журнал, архиви, настройки | Неизменяем журнал с предишни и нови стойности; ръчно и автоматично архивиране с ротация и проверка на целостта; възстановяване със защитен архив; настройки в база и appsettings.json. |

Общи изисквания към всички списъци: бързо търсене по част от дума, филтри, сортиране, групиране, виртуализация, запазени филтри на потребителя, избор на видими колони и експорт на текущия резултат.

## Нефункционални изисквания

Основните цели са надеждност на данните и бърза работа за малък екип, а не мащабируемост.

| Код | Категория | Изискване и измерим критерий |
| --- | --- | --- |
| Н01 | Производителност | Отваряне на списък с 50 000 артикула под 1 s (виртуализация + странициране на заявката). Търсене по баркод под 100 ms. Приключване на документ със 100 реда под 2 s. |
| Н02 | Отзивчивост | Всяка операция над 200 ms е асинхронна, с индикатор и възможност за отказ (CancellationToken). UI нишката никога не чака базата. |
| Н03 | Целостност | Всяко приключване, анулиране и сторниране е една транзакция. При грешка няма частичен запис. Стоковите количества и стойности се пазят като decimal. |
| Н04 | Едновременност | Optimistic concurrency с версия на реда за документи, наличности и номенклатури. Конфликт води до ясно съобщение и презареждане, без загуба на данни. |
| Н05 | Сигурност | Пароли с PBKDF2-HMAC-SHA256, 600 000 итерации, 16-байтова случайна сол. Чувствителни настройки, шифровани с Windows DPAPI. Без SQL низове, конкатенирани ръчно. |
| Н06 | Проследимост | Неизменяем журнал за всички критични операции. Обикновен потребител не може да чете чужди записи, никой не може да ги редактира от UI. |
| Н07 | Наличност на данните | Автоматичен архив при затваряне и по график. Проверка на целостта (PRAGMA integrity\_check) на всеки архив. Възстановяване само след защитен архив. |
| Н08 | Използваемост | Български интерфейс; работа изцяло с клавиатура (Tab, Enter, F-клавиши, Ctrl+S, Ctrl+N, Esc); минимална резолюция 1366×768; светла и тъмна тема; потвърждение при рискови операции. |
| Н09 | Грешки | Потребителят вижда разбираемо съобщение на български и код на събитието. Техническите детайли отиват само в лог файл (ротация по ден, 30 дни). |
| Н10 | Поддържаемост | Clean Architecture, без бизнес логика в code-behind, покритие с тестове на домейна и бизнес процесите поне 80%. |
| Н11 | Преносимост на базата | Достъп до данни само през EF Core и абстракции в Application. Смяна на доставчика (SQL Server, PostgreSQL) изисква нов проект с миграции и промяна на конфигурацията, без промени в Domain и Application. |
| Н12 | Инсталиране | Self-contained win-x64, работи на чист Windows без инсталиран .NET. Данните не се пишат в Program Files. |

## Случаи на употреба

Четирите актьора съвпадат с четирите системни роли. Таблицата описва 18-те основни случая; всеки ще стане приемателен тест.

| UC | Актьор | Случай | Основен поток | Резултат и изключения |
| --- | --- | --- | --- | --- |
| UC01 | Всички | Вход в системата | Въвежда потребител и парола; системата проверява хеша и активността. | Успех: сесия с правата на ролите. 5 грешни опита: заключване за 15 мин. Първи вход: задължителна смяна на паролата. |
| UC02 | Администратор | Управление на потребители и роли | Създава потребител, задава роли, разрешени складове и временна парола. | Записва се в журнала. Не може да деактивира последния активен администратор. |
| UC03 | Управител, Администратор | Създаване и редакция на артикул | Попълва карта, мерни единици, баркодове, цени. | Дублиран код или баркод: грешка на полето. Промяна на цена: ред в PriceHistory. |
| UC04 | Складов служител | Доставка от доставчик | Създава документ, сканира артикули, въвежда партида, срок и серийни номера, потвърждава. | Чернова → Потвърден. Наличността не се променя до приключване. |
| UC05 | Управител | Приключване на документ | Преглежда потвърден документ и го приключва. | В една транзакция: движения, наличности, себестойност, журнал. Повторно приключване се отхвърля. |
| UC06 | Складов служител | Продажба или експедиция | Избира клиент, сканира артикули; системата предлага партиди по FEFO/FIFO. | Недостатъчна свободна наличност: блокиране. Изтекъл срок: само с право ExpiredStock.Issue. |
| UC07 | Складов служител | Трансфер между складове | Избира склад източник и получател, добавя редове. | При приключване: изход от източника и вход в получателя в една транзакция, себестойността се пренася. |
| UC08 | Складов служител | Преместване между места | Избира склад, място източник и място получател. | Количеството и стойността на склада не се променят. |
| UC09 | Складов служител, Управител | Резервиране и освобождаване | Създава резервация за клиент и количество. | Резервираното не е свободно. Освобождаването или изписването закрива резервацията. |
| UC10 | Управител | Бракуване | Създава документ за брак с причина. | Стоката излиза от наличност със статус „бракувана“ в историята; стойността се отчита като брак. |
| UC11 | Управител | Корекция на наличност | Въвежда разлика с причина. | Само с право Corrections.Post. Задължителна причина. |
| UC12 | Управител, Складов служител | Инвентаризация | Създава документ, избира обхват, замразява, служителите броят (скрито), управителят одобрява. | Автоматично се създават документи за липси и излишъци. |
| UC13 | Администратор | Сторниране на приключен документ | Избира документ и въвежда причина. | Създава се огледален сторниращ документ; оригиналът става „Сторниран“. Проверка, че обратното движение не води до отрицателна наличност. |
| UC14 | Всички с право | Справка | Избира справка, период и филтри. | Таблица с групиране и суми; печат, CSV, Excel, PDF. Цените се скриват без съответното право. |
| UC15 | Управител, Администратор | Импорт на данни | Избира файл, съпоставя колони, преглежда грешките, потвърждава. | Всичко или нищо при критична грешка; отчет за импорта. |
| UC16 | Складов служител | Печат на етикети | Избира артикули или редове от документ и шаблон. | Етикет с баркод, наименование, цена, партида и срок. |
| UC17 | Администратор | Архивиране и възстановяване | Ръчен архив или избор на архив за възстановяване. | Преди възстановяване: защитен архив и предупреждение; рестарт на приложението. |
| UC18 | Администратор | Преглед на журнала | Филтрира по потребител, обект, операция, период. | Само четене и експорт. |

## Архитектура

Решението следва Clean Architecture: Domain не зависи от нищо, Application зависи само от Domain, а Infrastructure и Desktop са външни слоеве. Desktop е единственото място, където всичко се свързва (composition root).

```mermaid
flowchart TB
    Desktop["Warehouse.Desktop<br/>WPF изгледи, ViewModel, навигация<br/>Composition root: DI, конфигурация, логване"]
    App["Warehouse.Application<br/>Команди и заявки, услуги, DTO, валидиране<br/>Интерфейси към инфраструктурата, права"]
    Domain["Warehouse.Domain<br/>Обекти, стойностни обекти, изброими типове<br/>Бизнес правила, домейн изключения"]
    Infra["Warehouse.Infrastructure<br/>EF Core 10 + SQLite, миграции<br/>Архивиране, журнал, импорт и експорт"]
    Tests["Warehouse.Tests<br/>xUnit: модулни, интеграционни, архитектурни"]
    Desktop --> App
    Desktop -. "само регистрация в DI" .-> Infra
    Infra -- "реализира интерфейсите" --> App
    App --> Domain
    Infra --> Domain
    Tests --> Domain
```

Всички зависимости сочат навътре, към Domain.

Infrastructure реализира интерфейсите, обявени в Application. Desktop познава Infrastructure само за регистрацията на услугите в DI контейнера и никога не я вика директно от ViewModel.

### Ключови архитектурни решения

| № | Решение | Обосновка |
| --- | --- | --- |
| А1 | Generic Host (Microsoft.Extensions.Hosting) в App.xaml.cs | Един механизъм за DI, конфигурация и логване; стандартен за .NET 10. |
| А2 | IDbContextFactory\<WarehouseDbContext>, нов контекст за всяка операция | WPF няма HTTP заявка като граница; дълго живеещ DbContext води до остарели данни и изтичане на памет. DbContext е Unit of Work на една операция. |
| А3 | Application зависи от абстракцията IWarehouseDbContext (DbSet-ове + SaveChangesAsync + транзакция) | Заявките се пишат директно с LINQ. Няма generic Repository, който само обвива DbSet. |
| А4 | Специализирани хранилища само за StockBalances и номерацията на документи | Там има реална логика: заключване, upsert, пресмятане на свободно количество, поредни номера без пропуски. |
| А5 | Собствени интерфейси ICommandHandler и IQueryHandler, регистрирани в DI, без MediatR | MediatR от версия 13 изисква търговски лиценз за фирми над определен оборот; собственият вариант е около 40 реда код. |
| А6 | Валидиране с FluentValidation в Application; инварианти в конструкторите и методите на Domain | Двойна защита: потребителски съобщения от валидатора, гарантирана цялост от домейна. |
| А7 | Очаквани грешки като Result / Result\<T>; нарушени инварианти като DomainException | UI показва съобщенията на Result; неочакваните изключения отиват към централния обработчик. |
| А8 | Централен обработчик на DispatcherUnhandledException, TaskScheduler.UnobservedTaskException и AppDomain.UnhandledException | Потребителят вижда кратко съобщение и код; детайлите се записват в лог файла. |
| А9 | Microsoft.Extensions.Logging + Serilog файлов sink, структурирани съобщения с шаблони | MEL е изискване; Serilog дава ротация на файлове и структурирани полета. |
| А10 | Навигация ViewModel-first чрез INavigationService и DataTemplate за всеки ViewModel | Без препратки от ViewModel към изгледи; изгледите се тестват отделно от логиката. |
| А11 | MVVM с CommunityToolkit.Mvvm (source generators за ObservableProperty и RelayCommand) | По-малко повтарящ се код; MIT лиценз; поддържан от Microsoft. |
| А12 | ICurrentUserContext и IPermissionService в Application; проверка на права във всеки handler | Правата се спазват дори ако UI пропусне да скрие бутон. |
| А13 | TimeProvider вместо DateTime.Now | Детерминирани тестове за срокове на годност и заключване на акаунти. |
| А14 | Доставчикът на база се избира в Infrastructure чрез конфигурация; миграциите са в отделен проект за всеки доставчик | Бъдеща смяна на SQLite със SQL Server или PostgreSQL без промени в Domain и Application. |

## Структура на решението

Решението WarehouseErp.sln съдържа пет проекта в src/ и tests/, с общи настройки в Directory.Build.props (net10.0, Nullable enable, TreatWarningsAsErrors) и централно управление на версиите в Directory.Packages.props.

```
WarehouseErp/
├─ WarehouseErp.sln
├─ Directory.Build.props
├─ Directory.Packages.props
├─ global.json                      (фиксиран .NET 10 SDK)
├─ README.md
├─ docs/                            (ръководства, схема на базата, лицензи)
├─ installer/WarehouseErp.iss       (Inno Setup скрипт)
├─ src/
│  ├─ Warehouse.Domain/
│  │  ├─ Common/          Entity, AuditableEntity, IAggregateRoot, DomainException
│  │  ├─ ValueObjects/    Quantity, Money, UnitPrice, ProductCode, Barcode, LocationCode
│  │  ├─ Enums/           DocumentType, DocumentStatus, StockStatus, ValuationMethod, PartnerType, PartnerRole, Operation
│  │  ├─ Catalog/         Product, ProductCategory, UnitOfMeasure, ProductUnit, ProductBarcode, PriceHistory
│  │  ├─ Partners/        BusinessPartner
│  │  ├─ Warehousing/     Warehouse, StorageLocation
│  │  ├─ Stock/           Batch, SerialNumber, StockBalance, StockMovement, Reservation, CostLayer
│  │  ├─ Documents/       StockDocument, StockDocumentLine, DocumentTypeRules
│  │  ├─ Inventory/       InventoryDocument, InventoryLine, InventoryCount
│  │  ├─ Security/        User, Role, Permission, UserRole, RolePermission, UserWarehouse
│  │  └─ Services/        StockAllocator (FEFO/FIFO), CostCalculator, CategoryHierarchyValidator
│  ├─ Warehouse.Application/
│  │  ├─ Abstractions/    IWarehouseDbContext, ICurrentUserContext, IPermissionService, IPasswordHasher,
│  │  │                   IAuditWriter, IBackupService, IFileExporter, ISecretProtector, IDocumentNumberGenerator
│  │  ├─ Common/          Result, Error, PagedResult, ICommandHandler, IQueryHandler, ValidationBehavior
│  │  ├─ Products/        Commands/, Queries/, Dtos/, Validators/
│  │  ├─ Partners/  Warehouses/  Documents/  Stock/  Inventory/  Reservations/
│  │  ├─ Reports/         по една заявка и DTO на справка
│  │  ├─ Import/          ImportPipeline, ColumnMapping, ImportReport
│  │  ├─ Security/        LoginHandler, ChangePasswordHandler, UserAdmin
│  │  ├─ Posting/         StockPostingService (приключване, сторниране)
│  │  └─ DependencyInjection.cs
│  ├─ Warehouse.Infrastructure/
│  │  ├─ Persistence/     WarehouseDbContext, Configurations/, Interceptors/ (одит, време), Seed/
│  │  ├─ Persistence/Migrations/
│  │  ├─ Repositories/    StockBalanceStore, DocumentNumberGenerator
│  │  ├─ Security/        Pbkdf2PasswordHasher, DpapiSecretProtector
│  │  ├─ Backup/          SqliteBackupService (Online Backup API), BackupScheduler
│  │  ├─ Export/          CsvExporter, ExcelExporter, PdfExporter
│  │  ├─ Import/          CsvReader, ExcelReader
│  │  ├─ Barcodes/        BarcodeImageGenerator
│  │  └─ DependencyInjection.cs
│  └─ Warehouse.Desktop/
│     ├─ App.xaml(.cs)     Generic Host, DI, глобални обработчици на грешки
│     ├─ appsettings.json
│     ├─ Themes/           Light.xaml, Dark.xaml, общи стилове
│     ├─ Navigation/       INavigationService, DialogService, NotificationService
│     ├─ Controls/         SearchBox, BarcodeInputBehavior, ColumnChooser, BusyOverlay
│     ├─ Views/            по папка за всеки модул от менюто
│     ├─ ViewModels/       огледално на Views/
│     ├─ Printing/         ReportPrinter, LabelPrinter (FlowDocument / FixedDocument)
│     └─ Resources/        Strings.bg.resx
└─ tests/
   └─ Warehouse.Tests/
      ├─ Domain/           правила за количества, партиди, серийни номера, FIFO/FEFO, средна цена
      ├─ Application/      handler-и с SQLite в паметта
      ├─ Integration/      пълни сценарии върху файлова SQLite база
      └─ TestSupport/      TestDbFactory, Builders, FakeTimeProvider
```

### Зависимости между проектите

| Проект | Тип | Препраща към |
| --- | --- | --- |
| Warehouse.Domain | Class library | — |
| Warehouse.Application | Class library | Domain |
| Warehouse.Infrastructure | Class library | Application, Domain |
| Warehouse.Desktop | WPF приложение (net10.0-windows) | Application, Infrastructure |
| Warehouse.Tests | xUnit (net10.0-windows) | всички четири |

Правилото за зависимостите се проверява с архитектурен тест (NetArchTest.eNhancedEdition), така че нарушение счупва build-а.

### Папки по време на работа

| Съдържание | Път по подразбиране | Настройка |
| --- | --- | --- |
| База данни | %ProgramData%\\WarehouseErp\\Data\\warehouse.db | Database:Path |
| Архиви | %ProgramData%\\WarehouseErp\\Backups | Backup:Folder |
| Снимки на артикули | %ProgramData%\\WarehouseErp\\Images | Storage:ImagesFolder |
| Логове | %LocalAppData%\\WarehouseErp\\Logs | Logging:Folder |
| Потребителски филтри и колони | в базата, таблица UserPreferences | — |

Инсталаторът създава папките в %ProgramData% и дава права за промяна на групата Users. Приложението ги създава отново при стартиране, ако липсват.

## Модел на базата

Моделът е в трета нормална форма с 33 таблици: 26-те задължителни от заданието и 7 спомагателни. StockMovements е единственият източник на истина за наличностите; StockBalances е материализиран текущ остатък, който може да се преизчисли от движенията по всяко време.

Общи конвенции:

- Първичен ключ Id от тип INTEGER (long), автоматично нарастващ. Лесно се пренася към SQL Server и PostgreSQL.
- Одитни колони на номенклатурите и документите: CreatedAtUtc, CreatedByUserId, ModifiedAtUtc, ModifiedByUserId (попълват се от SaveChanges interceptor).
- Optimistic concurrency: колона Version (INTEGER), увеличавана при всяка промяна и маркирана като IsConcurrencyToken. SQLite няма rowversion, затова стойността се управлява от interceptor.
- decimal се съхранява в SQLite като TEXT (поведението на EF Core по подразбиране), за да не се губи точност. Сумирането за справки се извършва в паметта или чрез предварително изчислени остатъци (виж Рискове).
- Изтриване: по подразбиране Restrict. Cascade само за чисто принадлежащи редове на чернова (редове на документ в статус Чернова, баркодове и мерни единици на артикул без движения). StockMovements, AuditLogs и PriceHistory никога не се изтриват каскадно.
- Номенклатурите се деактивират (IsActive = 0), не се изтриват, ако имат история.
- Уникалните текстови кодове се сравняват без значение на регистъра: допълнителна колона Normalized\* (големи букви, без интервали) с уникален индекс. NOCASE в SQLite работи само за ASCII и не покрива кирилица.

### Сигурност

| Таблица | Основни колони | Ключове, индекси, ограничения |
| --- | --- | --- |
| Users | UserName, NormalizedUserName, FullName, PasswordHash, PasswordSalt, PasswordIterations, MustChangePassword, FailedLoginCount, LockoutEndUtc, LastLoginUtc, AllowNegativeStock, IsActive, Version | UQ NormalizedUserName |
| Roles | Name, Description, IsSystem | UQ Name; системните роли не се изтриват |
| Permissions | Code (напр. Documents.Post), Resource, Operation, Description | UQ Code; UQ (Resource, Operation) |
| UserRoles | UserId, RoleId | PK (UserId, RoleId); FK Restrict |
| RolePermissions | RoleId, PermissionId | PK (RoleId, PermissionId); FK Cascade от Roles |
| UserWarehouses | UserId, WarehouseId | PK (UserId, WarehouseId); разрешени складове |

### Номенклатури

| Таблица | Основни колони | Ключове, индекси, ограничения |
| --- | --- | --- |
| ProductCategories | ParentId, Name, Description, IsActive, Version | FK ParentId → ProductCategories (Restrict); UQ (ParentId, Name); циклите се забраняват в Domain |
| UnitsOfMeasure | Code, Name, DecimalPlaces, IsSystem, IsActive | UQ Code; CHECK DecimalPlaces BETWEEN 0 AND 4 |
| TaxGroups | Code, Name, RatePercent, IsActive | UQ Code; CHECK RatePercent BETWEEN 0 AND 100 |
| Products | Code, NormalizedCode, Name, ShortName, Description, CategoryId, BaseUnitId, CatalogNumber, Manufacturer, DefaultSupplierId, PurchasePrice, SalePrice, TaxGroupId, MinQuantity, MaxQuantity, ReorderPoint, ImagePath, TracksBatches, TracksSerials, TracksExpiry, IsActive, одит, Version | UQ NormalizedCode; IX Name, CategoryId, Manufacturer, DefaultSupplierId; CHECK цени ≥ 0; CHECK MinQuantity ≤ MaxQuantity; CHECK TracksSerials → BaseUnit е целобройна |
| ProductUnits | ProductId, UnitId, Factor (колко основни единици), IsDefaultForPurchase, IsDefaultForSale | UQ (ProductId, UnitId); CHECK Factor > 0 |
| ProductBarcodes | ProductId, ProductUnitId (незадължително), Code, IsPrimary | UQ Code (глобално); UQ филтриран (ProductId) WHERE IsPrimary = 1 |
| PriceHistory | ProductId, PriceKind (Покупна/Продажна), OldPrice, NewPrice, ChangedAtUtc, ChangedByUserId, Reason | IX (ProductId, ChangedAtUtc); само добавяне |
| BusinessPartners | Code, PartnerType, Name, Eik, VatNumber, Address, City, ContactPerson, Phone, Email, BankName, Iban, Bic, Notes, IsSupplier, IsCustomer, IsActive, одит, Version | UQ Code; UQ филтриран Eik WHERE Eik IS NOT NULL; IX Name; CHECK IsSupplier = 1 OR IsCustomer = 1 |

### Складове и наличности

| Таблица | Основни колони | Ключове, индекси, ограничения |
| --- | --- | --- |
| Warehouses | Code, Name, Address, ResponsiblePerson, IsActive, Version | UQ Code |
| StorageLocations | WarehouseId, ParentId, Level (Зона/Ред/Стелаж/Ниво/Клетка), Code, FullCode (напр. A-01-03-2-05), Name, IsActive | UQ (WarehouseId, FullCode); FK ParentId Restrict; CHECK нивото на детето = нивото на родителя + 1 (в Domain) |
| Batches | ProductId, BatchNumber, ExpiryDate, ProductionDate, SupplierId, ReceivedAtUtc | UQ (ProductId, BatchNumber); IX ExpiryDate |
| SerialNumbers | ProductId, Serial, BatchId, Status (В наличност/Изписан/Бракуван), CurrentWarehouseId, CurrentLocationId, Version | UQ (ProductId, Serial); IX Serial |
| StockBalances | WarehouseId, LocationId, ProductId, BatchId, SerialNumberId, StockStatus, Quantity, ReservedQuantity, TotalCost, Version | UQ (WarehouseId, LocationId, ProductId, BatchId, SerialNumberId, StockStatus) с COALESCE за NULL; CHECK Quantity ≥ 0 или разрешена отрицателна наличност; CHECK 0 ≤ ReservedQuantity ≤ Quantity; CHECK SerialNumberId → Quantity ∈ {0, 1} |
| StockMovements | DocumentId, DocumentLineId, MovementDateUtc, DocumentDate, WarehouseId, LocationId, ProductId, BatchId, SerialNumberId, StockStatus, Direction (+1/−1), Quantity, UnitCost, InValue, OutValue, BalanceQuantityAfter, BalanceValueAfter, ValuationMethod, ReversalOfMovementId | IX (ProductId, WarehouseId, DocumentDate); IX DocumentId; IX BatchId; CHECK Quantity > 0; FK Restrict навсякъде; само добавяне |
| CostLayers | ProductId, WarehouseId, MovementId (вход), ReceivedDate, OriginalQuantity, RemainingQuantity, UnitCost | IX (ProductId, WarehouseId, ReceivedDate); CHECK 0 ≤ RemainingQuantity ≤ OriginalQuantity; използва се за FIFO остойностяване |
| Reservations | WarehouseId, ProductId, BatchId, LocationId, CustomerId, SourceDocumentId, Quantity, FulfilledQuantity, Status (Активна/Изпълнена/Освободена/Изтекла), ExpiresAtUtc, Version | IX (ProductId, WarehouseId, Status); CHECK 0 ≤ FulfilledQuantity ≤ Quantity |

### Документи и инвентаризация

| Таблица | Основни колони | Ключове, индекси, ограничения |
| --- | --- | --- |
| StockDocuments | Number, DocumentType, DocumentDate, Status, SourceWarehouseId, TargetWarehouseId, PartnerId, ExternalNumber, ReferenceDocumentId, ReversedByDocumentId, AuthorUserId, ResponsibleUserId, Notes, одит, ConfirmedAtUtc/ByUserId, PostedAtUtc/ByUserId, CancelledAtUtc/ByUserId, CancelReason, Version | UQ Number; IX (DocumentType, DocumentDate); IX Status; IX PartnerId; CHECK трансфер → Source ≠ Target; CHECK Status = Приключен → PostedAtUtc NOT NULL |
| StockDocumentLines | DocumentId, LineNo, ProductId, Quantity, ProductUnitId, Factor, BaseQuantity, UnitPrice, DiscountPercent, TaxRatePercent, LineNetAmount, BatchId / BatchNumber, SerialNumberId / Serial, ExpiryDate, SourceLocationId, TargetLocationId, StockStatus, TargetStockStatus, Note | UQ (DocumentId, LineNo); FK DocumentId Cascade (само чернови могат да се трият); CHECK Quantity > 0; CHECK DiscountPercent BETWEEN 0 AND 100 |
| DocumentNumberSequences | DocumentType, Year, Prefix, LastNumber, Version | PK (DocumentType, Year) |
| InventoryDocuments | StockDocumentId (връзка към общия документ), WarehouseId, ScopeType (Склад/Зона/Категория/Артикули), ScopeJson, SnapshotAtUtc, IsBlindCount, Stage (Подготовка/Броене/Преглед/Одобрена/Приключена), ApprovedByUserId, ApprovedAtUtc, Version | UQ StockDocumentId |
| InventoryLines | InventoryDocumentId, ProductId, LocationId, BatchId, SerialNumberId, BookQuantity, BookUnitCost, CountedQuantity, RecountQuantity, FinalQuantity, Difference, DifferenceValue | UQ (InventoryDocumentId, ProductId, LocationId, BatchId, SerialNumberId) |
| InventoryCounts | InventoryLineId, CountRound (1, 2 …), Quantity, CountedByUserId, CountedAtUtc | IX InventoryLineId; пази всички преброявания |

### Системни

| Таблица | Основни колони | Ключове, индекси, ограничения |
| --- | --- | --- |
| AuditLogs | OccurredAtUtc, UserId, UserName, MachineName, SessionId, Action, EntityType, EntityId, OldValuesJson, NewValuesJson, Reason, PreviousHash, Hash | IX OccurredAtUtc; IX (EntityType, EntityId); IX UserId; SQLite тригери, които забраняват UPDATE и DELETE; верига от хешове за откриване на подмяна |
| ApplicationSettings | Key, Value, IsProtected (стойността е DPAPI-шифрирана), Version, ModifiedAtUtc, ModifiedByUserId | PK Key |
| BackupHistory | CreatedAtUtc, FilePath, FileSizeBytes, Sha256, Kind (Ръчен/Автоматичен/Защитен/Преди миграция), IntegrityOk, UserId, RestoredAtUtc | IX CreatedAtUtc |
| UserPreferences | UserId, ViewKey, FiltersJson, ColumnsJson | UQ (UserId, ViewKey) |
| LabelTemplates | Name, WidthMm, HeightMm, LayoutJson, IsDefault | UQ Name |

Пълната ER диаграма ще се генерира в docs/database.md след Етап 3, когато схемата е фиксирана от миграциите.

### Миграции

- При първо стартиране (няма файл на базата) приложението създава базата с Database.MigrateAsync() и началните данни.
- При съществуваща база с чакащи миграции приложението не ги прилага само. Показва се диалог за администратор: задължителен архив „Преди миграция“ → прилагане в транзакция → integrity\_check → запис в журнала.
- Алтернатива за извънредни случаи: идемпотентен SQL скрипт (dotnet ef migrations script --idempotent) или migration bundle (dotnet ef migrations bundle).

## Основни бизнес правила

Всяка промяна в наличността минава през един път: приключване на документ в StockPostingService, в една транзакция. Няма екран или API, който променя StockBalances директно.

### Жизнен цикъл на документа

```mermaid
stateDiagram-v2
    [*] --> Чернова
    Чернова --> Потвърден: потвърди
    Потвърден --> Чернова: върни за корекция
    Потвърден --> Приключен: приключи
    Чернова --> Анулиран: анулирай с причина
    Потвърден --> Анулиран: анулирай с причина
    Приключен --> Сторниран: сторнирай (създава огледален документ)
    Чернова --> [*]: изтриване на чернова
```

Само приключен документ променя наличността.

Черновата може да се редактира и изтрива (право „изтриване на чернова“). Приключеният документ е замразен; поправка = сторно + нов документ.

- Приключването зарежда документа с неговата Version, проверява статус Потвърден (или Чернова с право за директно приключване), създава движенията, обновява остатъците, слоевете себестойност и журнала и записва статус Приключен. Второ приключване се проваля или на проверката за статус, или на конфликта на Version.
- Окончателният номер се дава при потвърждаване, в същата транзакция с увеличаването на DocumentNumberSequences; черновата има временен номер. Така изтрити чернови не оставят пропуски.
- Анулиране е възможно само преди приключване и изисква причина. Сторниране е възможно само след приключване, само веднъж и само от Администратор.
- Сторниращият документ носи огледалните движения с оригиналната себестойност и се проверява срещу същите правила (напр. сторно на доставка, чиято стока вече е продадена, се блокира).
- Датата на документа не може да е преди датата на заключен период (настройка Stock:LockedUntil). Документ със задна дата в открит период се остойностява към момента на приключване и се отбелязва за преизчисляване.

### Ефект на видовете документи

| Вид | Префикс | Склад | Ефект върху наличността | Себестойност |
| --- | --- | --- | --- | --- |
| Складова разписка | SR | Получател | + | Цена на реда |
| Доставка от доставчик | DOS | Получател | + | Цена на реда след отстъпка, без ДДС |
| Връщане към доставчик | VDS | Източник | − | По метода (средна или FIFO слоеве) |
| Продажба / експедиция | PRD | Източник | −, закрива свързани резервации | По метода; продажната цена е само за справки |
| Връщане от клиент | VKL | Получател | +, статус „за проверка“ по подразбиране | Себестойността от референтната продажба |
| Вътрешно изписване | VIZ | Източник | − | По метода |
| Вътрешно заприхождаване | VZP | Получател | + | Цена на реда или текуща средна |
| Трансфер между складове | TRF | Източник + получател | − в източника, + в получателя | Изходящата стойност става входяща |
| Преместване между места / смяна на статус | PRM | Един склад | − място/статус A, + място/статус B | Без промяна на стойността на склада |
| Бракуване | BRK | Източник | − (движение със статус „бракувана“) | По метода |
| Корекция на наличност | KOR | Един склад | + или − по ред, задължителна причина | Плюс: текуща средна или въведена цена; минус: по метода |
| Инвентаризация | INV | Един склад | Няма пряк ефект; при одобрение създава KOR за липси и излишъци | Като KOR |
| Резервиране | REZ | Един склад | Без движение; ReservedQuantity + | — |
| Освобождаване на резервация | ORZ | Един склад | Без движение; ReservedQuantity − | — |
| Сторниращ документ | STR | Като оригинала | Обратно на всяко движение на оригинала | Оригиналната себестойност |

### Правила за наличностите

| Код | Правило | Къде се гарантира |
| --- | --- | --- |
| П01 | Отрицателна наличност е забранена. Изключение: настройка Stock:AllowNegative = true И потребител с право Stock.AllowNegative. | Domain (StockBalance.Decrease) + CHECK в базата |
| П02 | Свободно = Quantity − ReservedQuantity, само за статус „налична“. Изписване е възможно само от свободното или от собствена резервация. | Domain |
| П03 | Блокирана, повредена и „за проверка“ стока се изписва само с BRK, VDS или PRM (смяна на статус). | DocumentTypeRules |
| П04 | Сериен номер е в най-много една активна наличност; количеството по ред с сериен номер е точно 1. Повторно заприхождаване на наличен сериен номер се отхвърля. | Domain + UQ индекс + SerialNumbers.Status |
| П05 | Партидата е задължителна при TracksBatches; срокът е задължителен при TracksExpiry (срокът се пази на партидата, затова TracksExpiry влече TracksBatches). | Валидатор + Domain |
| П06 | Изписване на стока с изтекъл срок изисква право Stock.IssueExpired; бракуването е винаги разрешено. | StockPostingService |
| П07 | Предложение при изписване: FEFO (най-ранен неизтекъл срок) за стоки със срок, FIFO (най-стара партида по ReceivedAtUtc) за останалите партидни. Потребителят може да избере друга партида. | Domain (StockAllocator) |
| П08 | Всички количества се осчетоводяват в основна мерна единица: BaseQuantity = Quantity × Factor, закръглено до DecimalPlaces на основната единица. | Domain (Quantity) |
| П09 | Всички промени са в една транзакция (BEGIN IMMEDIATE). При изключение — пълен Rollback. | StockPostingService |
| П10 | Артикул не се деактивира при неприключени документи, активни резервации или ненулева наличност; не се трие физически, ако има ред в документ. | Application + FK Restrict |
| П11 | Флаговете за партида, сериен номер и срок и основната мерна единица не се променят след първото движение на артикула. | Application |

### Остойностяване

Методът е един за цялата база (настройка Valuation:Method) и себестойността се води по артикул и склад. След първото приключено движение методът се сменя само чрез процедура за преизчисляване (архив → преизчисляване на всички движения хронологично → отчет за разликите → журнал).

Среднопретеглена цена, преизчислявана при всеки вход:

```latex
\bar{c}_{\text{нова}} = \frac{V_{\text{остатък}} + Q_{\text{вход}} \cdot c_{\text{вход}}}{Q_{\text{остатък}} + Q_{\text{вход}}}
```

- Изходяща стойност = round(Q × средна цена, 2). Ако изходът нулира количеството, изходящата стойност = цялата остатъчна стойност. Така никога не остава стойност без количество.
- FIFO: всеки вход създава слой в CostLayers; изходът изчерпва най-старите слоеве. Стойността се закръгля по слой, а последната единица от слоя взима цялата му остатъчна стойност.
- Всяко движение пази InValue, OutValue, UnitCost, BalanceQuantityAfter, BalanceValueAfter и ValuationMethod. Инвариант с тест: сумата на InValue − OutValue = BalanceValueAfter на последното движение = сума на TotalCost в StockBalances.

### Инвентаризация

1. Създаване на документ INV и избор на обхват: склад, зона, категория или списък артикули; избор на скрито преброяване.
2. Замразяване: отчетните количества и себестойности се копират в InventoryLines към SnapshotAtUtc.
3. Движения след замразяването по артикулите в обхвата се блокират по подразбиране; при разрешени движения разликата се изчислява спрямо наличността към момента на замразяване + движенията след него.
4. Въвеждане на преброени количества (скенер или ръчно); при скрито броене BookQuantity не се показва и не се връща в DTO за служителя.
5. Повторно преброяване на редове с разлика над праг (настройка); всички преброявания се пазят в InventoryCounts.
6. Преглед: отчетно срещу фактическо, липси и излишъци в количество и стойност.
7. Одобрение от потребител с право Inventory.Approve (Управител или Администратор).
8. Автоматично създаване и приключване на KOR документи в една транзакция с одобрението; всяка стъпка се записва в журнала.

### Права на системните роли

Правата са формат Ресурс.Операция (напр. Deliveries.Post, Reports.ViewCost). Таблицата показва началните стойности; Администраторът може да създава нови роли.

| Операция | Администратор | Управител | Складов служител | Наблюдател |
| --- | --- | --- | --- | --- |
| Преглед | Всички складове | Всички складове | Разрешените складове | Разрешените складове |
| Създаване / редактиране на документи | Да | Да | Доставки, изписвания, трансфери, премествания, резервации, преброяване | Не |
| Приключване | Да | Да | Не (настройваемо) | Не |
| Корекции и бракуване | Да | Да | Не | Не |
| Одобряване на инвентаризация | Да | Да | Не | Не |
| Анулиране и сторниране | Да | Анулиране на неприключени | Не | Не |
| Изтриване на чернова | Да | Да | Само собствени | Не |
| Експорт | Да | Да | Да | Да |
| Преглед на доставни цени и себестойност | Да | Да | Не | Не |
| Преглед на продажни цени | Да | Да | Да | Да |
| Номенклатури (артикули, контрагенти, складове) | Да | Да | Само преглед и баркодове | Само преглед |
| Потребители, роли, настройки, архиви, журнал | Да | Не | Не | Не |
| Отрицателна наличност, изписване на изтекла стока | Да | По избор | Не | Не |

### Сигурност на входа

- PBKDF2-HMAC-SHA256 (Rfc2898DeriveBytes.Pbkdf2), 600 000 итерации, 16 байта сол, 32 байта хеш; сравнение с CryptographicOperations.FixedTimeEquals; броят итерации се пази, за да може да се увеличи при следващ вход.
- Политика за парола: минимум 10 знака, не съвпада с потребителското име, не съвпада с предишната.
- 5 поредни неуспешни опита → заключване за 15 минути (настройваемо); Администраторът може да отключи по-рано. Съобщението не разкрива дали потребителят съществува.
- Началният администратор (admin) се създава с MustChangePassword = true; интерфейсът не се отключва до смяната.

## Рискове и ограничения

Най-големият риск е едновременната работа върху SQLite през мрежа; системата е проектирана за един потребител или до около 5 в локална мрежа.

### SQLite при едновременна работа

- SQLite позволява много четящи, но само един записващ в даден момент. С WAL режим четенето не блокира записа, а записите се изпълняват последователно.
- WAL не работи надеждно върху мрежови споделени папки (SMB), защото изисква споделена памет на един компютър. При база в споделена папка се използва режим DELETE (journal\_mode=DELETE) и заключване на файла; това е по-бавно и зависи от правилното заключване на мрежовата файлова система.
- Препоръка: базата да е на локален диск на един компютър. За 2 или повече работни места в мрежа: препоръчва се преминаване към SQL Server Express или PostgreSQL (архитектурата го позволява).
- Мерки: busy\_timeout 5 s; транзакциите за приключване се отварят с BEGIN IMMEDIATE, за да не се стига до deadlock при надграждане на заключването; кратки транзакции; повторен опит при SQLITE\_BUSY до 3 пъти.

### Други рискове

| Риск | Въздействие | Мярка |
| --- | --- | --- |
| decimal в SQLite се пази като TEXT; SUM и ORDER BY в базата не работят коректно | Грешни суми или сортиране в справки | Агрегиране в паметта за малки набори; за големи справки се използват предварително изчислени BalanceValueAfter и StockBalances; тестове за сумите |
| Документи със задна дата при средна цена | Себестойността на по-късни изходи става неточна | Заключен период; предупреждение; процедура за преизчисляване |
| Голям обем на StockMovements за години | Бавни справки „наличност към дата“ | Индекси (ProductId, WarehouseId, DocumentDate); месечни снимки на остатъците като бъдещо подобрение |
| Възстановяване на архив при отворени други клиенти | Повредена база | Възстановяването изисква всички други сесии да са затворени (файл за заключване + проверка); рестарт |
| Обхват: 15 вида документи, 23 справки, 14 менюта | Голям обем код и тестове | Изпълнение на етапи с build и тестове след всеки; общ модел за документи и общ генератор за справки |
| Генериране на PDF без платени библиотеки | Ограничено оформление | PDFsharp/MigraDoc (MIT); QuestPDF е изключен заради лиценз с праг на оборота |
| WPF работи само под Windows | Desktop проектът не се стартира в CI под Linux | Domain, Application и Infrastructure се тестват на всяка платформа; WPF се компилира с EnableWindowsTargeting |
| Сменени настройки на шрифта и DPI | Разместен интерфейс при 1366×768 | Проверка при 100% и 125% мащаб |

### Извън обхвата

Фактуриране, счетоводство, фискални устройства, многовалутност, уеб и мобилен достъп, синхронизация между отделни бази, интеграция с куриери.

## Библиотеки и лицензи

Всички избрани библиотеки са безплатни и позволяват търговска употреба. Точните версии се фиксират в Directory.Packages.props в Етап 2.

| Библиотека | Предназначение | Лиценз |
| --- | --- | --- |
| Microsoft.EntityFrameworkCore.Sqlite 10, .Design, .Tools | ORM, SQLite, миграции | MIT |
| Microsoft.Extensions.Hosting / DependencyInjection / Logging / Configuration | Хост, DI, логване, конфигурация | MIT |
| CommunityToolkit.Mvvm | MVVM (ObservableObject, RelayCommand, съобщения) | MIT |
| FluentValidation | Валидиране на команди | Apache 2.0 |
| Serilog.Extensions.Hosting + Serilog.Sinks.File | Структурирано логване във файл | Apache 2.0 |
| CsvHelper | Импорт и експорт на CSV | MS-PL / Apache 2.0 |
| ClosedXML | Импорт и експорт на Excel (.xlsx) | MIT |
| PDFsharp + MigraDoc | Експорт на справки в PDF ([лиценз](https://pdfsharp.net/Licensing.ashx)) | MIT |
| ZXing.Net | Генериране на изображения на баркодове (EAN-13, Code128) | Apache 2.0 |
| LiveChartsCore.SkiaSharpView.WPF | Прости графики на таблото | MIT |
| xUnit, Microsoft.NET.Test.Sdk, coverlet.collector | Тестове и покритие | Apache 2.0 / MIT |
| NetArchTest.eNhancedEdition | Архитектурни тестове | MIT |
| Inno Setup (инструмент, не NuGet) | Инсталационен пакет | Безплатен, собствен лиценз, позволява търговска употреба |

Изключени съзнателно: MediatR (търговски лиценз от версия 13, [обявление](https://github.com/LuckyPennySoftware/MediatR/discussions/1123)), QuestPDF ([Community лиценз с праг на оборота](https://www.questpdf.com/license/community.html)), WiX v6+ ([Open Source Maintenance Fee](https://docs.firegiant.com/wix/osmf/) за търговска употреба), платени UI пакети (DevExpress, Telerik, Syncfusion).

Светлата и тъмната тема са собствени ResourceDictionary файлове за стандартните WPF контроли, без външна библиотека.

Източници, проверени на 7.12.2026: [MediatR – търговска версия](https://github.com/LuckyPennySoftware/MediatR/discussions/1123), [QuestPDF Community License](https://www.questpdf.com/license/community.html), [PDFsharp лиценз](https://pdfsharp.net/Licensing.ashx), [WiX OSMF](https://docs.firegiant.com/wix/osmf/).
