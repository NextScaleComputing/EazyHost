using EazyHost.Core.Entities;
using EazyHost.Core.Interfaces;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace EazyHost.Web.Controllers;

public class AccountController : Controller
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IOAuthService _oauthService;

    public AccountController(
        SignInManager<ApplicationUser> signInManager,
        UserManager<ApplicationUser> userManager,
        IOAuthService oauthService)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _oauthService = oauthService;
    }

    [HttpGet]
    public async Task<IActionResult> Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToAction("Index", "Vm");

        ViewBag.OAuthServers = await _oauthService.GetActiveAsync();
        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid)
        {
            ViewBag.OAuthServers = await _oauthService.GetActiveAsync();
            return View(model);
        }

        var result = await _signInManager.PasswordSignInAsync(
            model.Email, model.Password, model.RememberMe, lockoutOnFailure: false);

        if (result.Succeeded)
            return RedirectToLocal(model.ReturnUrl);

        ModelState.AddModelError(string.Empty, "Invalid email or password.");
        ViewBag.OAuthServers = await _oauthService.GetActiveAsync();
        return View(model);
    }

    [HttpGet("/Account/OAuth/Login/{slug}")]
    public async Task<IActionResult> OAuthLogin(string slug, string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToLocal(returnUrl);

        var callbackUrl = BuildOAuthCallbackUrl(slug);
        var authRequest = await _oauthService.BuildAuthorizationUrlAsync(slug, callbackUrl, returnUrl);
        if (!authRequest.Succeeded || string.IsNullOrWhiteSpace(authRequest.AuthorizationUrl))
        {
            TempData["OAuthError"] = authRequest.ErrorMessage ?? "Unable to start OAuth sign-in.";
            return RedirectToAction(nameof(Login), new { returnUrl });
        }

        return Redirect(authRequest.AuthorizationUrl);
    }

    [HttpGet("/Account/OAuth/Callback/{slug}")]
    public async Task<IActionResult> OAuthCallback(
        string slug,
        string? code = null,
        string? state = null,
        string? error = null,
        string? error_description = null)
    {
        if (!string.IsNullOrWhiteSpace(error))
        {
            TempData["OAuthError"] = string.IsNullOrWhiteSpace(error_description)
                ? $"OAuth provider returned error: {error}"
                : error_description;
            return RedirectToAction(nameof(Login));
        }

        var callbackUrl = BuildOAuthCallbackUrl(slug);
        var result = await _oauthService.HandleCallbackAsync(slug, code ?? string.Empty, state ?? string.Empty, callbackUrl);
        if (!result.Succeeded || string.IsNullOrWhiteSpace(result.UserId))
        {
            TempData["OAuthError"] = result.ErrorMessage ?? "OAuth authentication failed.";
            return RedirectToAction(nameof(Login));
        }

        var user = await _userManager.FindByIdAsync(result.UserId);
        if (user == null)
        {
            TempData["OAuthError"] = "Authenticated user account could not be loaded.";
            return RedirectToAction(nameof(Login));
        }

        await _signInManager.SignInAsync(user, isPersistent: true);
        return RedirectToLocal(result.ReturnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await _signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    public IActionResult AccessDenied() => View();

    private string BuildOAuthCallbackUrl(string slug) =>
        $"{Request.Scheme}://{Request.Host}/Account/OAuth/Callback/{Uri.EscapeDataString(slug)}";

    private IActionResult RedirectToLocal(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? Redirect(returnUrl)
            : RedirectToAction("Index", "Vm");
}
