namespace Service.SocialModule.Services;

public class FriendException(int statusCode, string message) : ServiceException(statusCode, message);