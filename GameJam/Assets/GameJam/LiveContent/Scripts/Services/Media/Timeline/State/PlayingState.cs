namespace GameJam.Service.Media
{
    public sealed class PlayingState : TimelineState
    {
        private const int AVSyncThresholdMs = 50;
        private const double AVSyncIntervalSeconds = 2.0;
        
        private double _timeSinceLastSync;
        private double _accumulatedTimeMs;

        public PlayingState(Timeline timeline) : base(timeline) { }

        public override void OnEnter()
        {
            _timeSinceLastSync = 0;
            _accumulatedTimeMs = Timeline.PlaybackTimeMSec;
            Timeline.ResetPlaybackEndedFlag();

            if (Timeline.PlaybackTimeMSec < 2)
                Timeline.RaiseStartedPlay();
            else
                Timeline.RaiseResumedPlay();
        }

        public override void OnExit() { }

        public override void OnUpdate()
        {
            if (Timeline.EnableAVSync && Timeline.UnityMusicPlayer != null)
            {
                long audioPlaybackTimeMsec = Timeline.UnityMusicPlayer.GetPlaybackTimeMSec();
                Timeline.SetPlaybackTimeMSec(audioPlaybackTimeMsec);

                _timeSinceLastSync += UnityEngine.Time.deltaTime;
                if (_timeSinceLastSync >= AVSyncIntervalSeconds)
                {
                    SyncVideoToAudio(audioPlaybackTimeMsec);
                    _timeSinceLastSync = 0;
                }
            }
            else
            {
                long currentTimeMs;
                if (Timeline.UnityVideoPlayer != null)
                {
                    currentTimeMs = Timeline.UnityVideoPlayer.GetPlaybackTimeMSec();
                }
                else
                {
                    // Independent time axis mode
                    _accumulatedTimeMs += UnityEngine.Time.deltaTime * 1000.0;
                    currentTimeMs = (long)_accumulatedTimeMs;

                    if (Timeline.MediaDurationMs > 0 && currentTimeMs >= Timeline.MediaDurationMs)
                    {
                        Timeline.RaisePlaybackEnded();
                    }
                }
                Timeline.SetPlaybackTimeMSec(currentTimeMs);
            }
        }

        private void SyncVideoToAudio(long audioPlaybackTimeMSec)
        {
            if (Timeline.UnityVideoPlayer == null) return;

            long videoPlaybackTimeMSec = Timeline.UnityVideoPlayer.GetPlaybackTimeMSec();
            long diff = audioPlaybackTimeMSec - videoPlaybackTimeMSec;
            
            if (diff > AVSyncThresholdMs || diff < -AVSyncThresholdMs)
            {
                Timeline.UnityVideoPlayer.SeekTime(audioPlaybackTimeMSec);
            }
        }
    }
}