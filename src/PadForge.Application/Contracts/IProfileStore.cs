using PadForge.Domain;

namespace PadForge.Application.Contracts;

public interface IProfileStore
{
    Task SaveAsync(MappingProfile profile, CancellationToken cancellationToken);

    Task<MappingProfile?> LoadAsync(string profileId, CancellationToken cancellationToken);

    Task<IReadOnlyList<MappingProfile>> ListAsync(CancellationToken cancellationToken);

    Task DeleteAsync(string profileId, CancellationToken cancellationToken);
}
