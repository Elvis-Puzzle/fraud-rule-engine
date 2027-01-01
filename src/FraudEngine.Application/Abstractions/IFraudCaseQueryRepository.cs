using FraudEngine.Application.Models;
using FraudEngine.Domain.Models;

namespace FraudEngine.Application.Abstractions;

/// <summary>Read-side repository, backed by the read-only connection. Used only by the retrieval API.</summary>
public interface IFraudCaseQueryRepository
{
    Task<FraudCaseResult?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<FraudCaseResult>> GetByTransactionIdAsync(string transactionId, CancellationToken cancellationToken);

    Task<PagedResult<FraudCaseResult>> QueryAsync(FraudCaseQuery query, CancellationToken cancellationToken);

    Task<FraudCaseSummary> GetSummaryAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);
}
