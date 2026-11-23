using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace CertSight.Web.Components.Pages;

/// <summary>Renders the Worker banner alone, so that open pages keep it up to date without reloading (wwwroot/worker-status.js).</summary>
internal static class WorkerStatusEndpoint
{
    public static IEndpointConventionBuilder MapWorkerStatus(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/status/worker", async (IServiceProvider services, ILoggerFactory loggerFactory, bool? running) =>
        {
            await using var renderer = new HtmlRenderer(services, loggerFactory);
            var html = await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var output = await renderer.RenderComponentAsync<WorkerStatusBanner>(
                    ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(WorkerStatusBanner.ShowWhenRunning)] = running == true }));
                return output.ToHtmlString();
            });
            return Results.Content(html, "text/html");
        });
}
