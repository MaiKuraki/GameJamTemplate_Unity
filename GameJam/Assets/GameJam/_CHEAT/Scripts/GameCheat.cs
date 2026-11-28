using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace GameJam.Cheat.Runtime
{
    /// <summary>
    /// Optional debug-command bridge. CycloneGames.Cheat is resolved entirely through reflection,
    /// so a build without that package still compiles and runs - only cheat commands become inert.
    /// In release builds the framework additionally gates dispatch behind ENABLE_CHEAT.
    /// </summary>
    public static class GameCheat
    {
        public const string Ping = "Debug_Ping";

        private const string RuntimeTypeName =
            "CycloneGames.Cheat.Runtime.CheatCommandRuntime, CycloneGames.Cheat.Runtime";

        private static object _runtime;
        private static MethodInfo _publish;

        public static bool IsAvailable => _runtime != null && _publish != null;

        public static void Initialize()
        {
            _runtime = null;
            _publish = null;

            Type type = Type.GetType(RuntimeTypeName);
            if (type == null)
            {
                return; // Package absent: cheat silently disabled, no error.
            }

            try
            {
                // PublishAsync(string commandId, Router router = null)
                _publish = type
                    .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .FirstOrDefault(method =>
                        method.Name == "PublishAsync" &&
                        method.GetParameters().Length == 2 &&
                        method.GetParameters()[0].ParameterType == typeof(string));

                if (_publish != null)
                {
                    _runtime = Activator.CreateInstance(type);
                }
            }
            catch (Exception)
            {
                _runtime = null;
                _publish = null;
            }
        }

        /// <summary>
        /// Always leaves a visible trace in the Console, then forwards to the framework when present.
        /// </summary>
        public static void Publish(string commandId)
        {
            Debug.Log($"[Cheat] {commandId}");

            if (!IsAvailable)
            {
                return;
            }

            try
            {
                _publish.Invoke(_runtime, new object[] { commandId, null });
            }
            catch (Exception)
            {
                // Optional package failed at runtime: ignore, the game keeps running.
            }
        }

        public static void Shutdown()
        {
            if (_runtime is IDisposable disposable)
            {
                try
                {
                    disposable.Dispose();
                }
                catch (Exception)
                {
                    // Best-effort teardown of an optional package.
                }
            }

            _runtime = null;
            _publish = null;
        }
    }
}
