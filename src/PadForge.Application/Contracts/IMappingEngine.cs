using PadForge.Domain;

namespace PadForge.Application.Contracts;

public interface IMappingEngine
{
    GamepadState Apply(GamepadState input, MappingProfile profile);
}
