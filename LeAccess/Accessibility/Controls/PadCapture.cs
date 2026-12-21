namespace LeAccess.Accessibility.Controls;

internal enum CaptureStep { Wait, Cancel, Bind }

// Which pad input a capture takes this frame. A button that is the mod button on some pad cannot be bound, and
// pressing one cancels the capture: Back always, and L3 unless Back is the mod button on every pad.
internal static class PadCapture
{
    // The order decides when several inputs fire in one frame.
    private static readonly PadInput[] Order =
    {
        PadInput.FaceSouth, PadInput.FaceEast, PadInput.FaceWest, PadInput.FaceNorth,
        PadInput.LeftShoulder, PadInput.RightShoulder, PadInput.LeftTrigger, PadInput.RightTrigger,
        PadInput.DPadUp, PadInput.DPadDown, PadInput.DPadLeft, PadInput.DPadRight,
        PadInput.RightStickUp, PadInput.RightStickDown, PadInput.RightStickLeft, PadInput.RightStickRight,
        PadInput.RightStickPress, PadInput.LeftStickPress, PadInput.Start, PadInput.Back
    };

    internal static bool IsExcluded(PadInput input, ModifierChoice choice) =>
        input == PadInput.Back || input == PadInput.LeftStickPress && choice != ModifierChoice.Back;

    internal static (CaptureStep Step, PadInput Input) Decide(PadFrame pressed, ModifierChoice choice)
    {
        if (pressed.Has(PadInput.Back) || pressed.Has(PadInput.LeftStickPress) && IsExcluded(PadInput.LeftStickPress, choice))
            return (CaptureStep.Cancel, PadInput.None);
        foreach (var input in Order)
            if (pressed.Has(input)) return (CaptureStep.Bind, input);
        return (CaptureStep.Wait, PadInput.None);
    }
}
