using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface IVnPayPaymentRepository
{
    Task<bool> IsActiveUserAsync(int userId, CancellationToken cancellationToken);

    Task<SubscriptionPlan?> GetActivePlanAsync(int planId, CancellationToken cancellationToken);

    Task CreatePendingPaymentAsync(
        int userId,
        SubscriptionPlan plan,
        string transactionReference,
        CancellationToken cancellationToken);

    Task<PaymentTransaction?> GetPaymentAsync(string transactionReference, CancellationToken cancellationToken);

    Task<PaymentCallbackApplyResult> ApplyCallbackAsync(
        string transactionReference,
        bool succeeded,
        DateTime callbackTimeUtc,
        CancellationToken cancellationToken);
}

public enum PaymentCallbackApplyResult
{
    NotFound,
    AlreadyProcessed,
    Applied
}
