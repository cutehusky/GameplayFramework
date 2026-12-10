namespace RestfulAPI.Matchmaking.Views;

// Response shapes of the matchmaking endpoints. Ticket polls return Service's MatchmakingTicket as is: the
// service builds it per caller and already hides the game server endpoint and token until the ticket is confirmed.

public sealed record EnqueueView(Guid TicketId);
