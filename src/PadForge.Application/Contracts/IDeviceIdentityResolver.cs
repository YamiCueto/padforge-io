using PadForge.Domain;

namespace PadForge.Application.Contracts;

public interface IDeviceIdentityResolver
{
    DeviceIdentity Resolve(DeviceDescriptor descriptor);
}
