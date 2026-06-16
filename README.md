# OpenID Connect POC

This workspace contains two ASP.NET Core projects that demonstrate a basic OpenID Connect flow.

## Projects

- `src/Provider`: a minimal OpenID Connect provider that issues authorization codes, ID tokens, and access tokens.
- `src/Client`: an MVC app that uses the provider for sign-in through the OpenID Connect authorization code flow.

## Demo credentials

- Username: `alice`
- Password: `password123`

## Local URLs

- Provider: `http://localhost:5001`
- Client: `http://localhost:5003`
- Client HTTPS: `https://localhost:7003`

## How it works

1. Open the client app.
2. Click `Sign in with provider`.
3. The client redirects to the provider authorization endpoint.
4. If the provider session does not exist, sign in with the demo credentials.
5. The provider returns an authorization code.
6. The client exchanges the code for tokens and signs the user into its own cookie session.

The provider accepts either `http://localhost:5003/signin-oidc` or `https://localhost:7003/signin-oidc`, so you can run the client with either launch profile.

## Protected API

- Client API: `GET /api/profile`
- Behavior: requires the client auth cookie and uses the saved access token to call the provider `userinfo` endpoint
- Expected unauthenticated result: OpenID Connect challenge redirect to the provider

If the provider session is already active, the client signs in without showing the provider login page again. That is the single sign-on behavior this POC is intended to demonstrate.

## Run

```powershell
dotnet run --project src/Provider/Provider.csproj
dotnet run --project src/Client/Client.csproj
```
