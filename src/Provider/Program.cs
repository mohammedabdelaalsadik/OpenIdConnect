using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<OidcStore>();
builder.Services.AddSingleton<SigningMaterial>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "oidc_provider_auth";
        options.LoginPath = "/login";
        options.LogoutPath = "/logout";
        options.Cookie.SameSite = SameSiteMode.Lax;
    });
builder.Services.AddAuthorization();

var app = builder.Build();

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", (HttpContext http) =>
{
    var name = http.User.Identity?.IsAuthenticated == true
        ? http.User.Identity?.Name ?? "authenticated user"
        : "anonymous";

    var body = HtmlTemplates.Home(name, http.User.Identity?.IsAuthenticated == true);
    return Results.Content(body, "text/html");
});

app.MapGet("/login", (string? returnUrl, string? error) =>
{
    return Results.Content(HtmlTemplates.Login(returnUrl, error), "text/html");
});

app.MapPost("/login", async (HttpContext http, OidcStore store) =>
{
    var form = await http.Request.ReadFormAsync();
    var username = form["username"].ToString();
    var password = form["password"].ToString();
    var returnUrl = form["returnUrl"].ToString();

    if (!store.ValidateUser(username, password))
    {
        var failed = HtmlTemplates.Login(returnUrl, "Invalid username or password.");
        return Results.Content(failed, "text/html", statusCode: StatusCodes.Status401Unauthorized);
    }

    var claims = store.CreatePrincipalClaims(username);
    var identity = new System.Security.Claims.ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
    var principal = new System.Security.Claims.ClaimsPrincipal(identity);

    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);

    return Results.Redirect(string.IsNullOrWhiteSpace(returnUrl) ? "/" : returnUrl);
});

app.MapPost("/logout", async (HttpContext http) =>
{
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/");
});

app.MapGet("/.well-known/openid-configuration", () =>
{
    return Results.Json(new
    {
        issuer = DemoConstants.Issuer,
        authorization_endpoint = $"{DemoConstants.Issuer}/connect/authorize",
        token_endpoint = $"{DemoConstants.Issuer}/connect/token",
        userinfo_endpoint = $"{DemoConstants.Issuer}/connect/userinfo",
        end_session_endpoint = $"{DemoConstants.Issuer}/connect/logout",
        jwks_uri = $"{DemoConstants.Issuer}/jwks",
        response_types_supported = new[] { "code" },
        subject_types_supported = new[] { "public" },
        id_token_signing_alg_values_supported = new[] { "RS256" },
        scopes_supported = new[] { "openid", "profile", "email" },
        token_endpoint_auth_methods_supported = new[] { "client_secret_post", "client_secret_basic" },
        claims_supported = new[] { "sub", "name", "preferred_username", "email", "permissions", "iss", "aud", "exp", "iat", "nonce" }
    });
});

app.MapGet("/jwks", (SigningMaterial signing) => Results.Json(new { keys = new[] { signing.ToJwk() } }));

app.MapGet("/connect/logout", async (HttpContext http) =>
{
    var query = http.Request.Query;
    var postLogoutRedirectUri = query["post_logout_redirect_uri"].ToString();
    var state = query["state"].ToString();

    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

    var redirectTarget = string.IsNullOrWhiteSpace(postLogoutRedirectUri) ? "/" : postLogoutRedirectUri;
    if (!string.IsNullOrWhiteSpace(state))
    {
        var separator = redirectTarget.Contains('?') ? "&" : "?";
        redirectTarget = $"{redirectTarget}{separator}state={WebUtility.UrlEncode(state)}";
    }

    return Results.Redirect(redirectTarget);
});

app.MapGet("/connect/authorize", (HttpContext http, OidcStore store) =>
{
    var query = http.Request.Query;
    var clientId = query["client_id"].ToString();
    var redirectUri = query["redirect_uri"].ToString();
    var responseType = query["response_type"].ToString();
    var scope = query["scope"].ToString();
    var state = query["state"].ToString();
    var nonce = query["nonce"].ToString();

    if (!store.IsValidAuthorizationRequest(clientId, redirectUri, responseType, scope))
    {
        return Results.BadRequest("Invalid OpenID Connect authorization request.");
    }

    if (http.User.Identity?.IsAuthenticated != true)
    {
        var returnUrl = http.Request.Path + http.Request.QueryString;
        return Results.Redirect($"/login?returnUrl={WebUtility.UrlEncode(returnUrl)}");
    }

    var code = store.CreateAuthorizationCode(
        clientId,
        redirectUri,
        http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "alice",
        http.User.Identity?.Name ?? "alice",
        nonce,
        scope);

    var target = $"{redirectUri}?code={WebUtility.UrlEncode(code)}";
    if (!string.IsNullOrWhiteSpace(state))
    {
        target += $"&state={WebUtility.UrlEncode(state)}";
    }

    return Results.Redirect(target);
});

app.MapPost("/connect/token", async (HttpContext http, OidcStore store, SigningMaterial signing) =>
{
    var form = await http.Request.ReadFormAsync();
    var grantType = form["grant_type"].ToString();

    if (!string.Equals(grantType, "authorization_code", StringComparison.Ordinal))
    {
        return Results.BadRequest(new { error = "unsupported_grant_type" });
    }

    var clientId = form["client_id"].ToString();
    var clientSecret = form["client_secret"].ToString();
    var code = form["code"].ToString();
    var redirectUri = form["redirect_uri"].ToString();

    if (!store.ValidateClient(clientId, clientSecret))
    {
        return Results.Unauthorized();
    }

    if (!store.TryRedeemAuthorizationCode(code, clientId, redirectUri, out var authorizationCode))
    {
        return Results.BadRequest(new { error = "invalid_grant" });
    }

    var issuedAt = DateTimeOffset.UtcNow;
    var expiresAt = issuedAt.AddHours(1);

    var accessToken = store.CreateAccessToken(signing, authorizationCode.Subject, authorizationCode.UserName, authorizationCode.Scopes, expiresAt);
    var idToken = signing.CreateIdToken(new IdTokenDescriptor(
        Issuer: DemoConstants.Issuer,
        Audience: clientId,
        Subject: authorizationCode.Subject,
        UserName: authorizationCode.UserName,
        Email: store.GetEmail(authorizationCode.UserName),
        Nonce: authorizationCode.Nonce,
        IssuedAt: issuedAt,
        ExpiresAt: expiresAt));

    return Results.Json(new
    {
        access_token = accessToken,
        id_token = idToken,
        token_type = "Bearer",
        expires_in = 3600,
        scope = authorizationCode.Scopes
    });
});

app.MapGet("/connect/userinfo", (HttpContext http, OidcStore store) =>
{
    var authorizationHeader = http.Request.Headers.Authorization.ToString();
    var token = authorizationHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
        ? authorizationHeader["Bearer ".Length..].Trim()
        : string.Empty;

    if (!store.TryGetAccessToken(token, out var accessToken))
    {
        return Results.Unauthorized();
    }

    return Results.Json(new
    {
        sub = accessToken.Subject,
        name = accessToken.UserName,
        preferred_username = accessToken.UserName,
        email = store.GetEmail(accessToken.UserName),
        permissions = accessToken.Permissions
    });
});

app.Run();

public static class DemoConstants
{
    public const string Issuer = "http://localhost:5001";
    public const string ClientId = "poc-client";
    public const string ClientSecret = "client-secret";
    public static readonly string[] AllowedRedirectUris =
    [
        "http://localhost:5003/signin-oidc",
        "https://localhost:7003/signin-oidc"
    ];
    public static readonly string[] DemoPermissions =
    [
        "student",
        "profile.read"
    ];
    public const string DemoUserName = "alice";
    public const string DemoPassword = "password123";
}

static class HtmlTemplates
{
    public static string Home(string name, bool isAuthenticated) => $$"""
<!DOCTYPE html>
<html>
<head>
    <meta charset="utf-8" />
    <meta name="viewport" content="width=device-width, initial-scale=1" />
    <title>OIDC Provider</title>
    <style>
        body { font-family: Arial, sans-serif; margin: 2rem; max-width: 860px; line-height: 1.5; }
        .card { border: 1px solid #d0d7de; border-radius: 12px; padding: 1.25rem; margin-bottom: 1rem; }
        .muted { color: #57606a; }
        .btn { display: inline-block; padding: .7rem 1rem; border-radius: 8px; text-decoration: none; border: 1px solid #1f6feb; }
    </style>
</head>
<body>
    <h1>OpenID Connect Provider</h1>
    <div class="card">
        <h2>Current User</h2>
        <p><strong>Status:</strong> {{(isAuthenticated ? "signed in" : "anonymous")}}</p>
        <p><strong>Name:</strong> {{WebUtility.HtmlEncode(name)}}</p>
        <p class="muted">Demo credentials: <code>alice / password123</code></p>
    </div>
    <div class="card">
        <h2>Endpoints</h2>
        <ul>
            <li><a href="/.well-known/openid-configuration">Discovery document</a></li>
            <li><a href="/jwks">JSON Web Key Set</a></li>
            <li><a href="/connect/authorize">Authorize endpoint</a></li>
        </ul>
    </div>
    <form method="post" action="/logout">
        <button class="btn" type="submit">Sign out provider session</button>
    </form>
</body>
</html>
""";

    public static string Login(string? returnUrl, string? error) => $$"""
<!DOCTYPE html>
<html>
<head>
    <meta charset="utf-8" />
    <meta name="viewport" content="width=device-width, initial-scale=1" />
    <title>Provider Login</title>
    <style>
        body { font-family: Arial, sans-serif; margin: 2rem; max-width: 520px; line-height: 1.5; }
        .card { border: 1px solid #d0d7de; border-radius: 12px; padding: 1.25rem; }
        label { display:block; margin: .75rem 0 .25rem; }
        input { width: 100%; padding: .65rem; box-sizing: border-box; }
        .btn { margin-top: 1rem; padding: .7rem 1rem; border-radius: 8px; border: 1px solid #1f6feb; }
        .error { color: #b42318; margin-bottom: 1rem; }
        .muted { color: #57606a; }
    </style>
</head>
<body>
    <div class="card">
        <h1>Sign in</h1>
        <p class="muted">This is the identity provider used by the client app.</p>
        {{(string.IsNullOrWhiteSpace(error) ? string.Empty : $"<div class=\"error\">{WebUtility.HtmlEncode(error)}</div>")}}
        <form method="post" action="/login">
            <input type="hidden" name="returnUrl" value="{{WebUtility.HtmlEncode(returnUrl ?? string.Empty)}}" />
            <label for="username">Username</label>
            <input id="username" name="username" value="alice" />
            <label for="password">Password</label>
            <input id="password" type="password" name="password" value="password123" />
            <button class="btn" type="submit">Sign in</button>
        </form>
    </div>
</body>
</html>
""";
}

sealed class OidcStore
{
    private readonly ConcurrentDictionary<string, AuthorizationCode> _authorizationCodes = new();
    private readonly ConcurrentDictionary<string, AccessTokenRecord> _accessTokens = new();

    public bool ValidateUser(string username, string password) =>
        string.Equals(username, DemoConstants.DemoUserName, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(password, DemoConstants.DemoPassword, StringComparison.Ordinal);

    public IEnumerable<System.Security.Claims.Claim> CreatePrincipalClaims(string username) =>
        new[]
        {
            new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, username),
            new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name, username),
            new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Email, GetEmail(username))
        }.Concat(DemoConstants.DemoPermissions.Select(permission =>
            new System.Security.Claims.Claim("permissions", permission)));

    public bool IsValidAuthorizationRequest(string clientId, string redirectUri, string responseType, string scope) =>
        string.Equals(clientId, DemoConstants.ClientId, StringComparison.Ordinal) &&
        DemoConstants.AllowedRedirectUris.Contains(redirectUri, StringComparer.Ordinal) &&
        string.Equals(responseType, "code", StringComparison.Ordinal) &&
        scope.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains("openid", StringComparer.Ordinal);

    public bool ValidateClient(string clientId, string clientSecret) =>
        string.Equals(clientId, DemoConstants.ClientId, StringComparison.Ordinal) &&
        string.Equals(clientSecret, DemoConstants.ClientSecret, StringComparison.Ordinal);

    public string CreateAuthorizationCode(string clientId, string redirectUri, string subject, string userName, string? nonce, string scopes)
    {
        var code = Base64Url.Encode(Guid.NewGuid().ToByteArray());
        var record = new AuthorizationCode(
            Code: code,
            ClientId: clientId,
            RedirectUri: redirectUri,
            Subject: subject,
            UserName: userName,
            Nonce: nonce,
            Scopes: scopes,
            ExpiresAt: DateTimeOffset.UtcNow.AddMinutes(5));

        _authorizationCodes[code] = record;
        return code;
    }

    public bool TryRedeemAuthorizationCode(string code, string clientId, string redirectUri, out AuthorizationCode authorizationCode)
    {
        authorizationCode = default!;
        if (!_authorizationCodes.TryRemove(code, out var record))
        {
            return false;
        }

        if (!string.Equals(record.ClientId, clientId, StringComparison.Ordinal) ||
            !string.Equals(record.RedirectUri, redirectUri, StringComparison.Ordinal) ||
            !DemoConstants.AllowedRedirectUris.Contains(redirectUri, StringComparer.Ordinal) ||
            record.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            return false;
        }

        authorizationCode = record;
        return true;
    }

    public string CreateAccessToken(SigningMaterial signing, string subject, string userName, string scopes, DateTimeOffset expiresAt)
    {
        var token = signing.CreateAccessToken(new AccessTokenDescriptor(
            Issuer: DemoConstants.Issuer,
            Audience: DemoConstants.ClientId,
            Subject: subject,
            UserName: userName,
            Scopes: scopes,
            Permissions: DemoConstants.DemoPermissions,
            IssuedAt: DateTimeOffset.UtcNow,
            ExpiresAt: expiresAt));
        _accessTokens[token] = new AccessTokenRecord(token, subject, userName, scopes, DemoConstants.DemoPermissions, expiresAt);
        return token;
    }

    public bool TryGetAccessToken(string token, out AccessTokenRecord accessToken) =>
        _accessTokens.TryGetValue(token, out accessToken!) && accessToken.ExpiresAt > DateTimeOffset.UtcNow;

    public string GetEmail(string userName) => $"{userName}@example.local";
}

sealed record AuthorizationCode(
    string Code,
    string ClientId,
    string RedirectUri,
    string Subject,
    string UserName,
    string? Nonce,
    string Scopes,
    DateTimeOffset ExpiresAt);

sealed record AccessTokenRecord(
    string Token,
    string Subject,
    string UserName,
    string Scopes,
    IReadOnlyList<string> Permissions,
    DateTimeOffset ExpiresAt);

sealed record IdTokenDescriptor(
    string Issuer,
    string Audience,
    string Subject,
    string UserName,
    string Email,
    string? Nonce,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt);

sealed record AccessTokenDescriptor(
    string Issuer,
    string Audience,
    string Subject,
    string UserName,
    string Scopes,
    IReadOnlyList<string> Permissions,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt);

sealed class SigningMaterial
{
    private readonly RSA _rsa = RSA.Create(2048);

    public string Kid { get; } = "poc-provider-signing-key";

    public JsonElement ToJwk()
    {
        var parameters = _rsa.ExportParameters(false);
        var jwk = new Dictionary<string, object?>
        {
            ["kty"] = "RSA",
            ["use"] = "sig",
            ["alg"] = "RS256",
            ["kid"] = Kid,
            ["n"] = Base64Url.Encode(parameters.Modulus!),
            ["e"] = Base64Url.Encode(parameters.Exponent!)
        };

        return JsonSerializer.SerializeToElement(jwk);
    }

    public string CreateIdToken(IdTokenDescriptor descriptor)
    {
        var header = new Dictionary<string, object?>
        {
            ["alg"] = "RS256",
            ["typ"] = "JWT",
            ["kid"] = Kid
        };

        var payload = new Dictionary<string, object?>
        {
            ["iss"] = descriptor.Issuer,
            ["aud"] = descriptor.Audience,
            ["sub"] = descriptor.Subject,
            ["name"] = descriptor.UserName,
            ["preferred_username"] = descriptor.UserName,
            ["email"] = descriptor.Email,
            ["permissions"] = DemoConstants.DemoPermissions,
            ["iat"] = descriptor.IssuedAt.ToUnixTimeSeconds(),
            ["nbf"] = descriptor.IssuedAt.ToUnixTimeSeconds(),
            ["exp"] = descriptor.ExpiresAt.ToUnixTimeSeconds()
        };

        if (!string.IsNullOrWhiteSpace(descriptor.Nonce))
        {
            payload["nonce"] = descriptor.Nonce;
        }

        var encodedHeader = Base64Url.Encode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(header)));
        var encodedPayload = Base64Url.Encode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload)));
        var data = Encoding.ASCII.GetBytes($"{encodedHeader}.{encodedPayload}");
        var signature = _rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        return $"{encodedHeader}.{encodedPayload}.{Base64Url.Encode(signature)}";
    }

    public string CreateAccessToken(AccessTokenDescriptor descriptor)
    {
        var header = new Dictionary<string, object?>
        {
            ["alg"] = "RS256",
            ["typ"] = "at+jwt",
            ["kid"] = Kid
        };

        var payload = new Dictionary<string, object?>
        {
            ["iss"] = descriptor.Issuer,
            ["aud"] = descriptor.Audience,
            ["sub"] = descriptor.Subject,
            ["name"] = descriptor.UserName,
            ["scope"] = descriptor.Scopes,
            ["permissions"] = descriptor.Permissions,
            ["iat"] = descriptor.IssuedAt.ToUnixTimeSeconds(),
            ["nbf"] = descriptor.IssuedAt.ToUnixTimeSeconds(),
            ["exp"] = descriptor.ExpiresAt.ToUnixTimeSeconds()
        };

        var encodedHeader = Base64Url.Encode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(header)));
        var encodedPayload = Base64Url.Encode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload)));
        var data = Encoding.ASCII.GetBytes($"{encodedHeader}.{encodedPayload}");
        var signature = _rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        return $"{encodedHeader}.{encodedPayload}.{Base64Url.Encode(signature)}";
    }
}

static class Base64Url
{
    public static string Encode(byte[] bytes) => Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(bytes);
}
