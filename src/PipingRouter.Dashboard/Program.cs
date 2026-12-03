using PipingRouter.Dashboard.Components;
using PipingRouter.Dashboard.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// 資料夾（samples/、config/）：appsettings 的 DataRoot；空字串時往上找 PipingAutoRouter.sln 所在目錄。
builder.Services.AddSingleton(_ =>
    DataCatalog.Resolve(builder.Configuration["DataRoot"], builder.Environment.ContentRootPath, AppContext.BaseDirectory));
builder.Services.AddSingleton<DashboardService>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStaticFiles();
app.UseAntiforgery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
