using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace GameJam.Service.Media
{
    /// <summary>
    /// Gameplay video playback, callback-based or async.
    /// </summary>
    public interface IUnityVideoPlayer : IMediaPlayer
    {
        RenderTexture CurrentVideoTexture { get; }
        RenderTexture PreviousFrameTexture { get; }

        /// <summary>
        /// Prepares on a standby player and swaps in once preparation succeeds.
        /// </summary>
        void InitializeVideoPlayer(in string videoUrl, bool bLoop = false, Action OnPrepared = null);

        UniTask InitializeVideoPlayerAsync(string videoUrl, bool bLoop = false, CancellationToken cancellationToken = default);

        void SetVolume(float volume);
    }
}