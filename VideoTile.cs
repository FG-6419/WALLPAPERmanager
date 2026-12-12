using System.Runtime.InteropServices;
using static WALLPAPERmanager.Native;

namespace WALLPAPERmanager;

/// <summary>
/// Ein schlankes natives Fenster hinter den Desktop-Symbolen, in das ein MFPlay-Player
/// genau ein Video rendert. Ein Monitor besteht aus einer oder mehreren Kacheln.
/// Welche Datei abgespielt wird, entscheidet die <see cref="TileGroup"/>.
/// </summary>
internal sealed class VideoTile : NativeWindow, IDisposable
{
    private const int WM_APP_READY = 0x8001;
    private const int WM_APP_ENDED = 0x8002;
    private const int WM_APP_FAILED = 0x8003;

    private readonly PlayerCallback _callback;
    private IMFPMediaPlayer? _player;
    private Rectangle _bounds;
    private ScaleMode _scale;
    private bool _hasVideo, _isPlaying, _paused;
    private bool _mute = true;
    private float _volume = 0.5f;

    public string? CurrentFile { get; private set; }
    public Size VideoSize { get; private set; }
    public int FailCount { get; set; }

    /// <summary>Video ist geladen und bereit (wird außerhalb des MFPlay-Callbacks ausgelöst).</summary>
    public event Action<VideoTile>? Ready;
    public event Action<VideoTile>? Ended;
    public event Action<VideoTile>? Failed;

    public VideoTile(Rectangle bounds, ScaleMode scale)
    {
        _bounds = bounds;
        _scale = scale;
        _callback = new PlayerCallback(OnPlayerEvent);
    }

    public bool Start()
    {
        var host = DesktopHost.Find();
        if (host.Parent == IntPtr.Zero) return false;

        var pt = new POINT { X = _bounds.X, Y = _bounds.Y };
        MapWindowPoints(IntPtr.Zero, host.Parent, ref pt, 1);

        CreateHandle(new CreateParams
        {
            Caption = "WALLPAPERmanager",
            Parent = host.Parent,
            Style = WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS | WS_CLIPCHILDREN,
            ExStyle = host.Layered ? WS_EX_LAYERED : 0,
            X = pt.X, Y = pt.Y, Width = _bounds.Width, Height = _bounds.Height,
        });
        if (Handle == IntPtr.Zero) return false;

        if (host.Layered)
            SetLayeredWindowAttributes(Handle, 0, 255, LWA_ALPHA);
        SetWindowPos(Handle, host.InsertAfter, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);

        CreatePlayer();
        return _player != null;
    }

    private void CreatePlayer()
    {
        MfPlayNative.MFPCreateMediaPlayer(null, false, 0, _callback, Handle, out var player);
        _player = player;
        _playerUsed = false;
        ApplyAudio();
    }

    private bool _playerUsed;

    // ------------------------------------------------------------ Steuerung

    /// <summary>Lädt eine Datei direkt vom Originalpfad. false, wenn sie nicht geöffnet werden kann.</summary>
    public bool Load(string path)
    {
        if (_player == null) return false;
        try
        {
            if (_playerUsed)
            {
                // Für jede neue Datei einen frischen Player: Ein wiederverwendeter MFPlay-Player
                // bleibt nach dem Ende eines Videos beim nächsten auf dem ersten Bild stehen.
                ShutdownPlayer();
                CreatePlayer();
                if (_player == null) return false;
            }
            _playerUsed = true;
            _player.CreateMediaItemFromURL(path, true, IntPtr.Zero, out var item);
            try { _player.SetMediaItem(item); }
            finally { Marshal.Release(item); }
            _isPlaying = false;
            CurrentFile = path;
            _rotated = VideoInfo.GetRotation(path) is 90 or 270;
            return true;   // weiter in MediaItemSet
        }
        catch (Exception ex)
        {
            Log.Write($"Nicht abspielbar: {path}: {ex.Message}");
            return false;
        }
    }

    /// <summary>Spielt das aktuelle Video von vorn (Endlosschleife).</summary>
    public void Restart()
    {
        _isPlaying = false;
        if (_paused || _player == null || !_hasVideo) return;   // startet beim Fortsetzen von vorn
        try { _player.Play(); _isPlaying = true; } catch { }
    }

    public void Clear()
    {
        try { _player?.ClearMediaItem(); } catch { }
        _hasVideo = false;
        CurrentFile = null;
        InvalidateRect(Handle, IntPtr.Zero, true);
    }

    public void SetPaused(bool paused)
    {
        _paused = paused;
        if (_player == null || !_hasVideo || _isPlaying == !paused) return;
        try
        {
            if (paused) _player.Pause(); else _player.Play();
            _isPlaying = !paused;
        }
        catch { }
    }

    public void SetAudio(bool mute, double volume)
    {
        _mute = mute;
        _volume = (float)Math.Clamp(volume, 0, 1);
        ApplyAudio();
    }

    public void SetScale(ScaleMode scale)
    {
        _scale = scale;
        ApplyScale();
    }

    public void SetBounds(Rectangle bounds)
    {
        _bounds = bounds;
        ApplyScale();
    }

    private bool CropMode => (_scale is ScaleMode.Fill or ScaleMode.Tile) && VideoSize.Width > 0 && VideoSize.Height > 0;

    /// <summary>
    /// Füllen/Kacheln bei gedrehten Handyvideos: Dort greift der Quell-Zuschnitt von MFPlay nicht
    /// (er wird vor der Drehung angewendet). Stattdessen wird das Fenster auf das Seitenverhältnis
    /// des Videos vergrößert und per Fensterregion auf die Kachelfläche beschnitten.
    /// Für alle anderen Videos bleibt das Fenster so groß wie die Kachel (spart Grafikspeicher).
    /// </summary>
    private void ApplyWindowLayout()
    {
        if (Handle == IntPtr.Zero) return;
        var win = _bounds;
        if (CropMode && _rotated)
        {
            double va = (double)VideoSize.Width / VideoSize.Height;
            double wa = (double)_bounds.Width / _bounds.Height;
            if (va > wa)
            {
                int w = (int)Math.Ceiling(_bounds.Height * va);
                win = new Rectangle(_bounds.X - (w - _bounds.Width) / 2, _bounds.Y, w, _bounds.Height);
            }
            else
            {
                int h = (int)Math.Ceiling(_bounds.Width / va);
                win = new Rectangle(_bounds.X, _bounds.Y - (h - _bounds.Height) / 2, _bounds.Width, h);
            }
        }

        var parent = GetParent(Handle);
        var pt = new POINT { X = win.X, Y = win.Y };
        MapWindowPoints(IntPtr.Zero, parent, ref pt, 1);
        SetWindowPos(Handle, IntPtr.Zero, pt.X, pt.Y, win.Width, win.Height, SWP_NOACTIVATE | SWP_NOZORDER);

        bool needRegion = win != _bounds;
        if (needRegion)
        {
            // Region in Fensterkoordinaten; das System übernimmt das Handle.
            var rgn = CreateRectRgn(_bounds.X - win.X, _bounds.Y - win.Y,
                _bounds.Right - win.X, _bounds.Bottom - win.Y);
            SetWindowRgn(Handle, rgn, true);
            _hasRegion = true;
        }
        else if (_hasRegion)
        {
            SetWindowRgn(Handle, IntPtr.Zero, true);
            _hasRegion = false;
        }
    }

    private bool _hasRegion;
    private bool _rotated;

    private void ApplyAudio()
    {
        if (_player == null) return;
        try { _player.SetMute(_mute); _player.SetVolume(_volume); } catch { }
    }

    private void ApplyScale()
    {
        ApplyWindowLayout();
        if (_player == null || !_hasVideo) return;
        try
        {
            var rect = new MFVideoNormalizedRect { left = 0, top = 0, right = 1, bottom = 1 };
            int mode = _scale == ScaleMode.Fit
                ? MfPlayNative.MFVideoARMode_PreservePicture
                : MfPlayNative.MFVideoARMode_None;

            if (CropMode && _rotated)
                mode = MfPlayNative.MFVideoARMode_PreservePicture;   // Fenster hat schon das Video-Seitenverhältnis
            else if (CropMode)
            {
                // Zuschneiden, damit die Kachel ohne schwarze Balken gefüllt ist.
                double va = (double)VideoSize.Width / VideoSize.Height;
                double wa = (double)_bounds.Width / _bounds.Height;
                if (va > wa)
                {
                    float f = (float)(wa / va);
                    rect.left = (1 - f) / 2; rect.right = 1 - rect.left;
                }
                else
                {
                    float f = (float)(va / wa);
                    rect.top = (1 - f) / 2; rect.bottom = 1 - rect.top;
                }
            }
            try { _player.SetBorderColor(0); } catch { }
            _player.SetVideoSourceRect(ref rect);
            _player.SetAspectRatioMode(mode);
            _player.UpdateVideo();
        }
        catch { }
    }

    private void ReadVideoSize()
    {
        VideoSize = Size.Empty;
        try
        {
            // Liefert das Seitenverhältnis wie dargestellt (Drehung von Handyvideos ist berücksichtigt).
            _player!.GetNativeVideoSize(out var size, out var ar);
            VideoSize = ar.cx > 0 && ar.cy > 0 ? new Size(ar.cx, ar.cy) : new Size(size.cx, size.cy);        }
        catch { }
    }

    // ------------------------------------------------------------ MFPlay-Ereignisse

    private void OnPlayerEvent(MfpEventType type, int hr)
    {
        if (_player == null) return;        switch (type)
        {
            case MfpEventType.MediaItemSet:
                if (hr < 0) { Post(WM_APP_FAILED); break; }
                _hasVideo = true;
                ReadVideoSize();
                ApplyScale();
                _isPlaying = false;
                if (!_paused) { _player.Play(); _isPlaying = true; }
                else _player.Pause();   // zeigt das erste Bild an
                Post(WM_APP_READY);
                break;

            case MfpEventType.Play:
                if (hr >= 0) FailCount = 0;
                break;

            case MfpEventType.PlaybackEnded:
                _isPlaying = false;
                Post(WM_APP_ENDED);   // nicht im Callback neue Medien laden
                break;

            case MfpEventType.Error:
                Log.Write($"MFPlay-Fehler 0x{hr:X8} bei {CurrentFile}");
                Post(WM_APP_FAILED);
                break;
        }
    }

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessageNative(IntPtr hWnd, int msg, IntPtr w, IntPtr l);
    private void Post(int msg) => PostMessageNative(Handle, msg, IntPtr.Zero, IntPtr.Zero);

    // ------------------------------------------------------------ Fensterprozedur

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_ERASEBKGND:
                m.Result = (IntPtr)1;
                return;

            case WM_PAINT:
                IntPtr ps = Marshal.AllocHGlobal(128);
                try
                {
                    IntPtr hdc = BeginPaint(Handle, ps);
                    bool drawn = false;
                    if (_hasVideo && _player != null)
                    {
                        try { _player.UpdateVideo(); drawn = true; } catch { }
                    }
                    if (!drawn)
                    {
                        GetClientRect(Handle, out var r);
                        FillRect(hdc, ref r, GetStockObject(4 /* BLACK_BRUSH */));
                    }
                    EndPaint(Handle, ps);
                }
                finally { Marshal.FreeHGlobal(ps); }
                return;

            case WM_SIZE:
                if (_hasVideo) { try { _player?.UpdateVideo(); } catch { } }
                break;

            case WM_APP_READY: Ready?.Invoke(this); return;
            case WM_APP_ENDED: Ended?.Invoke(this); return;
            case WM_APP_FAILED: FailCount++; Failed?.Invoke(this); return;

            case WM_DESTROY:
                // z. B. wenn der Explorer neu startet und unser Elternfenster verschwindet
                ShutdownPlayer();
                break;
        }
        base.WndProc(ref m);
    }

    private void ShutdownPlayer()
    {
        var p = _player;
        _player = null;
        _hasVideo = false;
        if (p == null) return;
        try { p.Shutdown(); } catch { }
        try { Marshal.ReleaseComObject(p); } catch { }
    }

    public void Dispose()
    {
        Ready = null; Ended = null; Failed = null;
        ShutdownPlayer();
        if (Handle != IntPtr.Zero) DestroyHandle();
    }

    [ComVisible(true)]
    private sealed class PlayerCallback : IMFPMediaPlayerCallback
    {
        private readonly Action<MfpEventType, int> _handler;
        public PlayerCallback(Action<MfpEventType, int> handler) => _handler = handler;

        public void OnMediaPlayerEvent(IntPtr header)
        {
            if (header == IntPtr.Zero) return;
            // MFP_EVENT_HEADER: { MFP_EVENT_TYPE eEventType; HRESULT hrEvent; ... }
            var type = (MfpEventType)Marshal.ReadInt32(header, 0);
            int hr = Marshal.ReadInt32(header, 4);
            try { _handler(type, hr); } catch { }
        }
    }
}
