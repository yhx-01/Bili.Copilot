// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models;
using Richasy.BiliKernel.Models.Media;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BiliCopilot.UI.ViewModels.Core;

internal enum TabKind { Browse, Player, Article }

internal sealed class TabMedia
{
    public string? VideoId { get; set; }
    public string? SeasonId { get; set; }
    public string? EpisodeId { get; set; }
    public string? PartId { get; set; }
    public string? LiveId { get; set; }

    public MediaSnapshot Rebuild(string title)
    {
        MediaIdentifier Identifier(string id) => new(id, title, default);
        return VideoId is not null
            ? new MediaSnapshot(new VideoInformation(Identifier(VideoId), default))
            : new MediaSnapshot(SeasonId is null ? null : new SeasonInformation(Identifier(SeasonId)),
                EpisodeId is null ? null : new EpisodeInformation(Identifier(EpisodeId)));
    }
}

internal sealed class SessionTab
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public TabKind TabKind { get; set; }
    public string Title { get; set; } = "流行";
    public string Subtitle { get; set; } = "浏览";
    public string? CoverUrl { get; set; }
    public bool IsPinned { get; set; }
    public string Route { get; set; } = "PopularPage";
    public string? Parameter { get; set; }
    public TabMedia? MediaSnapshot { get; set; }
    public double PositionSeconds { get; set; }
    public double Duration { get; set; }
    public bool IsMuted { get; set; }
    public double PlaybackRate { get; set; } = 1;
    public bool IsDanmakuEnabled { get; set; } = true;
    [JsonIgnore] public MediaSnapshot? Source { get; set; }
    [JsonIgnore] public bool Playing { get; set; }
}

internal sealed class PersistedTabsSession
{
    public List<SessionTab> Tabs { get; set; } = [];
    public Guid ActiveTabId { get; set; }
    public double SidebarWidth { get; set; } = 256;
    public bool IsSidebarExpanded { get; set; } = true;
    public bool AutoPauseOnSwitch { get; set; } = true;
}

// Serialize immutable bytes on the UI thread. Only the newest queued write may replace the file.
internal sealed class TabStore
{
    private readonly object _gate = new();
    private readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private string? _path;
    private int _revision;

    public TabStore() => _delay.Tick += (_, _) => Save(true);

    public PersistedTabsSession Session { get; private set; } = new();

    public void Load(string account)
    {
        try
        {
            var folder = Microsoft.Windows.Storage.ApplicationData.GetDefault().LocalFolder.Path;
            _path = Path.Combine(folder, $"tabs_session_{account}.json");
            if (File.Exists(_path))
            {
                var data = JsonSerializer.Deserialize(File.ReadAllBytes(_path), GlobalSerializeContext.Default.PersistedTabsSession);
                if (data?.Tabs is { Count: > 0 } tabs && tabs.All(t => t != null && t.Id != Guid.Empty
                    && (t.TabKind != TabKind.Article || !string.IsNullOrWhiteSpace(t.Parameter))
                    && t.Title != null && t.Subtitle != null && t.Route != null && Enum.IsDefined(t.TabKind)
                    && t.Duration is >= 0 and < 100000000 && t.PositionSeconds is >= 0 and < 100000000
                    && t.PlaybackRate is >= 0.1 and <= 10
                    && (t.TabKind != TabKind.Player || (t.MediaSnapshot?.VideoId ?? t.MediaSnapshot?.EpisodeId
                        ?? t.MediaSnapshot?.SeasonId ?? t.MediaSnapshot?.LiveId) is { Length: > 0 }))
                    && tabs.Select(t => t.Id).Distinct().Count() == tabs.Count)
                {
                    Session = data;
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }

        if (Session.Tabs.Count == 0)
        {
            Session.Tabs.Add(new());
        }
    }

    public void Save(bool immediate = false, bool flush = false)
    {
        _delay.Stop();
        if (_path is not { } path)
        {
            return;
        }

        if (!immediate && !flush)
        {
            _delay.Start();
            return;
        }

        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(Session, GlobalSerializeContext.Default.PersistedTabsSession);
            var version = System.Threading.Interlocked.Increment(ref _revision);
            void Write()
            {
                lock (_gate)
                {
                    if (version != _revision)
                    {
                        return;
                    }

                    try
                    {
                        File.WriteAllBytes(path + ".tmp", bytes);
                        File.Move(path + ".tmp", path, true);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine(ex);
                    }
                }
            }

            if (flush)
            {
                Write();
            }
            else
            {
                _ = Task.Run(Write);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }
}
