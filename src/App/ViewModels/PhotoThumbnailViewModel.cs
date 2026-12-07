using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using PhotosEngine;

namespace App.ViewModels;

/// <summary>
/// One grid cell: a thumbnail bitmap plus the bits of metadata shown as an
/// overlay. The bitmap loads asynchronously (via <see cref="ThumbnailCache"/>)
/// so building a grid of hundreds of cells doesn't block the UI thread —
/// cells appear with a blank placeholder and pop in as their decode
/// finishes, rather than freezing navigation until every cell is ready.
/// </summary>
public partial class PhotoThumbnailViewModel : ObservableObject, IGamepadFocusable
{
    // Caps how many thumbnails decode at once: without this, opening a large album would fire one
    // Task.Run per cell simultaneously, saturating CPU/disk and fighting the UI thread for
    // responsiveness — exactly what this step ("fluidité") exists to avoid.
    private static readonly SemaphoreSlim ConcurrencyLimiter = new(Math.Max(2, Environment.ProcessorCount));

    private readonly PhotoAsset _asset;

    public string Uuid { get; }
    public DateTimeOffset DateCreated { get; }
    public bool IsFavorite { get; }
    public bool IsVideo { get; }

    [ObservableProperty]
    public partial Bitmap? Thumbnail { get; set; }

    /// <summary>Gamepad focus cursor (see <see cref="NavigationItemViewModel.IsFocused"/> for the same concept on the other pane).</summary>
    [ObservableProperty]
    public partial bool IsFocused { get; set; }

    public string DateLabel => DateCreated.ToString("d MMM yyyy");

    public static readonly IValueConverter FocusBorderConverter =
        new FuncValueConverter<bool, IBrush>(isFocused => isFocused ? Brushes.DodgerBlue : Brushes.Transparent);

    private PhotoThumbnailViewModel(PhotoAsset asset)
    {
        _asset = asset;
        Uuid = asset.Uuid;
        DateCreated = asset.DateCreated;
        IsFavorite = asset.IsFavorite;
        IsVideo = asset.Kind == PhotoKind.Video;
    }

    public static PhotoThumbnailViewModel FromAsset(PhotoAsset asset)
    {
        var viewModel = new PhotoThumbnailViewModel(asset);
        _ = viewModel.LoadAsync();
        return viewModel;
    }

    private async Task LoadAsync()
    {
        await ConcurrencyLimiter.WaitAsync().ConfigureAwait(false);
        try
        {
            var bitmap = await Task.Run(() => ThumbnailCache.Load(_asset)).ConfigureAwait(false);
            Dispatcher.UIThread.Post(() => Thumbnail = bitmap);
        }
        finally
        {
            ConcurrencyLimiter.Release();
        }
    }
}
