namespace GameJam.Scene
{
    public enum ELoadingState
    {
        None,
        Loading,
        Loaded,
    }

    public readonly struct LoadingProgressData
    {
        public float Progress { get; }
        public string Message { get; }
        public ELoadingState State { get; }

        public LoadingProgressData(ELoadingState state, float progress, string message)
        {
            Progress = progress;
            Message = message ?? string.Empty;
            State = state;
        }
    }

    public readonly struct TransitionDisplayData
    {
        public float EnterTransitionDuration { get; }
        public float ExitTransitionDuration { get; }

        public TransitionDisplayData(float enterTransitionDuration, float exitTransitionDuration)
        {
            EnterTransitionDuration = enterTransitionDuration;
            ExitTransitionDuration = exitTransitionDuration;
        }
    }
}
