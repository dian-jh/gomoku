using Gomoku.Ai.Managed;
using Gomoku.Core.Application.Actors;
using Gomoku.Core.Application.Controller;
using Gomoku.Web.Components;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddSingleton<Func<IGameController>>(_ => static () => new GameController());
builder.Services.AddSingleton<Func<ISearchEngine>>(_ => static () => SearchStrategyFactory.Create(SearchStrategyKind.Random));

WebApplication app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
