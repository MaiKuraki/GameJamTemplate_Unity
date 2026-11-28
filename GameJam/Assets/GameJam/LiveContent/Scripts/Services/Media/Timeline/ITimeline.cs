using System;

namespace GameJam.Service.Media
{
    public interface ITimeline
    {
        event Action OnPlaybackEnded;

        void Play();
        void Pause();
        void Stop();
        void Resume();
        ITimelineState State { get; }
    }
}