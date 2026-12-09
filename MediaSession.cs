using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Amberpane;

public sealed class MediaState
{
    public bool HasSession;
    public bool IsPlaying;
    public string Title = "";
    public string Artist = "";
    public string Album = "";
    public string App = "";
    public TimeSpan Position;
    public TimeSpan Duration;
    public ImageSource? Art;
    public string TrackKey => Title + "\u0001" + Artist + "\u0001" + Album;
}

/// <summary>
/// Reads the system's active media session (SMTC) and drives the transport
/// controls. No second window, no audio capture: just what Windows already
/// exposes to the media overlay.
/// </summary>
public static class MediaSession
{
    private static GlobalSystemMediaTransportControlsSessionManager? _manager;
    private static string _artKey = "";
    private static ImageSource? _art;
    private static bool _artRequested;

    private static async Task<bool> EnsureManagerAsync()
    {
        if (_manager != null) return true;
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            return _manager != null;
        }
        catch (Exception ex) { Log.Write("SMTC manager: " + ex.Message); return false; }
    }

    public static async Task<MediaState> PollAsync()
    {
        var st = new MediaState();
        if (!await EnsureManagerAsync().ConfigureAwait(false)) return st;
        try
        {
            var session = _manager!.GetCurrentSession();
            if (session == null) { _artKey = ""; _art = null; return st; }

            st.HasSession = true;
            st.App = session.SourceAppUserModelId ?? "";
            var props = await session.TryGetMediaPropertiesAsync();
            if (props != null)
            {
                st.Title = props.Title ?? "";
                st.Artist = props.Artist ?? "";
                st.Album = props.AlbumTitle ?? "";
            }

            var info = session.GetPlaybackInfo();
            st.IsPlaying = info?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            try
            {
                var tl = session.GetTimelineProperties();
                if (tl != null)
                {
                    var pos = tl.Position;
                    if (st.IsPlaying && tl.LastUpdatedTime > DateTimeOffset.MinValue)
                    {
                        var drift = DateTimeOffset.Now - tl.LastUpdatedTime;
                        if (drift > TimeSpan.Zero && drift < TimeSpan.FromHours(1)) pos += drift;
                    }
                    st.Position = pos < TimeSpan.Zero ? TimeSpan.Zero : pos;
                    st.Duration = tl.EndTime > tl.StartTime ? tl.EndTime - tl.StartTime : TimeSpan.Zero;
                    if (st.Duration > TimeSpan.Zero && st.Position > st.Duration) st.Position = st.Duration;
                }
            }
            catch { }

            var key = st.TrackKey;
            if (props?.Thumbnail != null && key != _artKey)
            {
                _artKey = key;
                _art = null;
                _artRequested = false;
            }
            if (props?.Thumbnail != null && !_artRequested && _art == null)
            {
                _artRequested = true;
                try { _art = await ReadThumbAsync(props.Thumbnail); } catch { }
            }
            st.Art = _art;

            if (string.IsNullOrWhiteSpace(st.Title)) st.Title = "Now playing";
        }
        catch (Exception ex) { Log.Write("SMTC poll: " + ex.Message); }
        return st;
    }

    private static async Task<ImageSource?> ReadThumbAsync(IRandomAccessStreamReference r)
    {
        using var s = await r.OpenReadAsync();
        if (s == null || s.Size == 0 || s.Size > 8 * 1024 * 1024) return null;
        var bytes = new byte[s.Size];
        using var reader = new DataReader(s.GetInputStreamAt(0));
        await reader.LoadAsync((uint)s.Size);
        reader.ReadBytes(bytes);
        var bmp = new BitmapImage();
        using var ms = new MemoryStream(bytes);
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    public static async Task ToggleAsync()
    {
        try { if (await EnsureManagerAsync()) await _manager!.GetCurrentSession()?.TryTogglePlayPauseAsync()!; } catch { }
    }

    public static async Task NextAsync()
    {
        try { if (await EnsureManagerAsync()) await _manager!.GetCurrentSession()?.TrySkipNextAsync()!; } catch { }
    }

    public static async Task PrevAsync()
    {
        try { if (await EnsureManagerAsync()) await _manager!.GetCurrentSession()?.TrySkipPreviousAsync()!; } catch { }
    }
}
