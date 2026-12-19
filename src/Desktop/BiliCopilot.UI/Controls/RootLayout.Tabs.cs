// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Forms;
using BiliCopilot.UI.Models;
using BiliCopilot.UI.Pages;
using BiliCopilot.UI.ViewModels.View;
using BiliCopilot.UI.Pages.Overlay;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using Microsoft.UI.Windowing;
using Richasy.BiliKernel.Models.Article;
using Richasy.MpvKernel.Core.Enums;
using VirtualKey = Windows.System.VirtualKey;
using WinUIEx;

namespace BiliCopilot.UI.Controls;

public sealed partial class RootLayout
{
    private readonly TabStore _store = new();
    private readonly Stack<SessionTab> _closed = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly System.Threading.SemaphoreSlim _switch = new(1);
    private readonly Type[] _routes = [typeof(PopularPage), typeof(MomentPage), typeof(VideoPartitionPage),
        typeof(LivePartitionPage), typeof(AnimePage), typeof(CinemaPage), typeof(ArticlePartitionPage),
        typeof(MessagePage), typeof(SettingsPage), typeof(SearchPage), typeof(FavoritesPage),
        typeof(HistoryPage), typeof(ViewLaterPage), typeof(ArticleReaderPage)];
    private PersistedTabsSession Session => _store.Session;
    private List<SessionTab> Tabs => Session.Tabs;
    private SessionTab _active = null!;
    private PlayerViewModel? _mpv;
    private WebView2? _live;
    private MainWindow _main = null!;
    private bool _routing;
    private bool _ready;
    private bool _immersive;
    private Task _release = Task.CompletedTask;
    private long _checkpoint;
    private int _generation;

    private void InitializeTabs()
    {
        if (_ready) return;
        _main = _appViewModel.Windows.OfType<MainWindow>().First();
        _store.Load(_appViewModel.TabAccount);
        _active = Tabs.FirstOrDefault(t => t.Id == Session.ActiveTabId) ?? Tabs[0];
        AutoPause.IsOn = Session.AutoPauseOnSwitch;
        _appViewModel.TabHost = this;
        _ready = true;
        _main.AppWindow.Changed += (_, _) => Dock();
        MainGrid.SizeChanged += (_, _) => ApplyRailWidth();
        Workspace.SizeChanged += (_, _) => ArrangeWatchPage();
        VideoSurface.SizeChanged += (_, _) => Dock();
        VideoColumn.SizeChanged += (_, _) => ArrangeControls();
        _seekTimer.Tick += CommitSeek;
        _clock.Tick += (_, _) =>
        {
            Capture();
            Dock();
        };
        _clock.Start();
        Activate(_active, restore: true);
    }

    internal void FlushTabs()
    {
        if (!_ready) return;
        Capture();
        _store.Save(flush: true);
    }

    private void Capture()
    {
        if (_mpv?.CurrentTab is not { } t) return;
        if (_mpv.Window?.IsClosed == true)
        {
            t.Playing = false;
            _release = _mpv.Released;
            _mpv = null;
            LeaveWatchPage();
            Rail.Visibility = Visibility.Visible;
            if (_active == t) Preview(t);
            RefreshCard(t);
            _store.Save(true);
            return;
        }

        if (_mpv.IsConnecting || _mpv.Player is not { IsPlaybackInitialized: true } player || _mpv.PendingSeek != null) return;
        var wasPlaying = t.Playing;
        var changed = t.IsMuted != _mpv.IsMute || t.IsDanmakuEnabled != _mpv.Danmaku.IsShowDanmaku
            || Math.Abs(player.PlaybackRate - t.PlaybackRate) > 0.001;
        if (player.Position is >= 0 and < 100000000) t.PositionSeconds = player.Position;
        if (player.Duration is > 0 and < 100000000) t.Duration = player.Duration;
        if (player.PlaybackRate is >= 0.1 and <= 10) t.PlaybackRate = player.PlaybackRate;
        t.IsDanmakuEnabled = _mpv.Danmaku.IsShowDanmaku;
        t.IsMuted = _mpv.IsMute;
        t.Playing = player.PlaybackState == MpvPlayerState.Playing;
        if (_mpv.CurrentMedia is { } media)
        {
            t.Source = media;
            var cover = (_mpv.Connector as VideoConnectorViewModel)?.Cover ?? (_mpv.Connector as PgcConnectorViewModel)?.Cover;
            if (cover != null && t.CoverUrl != cover.ToString())
            {
                t.CoverUrl = cover.ToString();
                RenderTabs();
            }
            t.MediaSnapshot!.VideoId = media.Video?.Identifier.Id;
            t.MediaSnapshot.SeasonId = media.Season?.Identifier.Id;
            t.MediaSnapshot.EpisodeId = (_mpv.Connector as PgcConnectorViewModel)?._episode?.Identifier.Id ?? media.Episode?.Identifier.Id;
            t.MediaSnapshot.PartId = (_mpv.Connector as VideoConnectorViewModel)?._part?.Identifier.Id;
            if (!string.IsNullOrEmpty(_mpv.Title)) t.Title = _mpv.Title;
        }

        RefreshCard(t);
        if ((wasPlaying && !t.Playing) || (t.Playing && Environment.TickCount64 - _checkpoint >= 7000))
        {
            _checkpoint = Environment.TickCount64;
            _store.Save(true);
        }
        else if (changed) _store.Save();
    }

    internal void OpenVideo(MediaSnapshot source, bool background = false)
    {
        var media = new TabMedia
        {
            VideoId = source.Video?.Identifier.Id,
            EpisodeId = source.Episode?.Identifier.Id,
            SeasonId = source.Season?.Identifier.Id,
            PartId = source.PreferPart?.Identifier.Id,
        };
        var old = Tabs.FirstOrDefault(t => t.MediaSnapshot is { LiveId: null } m &&
            (media.VideoId != null ? m.VideoId == media.VideoId && (media.PartId == null || m.PartId == media.PartId)
            : media.EpisodeId != null ? m.EpisodeId == media.EpisodeId : m.SeasonId == media.SeasonId));
        if (!background && old != null)
        {
            Activate(old);
            return;
        }

        var id = source.Video?.Identifier ?? source.Episode?.Identifier ?? source.Season?.Identifier;
        Add(new SessionTab
        {
            TabKind = TabKind.Player, Route = "MPV", Source = source, MediaSnapshot = media,
            Title = id?.Title is { Length: > 0 } title ? title : id?.Id ?? "视频",
            Subtitle = source.Video?.Publisher?.User?.Name ?? (source.Video == null ? "番剧" : "视频"),
            CoverUrl = id?.Cover?.Uri?.ToString(), PositionSeconds = source.StartPosition ?? 0,
            Duration = source.Video?.Duration ?? 0,
        }, background);
    }

    internal void OpenLive(string room, string title, string? cover)
        => Add(new SessionTab { TabKind = TabKind.Player, Route = "Live", MediaSnapshot = new() { LiveId = room },
            Title = title, Subtitle = "直播", CoverUrl = cover });

    internal void RecordSection(string route, string id)
    {
        if (!_ready || _active.Route != route || _active.Parameter == id) return;
        _active.Parameter = id;
        _store.Save();
    }

    internal void RecordPage(Type type, object? parameter, bool overlay)
    {
        if (_routing || !_ready) return;
        var article = parameter as ArticleIdentifier?;
        var known = _routes.Contains(type);
        var t = !overlay && _active.TabKind == TabKind.Browse ? _active : new SessionTab();
        if (!known)
        {
            if (_active.TabKind == TabKind.Browse) return;
            t = Tabs.LastOrDefault(x => x.TabKind == TabKind.Browse) ?? t;
        }
        else
        {
            if (!overlay && t.Route == type.Name && t == _active) return;
            t.Route = type.Name;
            t.TabKind = article != null ? TabKind.Article : TabKind.Browse;
            t.Parameter = article?.Id ?? parameter as string;
            t.CoverUrl = article?.Cover?.Uri?.ToString();
            t.Title = article?.Title ?? parameter as string ?? ViewModel.MenuItems.Concat(ViewModel.FooterItems)
                .FirstOrDefault(i => i.PageKey == type.FullName)?.Title ?? (type == typeof(HistoryPage) ? "历史记录"
                : type == typeof(FavoritesPage) ? "收藏" : type == typeof(ViewLaterPage) ? "稍后再看" : "浏览");
            t.Subtitle = article != null ? "专栏" : type == typeof(SearchPage) ? "搜索" : "浏览";
        }

        if (!Tabs.Contains(t)) Tabs.Add(t);
        Activate(t, navigating: true);
    }

    private void Add(SessionTab t, bool background = false)
    {
        if (t.IsPinned) Tabs.Insert(0, t);
        else Tabs.Add(t);
        if (!background) Activate(t);
        else
        {
            RenderTabs();
            _store.Save();
        }
    }

    private void Preview(SessionTab t)
    {
        Poster.Source = Picture(t);
        ResumeTitle.Text = t.Title + "  " + Detail(t);
        Standby.Visibility = Visibility.Visible;
    }

    private async void Activate(SessionTab t, bool restore = false, bool navigating = false)
    {
        if (!Tabs.Contains(t)) return;
        var generation = ++_generation;
        Capture();
        if (_active != t || restore) LeaveWatchPage();
        _active = t;
        Session.ActiveTabId = t.Id;
        if (_live != null)
        {
            Workspace.Children.Remove(_live);
            _live.Close();
            _live = null;
        }

        Standby.Visibility = Visibility.Collapsed;
        BrowserPages.Visibility = t.TabKind == TabKind.Player ? Visibility.Collapsed : Visibility.Visible;
        if (_mpv is { } vm && vm.CurrentTab != t)
        {
            vm.PauseWhenReady = Session.AutoPauseOnSwitch || !Tabs.Contains(vm.CurrentTab!) || t.TabKind == TabKind.Player;
            if (vm.Window?.IsClosed == false) vm.Window.GetWindow().Hide();
        }

        RenderTabs();
        _store.Save(true);
        if (!navigating && t.TabKind != TabKind.Player)
        {
            _routing = true;
            try
            {
                var route = _routes.FirstOrDefault(r => r.Name == t.Route) ?? typeof(PopularPage);
                ViewModel.TryClearOverlayPages();
                if (route == typeof(ArticleReaderPage) && t.Parameter != null)
                    ViewModel.NavigateToOver(route, new ArticleIdentifier(t.Parameter, t.Title, default, default));
                else if (route.Namespace == typeof(SearchPage).Namespace)
                    ViewModel.NavigateToOver(route, t.Parameter);
                else
                {
                    ViewModel.NavigateTo(route);
                    if (t.Parameter is { Length: > 0 } section)
                    {
                        if (route == typeof(PopularPage)) this.Get<PopularPageViewModel>().RestoreSection(section);
                        if (route == typeof(VideoPartitionPage)) this.Get<VideoPartitionPageViewModel>().RestoreSection(section);
                        if (route == typeof(ArticlePartitionPage)) this.Get<ArticlePartitionPageViewModel>().RestoreSection(section);
                    }
                }
            }
            catch (Exception)
            {
                ViewModel.NavigateTo(typeof(PopularPage));
            }
            finally { _routing = false; }
        }

        await _switch.WaitAsync();
        try
        {
            if (generation != _generation) return;
            if (_mpv is { PauseWhenReady: true, Client: { IsDisposed: false } client })
                await client.PauseAsync();
            if (generation != _generation) return;
            if (_mpv?.CurrentTab is { } removed && !Tabs.Contains(removed))
            {
                var closing = _mpv;
                _release = closing.Released;
                _mpv = null;
                closing.Close();
            }

            if (t.TabKind != TabKind.Player) return;
            if (restore)
            {
                Preview(t);
                return;
            }

            if (t.MediaSnapshot?.LiveId is { } room)
            {
                _live = new WebView2 { Source = new Uri("https://live.bilibili.com/" + Uri.EscapeDataString(room)) };
                Workspace.Children.Add(_live);
                return;
            }

            if (_mpv == null)
            {
                await _release;
                if (generation != _generation) return;
                _mpv = this.Get<PlayerViewModel>();
                _appViewModel.Players.Add(_mpv);
            }

            var player = _mpv;
            EnterWatchPage(player);
            player.PauseWhenReady = false;
            if (player.CurrentTab == t && !player.IsConnecting && player.Client != null && player.Player?.IsPlaybackInitialized == true)
            {
                player.Window!.GetWindow().Show();
                Dock();
                await player.Client.ResumeAsync();
                return;
            }

            var source = t.Source ??= t.MediaSnapshot!.Rebuild(t.Title);
            source.TabPartId = t.MediaSnapshot!.PartId;
            if (t.PositionSeconds > 0) source.StartPosition = t.PositionSeconds;
            player.CurrentTab = t;
            player.IsMute = t.IsMuted;
            player.PendingSeek = t.PositionSeconds > 0 ? t.PositionSeconds : null;
            var loading = player.InitializeAsync(source);
            Dock();
            await loading;
            if (player.PauseWhenReady && player.Client?.IsDisposed == false) await player.Client.PauseAsync();
        }
        catch (Exception ex)
        {
            if (generation == _generation && t.TabKind == TabKind.Player)
            {
                _mpv?.Window?.GetWindow().Hide();
                LeaveWatchPage();
                Preview(t);
                ResumeTitle.Text = ex.Message;
            }
        }
        finally { _switch.Release(); }
    }

    private void Dock()
    {
        if (!_ready || _mpv?.Window is not { IsClosed: false } host || XamlRoot == null)
        {
            if (_immersive)
            {
                _immersive = false;
                ApplyRailWidth();
            }

            return;
        }
        var window = host.GetWindow();
        var full = window.IsVisible && (window.Presenter.Kind == AppWindowPresenterKind.FullScreen
            || window.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized });
        if (_immersive != full)
        {
            _immersive = full;
            ApplyRailWidth();
        }

        _mpv.IsDocked = !full && window.Presenter.Kind == AppWindowPresenterKind.Overlapped;
        if (_mpv.CurrentTab == _active && WatchPage.Visibility == Visibility.Visible) UpdateWatchPage(_mpv);

        if (_main.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized }) return;
        if (full || !window.IsVisible || _mpv.CurrentTab != _active || VideoSurface.ActualWidth < 1 || VideoSurface.ActualHeight < 1 || WatchPage.Visibility != Visibility.Visible
            || window.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Restored } presenter) return;
        if (presenter.HasBorder || presenter.HasTitleBar) presenter.SetBorderAndTitleBar(false, false);
        if (presenter.IsResizable) presenter.IsResizable = false;
        var origin = new System.Drawing.Point();
        if (!PInvoke.ClientToScreen(new(_main.GetWindowHandle()), ref origin)) return;
        var point = VideoSurface.TransformToVisual(null).TransformPoint(default);
        var scale = XamlRoot.RasterizationScale;
        var rect = new Windows.Graphics.RectInt32(origin.X + (int)Math.Round(point.X * scale),
            origin.Y + (int)Math.Round(point.Y * scale), (int)Math.Round(VideoSurface.ActualWidth * scale),
            (int)Math.Round(VideoSurface.ActualHeight * scale));
        if (window.Position.X != rect.X || window.Position.Y != rect.Y || window.Size.Width != rect.Width || window.Size.Height != rect.Height)
            window.MoveAndResize(rect);
    }

    internal bool TabKey(VirtualKey key)
    {
        if (!_ready) return false;
        if (key == VirtualKey.Escape && _theater && !_immersive) ToggleTheater(this, null!);
        else if ((int)key == 0xDC && AppToolkit.IsOnlyCtrlPressed()) ToggleTabs(this, null!);
        else if (key == VirtualKey.T && AppToolkit.IsCtrlPressed() && AppToolkit.IsShiftPressed())
        {
            if (_closed.TryPop(out var tab)) Add(tab);
        }
        else if (AppToolkit.IsOnlyAltPressed() && key == VirtualKey.W) CloseTabs([_active]);
        else if (AppToolkit.IsOnlyAltPressed() && key is VirtualKey.Up or VirtualKey.Down)
            Activate(Tabs[(Tabs.IndexOf(_active) + Tabs.Count + (key == VirtualKey.Down ? 1 : -1)) % Tabs.Count]);
        else return false;
        return true;
    }
}
