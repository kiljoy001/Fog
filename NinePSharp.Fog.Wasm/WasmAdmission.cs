namespace NinePSharp.Fog.Wasm;

// The number of WASM guests that may run at once. A guest that finds no slot waits, holding its
// process but no kernel task, until one ends.
internal sealed class WasmAdmission(int limit)
{
    private readonly SemaphoreSlim slots = new(limit, limit);

    public async ValueTask<IDisposable> EnterAsync()
    {
        await slots.WaitAsync();
        return new Slot(this);
    }

    private void Release() => slots.Release();

    private sealed class Slot(WasmAdmission admission) : IDisposable
    {
        public void Dispose() => admission.Release();
    }
}
