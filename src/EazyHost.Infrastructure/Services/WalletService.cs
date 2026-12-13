using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Infrastructure.Services;

public class WalletService : IWalletService
{
    private readonly EazyHostDbContext _db;

    public WalletService(EazyHostDbContext db)
    {
        _db = db;
    }

    public async Task<decimal> GetBalanceAsync(string userId, CancellationToken ct = default)
    {
        return await _db.Users
            .Where(u => u.Id == userId)
            .Select(u => u.CreditBalance)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<ServiceResult<WalletTransaction>> CreditAsync(string userId, decimal amount, WalletTransactionType type, string description, CancellationToken ct = default)
    {
        if (amount <= 0)
            return ServiceResult<WalletTransaction>.Fail("Amount must be greater than zero.");

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user == null)
            return ServiceResult<WalletTransaction>.Fail("User not found.");

        user.CreditBalance += amount;
        var tx = new WalletTransaction
        {
            UserId = userId,
            Amount = amount,
            BalanceAfter = user.CreditBalance,
            Type = type,
            Description = description,
            CreatedAt = DateTime.UtcNow
        };

        _db.WalletTransactions.Add(tx);
        await _db.SaveChangesAsync(ct);

        return ServiceResult<WalletTransaction>.Ok(tx);
    }

    public async Task<ServiceResult<WalletTransaction>> DebitAsync(string userId, decimal amount, WalletTransactionType type, string description, CancellationToken ct = default)
    {
        if (amount <= 0)
            return ServiceResult<WalletTransaction>.Fail("Amount must be greater than zero.");

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user == null)
            return ServiceResult<WalletTransaction>.Fail("User not found.");

        if (user.CreditBalance < amount)
            return ServiceResult<WalletTransaction>.Fail($"Insufficient credit balance. Required: ${amount:F2}, Available: ${user.CreditBalance:F2}.");

        user.CreditBalance -= amount;
        var tx = new WalletTransaction
        {
            UserId = userId,
            Amount = -amount,
            BalanceAfter = user.CreditBalance,
            Type = type,
            Description = description,
            CreatedAt = DateTime.UtcNow
        };

        _db.WalletTransactions.Add(tx);
        await _db.SaveChangesAsync(ct);

        return ServiceResult<WalletTransaction>.Ok(tx);
    }

    public async Task<List<WalletTransaction>> GetTransactionsAsync(string userId, int take = 50, CancellationToken ct = default)
    {
        return await _db.WalletTransactions
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .Take(take)
            .ToListAsync(ct);
    }
}
