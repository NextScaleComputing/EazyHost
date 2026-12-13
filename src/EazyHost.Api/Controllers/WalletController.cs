using System.Security.Claims;
using EazyHost.Api.Models;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class WalletController : ControllerBase
{
    private readonly IWalletService _wallet;
    private readonly EazyHostDbContext _db;

    public WalletController(IWalletService wallet, EazyHostDbContext db)
    {
        _wallet = wallet;
        _db = db;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpGet]
    public async Task<IActionResult> GetWallet()
    {
        var balance = await _wallet.GetBalanceAsync(UserId);
        var transactions = await _db.WalletTransactions
            .Where(t => t.UserId == UserId)
            .OrderByDescending(t => t.CreatedAt)
            .Take(50)
            .Select(t => new { t.Id, t.Amount, t.BalanceAfter, Type = t.Type.ToString(), t.Description, t.CreatedAt })
            .ToListAsync();

        var orders = await _db.Orders
            .Where(o => o.UserId == UserId)
            .OrderByDescending(o => o.CreatedAt)
            .Take(30)
            .Select(o => new { o.Id, o.OrderNumber, PlanName = o.VmPlan.Name, o.Amount, Status = o.Status.ToString(), o.CreatedAt })
            .ToListAsync();

        return Ok(new { balance, transactions, orders });
    }

    [HttpPost("topup")]
    public async Task<IActionResult> DemoTopUp([FromBody] TopUpRequest request)
    {
        var res = await _wallet.CreditAsync(UserId, request.Amount, WalletTransactionType.TopUp, request.Note ?? $"Mobile/API Top-Up (+${request.Amount:F2})");
        if (!res.Success) return BadRequest(new { error = res.Error });

        return Ok(new { balanceAfter = res.Data!.BalanceAfter, transactionId = res.Data.Id });
    }
}
