# Yaara Frames & Gifts Admin

The Admin app hosts the protected catalog APIs and management UI and can run without the storefront process. It uses the shared EF Core model and migrations and connects directly to the configured catalog SQL Server database; it does not create another database or connect to SQL Server from the browser.

## Configuration

- `ConnectionStrings__DefaultConnection` configures the Admin app's SQL Server connection to the catalog database. The Admin app reads its own configuration and does not load settings from or require the storefront app to be running.
- For local development, store the connection string in Admin user secrets instead of committing it to `appsettings.json`:

  ```powershell
  dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<your SQL Server connection string>" `
    --project .\YaaraFramesGifts.Admin\YaaraFramesGifts.Admin.csproj
  ```

  In a hosted environment, configure `ConnectionStrings__DefaultConnection` through the platform's secret or environment-variable settings.
- `AdminApi__BaseUrl` is the Admin app's own root URL. The Development profile uses HTTP locally; use HTTPS in every non-Development environment.
- `AdminAuth__KeyRingPath` must be a persistent directory accessible to the Admin app in non-Development environments. Share this key ring with the storefront only if the storefront also needs to validate Admin-issued bearer tokens.
- Configure bootstrap administrators through environment variables or a secret store, never checked-in settings files. For each indexed user, provide:
  - `AdminBootstrap__Users__0__Username`
  - `AdminBootstrap__Users__0__Password`
  - `AdminBootstrap__Users__0__FullName`
  - `AdminBootstrap__Users__0__Email`

Additional administrators can use indices `1`, `2`, and so on. Bootstrap accounts are created only when their normalized username does not already exist. Passwords must be at least 12 characters and contain lowercase, uppercase, numeric, and non-alphanumeric characters. Passwords are stored as hashes.

## IIS deployment

The Admin app fails startup outside Development if `AdminAuth__KeyRingPath` is missing. Create a persistent directory outside the publish folder, such as `C:\ProgramData\YaaraFramesGifts\AdminKeyRing`, and grant Modify permission on it to the Admin IIS application-pool identity. For example, replace the pool name below with the name configured in IIS:

```powershell
New-Item -ItemType Directory -Force C:\ProgramData\YaaraFramesGifts\AdminKeyRing
icacls C:\ProgramData\YaaraFramesGifts\AdminKeyRing /grant `
  "IIS AppPool\YaaraFramesGiftsAdmin:(OI)(CI)M"
```

Set `AdminAuth__KeyRingPath` to this directory for the Admin site. If the storefront also validates Admin-issued tokens, configure both apps to use the same directory. One option is to add the setting to the Admin site's `web.config`, inside the existing `<aspNetCore>` element:

```xml
<environmentVariables>
  <environmentVariable name="AdminAuth__KeyRingPath"
                       value="C:\ProgramData\YaaraFramesGifts\KeyRing" />
</environmentVariables>
```

Keep the directory outside the publish folder so deployments do not replace the keys. If the storefront validates Admin-issued tokens, separate keys prevent it from validating those tokens.

## Database migration

The `AddAdminUsers` migration adds the administrator account table, and `PersistCategoryImages` adds an optional image URL to Categories. They apply to the existing catalog database; neither creates another database. From the repository root, apply pending migrations using the Admin app's configuration:

```powershell
dotnet ef database update `
  --project .\YaaraFramesGifts.Shared\YaaraFramesGifts.Shared.csproj `
  --startup-project .\YaaraFramesGifts.Admin\YaaraFramesGifts.Admin.csproj
```

Development startup applies pending migrations automatically. Apply migrations deliberately before production deployment; production startup does not migrate the database.

## Catalog administration

The Admin UI manages Categories and Products through `/api/admin/categories` and `/api/admin/products`. These Admin-hosted APIs use the configured catalog database directly and do not call the storefront app. They provide paginated, searchable, sortable lists and use duplicate, foreign-key, and dependent-record deletion checks. Categories and Products do not have persisted active/inactive fields, so no status toggle is offered.

Administrators can upload JPG, JPEG, PNG, and WEBP catalog images up to 5 MB through the protected `/api/admin/images` endpoint. Images are stored under the Admin app's `wwwroot/uploads/catalog` directory and served as static files. Ensure the Admin app identity can write to this directory and that deployments preserve it; otherwise uploaded image URLs will stop working after a deployment.

Admin login posts username and password to `/api/admin/auth/login`. The API validates credentials against `AdminUsers`, rejects inactive accounts, and returns a short-lived protected bearer token. Admin UI pages use a local secure cookie, and Admin APIs enforce the administrator policy server-side.
