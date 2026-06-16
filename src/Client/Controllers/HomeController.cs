using Client.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Client.Controllers;

public class HomeController : Controller
{
    [AllowAnonymous]
    public async Task<IActionResult> Index()
    {
        var model = new HomeViewModel
        {
            IsAuthenticated = User.Identity?.IsAuthenticated == true,
            Name = User.Identity?.Name,
            Claims = User.Claims.Select(claim => new ClaimViewModel(claim.Type, claim.Value)).ToList(),
            AccessToken = await HttpContext.GetTokenAsync("access_token"),
            IdToken = await HttpContext.GetTokenAsync("id_token")
        };

        return View(model);
    }

    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
    {
        return Challenge(new AuthenticationProperties
        {
            RedirectUri = string.IsNullOrWhiteSpace(returnUrl) ? Url.Action(nameof(Index)) : returnUrl
        }, "oidc");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Logout()
    {
        var redirectUri = Url.Action(nameof(Index), "Home", null, Request.Scheme);
        return SignOut(new AuthenticationProperties
        {
            RedirectUri = redirectUri
        }, CookieAuthenticationDefaults.AuthenticationScheme, "oidc");
    }
}
