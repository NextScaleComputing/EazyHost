using System.Security.Claims;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

[Authorize]
public class WalletController : Controller
{
    private readonly IWalletService _wallet;
    private readonly EazyHostDbContext _db;

    public WalletController(IWalletService wallet, EazyHostDbContext db)
    {
        _wallet = wallet;
        _db = db;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    public async Task<IActionResult> Index()
    {
        var model = new WalletViewModel
        {
            Balance = await _wallet.GetBalanceAsync(UserId),
            Transactions = await _wallet.GetTransactionsAsync(UserId, 50),
            Orders = await _db.Orders
                .Include(o => o.VmPlan)
                .Include(o => o.VirtualMachine)
                .Where(o => o.UserId == UserId)
                .OrderByDescending(o => o.CreatedAt)
                .Take(30)
                .ToListAsync()
        };
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DemoTopUp(decimal amount)
    {
        if (amount is < 1 or > 1000)
        {
            TempData["Error"] = "Demo top-up amount must be between $1 and $1,000.";
            return RedirectToAction(nameof(Index));
        }

        var result = await _wallet.CreditAsync(UserId, amount, WalletTransactionType.TopUp, $"Demo Wallet Top-Up (+${amount:F2})");
        if (result.Success)
            TempData["Success"] = $"Added ${amount:F2} to your wallet!";
        else
            TempData["Error"] = result.Error;

        return RedirectToAction(nameof(Index));
    }
}
