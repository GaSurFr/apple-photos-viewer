using Avalonia.Data.Converters;
using App.Localization;

namespace App.ViewModels;

public static class MainWindowConverters
{
    public static readonly IValueConverter DrivePathReminder =
        new FuncValueConverter<string, string>(path => Strings.WaitingForDrivePathReminder(path ?? ""));
}
