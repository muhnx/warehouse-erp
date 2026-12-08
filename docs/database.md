# Схема на базата данни

Документът е генериран от миграциите след Етап 4 (`InitialCreate`, `DomainSchema` и `WarehouseOperations`). Базата е SQLite, 33 таблици. Десетичните стойности се пазят като текст с точност, зададена в EF Core: количество 4 знака, цена 4, сума 2, себестойност 6.

Изтриването е `Restrict` навсякъде, освен за редове, които изцяло принадлежат на родителя си: мерни единици и баркодове на артикул, редове на документ, роли и складове на потребител, права на роля. Движенията пазят документите и редовете си с `Restrict`, така че каскадата не може да стигне до складовата история.

## Сигурност

```mermaid
erDiagram
    Users {
        INTEGER Id PK
        TEXT UserName
        TEXT NormalizedUserName
        TEXT FullName
        TEXT Email
        TEXT PasswordHash
        TEXT PasswordSalt
        INTEGER PasswordIterations
        TEXT PasswordChangedAtUtc
        INTEGER MustChangePassword
        INTEGER FailedLoginCount
        TEXT LockoutEndUtc
        TEXT LastLoginUtc
        INTEGER AllowNegativeStock
        INTEGER IsActive
        TEXT CreatedAtUtc
        INTEGER CreatedByUserId
        TEXT ModifiedAtUtc
        INTEGER ModifiedByUserId
        INTEGER Version
    }
    Roles {
        INTEGER Id PK
        TEXT Name
        TEXT Description
        INTEGER IsSystem
        INTEGER GrantsAllWarehouses
        TEXT CreatedAtUtc
        INTEGER CreatedByUserId
        TEXT ModifiedAtUtc
        INTEGER ModifiedByUserId
        INTEGER Version
    }
    Permissions {
        INTEGER Id PK
        TEXT Code
        TEXT Resource
        TEXT Operation
        TEXT Description
    }
    UserRoles {
        INTEGER UserId PK
        INTEGER RoleId PK
    }
    RolePermissions {
        INTEGER RoleId PK
        INTEGER PermissionId PK
    }
    UserWarehouses {
        INTEGER UserId PK
        INTEGER WarehouseId PK
    }
    Permissions ||--o{ RolePermissions : "PermissionId"
    Roles ||--o{ RolePermissions : "RoleId"
    Roles ||--o{ UserRoles : "RoleId"
    Users ||--o{ UserRoles : "UserId"
    Users ||--o{ UserWarehouses : "UserId"
```

Връзки към таблици от други групи: `UserWarehouses.WarehouseId → Warehouses`.

## Номенклатури

```mermaid
erDiagram
    UnitsOfMeasure {
        INTEGER Id PK
        TEXT Code
        TEXT Name
        INTEGER DecimalPlaces
        INTEGER IsSystem
        INTEGER IsActive
    }
    TaxGroups {
        INTEGER Id PK
        TEXT Code
        TEXT Name
        TEXT RatePercent
        INTEGER IsActive
    }
    ProductCategories {
        INTEGER Id PK
        INTEGER ParentId FK
        TEXT Name
        TEXT Description
        INTEGER IsActive
        TEXT CreatedAtUtc
        INTEGER CreatedByUserId
        TEXT ModifiedAtUtc
        INTEGER ModifiedByUserId
        INTEGER Version
    }
    Products {
        INTEGER Id PK
        TEXT Code
        TEXT NormalizedCode
        TEXT Name
        TEXT ShortName
        TEXT Description
        INTEGER CategoryId FK
        INTEGER BaseUnitId FK
        TEXT CatalogNumber
        TEXT Manufacturer
        INTEGER DefaultSupplierId FK
        TEXT PurchasePrice
        TEXT SalePrice
        INTEGER TaxGroupId FK
        TEXT MinQuantity
        TEXT MaxQuantity
        TEXT ReorderPoint
        TEXT ImagePath
        INTEGER TracksBatches
        INTEGER TracksSerialNumbers
        INTEGER TracksExpiry
        INTEGER IsActive
        TEXT CreatedAtUtc
        INTEGER CreatedByUserId
        TEXT ModifiedAtUtc
        INTEGER ModifiedByUserId
        INTEGER Version
    }
    ProductUnits {
        INTEGER Id PK
        INTEGER ProductId FK
        INTEGER UnitId FK
        TEXT Factor
        INTEGER IsDefaultForPurchase
        INTEGER IsDefaultForSale
    }
    ProductBarcodes {
        INTEGER Id PK
        INTEGER ProductId FK
        INTEGER ProductUnitId FK
        TEXT Code
        INTEGER IsPrimary
    }
    PriceHistory {
        INTEGER Id PK
        INTEGER ProductId FK
        INTEGER Kind
        TEXT OldPrice
        TEXT NewPrice
        TEXT ChangedAtUtc
        INTEGER ChangedByUserId
        TEXT Reason
    }
    BusinessPartners {
        INTEGER Id PK
        TEXT Code
        TEXT NormalizedCode
        INTEGER Type
        TEXT Name
        TEXT Eik
        TEXT VatNumber
        TEXT Address
        TEXT City
        TEXT ContactPerson
        TEXT Phone
        TEXT Email
        TEXT BankName
        TEXT Iban
        TEXT Bic
        TEXT Notes
        INTEGER IsSupplier
        INTEGER IsCustomer
        INTEGER IsActive
        TEXT CreatedAtUtc
        INTEGER CreatedByUserId
        TEXT ModifiedAtUtc
        INTEGER ModifiedByUserId
        INTEGER Version
    }
    BusinessPartners ||--o{ Products : "DefaultSupplierId"
    ProductCategories ||--o{ ProductCategories : "ParentId"
    ProductCategories ||--o{ Products : "CategoryId"
    ProductUnits ||--o{ ProductBarcodes : "ProductUnitId"
    Products ||--o{ PriceHistory : "ProductId"
    Products ||--o{ ProductBarcodes : "ProductId"
    Products ||--o{ ProductUnits : "ProductId"
    TaxGroups ||--o{ Products : "TaxGroupId"
    UnitsOfMeasure ||--o{ ProductUnits : "UnitId"
    UnitsOfMeasure ||--o{ Products : "BaseUnitId"
```

## Складове и наличности

```mermaid
erDiagram
    Warehouses {
        INTEGER Id PK
        TEXT Code
        TEXT NormalizedCode
        TEXT Name
        TEXT Address
        TEXT ResponsiblePerson
        INTEGER IsActive
        TEXT CreatedAtUtc
        INTEGER CreatedByUserId
        TEXT ModifiedAtUtc
        INTEGER ModifiedByUserId
        INTEGER Version
    }
    StorageLocations {
        INTEGER Id PK
        INTEGER WarehouseId FK
        INTEGER ParentId FK
        INTEGER Level
        TEXT Code
        TEXT FullCode
        TEXT Name
        INTEGER IsActive
        TEXT CreatedAtUtc
        INTEGER CreatedByUserId
        TEXT ModifiedAtUtc
        INTEGER ModifiedByUserId
        INTEGER Version
    }
    Batches {
        INTEGER Id PK
        INTEGER ProductId FK
        TEXT BatchNumber
        TEXT ExpiryDate
        TEXT ProductionDate
        INTEGER SupplierId FK
        TEXT ReceivedAtUtc
    }
    SerialNumbers {
        INTEGER Id PK
        INTEGER ProductId FK
        TEXT Serial
        INTEGER BatchId FK
        INTEGER Status
        INTEGER CurrentWarehouseId FK
        INTEGER CurrentLocationId FK
        INTEGER Version
    }
    StockBalances {
        INTEGER Id PK
        INTEGER WarehouseId FK
        INTEGER LocationId FK
        INTEGER ProductId FK
        INTEGER BatchId FK
        INTEGER SerialNumberId FK
        INTEGER Status
        TEXT Quantity
        TEXT ReservedQuantity
        TEXT TotalCost
        INTEGER Version
    }
    StockMovements {
        INTEGER Id PK
        INTEGER DocumentId FK
        INTEGER DocumentLineId FK
        TEXT MovementDateUtc
        TEXT DocumentDate
        INTEGER WarehouseId FK
        INTEGER LocationId FK
        INTEGER ProductId FK
        INTEGER BatchId FK
        INTEGER SerialNumberId FK
        INTEGER StockStatus
        INTEGER Direction
        TEXT Quantity
        TEXT UnitCost
        TEXT InValue
        TEXT OutValue
        TEXT BalanceQuantityAfter
        TEXT BalanceValueAfter
        INTEGER ValuationMethod
        INTEGER ReversalOfMovementId FK
    }
    CostLayers {
        INTEGER Id PK
        INTEGER ProductId FK
        INTEGER WarehouseId FK
        INTEGER MovementId FK
        TEXT ReceivedAtUtc
        TEXT OriginalQuantity
        TEXT RemainingQuantity
        TEXT OriginalValue
        TEXT RemainingValue
        TEXT UnitCost
        INTEGER Version
    }
    Reservations {
        INTEGER Id PK
        INTEGER WarehouseId FK
        INTEGER ProductId FK
        INTEGER BatchId FK
        INTEGER LocationId FK
        INTEGER SerialNumberId FK
        INTEGER CustomerId FK
        INTEGER SourceDocumentId FK
        TEXT Quantity
        TEXT FulfilledQuantity
        INTEGER Status
        TEXT ExpiresAtUtc
        TEXT CreatedAtUtc
        INTEGER CreatedByUserId
        TEXT ModifiedAtUtc
        INTEGER ModifiedByUserId
        INTEGER Version
    }
    Batches ||--o{ Reservations : "BatchId"
    SerialNumbers ||--o{ Reservations : "SerialNumberId"
    Batches ||--o{ SerialNumbers : "BatchId"
    Batches ||--o{ StockBalances : "BatchId"
    Batches ||--o{ StockMovements : "BatchId"
    SerialNumbers ||--o{ StockBalances : "SerialNumberId"
    SerialNumbers ||--o{ StockMovements : "SerialNumberId"
    StockMovements ||--o{ CostLayers : "MovementId"
    StockMovements ||--o{ StockMovements : "ReversalOfMovementId"
    StorageLocations ||--o{ Reservations : "LocationId"
    StorageLocations ||--o{ SerialNumbers : "CurrentLocationId"
    StorageLocations ||--o{ StockBalances : "LocationId"
    StorageLocations ||--o{ StockMovements : "LocationId"
    StorageLocations ||--o{ StorageLocations : "ParentId"
    Warehouses ||--o{ CostLayers : "WarehouseId"
    Warehouses ||--o{ Reservations : "WarehouseId"
    Warehouses ||--o{ SerialNumbers : "CurrentWarehouseId"
    Warehouses ||--o{ StockBalances : "WarehouseId"
    Warehouses ||--o{ StockMovements : "WarehouseId"
    Warehouses ||--o{ StorageLocations : "WarehouseId"
```

Връзки към таблици от други групи: `Batches.ProductId → Products`; `Batches.SupplierId → BusinessPartners`; `CostLayers.ProductId → Products`; `Reservations.CustomerId → BusinessPartners`; `Reservations.ProductId → Products`; `Reservations.SourceDocumentId → StockDocuments`; `SerialNumbers.ProductId → Products`; `StockBalances.ProductId → Products`; `StockMovements.DocumentId → StockDocuments`; `StockMovements.DocumentLineId → StockDocumentLines`; `StockMovements.ProductId → Products`.

## Документи и инвентаризация

```mermaid
erDiagram
    StockDocuments {
        INTEGER Id PK
        TEXT Number
        INTEGER Type
        TEXT DocumentDate
        INTEGER Status
        INTEGER SourceWarehouseId FK
        INTEGER TargetWarehouseId FK
        INTEGER PartnerId FK
        TEXT ExternalNumber
        INTEGER ReferenceDocumentId FK
        INTEGER ReversedByDocumentId FK
        INTEGER AuthorUserId FK
        INTEGER ResponsibleUserId FK
        TEXT Notes
        TEXT ConfirmedAtUtc
        INTEGER ConfirmedByUserId FK
        TEXT PostedAtUtc
        INTEGER PostedByUserId FK
        TEXT CancelledAtUtc
        INTEGER CancelledByUserId FK
        TEXT CancelReason
        TEXT CreatedAtUtc
        INTEGER CreatedByUserId
        TEXT ModifiedAtUtc
        INTEGER ModifiedByUserId
        INTEGER Version
    }
    StockDocumentLines {
        INTEGER Id PK
        INTEGER DocumentId FK
        INTEGER LineNo
        INTEGER ProductId FK
        TEXT Quantity
        INTEGER UnitId FK
        INTEGER ProductUnitId FK
        TEXT Factor
        TEXT BaseQuantity
        TEXT UnitPrice
        TEXT DiscountPercent
        TEXT TaxRatePercent
        TEXT LineNetAmount
        INTEGER BatchId FK
        TEXT BatchNumber
        INTEGER SerialNumberId FK
        TEXT Serial
        TEXT ExpiryDate
        INTEGER SourceLocationId FK
        INTEGER TargetLocationId FK
        INTEGER StockStatus
        INTEGER TargetStockStatus
        TEXT Note
        INTEGER Direction
    }
    DocumentNumberSequences {
        INTEGER DocumentType PK
        INTEGER Year PK
        TEXT Prefix
        INTEGER LastNumber
        INTEGER Version
    }
    InventoryDocuments {
        INTEGER Id PK
        INTEGER StockDocumentId FK
        INTEGER WarehouseId FK
        INTEGER ScopeType
        TEXT ScopeJson
        INTEGER IsBlindCount
        INTEGER Stage
        TEXT SnapshotAtUtc
        INTEGER ApprovedByUserId FK
        TEXT ApprovedAtUtc
        TEXT CreatedAtUtc
        INTEGER CreatedByUserId
        TEXT ModifiedAtUtc
        INTEGER ModifiedByUserId
        INTEGER Version
    }
    InventoryLines {
        INTEGER Id PK
        INTEGER InventoryDocumentId FK
        INTEGER ProductId FK
        INTEGER LocationId FK
        INTEGER BatchId FK
        INTEGER SerialNumberId FK
        TEXT BookQuantity
        TEXT BookUnitCost
        TEXT CountedQuantity
        TEXT RecountQuantity
        TEXT FinalQuantity
        TEXT Difference
        TEXT DifferenceValue
    }
    InventoryCounts {
        INTEGER Id PK
        INTEGER InventoryLineId FK
        INTEGER CountRound
        TEXT Quantity
        INTEGER CountedByUserId FK
        TEXT CountedAtUtc
    }
    InventoryDocuments ||--o{ InventoryLines : "InventoryDocumentId"
    InventoryLines ||--o{ InventoryCounts : "InventoryLineId"
    StockDocuments ||--o{ InventoryDocuments : "StockDocumentId"
    StockDocuments ||--o{ StockDocumentLines : "DocumentId"
    StockDocuments ||--o{ StockDocuments : "ReferenceDocumentId"
    StockDocuments ||--o{ StockDocuments : "ReversedByDocumentId"
```

Връзки към таблици от други групи: `InventoryCounts.CountedByUserId → Users`; `InventoryDocuments.ApprovedByUserId → Users`; `InventoryDocuments.WarehouseId → Warehouses`; `InventoryLines.BatchId → Batches`; `InventoryLines.LocationId → StorageLocations`; `InventoryLines.ProductId → Products`; `InventoryLines.SerialNumberId → SerialNumbers`; `StockDocumentLines.BatchId → Batches`; `StockDocumentLines.ProductId → Products`; `StockDocumentLines.ProductUnitId → ProductUnits`; `StockDocumentLines.SerialNumberId → SerialNumbers`; `StockDocumentLines.SourceLocationId → StorageLocations`; `StockDocumentLines.TargetLocationId → StorageLocations`; `StockDocumentLines.UnitId → UnitsOfMeasure`; `StockDocuments.AuthorUserId → Users`; `StockDocuments.CancelledByUserId → Users`; `StockDocuments.ConfirmedByUserId → Users`; `StockDocuments.PartnerId → BusinessPartners`; `StockDocuments.PostedByUserId → Users`; `StockDocuments.ResponsibleUserId → Users`; `StockDocuments.SourceWarehouseId → Warehouses`; `StockDocuments.TargetWarehouseId → Warehouses`.

## Системни

```mermaid
erDiagram
    AuditLogs {
        INTEGER Id PK
        TEXT OccurredAtUtc
        INTEGER UserId
        TEXT UserName
        TEXT MachineName
        TEXT SessionId
        TEXT Action
        TEXT EntityType
        TEXT EntityId
        TEXT OldValuesJson
        TEXT NewValuesJson
        TEXT Reason
        TEXT PreviousHash
        TEXT Hash
    }
    ApplicationSettings {
        TEXT Key PK
        TEXT Value
        TEXT ModifiedAtUtc
        INTEGER ModifiedByUserId
        INTEGER Version
    }
    BackupHistory {
        INTEGER Id PK
        TEXT CreatedAtUtc
        TEXT FilePath
        INTEGER FileSizeBytes
        TEXT Sha256
        INTEGER Kind
        INTEGER IntegrityOk
        INTEGER UserId FK
        TEXT RestoredAtUtc
    }
    UserPreferences {
        INTEGER Id PK
        INTEGER UserId FK
        TEXT ViewKey
        TEXT FiltersJson
        TEXT ColumnsJson
    }
    LabelTemplates {
        INTEGER Id PK
        TEXT Name
        TEXT WidthMm
        TEXT HeightMm
        TEXT LayoutJson
        INTEGER IsDefault
        TEXT CreatedAtUtc
        INTEGER CreatedByUserId
        TEXT ModifiedAtUtc
        INTEGER ModifiedByUserId
        INTEGER Version
    }
```

Връзки към таблици от други групи: `BackupHistory.UserId → Users`; `UserPreferences.UserId → Users`.

## Ограничения извън EF модела

Тези обекти са създадени с SQL в миграцията `DomainSchema`, защото EF Core не може да ги опише:

| Обект | Предназначение |
| --- | --- |
| `UX_StockBalances_Key` | Уникален ключ на наличността (склад, място, артикул, партида, сериен номер, статус). `IFNULL(..., 0)` прави празните място, партида и сериен номер сравними, защото в SQLite две NULL стойности не се смятат за равни. |
| `UX_InventoryLines_Key` | Един ред на инвентаризация за артикул, място, партида и сериен номер. |
| `UX_ProductCategories_ParentName` | Уникално име на категория в рамките на родителя, включително за коренните категории. |
| `TR_AuditLogs_NoUpdate`, `TR_AuditLogs_NoDelete` | Журналът само се допълва. |
| `TR_StockMovements_NoUpdate`, `TR_StockMovements_NoDelete` | Складовите движения не се променят и не се трият; грешка се поправя със сторно. |
| `TR_PriceHistory_NoUpdate`, `TR_PriceHistory_NoDelete` | Ценовата история само се допълва. |
| `TR_InventoryCounts_NoUpdate`, `TR_InventoryCounts_NoDelete` | Всички преброявания се пазят. |
| `TR_StockDocuments_DeleteDraftOnly` | Изтрива се само документ в статус Чернова. |

CHECK ограниченията върху десетични колони сравняват `CAST(колона AS REAL)`, защото иначе SQLite би сравнил текст и '10' би било по-малко от '9'.
