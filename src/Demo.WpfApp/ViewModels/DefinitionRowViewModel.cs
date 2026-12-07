namespace Demo.WpfApp.ViewModels;

using Demo.Shared.Models;
using Demo.WpfApp.Mvvm;

/// <summary>
/// Row ViewModel representing one tuneable game definition property inside the WPF DataGrid.
/// </summary>
public sealed class DefinitionRowViewModel : ObservableObject
{
    private double _currentValue;
    private double _vanillaValue;
    private bool _isModified;

    public DefinitionRowViewModel(DefinitionItemDto dto)
    {
        DefinitionId = dto.DefinitionId;
        DisplayName = dto.DisplayName;
        PropertyName = dto.PropertyName;
        Description = dto.Description;
        _currentValue = dto.CurrentValue;
        _vanillaValue = dto.VanillaValue;
        _isModified = dto.IsModified;
    }

    public string DefinitionId { get; }

    public string DisplayName { get; }

    public string PropertyName { get; }

    public string Description { get; }

    public double CurrentValue
    {
        get => _currentValue;
        private set => SetProperty(ref _currentValue, value);
    }

    public double VanillaValue
    {
        get => _vanillaValue;
        private set => SetProperty(ref _vanillaValue, value);
    }

    public bool IsModified
    {
        get => _isModified;
        private set
        {
            if (SetProperty(ref _isModified, value))
            {
                OnPropertyChanged(nameof(StateLabel));
            }
        }
    }

    public string StateLabel => IsModified ? "MODIFIED (Snapshotted)" : "Vanilla";

    /// <summary>Updates mutable fields in-place so selection in the WPF grid stays preserved across refreshes.</summary>
    public void UpdateFrom(DefinitionItemDto dto)
    {
        CurrentValue = dto.CurrentValue;
        VanillaValue = dto.VanillaValue;
        IsModified = dto.IsModified;
    }
}
