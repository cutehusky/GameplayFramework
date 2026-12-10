using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Service;

namespace RestfulAPI;

// Global handler for ServiceException (including MatchmakingException) from any endpoint:
// returns a problem response with the exception's status code and message.
// Other exceptions fall through to the default handler (500 without details).
internal sealed class ServiceExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is not ServiceException serviceException)
            return false;

        context.Response.StatusCode = serviceException.StatusCode;
        context.Response.Headers.CacheControl = "no-store";
        // Game server callbacks and player endpoints both use bearer credentials.
        if (serviceException.StatusCode == StatusCodes.Status401Unauthorized)
            context.Response.Headers.WWWAuthenticate = "Bearer";

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = serviceException.StatusCode,
                Detail = serviceException.Message
            }
        });
    }
}
