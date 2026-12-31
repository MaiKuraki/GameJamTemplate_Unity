using System;
using System.Reflection;
using UnityEngine;

namespace GameJam.Cheat.Runtime
{
    /// <summary>
    /// Optional bridge to CycloneGames.Utility's FPSCounter resolved through reflection so the Cheat
    /// assembly keeps compiling when the utility package is absent. Visibility is read from the live
    /// component on every page build rather than cached in UI state.
    /// </summary>
    internal static class FpsCounterBridge
    {
        private const string CounterTypeName =
            "CycloneGames.Utility.Runtime.FPSCounter, CycloneGames.Utility.Runtime";
        private const string CounterFallbackTypeName =
            "CycloneGames.Utility.Runtime.FPSCounter, Assembly-CSharp";

        private static readonly Type CounterType = ResolveCounterType();

        internal static bool IsAvailable => CounterType != null;

        internal static Component FindCounter()
        {
            if (CounterType == null)
            {
                return null;
            }

            try
            {
                UnityEngine.Object[] objects = FindAllIncludingInactive(CounterType);
                for (int index = 0; index < objects.Length; index++)
                {
                    if (objects[index] is Component component && component != null)
                    {
                        return component;
                    }
                }
            }
            catch (Exception)
            {
                // Optional diagnostic component: missing or unloaded means unavailable.
            }

            return null;
        }

        internal static bool TryGetVisible(Component counter, out bool visible)
        {
            visible = false;
            if (counter == null)
            {
                return false;
            }

            try
            {
                Type type = counter.GetType();
                PropertyInfo property = type.GetProperty(
                    "IsVisible",
                    BindingFlags.Public | BindingFlags.Instance);
                if (property != null
                    && property.CanRead
                    && property.PropertyType == typeof(bool))
                {
                    visible = (bool)property.GetValue(counter);
                    return true;
                }

                FieldInfo field = type.GetField(
                    "_isVisible",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                if (field != null && field.FieldType == typeof(bool))
                {
                    visible = (bool)field.GetValue(counter);
                    return true;
                }
            }
            catch (Exception)
            {
                // Optional diagnostic component: fall back to unchecked state.
            }

            return false;
        }

        internal static bool SetVisible(Component counter, bool visible)
        {
            if (counter == null)
            {
                return false;
            }

            try
            {
                Type type = counter.GetType();
                MethodInfo setter = type.GetMethod(
                    "SetVisible",
                    BindingFlags.Public | BindingFlags.Instance,
                    null,
                    new[] { typeof(bool) },
                    null);
                if (setter != null)
                {
                    setter.Invoke(counter, new object[] { visible });
                    return true;
                }

                PropertyInfo property = type.GetProperty(
                    "IsVisible",
                    BindingFlags.Public | BindingFlags.Instance);
                if (property != null
                    && property.CanWrite
                    && property.PropertyType == typeof(bool))
                {
                    property.SetValue(counter, visible);
                    return true;
                }

                FieldInfo field = type.GetField(
                    "_isVisible",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                if (field != null && field.FieldType == typeof(bool))
                {
                    field.SetValue(counter, visible);
                    return true;
                }
            }
            catch (Exception)
            {
                // Optional diagnostic component: keep the game running.
            }

            return false;
        }

        private static Type ResolveCounterType()
        {
            try
            {
                return Type.GetType(CounterTypeName)
                    ?? Type.GetType(CounterFallbackTypeName);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static UnityEngine.Object[] FindAllIncludingInactive(Type type)
        {
#if UNITY_6000_7_OR_NEWER
            return UnityEngine.Object.FindObjectsByType(type, FindObjectsInactive.Include);
#else
            return UnityEngine.Object.FindObjectsByType(type, FindObjectsInactive.Include, FindObjectsSortMode.None);
#endif
        }
    }
}
