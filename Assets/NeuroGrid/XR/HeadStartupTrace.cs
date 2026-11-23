using UnityEngine;
using UnityEngine.XR;

namespace NeuroGrid.XR
{
    // Startup-only sampling. Later manual overlay events get a separate, small budget.
    internal sealed class HeadStartupTrace
    {
        private const float WindowSeconds = 20f;
        private const float SampleInterval = 0.5f;
        private float started = -1f;
        private float nextSample;
        private int remaining = 64;
        private int overlayEvents = 8;
        private int previousState = -1;
        private int previousMask;

        internal bool TryRecordOverlayEvent()
        {
            if (overlayEvents == 0)
                return false;

            overlayEvents--;
            return true;
        }

        internal bool ShouldLog(bool loader, bool display, DesktopCameraFallback.HeadSample head, bool driver,
            bool xr, bool stereo, int mask, bool applied, bool force, bool overlay)
        {
            if (overlay)
                return true;

            float now = Time.realtimeSinceStartup;
            if (started < 0f)
                started = now;
            if (remaining == 0 || now - started > WindowSeconds)
                return false;

            var poseFlags = head.Flags & (InputTrackingState.Position | InputTrackingState.Rotation);
            int state = (loader ? 1 : 0) | (display ? 2 : 0) | (head.Detected ? 4 : 0) |
                (head.Valid ? 8 : 0) | (driver ? 16 : 0) | (xr ? 32 : 0) |
                (stereo ? 64 : 0) | (applied ? 128 : 0) | ((int)poseFlags << 8);
            if (!force && state == previousState && mask == previousMask && now < nextSample)
                return false;

            previousState = state;
            previousMask = mask;
            remaining--;
            nextSample = now + SampleInterval;
            return true;
        }
    }
}
