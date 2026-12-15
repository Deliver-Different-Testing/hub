namespace Hub.Features.ChatToken;

/// <summary>
/// Settings for the short-lived token a signed-in user presents to the DFRNT live chat host (Mc.Chat, in the Master Controller repo).
/// Off unless <c>ChatToken:Enabled</c> is true, because the chat host has to be configured to trust this issuer first.
/// </summary>
public sealed class ChatTokenOptions
{
    public const string SectionName = "ChatToken";
    public const int MaxLifetimeMinutes = 15;

    public bool Enabled { get; set; }

    /// <summary>The chat host's origin (for example https://chat.deliverdifferent.com), which the widget calls. Empty keeps the widget hidden.</summary>
    public string ChatUrl { get; set; } = "";

    /// <summary>Who the token is for. Mc.Chat rejects a token whose audience is not its own (VisitorAuth:Audience).</summary>
    public string Audience { get; set; } = "mc-chat";

    /// <summary>Minutes the token lives. Capped at <see cref="MaxLifetimeMinutes"/>; the widget asks for a new one per connection.</summary>
    public int LifetimeMinutes { get; set; } = 5;

    public int EffectiveLifetimeMinutes => Math.Clamp(LifetimeMinutes, 1, MaxLifetimeMinutes);
}
