# Customer authentication and profiles

The storefront uses ASP.NET Core Identity with SQL Server-backed customer accounts and an HttpOnly authentication cookie. The existing Admin authentication and `AdminUsers` table remain separate. Customers can browse and use the anonymous cart without signing in; the profile page is protected. The current storefront does not yet include a checkout or order-management flow.

## Database

Apply the new shared-model migration before deploying the updated storefront:

```powershell
dotnet ef database update `
  --project .\YaaraFramesGifts.Shared\YaaraFramesGifts.Shared.csproj `
  --startup-project .\YaaraFramesGifts\YaaraFramesGifts.csproj
```

Use the storefront's `ConnectionStrings:DefaultConnection` to point both the storefront and Admin app at the same SQL Server database. Development startup applies pending migrations automatically; production startup does not.

Customer Identity uses the unprefixed tables `Users`, `Roles`, `RoleClaims`, `UserClaims`, `UserLogins`, `UserRoles`, and `UserTokens`. The table-rename migration preserves existing Identity data and seeds the `Customer` and `Support` roles in `Roles`.

## Local secrets

Configure local credentials with the storefront project's user-secrets store. Never add real OAuth or SMS credentials to `appsettings*.json` or source control.

```powershell
$project = ".\YaaraFramesGifts\YaaraFramesGifts.csproj"
dotnet user-secrets set "Authentication:Google:ClientId" "<Google client ID>" --project $project
dotnet user-secrets set "Authentication:Google:ClientSecret" "<Google client secret>" --project $project
dotnet user-secrets set "Authentication:Facebook:AppId" "<Facebook app ID>" --project $project
dotnet user-secrets set "Authentication:Facebook:AppSecret" "<Facebook app secret>" --project $project
dotnet user-secrets set "Sms:Twilio:AccountSid" "<Twilio account SID>" --project $project
dotnet user-secrets set "Sms:Twilio:AuthToken" "<Twilio auth token>" --project $project
dotnet user-secrets set "Sms:Twilio:FromNumber" "<Twilio-capable E.164 sender number>" --project $project
```

Alternatively, set these configuration environment variables in the hosting platform's secret manager:

- `Authentication__Google__ClientId`
- `Authentication__Google__ClientSecret`
- `Authentication__Facebook__AppId`
- `Authentication__Facebook__AppSecret`
- `Sms__Twilio__AccountSid`
- `Sms__Twilio__AuthToken`
- `Sms__Twilio__FromNumber`
- `AdminAuth__KeyRingPath`

Google and Facebook buttons are enabled only when both credentials for the provider are configured.

## Google OAuth

1. Create a Google OAuth client for a Web application in Google Cloud Console.
2. Add the storefront origin to Authorized JavaScript origins.
3. Add `https://<storefront-host>/signin-google` to Authorized redirect URIs. For the HTTP development profile, use `http://localhost:5029/signin-google`.
4. Put the client ID and secret in user secrets or the hosting secret store as above.

The Google sign-in requests the user's basic profile and email. A Google identity is created on first successful sign-in; subsequent sign-ins use the stored provider login.

## Facebook OAuth

1. Create a Facebook app and enable Facebook Login for Web.
2. Request the `email` and `public_profile` permissions.
3. Add `https://<storefront-host>/signin-facebook` to Valid OAuth Redirect URIs. For the HTTP development profile, use `http://localhost:5029/signin-facebook`.
4. Set the Facebook app ID and secret as described above, and enable the app for the intended audience in Meta's app settings.

Facebook may not provide an email or profile picture for every account. The customer can add a picture from My Profile.

Accounts are never merged just because their email addresses match. If an email already belongs to a different sign-in, sign in with that method and connect Google or Facebook from My Profile. Linking requires an authenticated customer session and a successful provider callback.

## Twilio SMS

1. Create a Twilio account and obtain an SMS-capable sender number that can send to the countries you plan to support.
2. For a Twilio trial account, verify destination numbers before testing.
3. Store the Account SID, Auth Token, and sender number in user secrets or a hosting secret manager.

OTP codes are generated with a cryptographic random-number generator and stored only as Identity password hashes. Codes expire after five minutes, have at most five verification attempts, can be resent after 60 seconds, and are limited to five messages per phone number per hour. The endpoints also have an IP-based rate limit. The site does not reveal whether a number already has an account.

The country selector currently offers India, United States/Canada, United Kingdom, and Australia. The server validates E.164 numbers; extend the selector as needed for additional markets.

## Production data-protection keys

The storefront already requires a persistent, private data-protection key directory through `AdminAuth:KeyRingPath` outside Development. The customer Identity cookies and external sign-in state use that same configured provider/key ring; their cookie and provider schemes remain distinct from the Admin bearer scheme. Preserve the key directory across deployments and grant the storefront process write access, or existing customer cookies and in-flight sign-ins will no longer validate.

Customer auth cookies are HttpOnly, SameSite=Lax, and Secure in non-Development environments. Configure the public site and OAuth callback URLs to use HTTPS in production.

## Manual verification

1. Run the storefront and verify that public catalog, category, product, and cart pages still work without sign-in.
2. Visit `/sign-up`, request a mobile code, then enter it. Verify a new user and confirmed phone are stored and the header changes to the profile menu.
3. Verify wrong, expired, repeated, and rate-limited OTP flows; confirm no code is stored in plaintext.
4. Sign in with configured Google and Facebook accounts. Test the first-login profile creation, repeat login, provider link from `/profile`, and account-link conflict handling.
5. Update a name and a valid image, verify invalid file type/size is rejected, and change a phone only after OTP verification.
6. Visit `/profile` while signed out and verify redirect to `/sign-in`; complete login and verify return to the requested page.
7. Log out and verify the cookie is removed, the homepage is loaded, and the header returns to guest links.

Live OAuth callbacks and SMS delivery require provider-created credentials and cannot be exercised against the external providers without them.
