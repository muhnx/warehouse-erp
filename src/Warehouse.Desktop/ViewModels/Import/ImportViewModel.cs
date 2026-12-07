using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Import;
using Warehouse.Application.Reports;
using Warehouse.Application.Warehousing;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels.Import;

/// <summary>
/// Помощник за импорт от CSV и Excel: избор на вид данни и файл, преглед, съпоставяне на колоните,
/// проверка с показване на грешните редове, импорт и отчет за резултата.
/// </summary>
public sealed partial class ImportViewModel : DialogViewModelBase, ILoadable
{
    private const int PreviewRows = 50;

    private readonly IImportService _import;
    private readonly ITabularFileReader _reader;
    private readonly IWarehouseService _warehouses;
    private ChoiceItem<ImportKind> _selectedKind;
    private TabularData? _data;
    private string? _filePath;
    private ReportView? _preview;
    private ImportCheckResult? _check;
    private ImportResult? _result;
    private ReportView? _resultView;
    private ChoiceItem<long?>? _selectedWarehouse;
    private DateTime? _documentDate = DateTime.Today;
    private bool _skipInvalidRows;

    public ImportViewModel(ViewModelServices services, IImportService import, ITabularFileReader reader, IWarehouseService warehouses)
        : base(services)
    {
        _import = import;
        _reader = reader;
        _warehouses = warehouses;
        Kinds = ImportKinds.All.Select(k => new ChoiceItem<ImportKind>(k, ImportKinds.Title(k))).ToList();
        _selectedKind = Kinds[0];
    }

    public override string Title => "Импорт на данни";

    public override double PreferredWidth => 1000;

    public override double PreferredHeight => 760;

    /// <summary>Видът, избран при отваряне (напр. „Контрагенти“ от списъка с контрагенти).</summary>
    public ImportKind InitialKind
    {
        set => SelectedKind = Kinds.First(k => k.Value == value);
    }

    /// <summary>Истина, ако е импортирано поне нещо (списъкът, от който е отворен прозорецът, се обновява).</summary>
    public bool WasImported { get; private set; }

    public IReadOnlyList<ChoiceItem<ImportKind>> Kinds { get; }

    public ObservableCollection<ImportFieldMapping> Mappings { get; } = new();

    public ObservableCollection<ChoiceItem<long?>> Warehouses { get; } = new();

    public ObservableCollection<ImportRowError> Errors { get; } = new();

    public bool CanExport => Can(Code(Resources.Reports, Operations.Export));

    public ChoiceItem<ImportKind> SelectedKind
    {
        get => _selectedKind;
        set
        {
            if (SetProperty(ref _selectedKind, value ?? Kinds[0]))
            {
                OnPropertyChanged(nameof(KindHint));
                OnPropertyChanged(nameof(IsOpeningStock));
                RebuildMappings();
            }
        }
    }

    public string KindHint => ImportKinds.Hint(SelectedKind.Value);

    public bool IsOpeningStock => SelectedKind.Value == ImportKind.OpeningStock;

    public string FileText => _data is null ? "Няма избран файл." : $"{_data.SourceName} · {_data.Rows.Count} реда · {_data.Headers.Count} колони";

    public bool HasFile => _data is not null;

    public ReportView? Preview
    {
        get => _preview;
        private set => SetProperty(ref _preview, value);
    }

    public ChoiceItem<long?>? SelectedWarehouse
    {
        get => _selectedWarehouse;
        set
        {
            if (SetProperty(ref _selectedWarehouse, value))
            {
                ResetCheck();
            }
        }
    }

    public DateTime? DocumentDate
    {
        get => _documentDate;
        set => SetProperty(ref _documentDate, value);
    }

    public bool SkipInvalidRows
    {
        get => _skipInvalidRows;
        set
        {
            if (SetProperty(ref _skipInvalidRows, value))
            {
                ResetCheck();
            }
        }
    }

    public string CheckText => _check switch
    {
        null => "Съпоставете колоните и натиснете „Провери“.",
        { HasCriticalErrors: true } => "Има критични грешки. Импортът не е възможен.",
        { TotalRows: var total, InvalidRows: 0 } => $"Проверката е успешна: всички {total} реда са валидни.",
        { CanImport: true } c => $"{c.ValidRows} валидни и {c.InvalidRows} грешни реда. Грешните редове ще бъдат пропуснати.",
        { } c => $"{c.ValidRows} валидни и {c.InvalidRows} грешни реда. Поправете файла или изберете „Пропусни грешните редове“.",
    };

    public bool HasResult => _result is not null;

    public string ResultText => _result?.Summary ?? string.Empty;

    public ReportView? ResultView
    {
        get => _resultView;
        private set => SetProperty(ref _resultView, value);
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        OnPropertyChanged(nameof(CanExport));
        Warehouses.Clear();
        foreach (WarehouseDto warehouse in (await _warehouses.GetWarehousesAsync(includeInactive: false, cancellationToken).ConfigureAwait(true))
                     .Where(w => Access?.CanAccessWarehouse(w.Id) == true))
        {
            Warehouses.Add(new ChoiceItem<long?>(warehouse.Id, $"{warehouse.Code} – {warehouse.Name}"));
        }

        SelectedWarehouse = Warehouses.FirstOrDefault();
        RebuildMappings();
    }

    [RelayCommand]
    private async Task ChooseFileAsync()
    {
        string? path = Services.Dialogs.OpenFile("Избор на файл за импорт", "CSV и Excel|*.csv;*.txt;*.xlsx|CSV файлове|*.csv;*.txt|Excel файлове|*.xlsx");
        if (path is null)
        {
            return;
        }

        TabularData? data = null;
        if (await RunAsync(async ct => data = await Task.Run(() => ReadFile(path), ct).ConfigureAwait(true), "Четене на файла").ConfigureAwait(true)
            && data is not null)
        {
            _filePath = path;
            _data = data;
            OnPropertyChanged(nameof(FileText));
            OnPropertyChanged(nameof(HasFile));
            Preview = BuildPreview(data);
            RebuildMappings();
        }
    }

    [RelayCommand]
    private async Task ReloadFileAsync()
    {
        if (_filePath is null)
        {
            return;
        }

        TabularData? data = null;
        if (await RunAsync(async ct => data = await Task.Run(() => ReadFile(_filePath), ct).ConfigureAwait(true), "Четене на файла").ConfigureAwait(true)
            && data is not null)
        {
            _data = data;
            OnPropertyChanged(nameof(FileText));
            Preview = BuildPreview(data);
            ResetCheck();
        }
    }

    [RelayCommand]
    private async Task CheckAsync()
    {
        if (BuildRequest() is not { } request)
        {
            return;
        }

        ImportCheckResult? check = null;
        if (await RunAsync(async ct => check = await _import.ValidateAsync(request, ct).ConfigureAwait(true), "Проверка на данните").ConfigureAwait(true))
        {
            ApplyCheck(check);
        }
    }

    private bool CanRunImport() => _check?.CanImport == true && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRunImport))]
    private async Task ImportAsync()
    {
        if (BuildRequest() is not { } request || _check is null)
        {
            return;
        }

        string question = _check.InvalidRows > 0
            ? $"Да импортирам ли {_check.ValidRows} реда ({ImportKinds.Title(request.Kind)})? {_check.InvalidRows} грешни реда ще бъдат пропуснати."
            : $"Да импортирам ли {_check.ValidRows} реда ({ImportKinds.Title(request.Kind)})?";
        if (!Services.Dialogs.Confirm(question, "Импорт"))
        {
            return;
        }

        ImportResult? result = null;
        if (!await RunAsync(async ct => result = await _import.ImportAsync(request, ct).ConfigureAwait(true), "Импорт").ConfigureAwait(true)
            || result is null)
        {
            return;
        }

        _result = result;
        WasImported |= result.Imported;
        ResultView = ReportLayout.Build(result.Report, new ReportLayoutOptions(null, null, false, false));
        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(ResultText));
        Errors.Clear();
        foreach (ImportRowError error in result.Errors)
        {
            Errors.Add(error);
        }

        _check = null;
        OnPropertyChanged(nameof(CheckText));
        ImportCommand.NotifyCanExecuteChanged();
        if (result.Imported)
        {
            Services.Dialogs.ShowInformation(result.Summary, "Импорт");
        }
        else
        {
            Services.Dialogs.ShowWarning(result.Summary, "Импорт");
        }
    }

    [RelayCommand]
    private async Task SaveTemplateAsync(ExportFormat format)
    {
        IReadOnlyList<ImportField> fields = _import.GetFields(SelectedKind.Value);
        var table = new ReportTable(
            ImportKinds.Title(SelectedKind.Value),
            fields.Select(f => ReportColumn.Text(f.Key, f.Header)).ToList(),
            Array.Empty<object?[]>());
        await ExportViewAsync(ReportLayout.Build(table, new ReportLayoutOptions(null, null, false, false)), format).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ExportReportAsync(ExportFormat format)
    {
        if (ResultView is not null)
        {
            await ExportViewAsync(ResultView, format).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private void PrintReport()
    {
        if (ResultView is not null)
        {
            PrintView(ResultView);
        }
    }

    [RelayCommand]
    private void Done() => Close(WasImported);

    private TabularData ReadFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return _reader.Read(stream, path);
    }

    private ImportRequest? BuildRequest()
    {
        if (_data is null)
        {
            Services.Dialogs.ShowWarning("Изберете файл за импорт.");
            return null;
        }

        var mapping = Mappings.Where(m => m.SelectedColumn.Value is not null)
            .ToDictionary(m => m.Field.Key, m => m.SelectedColumn.Value!.Value, StringComparer.Ordinal);
        var options = new ImportOptions
        {
            WarehouseId = IsOpeningStock ? SelectedWarehouse?.Value : null,
            DocumentDate = IsOpeningStock && DocumentDate is DateTime date ? DateOnly.FromDateTime(date) : null,
            SkipInvalidRows = SkipInvalidRows,
        };
        return new ImportRequest(SelectedKind.Value, _data, mapping, options);
    }

    private void ApplyCheck(ImportCheckResult? check)
    {
        _check = check;
        Errors.Clear();
        foreach (ImportRowError error in check?.Errors ?? Array.Empty<ImportRowError>())
        {
            Errors.Add(error);
        }

        OnPropertyChanged(nameof(CheckText));
        ImportCommand.NotifyCanExecuteChanged();
    }

    private void ResetCheck() => ApplyCheck(null);

    private void RebuildMappings()
    {
        foreach (ImportFieldMapping old in Mappings)
        {
            old.PropertyChanged -= OnMappingChanged;
        }

        Mappings.Clear();
        var columns = new List<ChoiceItem<int?>> { new(null, "(не се импортира)") };
        if (_data is not null)
        {
            columns.AddRange(_data.Headers.Select((h, i) => new ChoiceItem<int?>(i, $"{i + 1}. {h}")));
        }

        Dictionary<string, int> suggested = _data is null
            ? new Dictionary<string, int>(StringComparer.Ordinal)
            : ImportKinds.SuggestMapping(SelectedKind.Value, _data.Headers);
        foreach (ImportField field in _import.GetFields(SelectedKind.Value))
        {
            var mapping = new ImportFieldMapping(field, columns, suggested.TryGetValue(field.Key, out int index) ? index : null);
            mapping.PropertyChanged += OnMappingChanged;
            Mappings.Add(mapping);
        }

        _result = null;
        ResultView = null;
        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(ResultText));
        ResetCheck();
    }

    private void OnMappingChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ResetCheck();

    private static ReportView BuildPreview(TabularData data)
    {
        var columns = data.Headers.Select((h, i) => ReportColumn.Text("c" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), h)).ToList();
        var rows = data.Preview(PreviewRows)
            .Select(r => Enumerable.Range(0, columns.Count).Select(i => (object?)(i < r.Count ? r[i] : null)).ToArray())
            .ToList();
        var table = new ReportTable($"Преглед (първите {Math.Min(PreviewRows, data.Rows.Count)} от {data.Rows.Count} реда)", columns, rows);
        return ReportLayout.Build(table, new ReportLayoutOptions(null, null, false, false));
    }
}
