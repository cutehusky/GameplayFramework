using Service.MatchmakingModule.Types;

namespace Service.MatchmakingModule.Services;

public interface IMatchmaking
{
    IReadOnlyList<TicketRecord[]> Match(IReadOnlyList<TicketRecord> tickets, int groupSize);
}

public sealed class RandomMatchmaking : IMatchmaking
{
    public IReadOnlyList<TicketRecord[]> Match(IReadOnlyList<TicketRecord> tickets, int groupSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(groupSize);
        var shuffled = tickets.ToArray();
        Random.Shared.Shuffle(shuffled.AsSpan());
        return shuffled.DistinctBy(ticket => ticket.PlayerId)
            .Chunk(groupSize)
            .Where(group => group.Length == groupSize)
            .ToArray();
    }
}
