namespace PadForge.Desktop.ViewModels;

public static class SpanishText
{
    public static string FormatConnectedControllers(int count) =>
        count switch
        {
            0 => "0 mandos conectados",
            1 => "1 mando conectado",
            _ => $"{count} mandos conectados"
        };

    public static string FormatRuleCount(int buttonCount, int triggerCount)
    {
        var buttons = buttonCount == 1 ? "1 botón" : $"{buttonCount} botones";
        var triggers = triggerCount == 1 ? "1 gatillo" : $"{triggerCount} gatillos";
        return $"{buttons} · {triggers}";
    }
}
