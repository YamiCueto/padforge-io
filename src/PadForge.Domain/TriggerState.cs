namespace PadForge.Domain;

public readonly record struct TriggerState(byte Left, byte Right)
{
    public static TriggerState Neutral => new(0, 0);
}
