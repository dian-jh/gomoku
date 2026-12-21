using Microsoft.Win32.SafeHandles;

namespace Gomoku.Ai.Native;

/// <summary>
/// SafeHandle managing the lifetime of an opaque native <c>gomoku_engine_t*</c> instance.
/// </summary>
internal sealed class EngineSafeHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public EngineSafeHandle()
        : base(ownsHandle: true)
    {
    }

    protected override bool ReleaseHandle()
    {
        NativeMethods.Destroy(handle);
        return true;
    }
}
