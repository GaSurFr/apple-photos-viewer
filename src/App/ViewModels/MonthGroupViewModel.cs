using System.Collections.ObjectModel;
using App.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace App.ViewModels;

/// <summary>
/// One section of the Months grid: every asset of a given calendar month (within the current
/// scope/media filter), under a localized "Août 2026"/"August 2026" header. <see cref="Count"/> is
/// always the month's full total (see MainViewModel.RebuildMonthGroupShells); <see cref="Thumbnails"/>
/// only holds however many of them have been realized so far by the same paging mechanism as the flat
/// grid (MainViewModel.LoadMore/PageSize) — reusing the same <see cref="PhotoThumbnailViewModel"/>
/// instances as the All Photos grid rather than decoding each bitmap twice.
/// </summary>
public partial class MonthGroupViewModel : ObservableObject
{
    public required int Year { get; init; }
    public required int Month { get; init; }
    public required int Count { get; init; }

    public string Header => Strings.MonthYearHeader(Year, Month);

    public ObservableCollection<PhotoThumbnailViewModel> Thumbnails { get; } = [];
}
