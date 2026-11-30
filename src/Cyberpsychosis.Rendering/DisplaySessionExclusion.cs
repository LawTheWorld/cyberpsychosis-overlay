using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.UI;
using WinRT;

namespace Cyberpsychosis.Rendering;

internal static class DisplaySessionExclusion
{
    // IDisplayGraphicsCaptureSession is newer than our 22621 projection. Query the actual
    // session for its documented WinRT interface, retaining the existing minimum OS.
    private static readonly Guid InterfaceId = new("bb91f61b-218a-587d-8580-2701a74c0525");

    internal static unsafe bool TryApply(GraphicsCaptureSession session, WindowId[] windows)
    {
        if (windows.Length == 0) return false;
        var native = ((IWinRTObject)session).NativeObject;
        if (Marshal.QueryInterface(native.ThisPtr, in InterfaceId, out var display) < 0) return false;
        try
        {
            // The Windows.Graphics.winmd interface has two methods after IInspectable.
            var methods = *(nint**)display;
            var set = (delegate* unmanaged[Stdcall]<nint, nint, ulong*, int>)methods[6];
            var get = (delegate* unmanaged[Stdcall]<nint, nint*, int>)methods[7];
            var list = MarshalInterface<IEnumerable<WindowId>>.FromManaged(windows);
            try
            {
                ulong version;
                if (set(display, list, &version) < 0) return false;
            }
            finally { MarshalInterface<IEnumerable<WindowId>>.DisposeAbi(list); }

            nint result = 0;
            if (get(display, &result) < 0 || result == 0) return false;
            try
            {
                var applied = MarshalInterface<IReadOnlyList<WindowId>>.FromAbi(result);
                return windows.All(applied.Contains);
            }
            finally { Marshal.Release(result); }
        }
        finally { Marshal.Release(display); GC.KeepAlive(session); }
    }
}
