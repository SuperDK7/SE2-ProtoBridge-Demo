namespace Demo.WpfApp.Mvvm;

using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

/// <summary>
/// Minimal, zero-NuGet base class implementing <see cref="INotifyPropertyChanged"/> for WPF MVVM ViewModels.
/// </summary>
/// <remarks>
/// Keeping this in plain C# (~30 lines) instead of pulling external packages keeps the demo
/// 100% dependency-free and lets beginners see exactly how WPF data binding notifications work.
/// </remarks>
public abstract class ObservableObject : INotifyPropertyChanged
{
    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Updates <paramref name="field"/> and notifies WPF bindings only when the value actually changed.
    /// </summary>
    protected bool SetProperty<T>(
        ref T field,
        T value,
        [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    /// <summary>
    /// Raises <see cref="PropertyChanged"/> for the given property name.
    /// </summary>
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
