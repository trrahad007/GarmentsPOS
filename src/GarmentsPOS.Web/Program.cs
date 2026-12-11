using GarmentsPOS.Application;
using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Infrastructure;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.Web.Authorization;
using GarmentsPOS.Web.Security;
using GarmentsPOS.Web.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddScoped<IRequestContext, HttpRequestContext>();
builder.Services.AddGarmentsAuthentication(builder.Environment);
builder.Services.AddGarmentsAuthorization();

builder.Services.AddControllersWithViews(options => options.AddAreaGuards());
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
    await app.Services.InitializeDatabaseAsync();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets().AllowAnonymous();
app.MapHealthChecks("/health").AllowAnonymous();
app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

await app.RunAsync();

/// <summary>Exposed for WebApplicationFactory in integration tests.</summary>
public partial class Program;
