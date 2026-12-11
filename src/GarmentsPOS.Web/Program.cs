using GarmentsPOS.Application;
using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Infrastructure;
using GarmentsPOS.Web.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddScoped<IRequestContext, HttpRequestContext>();

builder.Services.AddControllersWithViews();
builder.Services.AddHealthChecks();

var app = builder.Build();

if (string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString(GarmentsPOS.Infrastructure.DependencyInjection.ConnectionStringName)))
{
    app.Logger.LogWarning(
        "No 'ConnectionStrings:{Name}' is configured. Pages that use the database will fail. See README → Database setup.",
        GarmentsPOS.Infrastructure.DependencyInjection.ConnectionStringName);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();

app.MapStaticAssets();
app.MapHealthChecks("/health");
app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

await app.RunAsync();

/// <summary>Exposed for WebApplicationFactory in integration tests.</summary>
public partial class Program;
