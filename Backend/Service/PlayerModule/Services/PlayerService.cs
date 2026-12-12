using LinqToDB;
using LinqToDB.EntityFrameworkCore;
using LinqToDB.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NpgsqlTypes;
using Service.PlayerModule.Dtos;
using Service.PlayerModule.Models;
using Service.PlayerModule.Policies;
using Service.PlayerModule.Repositories;
using Service.PlayerModule.Views;
using Service.Shared;

namespace Service.PlayerModule.Services;

// Player operations shared by every module and API.
public sealed class PlayerService(IPlayerRepository playerRepo, AppDbContext db, IUserProfilePolicy profilePolicy,
    ILogger<PlayerService> logger)
{
    // Maps a JWT subject (GoTrue user id) to Player.Id, the gameplay ID used by tickets, rosters and
    // connection tokens. Throws 404 until the profile has been initialized.
    public async Task<Guid> GetRequiredActivePlayerIdAsync(string authId, CancellationToken cancellationToken)
    {
        var player = await FindRequiredPlayerAsync(authId, cancellationToken);
        return RequireActive(player).Id;
    }
    
    public async Task<PlayerProfileView> InitializePlayerAsync(string authId, string? displayName,
        CancellationToken cancellationToken)
    {
        var player = await playerRepo.InitializeAsync(authId, displayName, cancellationToken);
        return PlayerProfileView.From(RequireActive(player));
    }

    public async Task<PlayerProfileView> GetRequiredPlayerAsync(string authId, CancellationToken cancellationToken) =>
        PlayerProfileView.From(await FindRequiredPlayerAsync(authId, cancellationToken));

    public async Task<PlayerProfileView> GetRequiredPlayerAsync(Guid playerId, CancellationToken cancellationToken)
        => PlayerProfileView.From(await FindRequiredPlayerAsync(playerId, cancellationToken));

    private async Task<Player> FindRequiredPlayerAsync(Guid playerId, CancellationToken cancellationToken) =>
        await playerRepo.FindByIdAsync(playerId, cancellationToken)
        ?? throw new ServiceException(404, $"Player with ID {playerId} not found.");

    private async Task<Player> FindRequiredPlayerAsync(string authId, CancellationToken cancellationToken) =>
        await playerRepo.FindByAuthIdAsync(authId, cancellationToken)
        ?? throw new ServiceException(404, $"Player with auth ID {authId} not found.");

    private static Player RequireActive(Player player)
    {
        if (player.Status != PlayerStatus.Active)
            throw new ServiceException(403, "Player is banned.");
        return player;
    }

    public async Task<PlayerSettings> GetSettingsAsync(string authId, CancellationToken cancellationToken)
    {
        var player = await FindRequiredPlayerAsync(authId, cancellationToken);
        return PlayerSettings.From(RequireActive(player));
    }

    public async Task UpdateSettingsAsync(string authId, UpdatePlayerSettings request,
        CancellationToken cancellationToken)
    {
        if (request is (null, null, null, null, null))
            throw new ServiceException(400, "At least one setting must be specified.");

        var update = db.Players.ToLinqToDB()
            .Where(p => p.AuthId == authId && p.Status == PlayerStatus.Active)
            .AsUpdatable();
        if (request.CanReceiveFriendRequests is { } receiveFriendRequests)
            update = update.Set(p => p.CanReceiveFriendRequests, receiveFriendRequests);
        if (request.CanReceiveMessagesFromNonFriends is { } receiveMessagesFromNonFriends)
            update = update.Set(p => p.CanReceiveMessagesFromNonFriends, receiveMessagesFromNonFriends);
        if (request.CanJoinToIndividualGroupChatRooms is { } joinToIndividualGroupChatRooms)
            update = update.Set(p => p.CanJoinToIndividualGroupChatRooms, joinToIndividualGroupChatRooms);
        if (request.CanReceiveGroupInvites is { } receiveGroupInvites)
            update = update.Set(p => p.CanReceiveGroupInvites, receiveGroupInvites);
        if (request.CanOtherPlayersSeeFriends is { } otherPlayersSeeFriends)
            update = update.Set(p => p.CanOtherPlayersSeeFriends, otherPlayersSeeFriends);

        await ApplyPlayerUpdateAsync(update, authId, cancellationToken);
    }
    
    // Matches search terms, name fragments, or an exact player ID, filtered by status and sorted by name.
    // Leaves out the caller and players blocked either way; IsFriend marks the caller's friends.
    // Keyset: (Name, Id) ascending.
    public async Task<Page<(PlayerProfileView Player, bool IsFriend)>> SearchPlayersAsync(string authId, string? query,
        string? cursor, int? limit, CancellationToken cancellationToken, PlayerStatus status = PlayerStatus.Active)
    {
        if (!Enum.IsDefined(status))
            throw new ServiceException(400, "Invalid player status.");

        var take = Paging.ClampLimit(limit);
        var after = Paging.Decode(cursor, 2);
        var callerId = await GetRequiredActivePlayerIdAsync(authId, cancellationToken);
        var text = query?.Trim() ?? string.Empty;
        var candidates = db.Players.AsNoTracking()
            .Where(p => p.Status == status && p.Id != callerId)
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
            var pattern = SearchText.ContainsPattern(text);
            candidates = candidates.Where(p => EF.Property<NpgsqlTsVector>(p, SearchText.VectorProperty)
                    .Matches(EF.Functions.PlainToTsQuery(SearchText.Configuration, text))
                || EF.Functions.ILike(p.Name, pattern, "\\"));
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
                Player = new PlayerProfileView(p.Id, p.Name, p.AvatarId, p.BackgroundId),
                IsFriend = db.Friends.Any(f =>
                    (f.PlayerId == callerId && f.FriendId == p.Id) || (f.PlayerId == p.Id && f.FriendId == callerId)),
            }), cancellationToken);
        return Paging.ToPage(rows, take, r => Paging.Encode(r.Player.Name, r.Player.Id))
            .Map(r => (r.Player, r.IsFriend));
    }

    // Changes the player's own name, avatar and/or profile background; null leaves a field unchanged.
    // IUserProfilePolicy decides which values are allowed.
    public async Task UpdateProfileAsync(string authId, UpdatePlayerProfiles request,
        CancellationToken cancellationToken)
    {
        var player = RequireActive(await FindRequiredPlayerAsync(authId, cancellationToken));
        var (name, avatarId, backgroundId) = request;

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
            return;

        var update = db.Players.ToLinqToDB()
            .Where(p => p.Id == player.Id && p.AuthId == authId && p.Status == PlayerStatus.Active)
            .AsUpdatable();
        if (name is not null)
            update = update.Set(p => p.Name, name);
        if (avatarId is not null)
            update = update.Set(p => p.AvatarId, avatarId);
        if (backgroundId is not null)
            update = update.Set(p => p.BackgroundId, backgroundId);
        await ApplyPlayerUpdateAsync(update, authId, cancellationToken);
    }

    private async Task ApplyPlayerUpdateAsync(IUpdatable<Player> update, string authId,
        CancellationToken cancellationToken)
    {
        var updatedPlayer = await update.UpdateWithOutputAsync((_, player) => new { player.Id })
            .SingleOrDefaultAsync(cancellationToken);
        if (updatedPlayer is not null)
        {
            // Complete cache invalidation even if the caller disconnects after the update commits.
            await DualCacheInvalidate.InvalidateCacheWithDelayAsync(
                ct => playerRepo.InvalidateCacheAsync(updatedPlayer.Id, authId, ct),
                TimeSpan.FromSeconds(1 + Random.Shared.NextDouble() * 2), logger, CancellationToken.None);
            return;
        }

        var status = await db.Players.AsNoTracking().Where(p => p.AuthId == authId)
            .Select(p => (PlayerStatus?)p.Status).SingleOrDefaultAsync(cancellationToken);
        if (status is null)
            throw new ServiceException(404, $"Player with auth ID {authId} not found.");
        if (status != PlayerStatus.Active)
            throw new ServiceException(403, "Player is banned.");
        throw new ServiceException(409, "The player changed while applying the update. Retry the update.");
    }
}
