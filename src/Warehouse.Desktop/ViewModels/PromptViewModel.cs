using CommunityToolkit.Mvvm.Input;
using Warehouse.Desktop.Services;

namespace Warehouse.Desktop.ViewModels;

/// <summary>Въвеждане на текст – например причина за анулиране или сторниране.</summary>
public sealed partial class PromptViewModel : DialogViewModelBase
{
    private readonly string _title;
    private string _text = string.Empty;

    public PromptViewModel(ViewModelServices services, string title, string message, bool isRequired = true)
        : base(services)
    {
        _title = title;
        Message = message;
        IsRequired = isRequired;
    }

    public override string Title => _title;

    public override double PreferredWidth => 480;

    public override double PreferredHeight => 330;

    public string Message { get; }

    public bool IsRequired { get; }

    public string Text
    {
        get => _text;
        set
        {
            if (SetProperty(ref _text, value))
            {
                OkCommand.NotifyCanExecuteChanged();
            }
        }
    }

    private bool CanOk() => !IsRequired || !string.IsNullOrWhiteSpace(Text);

    [RelayCommand(CanExecute = nameof(CanOk))]
    private void Ok() => Close(true);
}
