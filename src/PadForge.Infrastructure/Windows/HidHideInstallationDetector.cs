using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using PadForge.Application.Models;

namespace PadForge.Infrastructure.Windows;

public sealed class HidHideInstallationDetector
{
    public const string DefaultCliPath = @"C:\Program Files\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe";
    public const string DefaultDriverPath = @"C:\Windows\System32\drivers\HidHide.sys";

    private readonly string _cliPath;
    private readonly string _driverPath;

    public HidHideInstallationDetector(string? cliPath = null, string? driverPath = null)
    {
        _cliPath = cliPath ?? DefaultCliPath;
        _driverPath = driverPath ?? DefaultDriverPath;
    }

    public HidHideInstallationInfo Detect()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new HidHideInstallationInfo(false, _cliPath, _driverPath, string.Empty, string.Empty, false, false, "Unsupported", "HidHide solo está disponible en Windows.");
        }

        var cliExists = File.Exists(_cliPath);
        var driverExists = File.Exists(_driverPath);
        if (!cliExists || !driverExists)
        {
            var missing = !cliExists && !driverExists
                ? "HidHideCLI.exe y HidHide.sys no encontrados."
                : (!cliExists ? "HidHideCLI.exe no encontrado." : "HidHide.sys no encontrado.");
            return new HidHideInstallationInfo(false, _cliPath, _driverPath, string.Empty, string.Empty, false, false, "NotInstalled", $"HidHide no está instalado: {missing}");
        }

        var cliVersion = FileVersionInfo.GetVersionInfo(_cliPath).FileVersion ?? "desconocida";
        var driverVersion = FileVersionInfo.GetVersionInfo(_driverPath).FileVersion ?? "desconocida";
        var cliSigned = HasEmbeddedSignature(_cliPath);
        var driverSigned = HasEmbeddedSignature(_driverPath);
        var serviceStatus = QueryServiceStatus("HidHide");

        var isReady = string.Equals(serviceStatus, "Running", StringComparison.OrdinalIgnoreCase);
        var reason = isReady
            ? $"HidHide disponible (CLI {cliVersion}, Driver {driverVersion}, servicio Running)."
            : $"HidHide instalado (CLI {cliVersion}, Driver {driverVersion}), pero el servicio no está activo ({serviceStatus}).";

        return new HidHideInstallationInfo(
            isReady,
            _cliPath,
            _driverPath,
            cliVersion,
            driverVersion,
            cliSigned,
            driverSigned,
            serviceStatus,
            reason);
    }

    private static bool HasEmbeddedSignature(string path)
    {
        try
        {
            using var cert = X509CertificateLoader.LoadCertificateFromFile(path);
            return cert.Subject.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private static string QueryServiceStatus(string serviceName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return "Unsupported";
        }

        var scm = OpenSCManagerW(null, null, 0x0001);
        if (scm == IntPtr.Zero)
        {
            return "Unknown";
        }

        try
        {
            var svc = OpenServiceW(scm, serviceName, 0x0004);
            if (svc == IntPtr.Zero)
            {
                return "Missing";
            }

            try
            {
                if (!QueryServiceStatusNative(svc, out var status))
                {
                    return "Unknown";
                }

                return status.CurrentState switch
                {
                    4 => "Running",
                    1 => "Stopped",
                    2 => "StartPending",
                    3 => "StopPending",
                    _ => $"State({status.CurrentState})"
                };
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusNative
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManagerW(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenServiceW(IntPtr scManager, string serviceName, uint desiredAccess);

    [DllImport("advapi32.dll", EntryPoint = "QueryServiceStatus", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatusNative(IntPtr service, out ServiceStatusNative status);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);
}
