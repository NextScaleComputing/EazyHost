using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Infrastructure.Services;
using Xunit;

namespace EazyHost.UnitTests;

public class WalletServiceTests
{
    [Fact]
    public async Task CreditAndDebit_UpdatesBalanceAndRecordsLedgerEntries()
    {
        await using var db = TestDbFactory.Create();
        var user = new ApplicationUser { Id = "user-1", UserName = "u@test.local", Email = "u@test.local", FullName = "Test User", CreditBalance = 100m };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var service = new WalletService(db);

        var credit = await service.CreditAsync(user.Id, 50m, WalletTransactionType.TopUp, "Top up");
        var debit = await service.DebitAsync(user.Id, 35.50m, WalletTransactionType.VmPurchase, "Monthly VM");
        var balance = await service.GetBalanceAsync(user.Id);
        var txs = await service.GetTransactionsAsync(user.Id);

        Assert.True(credit.Success);
        Assert.Equal(150m, credit.Data!.BalanceAfter);
        Assert.True(debit.Success);
        Assert.Equal(-35.50m, debit.Data!.Amount);
        Assert.Equal(114.50m, balance);
        Assert.Equal(2, txs.Count);
    }

    [Fact]
    public async Task DebitAsync_FailsWhenBalanceIsInsufficient()
    {
        await using var db = TestDbFactory.Create();
        var user = new ApplicationUser { Id = "user-2", UserName = "u2@test.local", Email = "u2@test.local", FullName = "Low Balance", CreditBalance = 10m };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var service = new WalletService(db);
        var result = await service.DebitAsync(user.Id, 25m, WalletTransactionType.VmPurchase, "Overdraft");

        Assert.False(result.Success);
        Assert.Contains("Insufficient", result.Error);
        Assert.Equal(10m, await service.GetBalanceAsync(user.Id));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task CreditAndDebit_RejectNonPositiveAmounts(decimal amount)
    {
        await using var db = TestDbFactory.Create();
        var service = new WalletService(db);

        var credit = await service.CreditAsync("missing", amount, WalletTransactionType.TopUp, "Bad");
        var debit = await service.DebitAsync("missing", amount, WalletTransactionType.VmPurchase, "Bad");

        Assert.False(credit.Success);
        Assert.False(debit.Success);
    }
}
