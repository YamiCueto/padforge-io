namespace PadForge.Application.Services;

public static class SpanishText
{
    public static string FormatConnectedControllers(int count) =>
        count switch
        {
            0 => "0 mandos conectados",
            1 => "1 mando conectado",
            _ => $"{count} mandos conectados"
        };

    public static string FormatSimulatedControllers(int count) =>
        count switch
        {
            0 => "0 mandos simulados",
            1 => "1 mando simulado",
            _ => $"{count} mandos simulados"
        };

    public static string FormatRuleCount(int buttonCount, int triggerCount)
    {
        var buttons = buttonCount == 1 ? "1 botón" : $"{buttonCount} botones";
        var triggers = triggerCount == 1 ? "1 gatillo" : $"{triggerCount} gatillos";
        return $"{buttons} · {triggers}";
    }

    public static string FormatRoutes(int count) =>
        count == 1 ? "1 ruta" : $"{count} rutas";

    public static string FormatDevices(int count) =>
        count == 1 ? "1 dispositivo" : $"{count} dispositivos";

    public static string FormatFreeSlots(int count) =>
        count == 1 ? "1 slot libre" : $"{count} slots libres";

    public static string FormatVirtualControllers(int count) =>
        count == 1 ? "1 mando virtual" : $"{count} mandos virtuales";
}
