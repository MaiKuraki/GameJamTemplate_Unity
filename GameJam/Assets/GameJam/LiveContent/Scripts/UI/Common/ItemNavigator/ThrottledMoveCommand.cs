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

            // Throttling must use unscaled time: timeScale is 0 while paused, so scaled time would move the menu
            // once and then block it.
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
