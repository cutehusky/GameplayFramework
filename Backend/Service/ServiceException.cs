namespace Service;

// A request-level failure with an HTTP-style status code. The REST API returns it as a problem response;
// the gRPC API maps it to the matching gRPC status. Module-specific exceptions derive from it.
public class ServiceException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
