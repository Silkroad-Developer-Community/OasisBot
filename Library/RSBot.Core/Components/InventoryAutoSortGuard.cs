using System;
using System.Threading;

namespace RSBot.Core.Components;

/// <summary>
///     Temporarily suppresses automatic inventory sorting while equipment is being swapped.
/// </summary>
public static class InventoryAutoSortGuard
{
    private static int _suppressionDepth;

    public static bool IsSuppressed => Volatile.Read(ref _suppressionDepth) > 0;

    public static IDisposable Suppress()
    {
        Interlocked.Increment(ref _suppressionDepth);
        return new Scope();
    }

    private sealed class Scope : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            Interlocked.Decrement(ref _suppressionDepth);
        }
    }
}
