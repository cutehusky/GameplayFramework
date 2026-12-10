namespace Service.SocialModule.Services;

public class GroupException(int statusCode, string message) : ServiceException(statusCode, message);