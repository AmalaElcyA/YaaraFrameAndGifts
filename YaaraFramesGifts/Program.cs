using YaaraFramesGifts.Components;
using YaaraFramesGifts.Data;
using Microsoft.EntityFrameworkCore;
using YaaraFramesGifts.Api;
using YaaraFramesGifts.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using YaaraFramesGifts.Models;
using YaaraFramesGifts.Security;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore.Diagnostics;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddControllersWithViews();
builder.Services.AddSwaggerGen();
builder.Services.AddProblemDetails();
builder.Services.AddDbContext<YaaraDbContext>(options =>
{
    options.ConfigureWarnings(warnings =>
        warnings.Ignore(RelationalEventId.PendingModelChangesWarning));
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("DefaultConnection"),
        sqlServer => sqlServer.MigrationsAssembly("YaaraFramesGifts.Shared"));
});
builder.Services.AddSharedAdminDataProtection(builder.Configuration, builder.Environment);
builder.Services.AddSingleton<AdminAccessTokenService>();
builder.Services.AddScoped<IPasswordHasher<AdminUser>, PasswordHasher<AdminUser>>();
builder.Services.AddIdentity<CustomerUser, IdentityRole>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<YaaraDbContext>()
    .AddDefaultTokenProviders();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "YaaraFramesGifts.Customer.Auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.LoginPath = "/sign-in";
    options.AccessDeniedPath = "/sign-in";
    options.ExpireTimeSpan = TimeSpan.FromDays(30);
    options.SlidingExpiration = true;
});
builder.Services.AddScoped<IUserClaimsPrincipalFactory<CustomerUser>, CustomerClaimsPrincipalFactory>();
builder.Services.AddAuthentication()
    .AddAdminBearer();
var googleClientId = builder.Configuration["Authentication:Google:ClientId"];
var googleClientSecret = builder.Configuration["Authentication:Google:ClientSecret"];
if (!string.IsNullOrWhiteSpace(googleClientId)
    && !string.IsNullOrWhiteSpace(googleClientSecret))
{
    builder.Services.AddAuthentication()
        .AddGoogle("Google", options =>
        {
            options.SignInScheme = IdentityConstants.ExternalScheme;
            options.ClientId = googleClientId;
            options.ClientSecret = googleClientSecret;
            options.CallbackPath = "/signin-google";
            options.SaveTokens = false;
            options.ClaimActions.MapJsonKey("picture", "picture");
            options.ClaimActions.MapJsonKey("email_verified", "email_verified");
        });
}

var facebookAppId = builder.Configuration["Authentication:Facebook:AppId"];
var facebookAppSecret = builder.Configuration["Authentication:Facebook:AppSecret"];
if (!string.IsNullOrWhiteSpace(facebookAppId)
    && !string.IsNullOrWhiteSpace(facebookAppSecret))
{
    builder.Services.AddAuthentication()
        .AddFacebook("Facebook", options =>
        {
            options.SignInScheme = IdentityConstants.ExternalScheme;
            options.AppId = facebookAppId;
            options.AppSecret = facebookAppSecret;
            options.CallbackPath = "/signin-facebook";
            options.Scope.Add("email");
            options.Fields.Add("email");
            options.Fields.Add("name");
            options.Fields.Add("picture");
            options.ClaimActions.MapCustomJson(
                "picture",
                user => user.TryGetProperty("picture", out var picture)
                    && picture.TryGetProperty("data", out var data)
                    && data.TryGetProperty("url", out var url)
                        ? url.GetString()
                        : null);
            options.SaveTokens = false;
        });
}

builder.Services.Configure<TwilioSmsOptions>(
    builder.Configuration.GetSection("Sms:Twilio"));
builder.Services.AddHttpClient<ITwilioSmsSender, TwilioSmsSender>();
builder.Services.AddScoped<IPasswordHasher<PhoneOtpChallenge>, PasswordHasher<PhoneOtpChallenge>>();
builder.Services.AddScoped<IPhoneOtpService, PhoneOtpService>();
builder.Services.AddScoped<ICustomerAccountService, CustomerAccountService>();
builder.Services.AddScoped<ICustomerProfileService, CustomerProfileService>();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("customer-otp", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 8,
                Window = TimeSpan.FromMinutes(10),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(AdminAuthenticationDefaults.Policy, policy =>
    {
        policy.AddAuthenticationSchemes(AdminAuthenticationDefaults.Scheme);
        policy.RequireRole("Admin");
    });
builder.Services.AddHttpClient<IYaaraApiClient, YaaraApiClient>();
builder.Services.AddScoped<CartSession>();
builder.Services.AddScoped<ICategoryService, CategoryService>();
builder.Services.AddScoped<IProductService, ProductService>();
builder.Services.AddScoped<ICartApiService, CartApiService>();
builder.Services.AddHttpClient();
builder.Services.AddScoped<ICheckoutService, CheckoutService>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    await using var scope = app.Services.CreateAsyncScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<YaaraDbContext>();
    await dbContext.Database.MigrateAsync();
    await DbSeeder.SeedAsync(dbContext);
}

app.UseWhen(
    context => context.Request.Path.StartsWithSegments("/api"),
    api =>
    {
        api.UseExceptionHandler();
        api.UseStatusCodePages();
    });

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseWhen(
        context => !context.Request.Path.StartsWithSegments("/api"),
        pages => pages.UseExceptionHandler("/Error", createScopeForErrors: true));
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseWhen(
    context => !context.Request.Path.StartsWithSegments("/api")
        && !context.Request.Path.StartsWithSegments("/auth/otp")
        && !context.Request.Path.StartsWithSegments("/profile/phone"),
    pages => pages.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));
app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapControllers();
app.UseSwagger();
app.UseSwaggerUI();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
