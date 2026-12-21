using GarmentsPOS.Application;
using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Infrastructure;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.Infrastructure.Seeding;
using GarmentsPOS.Web.Authorization;
using GarmentsPOS.Web.Middleware;
using Microsoft.AspNetCore.Mvc;
using GarmentsPOS.Web.Security;
using GarmentsPOS.Web.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
// Uploaded files (product photos) live outside wwwroot and are sent by authorized controllers.
builder.Services.PostConfigure<GarmentsPOS.Infrastructure.Files.FileStorageOptions>(o =>
    o.RootPath = string.IsNullOrWhiteSpace(o.RootPath) ? Path.Combine(builder.Environment.ContentRootPath, "App_Data", "uploads") : o.RootPath);

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddScoped<IRequestContext, HttpRequestContext>();
builder.Services.AddGarmentsAuthentication(builder.Environment);
builder.Services.AddGarmentsAuthorization();
builder.Services.AddGarmentsRateLimiting(builder.Configuration);

builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
    context.ProblemDetails.Extensions["correlationId"] = context.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddControllersWithViews(options =>
{
    options.AddAreaGuards();
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()); // every POST/PUT/DELETE needs a token
});
builder.Services.AddHealthChecks();

var app = builder.Build();

var hasConnectionString = !string.IsNullOrWhiteSpace(
    app.Configuration.GetConnectionString(GarmentsPOS.Infrastructure.DependencyInjection.ConnectionStringName));
if (!hasConnectionString)
{
    app.Logger.LogWarning(
        "No 'ConnectionStrings:{Name}' is configured. Pages that use the database will fail. See README → Database setup.",
        GarmentsPOS.Infrastructure.DependencyInjection.ConnectionStringName);
}
else if (app.Configuration.GetValue<bool>("Database:InitializeOnStartup"))
{
    // Development convenience: apply migrations and run the idempotent seeders.
    var seed = app.Configuration.GetSection(DevelopmentSeedOptions.SectionName).Get<DevelopmentSeedOptions>();
    var seedPassword = app.Environment.IsDevelopment() && seed is { Enabled: true } ? seed.Password : null;
    await app.Services.InitializeDatabaseAsync(seedPassword);
}

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();

if (!app.Environment.IsDevelopment())
{
    // Development keeps the detailed developer exception page.
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/Home/Status/{0}");
if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection(); // the Development "http" profile has no HTTPS port to redirect to
}
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<RequirePasswordChangeMiddleware>();
app.UseAuthorization();

app.MapStaticAssets().AllowAnonymous();
app.MapHealthChecks("/health").AllowAnonymous();
app.MapControllerRoute(
        name: "areas",
        pattern: "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}")
    .WithStaticAssets();
app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

await app.RunAsync();

/// <summary>Exposed for WebApplicationFactory in integration tests.</summary>
public partial class Program;
