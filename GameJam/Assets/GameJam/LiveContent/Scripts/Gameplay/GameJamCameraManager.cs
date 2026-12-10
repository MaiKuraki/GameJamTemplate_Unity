using CycloneGames.GameplayFramework.Runtime;
using CycloneGames.Logging;
using GameJam.Bootstrap;
using Unity.Cinemachine;
using UnityEngine;

namespace GameJam.Gameplay
{
    /// <summary>
    /// Syncs the framework's ViewTarget onto CinemachineCamera. The project has no CinemachineCameraOutput,
    /// so CameraPose never reaches Cinemachine; this only supplies the follow target.
    /// </summary>
    public class GameJamCameraManager : CameraManager
    {
        [SerializeField] private CinemachineCamera cinemachineCamera;

        protected override void Awake()
        {
            base.Awake();

            // GetComponentInChildren includes this object, covering both cases in one call.
            if (cinemachineCamera == null)
                cinemachineCamera = GetComponentInChildren<CinemachineCamera>(includeInactive: true);

            if (cinemachineCamera == null)
                GameJamLog.Channel.Warning("[GameJamCameraManager] 未找到 CinemachineCamera，相机不会跟随 ViewTarget。");
        }

        // The framework's only ViewTarget outlet: login, Possess, UnPossess and explicit switches all land here.
        public override void SetViewTarget(Transform NewTargetTF)
        {
            base.SetViewTarget(NewTargetTF);
            ApplyTrackingTarget(NewTargetTF);
        }

        protected override void OnWorldUnbound(EndPlayReason reason)
        {
            ApplyTrackingTarget(null);
            base.OnWorldUnbound(reason);
        }

        // Dropping the previous frame's state on a target change snaps the camera to the follow pose instead of
        // easing in from the origin.
        private void ApplyTrackingTarget(Transform target)
        {
            if (cinemachineCamera == null) return;

            Transform previous = cinemachineCamera.Target.TrackingTarget;
            cinemachineCamera.Target.TrackingTarget = target;

            if (target != null && target != previous) cinemachineCamera.PreviousStateIsValid = false;
        }
    }
}
