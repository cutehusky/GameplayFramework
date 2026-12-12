using System.Net.Http.Headers;
using System.Security.Claims;
using Grpc.Core;
using Service;

namespace GrcpAPI.Services;

// Helpers shared by the gRPC services.
internal static class GrpcCalls
{
    public static Guid ParseId(string value, string field)
    {
        if (Guid.TryParse(value, out var id) && id != Guid.Empty)
            return id;
        throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be a non-empty GUID."));
    }

    // GoTrue user ID ("sub") of the authenticated caller.
    public static string AuthId(ServerCallContext context) =>
        context.GetHttpContext().User.FindFirstValue("sub")
        ?? throw new RpcException(new Status(StatusCode.Unauthenticated, "A valid player token is required."));

    // The game server's MATCH_SERVER_KEY from "authorization: Bearer <key>".
    public static string CallbackKey(ServerCallContext context)
    {
        var header = context.RequestHeaders.GetValue("authorization");
        if (AuthenticationHeaderValue.TryParse(header, out var authorization) &&
            authorization.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(authorization.Parameter))
            return authorization.Parameter;
        throw new RpcException(new Status(StatusCode.Unauthenticated, "A game server credential is required."));
    }

    // Same meaning as the REST status codes the services raise.
    public static StatusCode ToStatusCode(int httpStatus) => httpStatus switch
    {
        400 => StatusCode.InvalidArgument,
        401 => StatusCode.Unauthenticated,
        403 => StatusCode.PermissionDenied,
        404 => StatusCode.NotFound,
        409 => StatusCode.FailedPrecondition,
        429 => StatusCode.ResourceExhausted,
        503 => StatusCode.Unavailable,
        _ => StatusCode.Unknown
    };
}

// Maps ServiceException (HTTP-style status, including MatchmakingException) to an RpcException for every gRPC call.
internal sealed class ServiceExceptionInterceptor : Grpc.Core.Interceptors.Interceptor
{
    public override async Task ServerStreamingServerHandler<TRequest, TResponse>(TRequest request,
        IServerStreamWriter<TResponse> responseStream, ServerCallContext context,
        ServerStreamingServerMethod<TRequest, TResponse> continuation)
    {
        try
        {
            await continuation(request, responseStream, context);
        }
        catch (ServiceException exception)
        {
            throw new RpcException(new Status(GrpcCalls.ToStatusCode(exception.StatusCode), exception.Message));
        }
    }

    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(TRequest request,
        ServerCallContext context, UnaryServerMethod<TRequest, TResponse> continuation)
    {
        try
        {
            return await continuation(request, context);
        }
        catch (ServiceException exception)
        {
            throw new RpcException(new Status(GrpcCalls.ToStatusCode(exception.StatusCode), exception.Message));
        }
    }
}
