using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using NPSMLib;

namespace Pomme;

internal enum PlayState { Unavailable, NoPlayer, Stopped, Paused, Playing }

internal enum MediaCommand { Previous, Toggle, Next, Seek }

/// <summary>Ce que le lecteur suivi joue, figé au moment de la lecture. Le HUD ne lit que ces instantanés.</summary>
internal sealed record NowPlaying
{
    public static readonly NowPlaying Empty = new() { State = PlayState.NoPlayer };

    public PlayState State { get; init; }
    public string Source { get; init; } = "";
    public bool IsApple { get; init; }
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Album { get; init; } = "";
    public TimeSpan Position { get; init; }
    public TimeSpan Duration { get; init; }
    /// <summary>Heure UTC à laquelle <see cref="Position"/> était juste.</summary>
    public DateTime PositionAt { get; init; }
    public double Rate { get; init; } = 1;
    public byte[]? Cover { get; init; }
    public int CoverVersion { get; init; }
    public bool CanPrevious { get; init; }
    public bool CanNext { get; init; }
    public bool CanToggle { get; init; }
    public bool CanSeek { get; init; }

    public bool HasTrack => State is PlayState.Playing or PlayState.Paused && (Title.Length > 0 || Artist.Length > 0);

    public string Key => $"{Source}\n{Title}\n{Artist}\n{Album}";

    /// <summary>Position actuelle : le lecteur ne la donne qu'à certains moments, elle avance entre deux.</summary>
    public TimeSpan PositionNow(DateTime utcNow)
    {
        var pos = Position;
        if (State == PlayState.Playing)
            pos += TimeSpan.FromTicks((long)((utcNow - PositionAt).Ticks * Rate));
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
        if (Duration > TimeSpan.Zero && pos > Duration) pos = Duration;
        return pos;
    }
}

/// <summary>
/// Suit les sessions multimédias de Windows (celles des touches multimédia et du panneau de volume) sur un fil
/// à part. Apple Music pour Windows y publie le titre, la pochette et la position. Tous les objets COM restent
/// sur ce fil : les commandes y sont envoyées par une file.
/// </summary>
internal sealed class MediaWatcher : IDisposable
{
    private readonly Func<bool> appleOnly;
    private readonly CancellationTokenSource stop = new();
    private readonly AutoResetEvent wake = new(false);
    private readonly ConcurrentQueue<(MediaCommand Command, TimeSpan Position)> commands = new();
    private readonly Thread thread;
    private volatile NowPlaying current = NowPlaying.Empty;

    // État propre au fil de lecture.
    private NowPlayingSessionManager? manager;
    private NowPlayingSession[] sessions = Array.Empty<NowPlayingSession>();
    private volatile bool sessionsDirty = true;
    private long nextSessionRead;
    private string? sourceId;
    private MediaPlaybackDataSource? source;
    private EventHandler<MediaPlaybackDataChangedArgs>? sourceHandler;
    private TimeSpan startTime;
    private string coverKey = "";
    private byte[]? cover;
    private int coverVersion;
    private int coverTries;
    private long nextCoverRead;
    private bool warned;

    internal MediaWatcher(Func<bool> appleOnly)
    {
        this.appleOnly = appleOnly;
        thread = new Thread(Run) { IsBackground = true, Name = "Pomme" };
        thread.Start();
    }

    internal NowPlaying Current => current;

    internal void Send(MediaCommand command, TimeSpan position = default)
    {
        commands.Enqueue((command, position));
        wake.Set();
    }

    /// <summary>La source suivie a changé dans les réglages : la liste des sessions est relue.</summary>
    internal void Refresh()
    {
        sessionsDirty = true;
        wake.Set();
    }

    public void Dispose()
    {
        stop.Cancel();
        wake.Set();
        thread.Join(2000);
        stop.Dispose();
        wake.Dispose();
    }

    private void Run()
    {
        var handles = new[] { stop.Token.WaitHandle, wake };
        while (!stop.IsCancellationRequested)
        {
            var delay = 500;
            try
            {
                if (manager == null) Connect();
                RunCommands();
                current = Read();
                warned = false;
            }
            catch (Exception ex) when (manager == null)
            {
                // Pas de lecteurs multimédias Windows (Wine, macOS, Linux) : on réessaie de loin en loin.
                if (!warned) Plugin.Log.Warning(ex, "Contrôles multimédias de Windows indisponibles.");
                warned = true;
                current = NowPlaying.Empty with { State = PlayState.Unavailable };
                delay = 30_000;
            }
            catch (Exception ex)
            {
                // Le lecteur s'est fermé entre deux lectures : on repart de la liste des sessions.
                if (!warned) Plugin.Log.Debug(ex, "Lecture des sessions interrompue.");
                warned = true;
                Detach();
                sessionsDirty = true;
                delay = 1000;
            }
            WaitHandle.WaitAny(handles, delay);
        }
        Detach();
    }

    private void Connect()
    {
        manager = new NowPlayingSessionManager();
        manager.SessionListChanged += (_, _) =>
        {
            sessionsDirty = true;
            wake.Set();
        };
        sessionsDirty = true;
    }

    private NowPlaying Read()
    {
        var now = Environment.TickCount64;
        if (sessionsDirty || now >= nextSessionRead)
        {
            sessionsDirty = false;
            nextSessionRead = now + 15_000;
            sessions = manager!.GetSessions() ?? Array.Empty<NowPlayingSession>();
        }

        var session = Pick();
        if (session == null)
        {
            Detach();
            return NowPlaying.Empty;
        }

        var id = session.SourceAppId ?? "";
        if (source == null || id != sourceId)
        {
            Detach();
            source = session.ActivateMediaPlaybackDataSource();
            sourceId = id;
            sourceHandler = (_, _) => wake.Set();
            try { source.MediaPlaybackDataChanged += sourceHandler; }
            catch { sourceHandler = null; }
        }
        var src = source!;

        var info = src.GetMediaPlaybackInfo();
        var media = src.GetMediaObjectInfo();
        var timeline = src.GetMediaTimelineProperties();
        var caps = info.PlaybackCaps;

        var previous = current;
        var state = info.PlaybackState switch
        {
            MediaPlaybackState.Playing => PlayState.Playing,
            MediaPlaybackState.Paused => PlayState.Paused,
            // Entre deux titres, le lecteur passe un instant par « en cours de changement » : l'état précédent est gardé.
            MediaPlaybackState.Changing or MediaPlaybackState.Opened when previous.State is PlayState.Playing or PlayState.Paused
                => previous.State,
            _ => PlayState.Stopped,
        };

        startTime = timeline.StartTime;
        var duration = timeline.EndTime - timeline.StartTime;
        var position = timeline.Position - timeline.StartTime;
        var utcNow = DateTime.UtcNow;
        var at = utcNow;
        try
        {
            var set = timeline.PositionSetFileTime.ToUniversalTime();
            if (set.Year > 2000 && set <= utcNow.AddSeconds(5)) at = set;
        }
        catch (ArgumentException) { }

        var title = media.Title ?? "";
        var artist = media.Artist ?? "";
        var album = media.AlbumTitle ?? "";
        (artist, album) = SplitArtist(artist, album);
        ReadCover(src, $"{id}\n{title}\n{artist}\n{album}", now);

        return new NowPlaying
        {
            State = state,
            Source = SourceName(id),
            IsApple = IsApple(id),
            Title = title.Trim(),
            Artist = artist.Trim(),
            Album = album.Trim(),
            Position = position < TimeSpan.Zero ? TimeSpan.Zero : position,
            Duration = duration > TimeSpan.Zero ? duration : TimeSpan.Zero,
            PositionAt = at,
            Rate = info.PlaybackRate > 0 ? info.PlaybackRate : 1,
            Cover = cover,
            CoverVersion = coverVersion,
            CanPrevious = caps.HasFlag(MediaPlaybackCapabilities.Previous),
            CanNext = caps.HasFlag(MediaPlaybackCapabilities.Next),
            CanToggle = caps.HasFlag(MediaPlaybackCapabilities.PlayPauseToggle) ||
                        caps.HasFlag(MediaPlaybackCapabilities.Play) || caps.HasFlag(MediaPlaybackCapabilities.Pause),
            CanSeek = caps.HasFlag(MediaPlaybackCapabilities.PlaybackPosition) && duration > TimeSpan.Zero,
        };
    }

    /// <summary>Apple Music (ou iTunes) en priorité ; sans le filtre, la session que Windows met en avant.</summary>
    private NowPlayingSession? Pick()
    {
        if (appleOnly())
        {
            var apple = sessions.Where(s => IsApple(SafeId(s))).ToList();
            return apple.FirstOrDefault();
        }
        NowPlayingSession? main = null;
        try { main = manager!.CurrentSession; }
        catch { /* pas de session mise en avant */ }
        return main ?? sessions.FirstOrDefault();
    }

    /// <summary>
    /// La pochette arrive parfois un peu après le titre, et l'ancienne peut encore être là au changement :
    /// elle est relue juste après le changement, puis à 1,5 s et 4 s.
    /// </summary>
    private void ReadCover(MediaPlaybackDataSource src, string key, long now)
    {
        if (key != coverKey)
        {
            coverKey = key;
            coverTries = 0;
            nextCoverRead = now;
            if (cover != null)
            {
                cover = null;
                coverVersion++;
            }
        }
        if (coverTries >= 3 || now < nextCoverRead) return;
        coverTries++;
        nextCoverRead = now + (coverTries == 1 ? 1500 : 2500);

        byte[]? bytes = null;
        try
        {
            using var stream = src.GetThumbnailStream();
            if (stream is { Length: > 0 })
            {
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                bytes = copy.ToArray();
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Pochette illisible.");
        }
        if (bytes == null || (cover != null && bytes.AsSpan().SequenceEqual(cover))) return;
        cover = bytes;
        coverVersion++;
    }

    private void RunCommands()
    {
        while (commands.TryDequeue(out var item))
        {
            var src = source;
            if (src == null) continue;
            try
            {
                switch (item.Command)
                {
                    case MediaCommand.Previous:
                        src.SendMediaPlaybackCommand(MediaPlaybackCommands.Previous);
                        break;
                    case MediaCommand.Next:
                        src.SendMediaPlaybackCommand(MediaPlaybackCommands.Next);
                        break;
                    case MediaCommand.Toggle:
                        var caps = src.GetMediaPlaybackInfo().PlaybackCaps;
                        if (caps.HasFlag(MediaPlaybackCapabilities.PlayPauseToggle))
                            src.SendMediaPlaybackCommand(MediaPlaybackCommands.PlayPauseToggle);
                        else
                            src.SendMediaPlaybackCommand(current.State == PlayState.Playing ? MediaPlaybackCommands.Pause : MediaPlaybackCommands.Play);
                        break;
                    case MediaCommand.Seek:
                        src.SendPlaybackPositionChangeRequest(startTime + item.Position);
                        break;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, "Commande de lecture refusée.");
            }
        }
    }

    private void Detach()
    {
        if (source != null && sourceHandler != null)
        {
            try { source.MediaPlaybackDataChanged -= sourceHandler; }
            catch { /* le lecteur est déjà fermé */ }
        }
        source = null;
        sourceHandler = null;
        sourceId = null;
    }

    /// <summary>
    /// Apple Music pour Windows range l'artiste et l'album dans un seul champ (l'artiste, un tiret long, puis l'album) et laisse le
    /// champ de l'album vide. Les deux sont séparés pour retrouver l'artiste seul.
    /// </summary>
    internal static (string Artist, string Album) SplitArtist(string artist, string album)
    {
        foreach (var separator in new[] { " \u2014 ", " \u2013 " })
        {
            var at = artist.LastIndexOf(separator, StringComparison.Ordinal);
            if (at <= 0) continue;
            var left = artist[..at].Trim();
            var right = artist[(at + separator.Length)..].Trim();
            if (album.Length == 0) return (left, right);
            if (string.Equals(right, album.Trim(), StringComparison.OrdinalIgnoreCase)) return (left, album);
        }
        return (artist, album);
    }

    private static string SafeId(NowPlayingSession session)
    {
        try { return session.SourceAppId ?? ""; }
        catch { return ""; }
    }

    internal static bool IsApple(string id) =>
        id.Contains("AppleMusic", StringComparison.OrdinalIgnoreCase) ||
        id.Contains("iTunes", StringComparison.OrdinalIgnoreCase);

    /// <summary>Nom lisible du lecteur à partir de son identifiant Windows.</summary>
    internal static string SourceName(string id)
    {
        if (id.Contains("AppleMusic", StringComparison.OrdinalIgnoreCase)) return "Apple Music";
        if (id.Contains("iTunes", StringComparison.OrdinalIgnoreCase)) return "iTunes";
        var name = id;
        var bang = name.IndexOf('!');
        if (bang >= 0) name = name[..bang];
        var underscore = name.LastIndexOf('_');
        if (underscore > 0) name = name[..underscore];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        var dot = name.LastIndexOf('.');
        if (dot >= 0 && dot < name.Length - 1) name = name[(dot + 1)..];
        return name.Length == 0 ? "Lecteur" : name;
    }
}
