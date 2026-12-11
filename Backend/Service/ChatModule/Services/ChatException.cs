namespace Service.ChatModule.Services;

public class ChatException : ServiceException
{
    public ChatException(int statusCode, string message) : base(statusCode, message)
    {
    }
}