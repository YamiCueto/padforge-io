using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using PadForge.Domain;

namespace PadForge.Infrastructure.Windows;

public interface IViGEmXbox360Controller
{
    void Connect();

    void Disconnect();

    void ApplyAndSubmit(GamepadState state);
}

public interface IViGEmClientAdapter : IDisposable
{
    IViGEmXbox360Controller CreateXbox360Controller();
}

internal sealed class NefariusViGEmXbox360Controller(IXbox360Controller inner) : IViGEmXbox360Controller
{
    public void Connect() => inner.Connect();

    public void Disconnect() => inner.Disconnect();

    public void ApplyAndSubmit(GamepadState state)
    {
        ViGEmReportMapper.ApplyToController(inner, state);
        inner.SubmitReport();
    }
}

internal sealed class NefariusViGEmClientAdapter : IViGEmClientAdapter
{
    private readonly ViGEmClient _client = new();

    public IViGEmXbox360Controller CreateXbox360Controller()
    {
        var controller = _client.CreateXbox360Controller();
        controller.AutoSubmitReport = false;
        return new NefariusViGEmXbox360Controller(controller);
    }

    public void Dispose()
    {
        _client.Dispose();
    }
}
