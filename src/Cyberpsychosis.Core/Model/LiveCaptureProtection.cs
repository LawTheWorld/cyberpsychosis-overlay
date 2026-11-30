namespace Cyberpsychosis.Core.Model;

public enum LiveCaptureProtection { Inactive, AllCapturers, PreferDisplaySessionFilter }

public static class LiveCapturePolicy
{
    public static LiveCaptureProtection Resolve(FrameSourceSettings source, bool shareEffects, bool pickedSource)
    {
        if (!source.WantsLiveCapture) return LiveCaptureProtection.Inactive;
        return shareEffects && !pickedSource
            ? LiveCaptureProtection.PreferDisplaySessionFilter
            : LiveCaptureProtection.AllCapturers;
    }
}
