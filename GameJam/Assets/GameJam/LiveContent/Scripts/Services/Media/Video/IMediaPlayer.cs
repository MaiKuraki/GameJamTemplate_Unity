using System;

namespace GameJam.Service.Media
{
    public interface IMediaPlayer
    {
        event Action OnPlaybackEnded;
        void Play();
        void Stop();
        void Pause();
        void Resume();
        long GetPlaybackTimeMSec();
        long GetMediaDurationMSec();
        void SeekTime(long milliSeconds);
    }
}