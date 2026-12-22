namespace PadForge.Domain;

public sealed record TriggerMappingRule(
    TriggerSource Source,
    TriggerTarget Target,
    byte ActivationThreshold = 0);
