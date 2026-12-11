using LinqToDB;
using LinqToDB.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Service.PlayerModule.Models;
using Service.PlayerModule.Policies;
using Service.PlayerModule.Repositories;
using Service.Shared;

namespace Service.PlayerModule.Services;

// Player operations shared by every module and API.
public sealed class PlayerService(IPlayerRepository players, AppDbContext db, IUserProfilePolicy profilePolicy)
{
    // Maps a JWT subject (GoTrue user id) to Player.Id, the gameplay ID used by tickets, rosters and
    // connection tokens. Throws 409 until the profile has been initialized (POST /players/initial).
    public async Task<Guid> GetRequiredActivePlayerIdAsync(string authId, CancellationToken cancellationToken)
    {
        var player = await players.FindByAuthIdAsync(authId, cancellationToken);
        if (player == null)
            throw new ServiceException(404, $"Player with auth ID {authId} not found.");
        if (player.Status != PlayerStatus.Active)
            throw new ServiceException(403, "Player is banned.");
        return player.Id;
    }
    
    public async Task<Player> InitializePlayerAsync(string authId, string? displayName, CancellationToken cancellationToken)
    {
        var player = await players.InitializeAsync(authId, displayName, cancellationToken);
        if (player.Status != PlayerStatus.Active)
            throw new ServiceException(403, "Player is banned.");
        return player;
    }
    
    public async Task<Player> GetRequiredPlayerAsync(string authId, CancellationToken cancellationToken)
    {
        var player = await players.FindByAuthIdAsync(authId, cancellationToken);
        return player ?? throw new ServiceException(404, $"Player with auth ID {authId} not found.");
    }
    
    public async Task<Player> GetRequiredPlayerAsync(Guid playerId, CancellationToken cancellationToken)
    {
        var player = await players.FindByIdAsync(playerId, cancellationToken);
        return player ?? throw new ServiceException(404, $"Player {playerId} not found.");
    }
    
    // Active players whose name contains the text (case-insensitive), or the player with that exact ID, sorted by
    // name. Leaves out the caller and players blocked either way; IsFriend marks the caller's friends.
    // Keyset: (Name, Id) ascending.
    public async Task<Page<(Player Player, bool IsFriend)>> SearchPlayersAsync(string authId, string? query,
        string? cursor, int? limit, CancellationToken cancellationToken)
    {
        var take = Paging.ClampLimit(limit);
        var after = Paging.Decode(cursor, 2);
        var callerId = await GetRequiredActivePlayerIdAsync(authId, cancellationToken);
        var text = query?.Trim() ?? string.Empty;
        var candidates = db.Players.AsNoTracking()
            .Where(p => p.Status == PlayerStatus.Active && p.Id != callerId)
            .Where(p => !db.BlacklistEntries.Any(b =>
                (b.PlayerId == callerId && b.BlockedPlayerId == p.Id) ||
                (b.PlayerId == p.Id && b.BlockedPlayerId == callerId)));
        if (Guid.TryParse(text, out var playerId))
            candidates = candidates.Where(p => p.Id == playerId);
        else if (text.Length < PlayerModelLimits.SearchMinLength)
            throw new ServiceException(400,
                $"Enter at least {PlayerModelLimits.SearchMinLength} characters of the name, or a player ID.");
        else
        {
            var pattern = "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            candidates = candidates.Where(p => EF.Functions.ILike(p.Name, pattern, "\\"));
        }
        if (after is not null)
        {
            var name = after.String(0);
            var id = after.Guid(1);
            candidates = candidates.Where(p => string.Compare(p.Name, name) > 0
                                               || (p.Name == name && p.Id > id));
        }

        // EF's ToListAsync, named in full: LinqToDB has one with the same signature.
        var rows = await EntityFrameworkQueryableExtensions.ToListAsync(candidates
            .OrderBy(p => p.Name)
            .ThenBy(p => p.Id)
            .Take(take + 1)
            .Select(p => new
            {
                Player = p,
                IsFriend = db.Friends.Any(f =>
                    (f.PlayerId == callerId && f.FriendId == p.Id) || (f.PlayerId == p.Id && f.FriendId == callerId)),
            }), cancellationToken);
        return Paging.ToPage(rows, take, r => Paging.Encode(r.Player.Name, r.Player.Id))
            .Map(r => (r.Player, r.IsFriend));
    }

    // Changes the player's own name, avatar and/or profile background; null leaves a field unchanged.
    // IUserProfilePolicy decides which values are allowed. Returns the updated profile.
    public async Task<Player> UpdateProfileAsync(string authId, string? name, string? avatarId, string? backgroundId,
        CancellationToken cancellationToken)
    {
        var player = await GetRequiredPlayerAsync(authId, cancellationToken);
        if (player.Status != PlayerStatus.Active)
            throw new ServiceException(403, "Player is banned.");

        if (name is not null)
        {
            name = name.Trim();
            if (!profilePolicy.ValidatePlayerName(name, out var nameError))
                throw new ServiceException(400, nameError ?? "This name is not allowed.");
            // The column sizes stay a hard cap, whatever the policy allows.
            if (name.Length > PlayerModelLimits.NameColumnMaxLength)
                throw new ServiceException(400, "This name is too long.");
        }
        if (avatarId is not null && (!profilePolicy.ValidateAvatar(player.Id, avatarId, out var avatarError)
                || avatarId.Length > PlayerModelLimits.AvatarIdMaxLength))
            throw new ServiceException(400, avatarError ?? "This avatar is not allowed.");
        if (backgroundId is not null && (!profilePolicy.ValidateBackground(player.Id, backgroundId, out var backgroundError)
                || backgroundId.Length > PlayerModelLimits.BackgroundIdMaxLength))
            throw new ServiceException(400, backgroundError ?? "This profile background is not allowed.");

        if (name is null && avatarId is null && backgroundId is null)
            return player;

        var update = db.Players.ToLinqToDB().Where(p => p.Id == player.Id).AsUpdatable();
        if (name is not null)
            update = update.Set(p => p.Name, name);
        if (avatarId is not null)
            update = update.Set(p => p.AvatarId, avatarId);
        if (backgroundId is not null)
            update = update.Set(p => p.BackgroundId, backgroundId);
        await update.UpdateAsync(cancellationToken);

        await players.InvalidateCacheAsync(player.Id, player.AuthId, cancellationToken);
        return await GetRequiredPlayerAsync(player.Id, cancellationToken);
    }
}
