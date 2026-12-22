using PadForge.Application.Models;

namespace PadForge.Application.Contracts;

public interface IIsolationRecoveryStore
{
    string FilePath { get; }

    Task<IsolationRecoveryRecord?> LoadAsync(CancellationToken cancellationToken);

    Task SaveAsync(IsolationRecoveryRecord record, CancellationToken cancellationToken);

    Task DeleteAsync(CancellationToken cancellationToken);
}
