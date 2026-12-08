using System.ComponentModel;
using System.Windows.Controls;
using Notchify.App.UI.Controls;
using Notchify.App.ViewModels;

namespace Notchify.App.UI.Panels;

public partial class MediaPanel : UserControl
{
    private MediaViewModel? _vm;
    private object? _lastThumbnail;

    public MediaPanel()
    {
        InitializeComponent();
        Progress.SeekRequested += (_, fraction) => (DataContext as MediaViewModel)?.Seek(fraction);
        Lyrics.LineClicked += (_, time) => (DataContext as MediaViewModel)?.SeekTo(time);
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null) _vm.PropertyChanged -= OnVmChanged;
            _vm = DataContext as MediaViewModel;
            if (_vm is not null) _vm.PropertyChanged += OnVmChanged;
        };
    }

    public VisualizerView VisualizerView => Visualizer;

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MediaViewModel.Thumbnail) || _vm is null) return;
        var thumbnail = _vm.Thumbnail;
        if (ReferenceEquals(thumbnail, _lastThumbnail)) return;
        _lastThumbnail = thumbnail;
        if (!IsVisible || thumbnail is null) return;
        // New artwork: it settles in with a soft elastic pop while the image fades up.
        Motion.Pop(Artwork, from: 0.95);
        Motion.Refresh(ArtworkImage, dy: 0, fromOpacity: 0);
    }
}
