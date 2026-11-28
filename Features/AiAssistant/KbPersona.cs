using System.Security.Claims;

namespace Hub.Features.AiAssistant;

/// <summary>
/// Who Auto-mate is answering for on this request, read once from the sign-in claims. The CSP Knowledge API narrows
/// its results to articles tagged for these audiences (an article tagged for nobody stays visible), so a customer
/// never sees the staff how-tos and a courier never sees the office ones. Staff get no narrowing at all: they may
/// read everything the Hub's token scopes allow. Scoped per request, like <see cref="KbTurnSources"/>.
/// </summary>
public sealed class KbPersona
{
    public const string CustomerAudience = "customer";
    public static readonly string[] CourierAudiences = ["courier", "driver"];

    // The same client-type rule the branch claim uses: tenant staff are client type 4, or 1 where a tenant still uses
    // the transitional Internal type; DF Admin is 5. Network partners (3) and everyone else are customers to the help centre.
    private static readonly int[] StaffClientTypes = [4, 1, 5];

    public static KbPersona Staff { get; } = new(KbPersonaKind.Staff, null);
    public static KbPersona Customer { get; } = new(KbPersonaKind.Customer, [CustomerAudience]);
    public static KbPersona Courier { get; } = new(KbPersonaKind.Courier, CourierAudiences);

    private KbPersona(KbPersonaKind kind, IReadOnlyList<string>? audiences)
    {
        Kind = kind;
        Audiences = audiences;
    }

    public KbPersonaKind Kind { get; }

    /// <summary>The audience list to send to the Knowledge API, or null for no narrowing (staff).</summary>
    public IReadOnlyList<string>? Audiences { get; }

    public bool IsStaff => Kind == KbPersonaKind.Staff;

    /// <summary>
    /// Courier login -> courier. Otherwise the tenant contact's client type decides: staff types -> staff, anything
    /// else (customer, network partner, unknown) -> customer. Fails closed: no principal or no claims = customer.
    /// </summary>
    public static KbPersona From(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true)
        {
            return Customer;
        }

        if (IsTrue(user.FindFirst("IsCourier")?.Value))
        {
            return Courier;
        }

        return int.TryParse(user.FindFirst("ClientTypeId")?.Value, out var clientType) && StaffClientTypes.Contains(clientType)
            ? Staff
            : Customer;
    }

    private static bool IsTrue(string? value) => string.Equals(value, bool.TrueString, StringComparison.OrdinalIgnoreCase);
}

public enum KbPersonaKind
{
    Staff,
    Customer,
    Courier
}
