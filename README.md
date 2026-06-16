# OpenID Connect POC

This repository is a self-contained OpenID Connect proof of concept built with ASP.NET Core 8.
It includes two apps:

- an identity provider that issues authorization codes, ID tokens, and access tokens
- a client MVC app that signs users in through the authorization code flow

The goal is to demonstrate the complete round trip:

1. the client redirects the browser to the provider
2. the provider authenticates a demo user
3. the provider returns an authorization code
4. the client exchanges the code for tokens
5. the client stores the auth session in a cookie
6. the client can call the provider `userinfo` endpoint with the access token

## Solution Layout

- [`src/Provider`](src/Provider)
  - minimal OpenID Connect provider
  - discovery document
  - authorization endpoint
  - token endpoint
  - userinfo endpoint
  - logout endpoint
- [`src/Client`](src/Client)
  - ASP.NET Core MVC app
  - OpenID Connect sign-in client
  - authenticated profile API
  - basic UI for login/logout and claims inspection

## Technology Stack

- .NET 8 / ASP.NET Core
- OpenID Connect authorization code flow
- Cookies for the client session
- RSA-signed JWTs for ID tokens and access tokens
- In-memory stores for authorization codes and access tokens

## Demo Credentials

Use these credentials on the provider login page:

- Username: `alice`
- Password: `password123`

These credentials are hard-coded for the POC and should not be treated as production-ready authentication.

## Default Ports And URLs

Provider:

- `http://localhost:5001`

Client:

- `http://localhost:5003`
- `https://localhost:7003`

Client callback endpoints:

- `http://localhost:5003/signin-oidc`
- `https://localhost:7003/signin-oidc`

The provider accepts both callback URLs.

## How The Flow Works

### Client app

The client configures OpenID Connect in [`src/Client/Program.cs`](src/Client/Program.cs):

- default sign-in scheme: cookie authentication
- challenge scheme: `oidc`
- authority: `http://localhost:5001`
- metadata address: `http://localhost:5001/.well-known/openid-configuration`
- client ID: `poc-client`
- client secret: `client-secret`
- response type: `code`
- scopes: `openid`, `profile`, `email`
- tokens are saved in the auth session
- claims are loaded from the provider `userinfo` endpoint

The main MVC controller in [`src/Client/Controllers/HomeController.cs`](src/Client/Controllers/HomeController.cs) exposes:

- `GET /Home/Index`
- `GET /Home/Login`
- `POST /Home/Logout`

The protected API in [`src/Client/Controllers/ProfileController.cs`](src/Client/Controllers/ProfileController.cs) exposes:

- `GET /api/profile`

This endpoint:

- requires the `StudentOnly` authorization policy
- reads the saved access token from the auth session
- forwards that token to the provider `userinfo` endpoint

### Provider app

The provider in [`src/Provider/Program.cs`](src/Provider/Program.cs) is a lightweight OpenID Connect server implemented directly in code.

It serves:

- `GET /.well-known/openid-configuration`
- `GET /jwks`
- `GET /connect/authorize`
- `POST /connect/token`
- `GET /connect/userinfo`
- `GET /connect/logout`
- `GET /login`
- `POST /login`

The provider uses:

- an in-memory authorization code store
- an in-memory access token store
- an RSA key pair generated at runtime for JWT signing

## Claims And Tokens

The provider issues these claims for the demo user:

- `sub`
- `name`
- `preferred_username`
- `email`
- `permissions`

The client maps the `name` claim as the display name and uses the `permissions` claim for authorization.

The sample access token includes:

- issuer
- audience
- subject
- scope
- permissions
- issued-at and expiration timestamps

The ID token includes:

- issuer
- audience
- subject
- name
- preferred username
- email
- permissions
- nonce when present

## Authorization Policy

The client defines a policy named `StudentOnly` in [`src/Client/Program.cs`](src/Client/Program.cs).
It requires the claim:

- `permissions=student`

The provider grants that permission to the demo user, so authenticated users can access `/api/profile`.

## What You Should See

After signing in:

- the client home page shows the authenticated user name
- the page lists the claims returned by the identity provider
- the page displays the saved ID token and access token
- `GET /api/profile` returns JSON from the provider `userinfo` endpoint

If the provider session is already active, the browser skips the login form and completes sign-in immediately.
That is the single sign-on behavior this POC is intended to demonstrate.

## Prerequisites

- .NET SDK 8.0 or later

You do not need a database or external identity server.

## Run Locally

From the repository root:

```powershell
dotnet run --project src/Provider/Provider.csproj
dotnet run --project src/Client/Client.csproj
```

Start the provider first, then the client.

If you want to run them in separate terminals:

```powershell
dotnet run --project src/Provider/Provider.csproj
```

```powershell
dotnet run --project src/Client/Client.csproj
```

## Manual Test Steps

1. Open the client app in a browser.
2. Click the sign-in link or navigate to the login endpoint.
3. You will be redirected to the provider.
4. Sign in with `alice / password123`.
5. The provider redirects back to the client with an authorization code.
6. The client exchanges the code for tokens and signs in with a cookie.
7. Open `GET /api/profile` to verify the access token can call the provider `userinfo` endpoint.

## Repository Notes

- This is a POC, so secrets, signing keys, and user data are all in-memory or hard-coded.
- The provider uses a fixed client ID and secret:
  - `poc-client`
  - `client-secret`
- The provider signing key is generated on startup, so tokens are only valid for the lifetime of the running process.

## Files Worth Reading

- [`src/Client/Program.cs`](src/Client/Program.cs) - client authentication and authorization setup
- [`src/Client/Controllers/HomeController.cs`](src/Client/Controllers/HomeController.cs) - login/logout and claims display
- [`src/Client/Controllers/ProfileController.cs`](src/Client/Controllers/ProfileController.cs) - protected API call to `userinfo`
- [`src/Provider/Program.cs`](src/Provider/Program.cs) - provider endpoints, token issuance, and in-memory stores

## Troubleshooting

- If login fails, make sure the provider is running at `http://localhost:5001`.
- If the client cannot complete sign-in, confirm the callback URL matches one of the provider's allowed redirect URIs.
- If `/api/profile` returns unauthorized, check that the client completed sign-in and stored the access token.
- If you switch between `http://localhost:5003` and `https://localhost:7003`, keep the callback URL consistent with the launch profile you are using.
