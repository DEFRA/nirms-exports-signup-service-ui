using Defra.Trade.Common.Api.Health;
using Defra.Trade.Common.Api.Infrastructure;
using Defra.Trade.Common.AppConfig;
using Defra.Trade.Common.Security.Authentication.Infrastructure;
using Defra.Trade.ReMoS.AssuranceService.UI.Core.Configuration;
using Defra.Trade.ReMoS.AssuranceService.UI.Hosting.Extensions;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.FeatureManagement;
using Serilog;
using Serilog.Events;

// Configure basic logging to be able to log errors during ASP.NET Core startup
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Override("Microsoft", LogEventLevel.Information)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    Log.Information("Starting the web host");

    var builder = WebApplication.CreateBuilder(args);

    // Full setup of serilog. We read log settings from appsettings.json
    builder.Services.AddSerilog((services, configuration) => configuration
        .ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext());

    builder.Services.AddApplicationInsightsTelemetry();
    builder.Configuration.ConfigureTradeAppConfiguration(settings =>
    {
        settings.UseKeyVaultSecrets = true;
        settings.RefreshKeys.Add("RemosSignUpService:Sentinel");
    });
    builder.Services.Configure<AppConfigurationService>(builder.Configuration.GetSection("Apim:Internal"));
    builder.Services.Configure<EhcoIntegration>(builder.Configuration.GetSection("EhcoIntegration"));
    builder.Services.Configure<GoogleTagManager>(builder.Configuration.GetSection("GoogleTagManager"));
    builder.Services.AddServiceConfigurations(builder.Configuration);
    builder.Services.AddApimAuthentication(builder.Configuration.GetSection("Apim:Internal"));
    builder.Services.AddTradeApi(builder.Configuration);
    builder.Services.AddHealthChecks();
    builder.Services.AddFeatureManagement();

    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie(options =>
        {
            options.LoginPath = "/Index";
            options.SlidingExpiration = true;
            options.Cookie.Name = "authentication";
        });

    builder.Services.AddAntiforgery(options => options.Cookie.Name = "anti-forgery");

    builder.Services.AddRazorPages(options =>
        {
            options.Conventions.AllowAnonymousToFolder("/Errors");
            options.Conventions.AllowAnonymousToFolder("/Footer");
        })
        .AddMvcOptions(options =>
        {
            var policy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build();
            options.Filters.Add(new AuthorizeFilter(policy));
        })
        .AddCustomRouting();

    builder.Services.Configure<CookiePolicyOptions>(options =>
    {
        // This lambda determines whether user consent for non-essential
        // cookies is needed for a given request.
        options.CheckConsentNeeded = context => true;
        options.MinimumSameSitePolicy = SameSiteMode.None;
        options.Secure = CookieSecurePolicy.Always;
    });

    var app = builder.Build();

    // We want to log all HTTP requests
    app.UseSerilogRequestLogging(options =>
        options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} ({UserId}) responded {StatusCode} in {Elapsed:0.0000}ms");

    app.Use(async (context, next) =>
    {
        var headers = context.Response.Headers;
        headers.CacheControl = "no-cache, no-store, must-revalidate";
        headers.Pragma = "no-cache";
        headers.ContentSecurityPolicy = "default-src *; style-src 'self' 'unsafe-inline'; script-src 'self' 'unsafe-inline' https:; img-src 'self' www.googletagmanager.com data:;";
        headers.XFrameOptions = "DENY";
        headers.XXSSProtection = "1; mode=block";
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "same-origin";
        headers["X-Permitted-Cross-Domain-Policies"] = "none";
        await next();
    });

    if (!app.Environment.IsDevelopment())
    {
        app.UseExceptionHandler("/Errors/Error");
        // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
        app.UseHsts();
    }

    app.UseStatusCodePagesWithReExecute("/Errors/{0}");
    app.UseTradeHealthChecks();
    app.UseCookiePolicy();
    app.UseHttpsRedirection();
    app.UseStaticFiles();
    app.UseRouting();
    app.UseAuthentication();
    app.UseAuthorization();
    app.MapRazorPages();

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Host terminated unexpectedly");
}
finally
{
    Log.CloseAndFlush();
}
