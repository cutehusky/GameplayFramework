namespace Service.MatchmakingModule.Services;

public sealed class MatchmakingException(int statusCode, string message) : ServiceException(statusCode, message);