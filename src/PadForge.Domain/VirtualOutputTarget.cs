namespace PadForge.Domain;

public sealed record VirtualOutputTarget(
    string TargetId,
    string DisplayName,
    bool IsPreviewOnly)
{
    public static VirtualOutputTarget Preview(string persistentKey) =>
        new($"virtual:{persistentKey}", "Xbox 360 Virtual (Vista previa)", true);
}
