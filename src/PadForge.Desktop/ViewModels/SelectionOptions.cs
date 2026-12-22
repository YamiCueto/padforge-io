using PadForge.Domain;

namespace PadForge.Desktop.ViewModels;

public sealed record LayoutOption(ControllerLayoutId Id, string DisplayName)
{
    public override string ToString() => DisplayName;
}

public sealed record InputTargetOption(LogicalInput Input, string Label)
{
    public override string ToString() => Label;
}
