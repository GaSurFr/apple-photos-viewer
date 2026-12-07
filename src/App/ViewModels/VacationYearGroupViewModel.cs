using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace App.ViewModels;

/// <summary>
/// One year-section of the "Souvenirs" grid: every vacation card for that year (see
/// <see cref="VacationGroupViewModel"/>), under a plain year header. Mirrors
/// <see cref="MonthGroupViewModel"/>'s role for the Months grid — the gamepad focus ring itself moves
/// over the flattened sequence of cards across every section (MainViewModel.VacationFocusItems), not
/// over these section headers.
/// </summary>
public partial class VacationYearGroupViewModel : ObservableObject
{
    public required int Year { get; init; }

    public ObservableCollection<VacationGroupViewModel> Vacations { get; } = [];
}
