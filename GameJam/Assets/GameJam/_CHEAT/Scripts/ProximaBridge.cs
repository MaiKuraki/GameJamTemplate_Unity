using System;
using System.Reflection;
using UnityEngine;

namespace GameJam.Cheat.Runtime
{
    /// <summary>
    /// Optional bridge to the commercial Proxima remote-debug package. Every Proxima type is resolved by
    /// reflection, so an open-source build without com.virtualmaker.proxima compiles and runs unchanged:
    /// IsAvailable stays false and the debug page is never registered. To drop the dependency, remove the
    /// manifest entry and the package folder; no C# change is required.
    /// </summary>
    public static class ProximaBridge
    {
        private const string InspectorTypeName = "Proxima.ProximaInspector, Proxima";
        private const string ConnectUITypeName = "Proxima.ProximaConnectUI, Proxima";
        private const string StatusUITypeName = "Proxima.ProximaStatusUI, Proxima";
        private const string ConnectUIResourcePath = "Proxima/ProximaConnectUI";
        private const string DefaultPassword = "debug";

        private static Type _inspectorType = Type.GetType(InspectorTypeName);
        private static Type _connectUIType = Type.GetType(ConnectUITypeName);
        private static Type _statusUIType = Type.GetType(StatusUITypeName);
        private static Component _connectUIInstance;

        public static bool IsAvailable => _inspectorType != null;

        /// <summary>Finds or creates the inspector component. Returns null when Proxima is absent.</summary>
        public static Component GetOrCreateInspector()
        {
            if (!IsAvailable) return null;

            try
            {
                UnityEngine.Object[] existing = FindAllIncludingInactive(_inspectorType);
                if (existing.Length > 0) return existing[0] as Component;

                var go = new GameObject("ProximaInspector");
                go.SetActive(false);
                Component inspector = go.AddComponent(_inspectorType);
                SetMember(inspector, "DisplayName", Application.productName);
                SetMember(inspector, "Password", DefaultPassword);
                SetMember(inspector, "StartOnEnable", false);
                SetMember(inspector, "InstantiateStatusUI", false);
                SetMember(inspector, "InstantiateConnectUI", false);
                go.SetActive(true);
                UnityEngine.Object.DontDestroyOnLoad(go);
                return inspector;
            }
            catch (Exception)
            {
                return null;
            }
        }

        // 6000.7 deprecated the FindObjectsSortMode overloads in favour of unordered lookups; earlier
        // editors only expose the sorted form.
        private static UnityEngine.Object[] FindAllIncludingInactive(Type type)
        {
#if UNITY_6000_7_OR_NEWER
            return UnityEngine.Object.FindObjectsByType(type, FindObjectsInactive.Include);
#else
            return UnityEngine.Object.FindObjectsByType(type, FindObjectsInactive.Include, FindObjectsSortMode.None);
#endif
        }

        public static void StartServer(Component inspector)
        {
            if (!IsAvailable || inspector == null) return;

            try
            {
                object status = GetMember(inspector, "Status");
                if (status != null && Equals(GetMember(status, "IsRunning"), true)) return;

                if (string.IsNullOrEmpty(GetMember(inspector, "Password") as string))
                {
                    SetMember(inspector, "Password", DefaultPassword);
                }

                Invoke(inspector, "Run");
            }
            catch (Exception)
            {
                // Optional package unavailable: the feature stays disabled.
            }
        }

        public static void StopServer(Component inspector)
        {
            if (!IsAvailable || inspector == null) return;
            try { Invoke(inspector, "Stop"); }
            catch (Exception) { }
        }

        public static bool IsListening(Component inspector)
        {
            if (!IsAvailable || inspector == null) return false;
            try
            {
                object status = GetMember(inspector, "Status");
                return Equals(GetMember(status, "Listening"), true);
            }
            catch (Exception) { return false; }
        }

        public static string GetConnectInfo(Component inspector)
        {
            if (!IsAvailable || inspector == null) return null;
            try
            {
                object status = GetMember(inspector, "Status");
                return GetMember(status, "ConnectInfo") as string;
            }
            catch (Exception) { return null; }
        }

        public static void ToggleConnectUI(Component inspector)
        {
            if (!IsAvailable || inspector == null) return;

            try
            {
                if (_connectUIInstance != null)
                {
                    Invoke(_connectUIInstance, "TogglePanel");
                    return;
                }

                if (_connectUIType == null) return;
                GameObject prefab = Resources.Load<GameObject>(ConnectUIResourcePath);
                if (prefab == null) return;

                bool wasActive = prefab.activeSelf;
                prefab.SetActive(false);

                GameObject instance = UnityEngine.Object.Instantiate(prefab);
                _connectUIInstance = instance.GetComponent(_connectUIType) as Component;
                if (_connectUIInstance != null)
                {
                    SetMember(_connectUIInstance, "ProximaInspector", inspector);
                }

                if (_statusUIType != null)
                {
                    Component statusUI = instance.GetComponent(_statusUIType) as Component;
                    if (statusUI != null) SetMember(statusUI, "ProximaInspector", inspector);
                }

                instance.SetActive(true);
                prefab.SetActive(wasActive);
                UnityEngine.Object.DontDestroyOnLoad(instance);
            }
            catch (Exception)
            {
            }
        }

        public static void CloseConnectUI()
        {
            if (_connectUIInstance == null) return;
            try { UnityEngine.Object.Destroy(_connectUIInstance.gameObject); }
            catch (Exception) { }
            _connectUIInstance = null;
        }

        private static object GetMember(object target, string name)
        {
            if (target == null) return null;
            Type type = target.GetType();
            PropertyInfo property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property != null) return property.GetValue(target);
            FieldInfo field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            return field?.GetValue(target);
        }

        private static void SetMember(object target, string name, object value)
        {
            if (target == null) return;
            Type type = target.GetType();
            PropertyInfo property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property != null && property.CanWrite)
            {
                property.SetValue(target, value);
                return;
            }

            FieldInfo field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (field != null) field.SetValue(target, value);
        }

        private static void Invoke(object target, string method)
        {
            target?.GetType()
                .GetMethod(method, BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)
                ?.Invoke(target, null);
        }
    }
}
