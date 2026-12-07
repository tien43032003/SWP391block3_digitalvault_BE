using System.Data;
using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public sealed class VnPayPaymentRepository : IVnPayPaymentRepository
{
    private readonly DigitalVaultDbContext _context;

    public VnPayPaymentRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public Task<bool> IsActiveUserAsync(int userId, CancellationToken cancellationToken)
        => _context.Users.AnyAsync(
            user => user.UserId == userId && user.Status == "Active",
            cancellationToken);

    public Task<SubscriptionPlan?> GetActivePlanAsync(int planId, CancellationToken cancellationToken)
        => _context.SubscriptionPlans
            .AsNoTracking()
            .SingleOrDefaultAsync(
                plan => plan.PlanId == planId && plan.IsActive,
                cancellationToken);

    public async Task CreatePendingPaymentAsync(
        int userId,
        SubscriptionPlan plan,
        string transactionReference,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var subscription = new UserSubscription
        {
            UserId = userId,
            PlanId = plan.PlanId,
            StartDate = now,
            EndDate = now.AddDays(plan.DurationDays),
            Status = "Pending"
        };

        var payment = new PaymentTransaction
        {
            UserId = userId,
            Subscription = subscription,
            Amount = plan.Price,
            PaymentMethod = "VNPay",
            TransactionCode = transactionReference,
            Status = "Pending",
            CreatedAt = now
        };

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        _context.UserSubscriptions.Add(subscription);
        _context.PaymentTransactions.Add(payment);
        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public Task<PaymentTransaction?> GetPaymentAsync(
        string transactionReference,
        CancellationToken cancellationToken)
        => _context.PaymentTransactions
            .AsNoTracking()
            .Include(payment => payment.Subscription)
            .SingleOrDefaultAsync(
                payment => payment.TransactionCode == transactionReference,
                cancellationToken);

    public async Task<PaymentCallbackApplyResult> ApplyCallbackAsync(
        string transactionReference,
        bool succeeded,
        DateTime callbackTimeUtc,
        CancellationToken cancellationToken)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var payment = await _context.PaymentTransactions
            .Include(item => item.Subscription)
            .ThenInclude(subscription => subscription!.Plan)
            .SingleOrDefaultAsync(
                item => item.TransactionCode == transactionReference,
                cancellationToken);

        if (payment is null)
        {
            return PaymentCallbackApplyResult.NotFound;
        }

        if (payment.Status != "Pending")
        {
            return PaymentCallbackApplyResult.AlreadyProcessed;
        }

        payment.Status = succeeded ? "Success" : "Failed";

        if (payment.Subscription is not null)
        {
            if (succeeded)
            {
                payment.Subscription.StartDate = callbackTimeUtc;
                payment.Subscription.EndDate = callbackTimeUtc.AddDays(payment.Subscription.Plan.DurationDays);
                payment.Subscription.Status = "Active";
            }
            else
            {
                payment.Subscription.Status = "Cancelled";
            }
        }

        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return PaymentCallbackApplyResult.Applied;
    }
}
