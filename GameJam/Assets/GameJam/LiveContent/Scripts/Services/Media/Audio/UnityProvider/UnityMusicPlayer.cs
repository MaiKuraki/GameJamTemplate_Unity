using System;

namespace GameJam.Service.Media
{
    /// <summary>
    /// Placeholder music player. The template currently drives video only through Timeline;
    /// connect this to an audio backend when the game actually needs music playback.
    /// All methods are intentionally no-ops so the Timeline state machine stays valid.
    /// </summary>
    public sealed class UnityMusicPlayer : IUnityMusicPlayer, IDisposable
    {
        private bool _isDisposed;
        private Action _onPlaybackEnded;

        public event Action OnPlaybackEnded
        {
            add => _onPlaybackEnded += value;
            remove => _onPlaybackEnded -= value;
        }

        public bool IsAnyAudioInitialized { get; private set; }

        public void InitializeMusicPlayer(in string InAudioKey, bool bLoop = false) => IsAnyAudioInitialized = true;

        public void Play() { }
        public void Stop() { }
        public void Pause() { }
        public void Resume() { }
        public void SeekTime(long milliSeconds) { }
        public long GetPlaybackTimeMSec() => 0;
        public long GetMediaDurationMSec() => 0;

        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;
            _onPlaybackEnded = null;
            IsAnyAudioInitialized = false;
        }
    }
}
