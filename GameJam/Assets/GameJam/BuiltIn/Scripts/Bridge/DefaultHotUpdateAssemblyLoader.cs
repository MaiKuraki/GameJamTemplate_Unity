using System;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace GameJam.Bridge
{
    public sealed class DefaultHotUpdateAssemblyLoader : IHotUpdateAssemblyLoader
    {
        public UniTask<Assembly> LoadAsync(string assemblyName, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(assemblyName))
                throw new ArgumentException("Assembly name must not be empty.", nameof(assemblyName));

            cancellationToken.ThrowIfCancellationRequested();
            foreach (Assembly loaded in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (string.Equals(loaded.GetName().Name, assemblyName, StringComparison.Ordinal))
                    return UniTask.FromResult(loaded);
            }

            return UniTask.FromResult(Assembly.Load(new AssemblyName(assemblyName)));
        }
    }
}
