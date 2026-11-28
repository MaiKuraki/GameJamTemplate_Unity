using UnityEngine;
using CycloneGames.InputSystem.Runtime;

namespace GameJam.UI
{
    public class ThrottledMoveCommand : IMoveCommand, System.IDisposable
    {
        private readonly System.Action<Vector2> _action;
        private readonly double _throttleSeconds;
        private double _lastExecuteTime = double.NegativeInfinity;

        public ThrottledMoveCommand(System.Action<Vector2> action, int throttleMs)
        {
            _action = action;
            _throttleSeconds = throttleMs / 1000.0;
        }

        public void Execute(Vector2 direction)
        {
            if (direction.sqrMagnitude <= 0.25f)
            {
                return;
            }

            // UI 输入节流必须用 unscaled 时间：暂停时 timeScale 为 0，用缩放时间会让菜单动一次后再也动不了。
            double now = Time.unscaledTimeAsDouble;
            if (now - _lastExecuteTime < _throttleSeconds)
            {
                return;
            }

            _lastExecuteTime = now;
            _action(direction);
        }

        public void Dispose()
        {
        }
    }
}
