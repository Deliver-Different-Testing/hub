namespace Hub.Features.ChatToken;

public static class ChatTokenExtensions
{
    public static IServiceCollection AddChatToken(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(ChatTokenOptions.SectionName).Get<ChatTokenOptions>() ?? new ChatTokenOptions();
        services.AddSingleton(options);
        services.AddSingleton<ChatTokenMinter>();
        services.AddSingleton(TimeProvider.System);
        return services;
    }
}
