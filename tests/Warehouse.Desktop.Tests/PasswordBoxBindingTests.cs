using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Data;
using Warehouse.Desktop.Behaviors;
using Xunit;

namespace Warehouse.Desktop.Tests;

/// <summary>
/// Свързването на PasswordBox с ViewModel. Дефект: при празна начална парола във ViewModel-а
/// въведеното в полето не стигаше до ViewModel-а и бутонът „Вход“ оставаше неактивен.
/// </summary>
public sealed class PasswordBoxBindingTests
{
    [Fact]
    public void TypedPassword_WithEmptyInitialValue_ReachesViewModel()
    {
        RunOnStaThread(() =>
        {
            // Arrange
            var model = new PasswordHolder { Password = string.Empty };
            var box = new PasswordBox();
            Bind(box, model);

            // Act
            box.Password = "Admin12345!";

            // Assert
            Assert.Equal("Admin12345!", model.Password);
        });
    }

    [Fact]
    public void ViewModelClearsPassword_ClearsBoxAndKeepsListening()
    {
        RunOnStaThread(() =>
        {
            // Arrange
            var model = new PasswordHolder { Password = string.Empty };
            var box = new PasswordBox();
            Bind(box, model);
            box.Password = "грешна";

            // Act
            model.Password = string.Empty;
            box.Password = "Admin12345!";

            // Assert
            Assert.Equal("Admin12345!", model.Password);
            Assert.Equal("Admin12345!", box.Password);
        });
    }

    [Fact]
    public void ViewModelValue_IsShownInBox()
    {
        RunOnStaThread(() =>
        {
            // Arrange
            var model = new PasswordHolder { Password = "начална" };
            var box = new PasswordBox();

            // Act
            Bind(box, model);

            // Assert
            Assert.Equal("начална", box.Password);
        });
    }

    private static void Bind(PasswordBox box, PasswordHolder model) =>
        BindingOperations.SetBinding(box, PasswordBoxBinding.PasswordProperty, new Binding(nameof(PasswordHolder.Password))
        {
            Source = model,
            Mode = BindingMode.TwoWay,
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
        });

    /// <summary>WPF контролите изискват STA нишка.</summary>
    private static void RunOnStaThread(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }

    private sealed class PasswordHolder : INotifyPropertyChanged
    {
        private string _password = string.Empty;

        public event PropertyChangedEventHandler? PropertyChanged;

        public string Password
        {
            get => _password;
            set
            {
                if (_password != value)
                {
                    _password = value;
                    OnPropertyChanged();
                }
            }
        }

        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
