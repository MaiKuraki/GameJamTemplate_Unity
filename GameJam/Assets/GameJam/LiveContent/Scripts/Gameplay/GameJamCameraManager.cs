using CycloneGames.GameplayFramework.Runtime;
using CycloneGames.Logging;
using GameJam.Bootstrap;
using Unity.Cinemachine;
using UnityEngine;

namespace GameJam.Gameplay
{
    /// <summary>
    /// 项目相机管理器：把框架的 ViewTarget 同步给 CinemachineCamera。
    /// 项目没挂 CinemachineCameraOutput，CameraPose 到不了 Cinemachine，这里只补"相机跟谁"。
    /// </summary>
    public class GameJamCameraManager : CameraManager
    {
        [SerializeField] private CinemachineCamera cinemachineCamera;

        protected override void Awake()
        {
            base.Awake();

            // GetComponentInChildren 含自身，一次覆盖同物体和子物体。
            if (cinemachineCamera == null)
                cinemachineCamera = GetComponentInChildren<CinemachineCamera>(includeInactive: true);

            if (cinemachineCamera == null)
                GameJamLog.Channel.Warning("[GameJamCameraManager] 未找到 CinemachineCamera，相机不会跟随 ViewTarget。");
        }

        // 框架唯一的 ViewTarget 出口：登录初始化、Possess、UnPossess、显式切换都会走到这里。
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

        // 换目标时丢弃上一帧状态，让相机直接贴到跟随位，而不是从原点飘过来。
        private void ApplyTrackingTarget(Transform target)
        {
            if (cinemachineCamera == null) return;

            Transform previous = cinemachineCamera.Target.TrackingTarget;
            cinemachineCamera.Target.TrackingTarget = target;

            if (target != null && target != previous) cinemachineCamera.PreviousStateIsValid = false;
        }
    }
}
