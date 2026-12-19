// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.ViewModels.Core;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Collections.ObjectModel;
using Windows.ApplicationModel.DataTransfer;

namespace BiliCopilot.UI.Controls;

public sealed partial class RootLayout
{
    private readonly ObservableCollection<Grid> _fixed = [];
    private readonly ObservableCollection<Grid> _others = [];
    private readonly Dictionary<Guid, Action> _refresh = [];

    private static BitmapImage? Picture(SessionTab tab)
        => Uri.TryCreate(tab.CoverUrl, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? new BitmapImage(uri) { DecodePixelWidth = 480 } : null;

    private static string Detail(SessionTab t)
    {
        static string Time(double seconds) => $"{(int)seconds / 60:00}:{(int)seconds % 60:00}";
        return t.MediaSnapshot is { LiveId: null }
            ? $"{(t.Playing ? "▶" : "Ⅱ")} {Time(t.PositionSeconds)}/{Time(t.Duration)} · {t.Subtitle}"
            : t.Subtitle;
    }

    private void RefreshCard(SessionTab tab)
    {
        if (_refresh.TryGetValue(tab.Id, out var refresh)) refresh();
    }

    private void ToggleTabs(object sender, RoutedEventArgs e)
    {
        Session.IsSidebarExpanded = !Session.IsSidebarExpanded;
        Filter.Text = "";
        RenderTabs();
        _store.Save();
    }

    private void FilterChanged(object sender, TextChangedEventArgs e)
    {
        if (_ready) RenderTabs();
    }

    private void PauseChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Session.AutoPauseOnSwitch = AutoPause.IsOn;
        if (AutoPause.IsOn && _mpv?.CurrentTab != _active && _mpv != null)
        {
            _mpv.PauseWhenReady = true;
            if (_mpv.Player?.PlaybackState == Richasy.MpvKernel.Core.Enums.MpvPlayerState.Playing)
                _mpv.PlayPauseCommand.Execute(null);
        }

        _store.Save();
    }

    private void NewBrowse(object sender, RoutedEventArgs e) => Add(new());
    private void Resume(object sender, RoutedEventArgs e) => Activate(_active);

    private void CloseTabs(IEnumerable<SessionTab> targets)
    {
        Capture();
        var index = Tabs.IndexOf(_active);
        foreach (var item in targets.ToArray())
        {
            if (!Tabs.Remove(item)) continue;
            item.Playing = false;
            _closed.Push(item);
        }

        if (Tabs.Count == 0) Tabs.Add(new());
        if (!Tabs.Contains(_active)) Activate(Tabs[Math.Min(index, Tabs.Count - 1)]);
        else if (_mpv?.CurrentTab is { } player && !Tabs.Contains(player)) Activate(_active);
        else
        {
            RenderTabs();
            _store.Save();
        }
    }

    private void Reordered(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (!string.IsNullOrEmpty(Filter.Text)) return;
        var sorted = _fixed.Concat(_others).Select(g => (SessionTab)g.Tag).ToList();
        if (sorted.Count == Tabs.Count && sorted.Distinct().Count() == Tabs.Count)
        {
            Session.Tabs = sorted;
            _store.Save();
        }
    }

    private void RenderTabs()
    {
        var wide = Session.IsSidebarExpanded;
        Rail.Width = wide ? 256 : 56;
        Tools.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        FixedTabs.ItemsSource ??= _fixed;
        OtherTabs.ItemsSource ??= _others;
        FixedTabs.CanReorderItems = OtherTabs.CanReorderItems = string.IsNullOrEmpty(Filter.Text);
        _fixed.Clear();
        _others.Clear();
        _refresh.Clear();
        foreach (var t in Tabs.Where(t => (t.Title + " " + t.Subtitle).Contains(Filter.Text, StringComparison.OrdinalIgnoreCase)))
            (t.IsPinned ? _fixed : _others).Add(Card(t, wide));
        FixedTabs.Header = wide && _fixed.Count > 0 ? $"  置顶固定    {_fixed.Count}" : null;
        OtherTabs.Header = wide ? $"  播放与浏览标签    {_others.Count}" : null;
        FixedTabs.Visibility = _fixed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Grid Card(SessionTab t, bool wide)
    {
        var video = t.MediaSnapshot is { LiveId: null };
        var blue = new SolidColorBrush(Microsoft.UI.Colors.DeepSkyBlue);
        var grid = new Grid
        {
            Width = wide ? 228 : 44, Height = wide ? 54 : 40, Tag = t, CornerRadius = new(6),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(t == _active ? (byte)32 : (byte)0, 128, 160, 192)),
        };
        if (t == _active)
            grid.Children.Add(new Border { Width = 3, Height = 26, Background = blue, HorizontalAlignment = HorizontalAlignment.Left });
        var image = Picture(t);
        var thumb = new Grid
        {
            Width = wide ? 64 : 36, Height = wide ? 36 : 20.25, Margin = new(wide ? 8 : 5, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new(4),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(42, 70, 160, 210)),
        };
        if (image != null) thumb.Children.Add(new Image { Source = image, Stretch = Stretch.UniformToFill });
        else thumb.Children.Add(new FontIcon { Glyph = video ? "\uE768" : "\uE8A5", FontSize = 14 });
        var progress = new Border { Background = blue, Height = 2, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left };
        var badge = new TextBlock { FontSize = 10, Foreground = blue, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, Margin = new(2, 0, 0, 0) };
        thumb.Children.Add(progress);
        thumb.Children.Add(badge);
        grid.Children.Add(thumb);
        var title = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13, MaxLines = 1 };
        var sub = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 11, Opacity = .75, MaxLines = 1 };
        var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(80, 0, 3, 0), Spacing = 3 };
        lines.Children.Add(title);
        lines.Children.Add(sub);
        if (wide) grid.Children.Add(lines);
        var tip = new StackPanel { Width = 224, Spacing = 6 };
        if (image != null) tip.Children.Add(new Image { Source = image, Height = 126, Stretch = Stretch.UniformToFill });
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap };
        tip.Children.Add(summary);
        ToolTipService.SetToolTip(grid, tip);
        var menu = new MenuFlyout();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        grid.Children.Add(actions);
        Button ActionButton(string glyph, string label, Action run)
        {
            var button = new Button { Width = 25, Height = 30, MinWidth = 0, Padding = new(0), FontSize = 12, Content = glyph };
            ToolTipService.SetToolTip(button, label);
            button.Click += (_, _) => run();
            actions.Children.Add(button);
            return button;
        }

        void Menu(string label, Action run)
        {
            var item = new MenuFlyoutItem { Text = label };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }

        void Pin()
        {
            Tabs.Remove(t);
            t.IsPinned = !t.IsPinned;
            Tabs.Insert(t.IsPinned ? 0 : Tabs.Count(x => x.IsPinned), t);
            RenderTabs();
            _store.Save();
        }

        void Mute()
        {
            if (_mpv?.CurrentTab == t && _mpv.Client != null)
            {
                _mpv.ToggleMuteStateCommand.Execute(null);
                t.IsMuted = _mpv.IsMute;
            }
            else t.IsMuted = !t.IsMuted;
            RefreshCard(t);
            _store.Save();
        }

        void Play()
        {
            if (_mpv?.CurrentTab == t && _mpv.Player?.IsPlaybackInitialized == true && (t.Playing || t == _active))
                _mpv.PlayPauseCommand.Execute(null);
            else Activate(t);
        }

        void Copy()
        {
            var data = new DataPackage();
            data.SetText(t.MediaSnapshot switch
            {
                { VideoId: { } av } => "https://www.bilibili.com/video/" + (av.StartsWith("BV") ? av : "av" + av),
                { EpisodeId: { } ep } => "https://www.bilibili.com/bangumi/play/ep" + ep,
                { SeasonId: { } ss } => "https://www.bilibili.com/bangumi/play/ss" + ss,
                { LiveId: { } room } => "https://live.bilibili.com/" + room,
                _ when t.TabKind == TabKind.Article => "https://www.bilibili.com/read/cv" + t.Parameter,
                _ => t.Title,
            });
            Clipboard.SetContent(data);
        }

        var play = video ? ActionButton("▶", "播放/暂停", Play) : null;
        var mute = video ? ActionButton("♪", "静音/取消静音", Mute) : null;
        ActionButton("📌", t.IsPinned ? "取消置顶" : "置顶", Pin);
        ActionButton("×", "关闭", () => CloseTabs([t]));
        Menu(t.IsPinned ? "取消置顶" : "置顶", Pin);
        if (video) Menu("静音/取消静音", Mute);
        Menu("复制", Copy);
        Menu("关闭其他未置顶", () => CloseTabs(Tabs.Where(x => x != t && !x.IsPinned)));
        Menu("关闭下方", () => CloseTabs(Tabs.Skip(Tabs.IndexOf(t) + 1).Where(x => !x.IsPinned)));
        Menu("关闭", () => CloseTabs([t]));
        grid.ContextFlyout = menu;
        grid.PointerEntered += (_, _) =>
        {
            if (!wide) return;
            actions.Visibility = Visibility.Visible;
            lines.Margin = new(80, 0, actions.Children.Count * 25 + 3, 0);
        };
        grid.PointerExited += (_, _) =>
        {
            actions.Visibility = Visibility.Collapsed;
            lines.Margin = new(80, 0, 3, 0);
        };
        grid.Tapped += (_, e) =>
        {
            for (var child = e.OriginalSource as DependencyObject; child != null && child != grid; child = VisualTreeHelper.GetParent(child))
            {
                if (child is Button) return;
            }
            e.Handled = true;
            Activate(t);
        };
        _refresh[t.Id] = () =>
        {
            title.Text = t.Title;
            sub.Text = Detail(t);
            summary.Text = t.Title + "\n" + sub.Text;
            progress.Width = t.Duration > 0 ? thumb.Width * Math.Clamp(t.PositionSeconds / t.Duration, 0, 1) : 0;
            badge.Text = !wide ? "" : t.IsMuted ? "🔇" : t.Playing ? (Environment.TickCount64 / 350 % 2 == 0 ? "▂▆▄" : "▅▂▇") : "";
            if (play != null) play.Content = t.Playing ? "Ⅱ" : "▶";
            if (mute != null) mute.Content = t.IsMuted ? "🔇" : "♪";
        };
        RefreshCard(t);
        return grid;
    }
}
