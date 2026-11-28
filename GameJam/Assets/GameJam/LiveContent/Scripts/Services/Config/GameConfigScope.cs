using System;
using CycloneGames.DataTable;

namespace GameJam.Services.Config
{
    /// <summary>
    /// A short-lived, immutable view over one config catalog.
    /// <see cref="DataTableCatalog"/> does not own the decoded tables, so disposal only invalidates
    /// this view; the underlying bytes are private copies owned by the Luban decoder.
    /// </summary>
    public sealed class GameConfigScope : IDisposable
    {
        private readonly DataTableCatalog _catalog;
        private bool _disposed;

        internal GameConfigScope(GameConfigScopeId scopeId, DataTableCatalog catalog)
        {
            ScopeId = scopeId;
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        }

        public GameConfigScopeId ScopeId { get; }

        public TTable Get<TTable>() where TTable : class
        {
            ThrowIfDisposed();
            return _catalog.Get<TTable>();
        }

        public bool TryGet<TTable>(out TTable table) where TTable : class
        {
            ThrowIfDisposed();
            return _catalog.TryGet(out table);
        }

        public void Dispose()
        {
            _disposed = true;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(GameConfigScope));
            }
        }
    }
}
