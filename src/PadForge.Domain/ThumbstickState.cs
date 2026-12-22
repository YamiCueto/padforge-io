namespace PadForge.Domain;

public readonly record struct ThumbstickState(short LeftX, short LeftY, short RightX, short RightY)
{
    public static ThumbstickState Neutral => new(0, 0, 0, 0);
}
