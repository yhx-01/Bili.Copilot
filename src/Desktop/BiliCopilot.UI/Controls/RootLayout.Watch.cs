// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Controls.Player;
using BiliCopilot.UI.ViewModels.Core;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using VirtualKey = Windows.System.VirtualKey;

namespace BiliCopilot.UI.Controls;

public sealed partial class RootLayout
{
    private readonly DispatcherTimer _seekTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private readonly InputSystemCursor _resizeCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
    private readonly InputSystemCursor _arrow = InputSystemCursor.Create(InputSystemCursorShape.Arrow);
    private bool _theater;
    private bool? _detailsOpen;
    private bool _syncing;
    private uint? _dragId;
    private double _gripOffset;
    private IPlayerConnectorViewModel? _displayedConnector;

    private void ApplyRailWidth()
    {
        if (!_ready) return;
        var wide = Session.IsSidebarExpanded;
        var limit = MainGrid.ActualWidth > 0 ? Math.Clamp(MainGrid.ActualWidth - 380, 224, 480) : 480;
        Rail.Width = wide ? Math.Clamp(Session.SidebarWidth, 224, limit) : 56;
        Rail.Visibility = _theater || _immersive ? Visibility.Collapsed : Visibility.Visible;
        RailGrip.Visibility = wide && Rail.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        foreach (var card in _fixed.Concat(_others)) card.Width = wide ? Rail.Width - 28 : 44;
    }

    private void EnterGrip(object sender, PointerRoutedEventArgs e)
    {
        ProtectedCursor = _resizeCursor;
        RailGrip.Background = new SolidColorBrush(Microsoft.UI.Colors.DeepSkyBlue) { Opacity = 0.4 };
    }

    private void LeaveGrip(object sender, PointerRoutedEventArgs e)
    {
        if (_dragId != null) return;
        ProtectedCursor = _arrow;
        RailGrip.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }

    private void StartSizing(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(MainGrid);
        if (!point.Properties.IsLeftButtonPressed || _dragId != null || !RailGrip.CapturePointer(e.Pointer)) return;
        _dragId = e.Pointer.PointerId;
        _gripOffset = Rail.Width - point.Position.X;
        e.Handled = true;
    }

    private void SizeRail(object sender, PointerRoutedEventArgs e)
    {
        if (_dragId != e.Pointer.PointerId) return;
        Session.SidebarWidth = e.GetCurrentPoint(MainGrid).Position.X + _gripOffset;
        ApplyRailWidth();
        Session.SidebarWidth = Rail.Width;
        _store.Save();
        e.Handled = true;
    }

    private void FinishSizing(object sender, PointerRoutedEventArgs e)
    {
        if (_dragId != e.Pointer.PointerId) return;
        _dragId = null;
        RailGrip.ReleasePointerCapture(e.Pointer);
        LeaveGrip(sender, e);
    }

    private void ResetWidth(object sender, DoubleTappedRoutedEventArgs e)
    {
        Session.SidebarWidth = 256;
        ApplyRailWidth();
        _store.Save();
    }

    private void EnterWatchPage(PlayerViewModel player)
    {
        WatchPage.Visibility = Visibility.Visible;
        WatchTitle.Text = _active.Title;
        WatchPlay.Command = player.PlayPauseCommand;
        WatchNext.Command = player.PlayNextCommand;
        WatchPip.Command = player.ToggleCompactOverlayCommand;
        WatchFull.Command = player.ToggleFullScreenCommand;
        MuteButton.Command = player.ToggleMuteStateCommand;
        BulletSettings.ViewModel = player.Danmaku;
        WatchBar.IsHitTestVisible = false;
        player.IsDocked = true;
        ArrangeWatchPage();
        WatchPage.UpdateLayout();
    }

    private void LeaveWatchPage()
    {
        _seekTimer.Stop();
        _theater = false;
        _displayedConnector = null;
        Details.Child = null;
        WatchShare.Command = null;
        BulletInput.Text = string.Empty;
        WatchPage.Visibility = Visibility.Collapsed;
        ApplyRailWidth();
    }

    private void ToggleTheater(object sender, RoutedEventArgs e)
    {
        _theater = !_theater;
        ApplyRailWidth();
        ArrangeWatchPage();
    }

    private void ToggleDetails(object sender, RoutedEventArgs e)
    {
        _detailsOpen = Details.Visibility != Visibility.Visible;
        ArrangeWatchPage();
    }

    private void ArrangeWatchPage()
    {
        if (WatchPage.Visibility != Visibility.Visible) return;
        var width = Workspace.ActualWidth;
        var show = !_theater && (_detailsOpen ?? width >= 800);
        WatchHeader.Visibility = _theater ? Visibility.Collapsed : Visibility.Visible;
        Details.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        // Keep the video usable on small windows while reading the episode list.
        var stacked = show && width < 650;
        Details.Width = Math.Min(361, Math.Max(width, 1));
        if (stacked)
        {
            Grid.SetColumnSpan(Details, 2);
            Grid.SetColumn(Details, 0);
            Details.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetRow(Details, 1);
            Details.Height = Math.Min(360, Workspace.ActualHeight * 0.44);
        }
        else
        {
            Grid.SetColumnSpan(Details, 1);
            Grid.SetColumn(Details, 1);
            Details.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetRow(Details, 0);
            Details.Height = double.NaN;
        }
    }

    private void ArrangeControls()
    {
        var width = VideoColumn.ActualWidth;
        WatchNext.Visibility = width >= 380 ? Visibility.Visible : Visibility.Collapsed;
        BulletOptions.Visibility = width >= 480 ? Visibility.Visible : Visibility.Collapsed;
        BulletInput.Visibility = width >= 540 ? Visibility.Visible : Visibility.Collapsed;
        WatchPip.Visibility = width >= 410 ? Visibility.Visible : Visibility.Collapsed;
        WatchQuality.Visibility = width >= 335 ? Visibility.Visible : Visibility.Collapsed;
        WatchRate.Visibility = width >= 310 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateWatchPage(PlayerViewModel vm)
    {
        if (vm.Connector != _displayedConnector && !vm.IsConnecting)
        {
            _displayedConnector = vm.Connector;
            Details.Child = vm.Connector switch
            {
                VideoConnectorViewModel video => new VideoPlayerPanel { ViewModel = video },
                PgcConnectorViewModel pgc => new PgcPlayerPanel { ViewModel = pgc },
                _ => null,
            };
            WatchShare.Command = vm.Connector switch
            {
                VideoConnectorViewModel video => video.ShareVideoUrlCommand,
                PgcConnectorViewModel pgc => pgc.ShareEpisodeUrlCommand,
                _ => null,
            };
        }

        WatchTitle.Text = vm.Connector is PgcConnectorViewModel series && !string.IsNullOrWhiteSpace(series.SeasonTitle)
            ? $"{series.SeasonTitle} - {series.EpisodeTitle}" : vm.Title ?? _active.Title;
        WatchBar.IsHitTestVisible = !vm.IsConnecting && vm.Player?.IsPlaybackInitialized == true;
        if (!WatchBar.IsHitTestVisible) return;
        _syncing = true;
        try
        {
            var player = vm.Player;
            PlayIcon.Glyph = player.IsPlaying ? "\uE769" : "\uE768";
            VolumeIcon.Glyph = vm.IsMute ? "\uE74F" : "\uE767";
            WatchNext.IsEnabled = vm.IsNextButtonEnabled;
            BulletToggle.IsChecked = vm.Danmaku.IsShowDanmaku;
            WatchQuality.IsEnabled = vm.Sources.Count > 0;
            ToolTipService.SetToolTip(WatchQuality, vm.SelectedSource?.Name ?? "清晰度");
            WatchRate.Content = $"{player.PlaybackRate:0.##}x";
            VolumeSlider.Maximum = Math.Max(100, vm.MaxVolume);
            VolumeSlider.Value = player.Volume;
            if (!_seekTimer.IsEnabled)
            {
                Timeline.Maximum = Math.Max(1, _active.Duration);
                Timeline.Value = _active.PositionSeconds;
                Elapsed.Text = ClockText(_active.PositionSeconds);
            }

            LengthLabel.Text = ClockText(_active.Duration);
        }
        finally { _syncing = false; }
    }

    private static string ClockText(double seconds)
        => TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? @"hh\:mm\:ss" : @"mm\:ss");

    private void Scrub(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_syncing || !_ready || _mpv?.CurrentTab != _active) return;
        Elapsed.Text = ClockText(e.NewValue);
        _seekTimer.Stop();
        _seekTimer.Start();
    }

    private async void CommitSeek(object? sender, object e)
    {
        _seekTimer.Stop();
        if (_mpv?.CurrentTab == _active && !_mpv.IsConnecting && _mpv.Client?.IsDisposed == false)
            await _mpv.ChangePositionAsync(Timeline.Value);
    }

    private async void AdjustVolume(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_syncing && _ready && _mpv?.CurrentTab == _active && _mpv.Client?.IsDisposed == false)
            await _mpv.ChangeVolumeAsync(e.NewValue);
    }

    private void ToggleBullets(object sender, RoutedEventArgs e)
    {
        if (_mpv != null) _mpv.Danmaku.IsShowDanmaku = BulletToggle.IsChecked == true;
    }

    private async void SendBullet(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || string.IsNullOrWhiteSpace(BulletInput.Text) ||
            _mpv?.CurrentTab != _active || _mpv.IsConnecting || _mpv.IsDanmakuLoading) return;
        e.Handled = true;
        var text = BulletInput.Text.Trim();
        var connector = _mpv.Connector;
        BulletInput.Text = string.Empty;
        await _mpv.DanmakuSend.SendDanmakuAsync(text, Convert.ToInt32(_mpv.Player.Position));
        if (_mpv != null && _mpv.Connector == connector) _mpv.Danmaku.AddDanmaku(text);
    }

    private void ShowQuality(object sender, RoutedEventArgs e)
    {
        if (_mpv == null) return;
        var menu = new MenuFlyout { ShouldConstrainToRootBounds = false };
        foreach (var source in _mpv.Sources)
            menu.Items.Add(new MenuFlyoutItem { Text = (source.IsSelected ? "✓ " : "") + source.Name, Command = source.ActiveCommand });
        menu.ShowAt(WatchQuality);
    }

    private void ShowRates(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout { ShouldConstrainToRootBounds = false };
        foreach (var speed in new[] { 0.5, 0.75, 1, 1.25, 1.5, 1.75, 2, 3 })
        {
            var item = new MenuFlyoutItem { Text = $"{speed}x" };
            item.Click += async (_, _) =>
            {
                if (_mpv?.Client?.IsDisposed == false) await _mpv.Client.SetSpeedAsync(speed);
            };
            menu.Items.Add(item);
        }

        menu.ShowAt(WatchRate);
    }
}
