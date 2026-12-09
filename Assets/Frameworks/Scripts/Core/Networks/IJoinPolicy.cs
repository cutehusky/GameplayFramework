// Server-only: compiled into Dedicated Server builds (UNITY_SERVER) and the editor; excluded from client player builds.
#if UNITY_SERVER || UNITY_EDITOR
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Frameworks.Scripts.Core.Networks
{
    /// <summary>
    /// Decides whether a roster player may join the match after the server finalized it.
    /// Set it on <see cref="DedicatedServerManagement.JoinPolicy"/>.
    /// Before finalize, roster players always join and rejoin without consulting the policy.
    /// </summary>
    public interface IJoinPolicy
    {
        /// <summary>
        /// Late join: the player was not connected when the server finalized the match
        /// (backend status Pending) and is joining for the first time.
        /// </summary>
        /// <param name="playerId">Roster player ID (the connection token subject).</param>
        UniTask<bool> CanLateJoinAsync(string playerId, CancellationToken cancellationToken);

        /// <summary>
        /// Rejoin: the player was in the match after the roster closed, left, and is coming back
        /// (backend status Leave).
        /// </summary>
        /// <param name="playerId">Roster player ID (the connection token subject).</param>
        UniTask<bool> CanRejoinAsync(string playerId, CancellationToken cancellationToken);
    }

    public sealed class AllowJoinPolicy : IJoinPolicy
    {
        public UniTask<bool> CanLateJoinAsync(string playerId, CancellationToken cancellationToken) =>
            UniTask.FromResult(true);

        public UniTask<bool> CanRejoinAsync(string playerId, CancellationToken cancellationToken) =>
            UniTask.FromResult(true);
    }

    public sealed class DenyJoinPolicy : IJoinPolicy
    {
        public UniTask<bool> CanLateJoinAsync(string playerId, CancellationToken cancellationToken) =>
            UniTask.FromResult(false);

        public UniTask<bool> CanRejoinAsync(string playerId, CancellationToken cancellationToken) =>
            UniTask.FromResult(false);
    }
}
#endif
