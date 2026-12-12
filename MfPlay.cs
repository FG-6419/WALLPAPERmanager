using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

// Minimale Interop für MFPlay (Media Foundation, mfplay.dll).
// MFPlay rendert über den Enhanced Video Renderer direkt in ein Fenster und nutzt
// die Hardware-Videodekodierung (DXVA) der Grafikkarte -> sehr geringe CPU-Last.

internal enum MfpEventType
{
    Play = 0, Pause = 1, Stop = 2, PositionSet = 3, RateSet = 4, MediaItemCreated = 5,
    MediaItemSet = 6, FrameStep = 7, MediaItemCleared = 8, MF = 9, Error = 10, PlaybackEnded = 11,
}

[StructLayout(LayoutKind.Sequential)]
internal struct SIZE { public int cx, cy; }

[StructLayout(LayoutKind.Sequential)]
internal struct MFVideoNormalizedRect { public float left, top, right, bottom; }

[ComImport, Guid("766C8FFB-5FDB-4fea-A28D-B912996F51BD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFPMediaPlayerCallback
{
    [PreserveSig] void OnMediaPlayerEvent(IntPtr pEventHeader);
}

[ComImport, Guid("A714590A-58AF-430a-85BF-44F5EC838D85"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFPMediaPlayer
{
    void Play();
    void Pause();
    void Stop();
    void FrameStep();
    void SetPosition(ref Guid guidPositionType, IntPtr pvPositionValue);
    void GetPosition(ref Guid guidPositionType, IntPtr pvPositionValue);
    void GetDuration(ref Guid guidPositionType, IntPtr pvDurationValue);
    void SetRate(float flRate);
    void GetRate(out float pflRate);
    void GetSupportedRates([MarshalAs(UnmanagedType.Bool)] bool fForward, out float slowest, out float fastest);
    void GetState(out int state);
    void CreateMediaItemFromURL([MarshalAs(UnmanagedType.LPWStr)] string url,
        [MarshalAs(UnmanagedType.Bool)] bool fSync, IntPtr dwUserData, out IntPtr ppMediaItem);
    void CreateMediaItemFromObject(IntPtr pIUnknownObj, [MarshalAs(UnmanagedType.Bool)] bool fSync,
        IntPtr dwUserData, out IntPtr ppMediaItem);
    void SetMediaItem(IntPtr pIMFPMediaItem);
    void ClearMediaItem();
    void GetMediaItem(out IntPtr ppIMFPMediaItem);
    void GetVolume(out float pflVolume);
    void SetVolume(float flVolume);
    void GetBalance(out float pflBalance);
    void SetBalance(float flBalance);
    void GetMute([MarshalAs(UnmanagedType.Bool)] out bool pfMute);
    void SetMute([MarshalAs(UnmanagedType.Bool)] bool fMute);
    void GetNativeVideoSize(out SIZE pszVideo, out SIZE pszARVideo);
    void GetIdealVideoSize(out SIZE pszMin, out SIZE pszMax);
    void SetVideoSourceRect(ref MFVideoNormalizedRect pnrcSource);
    void GetVideoSourceRect(out MFVideoNormalizedRect pnrcSource);
    void SetAspectRatioMode(int dwAspectRatioMode);
    void GetAspectRatioMode(out int pdwAspectRatioMode);
    void GetVideoWindow(out IntPtr phwndVideo);
    void UpdateVideo();
    void SetBorderColor(int clr);
    void GetBorderColor(out int pClr);
    void InsertEffect(IntPtr pEffect, [MarshalAs(UnmanagedType.Bool)] bool fOptional);
    void RemoveEffect(IntPtr pEffect);
    void RemoveAllEffects();
    void Shutdown();
}

internal static class MfPlayNative
{
    public const int MFVideoARMode_None = 0;
    public const int MFVideoARMode_PreservePicture = 1;

    [DllImport("mfplay.dll", ExactSpelling = true, PreserveSig = false)]
    public static extern void MFPCreateMediaPlayer(
        [MarshalAs(UnmanagedType.LPWStr)] string? pwszURL,
        [MarshalAs(UnmanagedType.Bool)] bool fStartPlayback,
        int creationOptions,
        IMFPMediaPlayerCallback? pCallback,
        IntPtr hWnd,
        out IMFPMediaPlayer ppMediaPlayer);
}
