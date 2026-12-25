namespace PadForge.Application.Models;

public enum OperationalMode
{
    Stopped = 0,
    Preview = 1,
    Starting = 2,
    RoutingExperimental = 3,
    IsolationPending = 4,
    IsolationApplied = 5,
    GameModeActive = 6,
    Stopping = 7,
    EmergencyStopped = 8,
    RecoveryRequired = 9,
    Faulted = 10,
    SupervisedDiagnosticActive = 11,
    ActivationBlockedInconclusive = 12
}

public enum OperationalTone
{
    Neutral = 0,
    Accent = 1,
    Success = 2,
    Warning = 3,
    Error = 4
}

public sealed record OperationalStatusInfo(
    OperationalMode Mode,
    string Title,
    string Description,
    OperationalTone Tone)
{
    public static OperationalStatusInfo For(OperationalMode mode) =>
        mode switch
        {
            OperationalMode.Preview => new(mode, "VISTA PREVIA ACTIVA", "Los cambios se muestran de forma simulada.", OperationalTone.Accent),
            OperationalMode.Starting => new(mode, "INICIANDO", "Preparando captura y rutas de remapeo.", OperationalTone.Accent),
            OperationalMode.RoutingExperimental => new(mode, "ENRUTAMIENTO EXPERIMENTAL", "Los mandos físicos y virtuales pueden producir entradas duplicadas.", OperationalTone.Warning),
            OperationalMode.IsolationPending => new(mode, "VERIFICANDO AISLAMIENTO", "Comprobando disponibilidad de los mandos.", OperationalTone.Warning),
            OperationalMode.IsolationApplied => new(mode, "AISLAMIENTO CONFIGURADO", "HidHide aplicado. Pendiente verificación externa y prueba física.", OperationalTone.Warning),
            OperationalMode.GameModeActive => new(mode, "MODO JUEGO ACTIVO", "Remapeo activo y aislamiento verificado.", OperationalTone.Success),
            OperationalMode.SupervisedDiagnosticActive => new(mode, "DIAGNÓSTICO SUPERVISADO", "Aislamiento de acceso OK; enumeración RawInput pendiente de verificación.", OperationalTone.Warning),
            OperationalMode.ActivationBlockedInconclusive => new(mode, "VERIFICACIÓN INCONCLUSA", "Acceso externo bloqueado; enumeración RawInput visible. Puedes reintentar en Diagnóstico supervisado.", OperationalTone.Warning),
            OperationalMode.Stopping => new(mode, "DETENIENDO", "Neutralizando salidas y liberando dispositivos.", OperationalTone.Neutral),
            OperationalMode.EmergencyStopped => new(mode, "PARADA DE EMERGENCIA", "Remapeo detenido y salidas neutralizadas.", OperationalTone.Error),
            OperationalMode.RecoveryRequired => new(mode, "RECUPERACIÓN NECESARIA", "No se pudo restaurar completamente el estado inicial.", OperationalTone.Error),
            OperationalMode.Faulted => new(mode, "ERROR DEL MOTOR", "Revisa Diagnóstico antes de reintentar.", OperationalTone.Error),
            _ => new(OperationalMode.Stopped, "MOTOR DETENIDO", "Sin enrutamiento activo.", OperationalTone.Neutral)
        };
}
