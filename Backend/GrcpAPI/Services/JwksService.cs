using Grpc.Core;
using Service;

namespace GrcpAPI.Services;

public sealed class JwksService(JwkService jwkService) : Jwks.JwksBase
{
    public override Task<GetPublicKeysReply> GetPublicKeys(GetPublicKeysRequest request, ServerCallContext context)
    {
        var reply = new GetPublicKeysReply();
        foreach (var key in jwkService.PublicJwks.GetProperty("keys").EnumerateArray())
        {
            reply.Keys.Add(new PublicJwk
            {
                Kty = key.GetProperty("kty").GetString()!,
                Alg = key.GetProperty("alg").GetString()!,
                Use = key.GetProperty("use").GetString()!,
                Kid = key.GetProperty("kid").GetString()!,
                N = key.GetProperty("n").GetString()!,
                E = key.GetProperty("e").GetString()!
            });
        }
        return Task.FromResult(reply);
    }
}
