using CertSight.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CertSight.Web.Components.Pages;

internal static partial class CertSightHealthEndpoints
{
    public static void MapCertSightHealth(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/healthz", () => Results.NoContent()).AllowAnonymous();
        endpoints.MapGet("/healthz/ready", async (
            CertSightDbContext dbContext,
            ILoggerFactory loggerFactory,
            CancellationToken cancellationToken) =>
        {
            try
            {
                if (!await dbContext.Database.CanConnectAsync(cancellationToken)
                    || (await dbContext.Database.GetPendingMigrationsAsync(cancellationToken)).Any())
                {
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                }

                return Results.NoContent();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                LogReadinessFailed(loggerFactory.CreateLogger("CertSight.Readiness"), exception);
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        }).AllowAnonymous();
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Readiness check failed.")]
    private static partial void LogReadinessFailed(ILogger logger, Exception exception);
}
