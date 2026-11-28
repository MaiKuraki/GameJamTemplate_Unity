using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using MackySoft.Navigathena;
using MackySoft.Navigathena.Transitions;
using MackySoft.Navigathena.SceneManagement;
using MackySoft.Navigathena.SceneManagement.Utilities;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.Logging;
using GameJam.Bootstrap;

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
            Message = message;
            State = state;
        }
    }
    public readonly struct TransitionDisplayData
    {
        public float EnterTransitionDuration { get; }
        public float ExitTransitionDuration { get; }
        public TransitionDisplayData(float EnterTransitionDuration, float ExitTransitionDuration)
        {
            this.EnterTransitionDuration = EnterTransitionDuration;
            this.ExitTransitionDuration = ExitTransitionDuration;
        }
    }
    public class SimpleTransitionDirector : ITransitionDirector
    {
        private readonly ISceneIdentifier m_SceneIdentifier;
        private readonly TransitionDisplayData transitionDisplayData;
        public SimpleTransitionDirector(ISceneIdentifier sceneIdentifier, TransitionDisplayData transitionDisplayData)
        {
            m_SceneIdentifier = sceneIdentifier;
            this.transitionDisplayData = transitionDisplayData;
        }

        public ITransitionHandle CreateHandle()
        {
            return new SimpleTransitionHandle(m_SceneIdentifier, transitionDisplayData);
        }

        sealed class SimpleTransitionHandle : ITransitionHandle, IProgress<IProgressDataStore>
        {
            private const string DEBUG_FLAG = "[SimpleTransitionHandle]";
            private readonly ISceneIdentifier m_SceneIdentifier;
            private MackySoft.Navigathena.SceneManagement.ISceneHandle m_SceneHandle;
            private SimpleTransitionDirectorBehaviour m_Director;
            private readonly TransitionDisplayData transitionDisplayData;

            public SimpleTransitionHandle(ISceneIdentifier sceneIdentifier, TransitionDisplayData transitionDisplayData)
            {
                m_SceneIdentifier = sceneIdentifier;
                this.transitionDisplayData = transitionDisplayData;
            }
            public async UniTask Start(CancellationToken cancellation = default)
            {
                try
                {
                    TransitionSceneLoad load = await TransitionSceneLoader.LoadAsync(
                        m_SceneIdentifier,
                        cancellation,
                        DEBUG_FLAG);

                    if (!load.Success)
                    {
                        // 降级：不带转场直接切换场景。
                        return;
                    }

                    if (!load.Scene.TryGetComponentInScene(out m_Director, true))
                    {
                        throw new InvalidOperationException($"{DEBUG_FLAG} Can not find {nameof(SimpleTransitionDirectorBehaviour)} in the Scene: {load.Scene.name}.");
                    }
                    
                    // Verify director is still valid after TryGetComponentInScene
                    if (!m_Director)
                    {
                        throw new InvalidOperationException($"{DEBUG_FLAG} Director became null immediately after TryGetComponentInScene");
                    }
                    
                    if (m_Director.gameObject == null)
                    {
                        throw new InvalidOperationException($"{DEBUG_FLAG} Director's gameObject is null after TryGetComponentInScene");
                    }
                    
                    m_Director.InitTransitionData(transitionDisplayData.EnterTransitionDuration, transitionDisplayData.ExitTransitionDuration);
                    m_SceneHandle = load.Handle;
                    
                    // Verify director is still valid before starting transition
                    if (!m_Director)
                    {
                        throw new InvalidOperationException($"{DEBUG_FLAG} Director became null after InitTransitionData");
                    }
                    
                    if (m_Director.gameObject == null)
                    {
                        throw new InvalidOperationException($"{DEBUG_FLAG} Director's gameObject became null after InitTransitionData");
                    }
                    
                    await m_Director.StartTransition(cancellation);
                    
                    // Verify director is still valid after StartTransition
                    if (!m_Director)
                    {
                        GameJamLog.Channel.Error($"{DEBUG_FLAG} Director became null after StartTransition completed");
                    }
                    else if (m_Director.gameObject == null)
                    {
                        GameJamLog.Channel.Error($"{DEBUG_FLAG} Director's gameObject became null after StartTransition completed");
                    }
                }
                catch (System.OperationCanceledException)
                {
                    // Cancellation is expected during scene transitions, but log it for debugging
                    GameJamLog.Channel.Warning($"{DEBUG_FLAG} Start() was canceled, m_Director is {(m_Director ? $"valid ({m_Director.gameObject?.name ?? "no name"})" : "null")}, m_SceneHandle is {(m_SceneHandle != null ? "set" : "null")}");
                    // Don't clear m_Director if it was set - this allows End() to potentially complete any partially started transition
                    throw;
                }
                catch (System.Exception ex)
                {
                    GameJamLog.Channel.Error($"{DEBUG_FLAG} Start() failed with exception: {ex.Message}\n{ex.StackTrace}");
                    // Only clear m_Director on unexpected errors that prevent proper initialization
                    // If m_Director was set but StartTransition was interrupted, keep it for End()
                    if (m_SceneHandle == null)
                    {
                        // Scene handle was never set, so initialization failed early - clear m_Director
                        GameJamLog.Channel.Warning($"{DEBUG_FLAG} Clearing m_Director because m_SceneHandle was never set");
                        m_Director = null;
                    }
                    else
                    {
                        GameJamLog.Channel.Warning($"{DEBUG_FLAG} Keeping m_Director for End() because m_SceneHandle was set (m_Director is {(m_Director ? "valid" : "null")})");
                    }
                    throw;
                }
            }

            public async UniTask End(CancellationToken cancellation = default)
            {
                // Ensure transition animation completes before scene unload
                // According to Navigathena lifecycle, End() is called in Phase 4 after OnInitialize,
                // at which point the transition scene should still be active
                // Use Unity's implicit null check (operator==) which correctly handles destroyed Unity objects
                if (m_Director)
                {
                    if (m_Director.gameObject == null)
                    {
                        GameJamLog.Channel.Warning($"{DEBUG_FLAG} End() called but m_Director.gameObject is null (object may be destroyed)");
                        m_Director = null;
                    }
                    else
                    {
                        try
                        {
                            await m_Director.EndTransition(cancellation);
                        }
                        catch (System.OperationCanceledException)
                        {
                            GameJamLog.Channel.Warning($"{DEBUG_FLAG} EndTransition was canceled");
                            throw;
                        }
                        catch (System.Exception ex)
                        {
                            // Animation may fail if object is destroyed during execution
                            // Log as error for debugging - this should not happen in normal flow
                            GameJamLog.Channel.Error($"{DEBUG_FLAG} EndTransition animation failed: {ex.Message}\n{ex.StackTrace}");
                        }
                    }
                }
                else
                {
                    // Director is null - this can happen if Start() was canceled before scene loading completed
                    // or if Start() failed early. Log as warning for debugging purposes.
                    GameJamLog.Channel.Warning($"{DEBUG_FLAG} EndTransition skipped: m_Director is null (Start() may not have completed successfully)");
                }
                m_Director = null;
                
                if (m_SceneHandle != null)
                {
                    try
                    {
                        await m_SceneHandle.Unload(cancellationToken: cancellation);
                    }
                    catch (System.OperationCanceledException)
                    {
                        throw;
                    }
                    catch (System.Exception ex)
                    {
                        GameJamLog.Channel.Warning($"{DEBUG_FLAG} Scene unload failed: {ex.Message}");
                    }
                }
                
            }

            public void Report(IProgressDataStore progressDataStore)
            {
                if (m_Director && progressDataStore.TryGetData(out LoadingProgressData myProgressData))
                {
                    if (myProgressData.Progress > 0.001f)
                    {
                        m_Director.SetPorgressGroupVisibility(true);
                    }

                    if (m_Director.ProgressText) m_Director.ProgressText.text = myProgressData.Progress.ToString("P1");
                    if (m_Director.MessageText) m_Director.MessageText.text = myProgressData.Message;
                    if (m_Director.ProgressSlider) m_Director.ProgressSlider.value = myProgressData.Progress;

                    if (myProgressData.State == ELoadingState.Loaded)
                    {
                        m_Director.SetPorgressGroupVisibility(false);
                        m_Director.SetSpinnerVisibility(false);
                    }
                }
            }
        }
    }
}