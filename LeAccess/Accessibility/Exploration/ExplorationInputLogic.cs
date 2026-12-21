using System;

namespace LeAccess.Accessibility.Exploration;

internal enum FlickDirection { None, Up, Down, Left, Right }

// Pure stick logic: no Unity or Rewired types so it can be unit tested.
internal static class StickFlick
{
    // Match D2R's deliberate half-travel gesture on Rewired's normalized axes.
    internal const float PushThreshold = 0.5f;

    // Only a push from neutral counts, and the dominant axis decides, so one flick yields one direction.
    internal static FlickDirection Detect(float x, float y, float previousX, float previousY)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(previousX) || !float.IsFinite(previousY))
            return FlickDirection.None;
        if (Math.Abs(previousX) >= PushThreshold || Math.Abs(previousY) >= PushThreshold)
            return FlickDirection.None;
        float ax = Math.Abs(x), ay = Math.Abs(y);
        if (Math.Max(ax, ay) < PushThreshold) return FlickDirection.None;
        if (ay >= ax) return y > 0 ? FlickDirection.Up : FlickDirection.Down;
        return x > 0 ? FlickDirection.Right : FlickDirection.Left;
    }
}

// How a guidance lock speaks and sounds: the beacon's pings (Cross), or the route trace's speech and countdown (R2).
internal enum GuidanceMode { Beacon, Trace }

internal enum TraceAction { Start, Retarget, SwitchToTrace, Cancel, Empty }

internal enum RepeatChoice { Entry, Stretch }

// What R2 does, from the selected entry's key (null when none), the locked key (null when none) and the lock's mode.
// Nothing selected is empty, as Circle says. The locked entry cancels in trace mode and switches to it from beacon mode.
internal static class TraceGuide
{
    internal static TraceAction Decide(string selectedKey, string lockedKey, GuidanceMode mode)
    {
        if (selectedKey == null) return TraceAction.Empty;
        if (selectedKey == lockedKey) return mode == GuidanceMode.Trace ? TraceAction.Cancel : TraceAction.SwitchToTrace;
        return lockedKey == null ? TraceAction.Start : TraceAction.Retarget;
    }

    // Circle: while trace speech is active for the current guidance it speaks the current stretch, else the entry.
    internal static RepeatChoice Repeat(bool locked, GuidanceMode mode, bool traceBeaconGuidance) =>
        locked && (mode == GuidanceMode.Trace || traceBeaconGuidance) ? RepeatChoice.Stretch : RepeatChoice.Entry;
}
