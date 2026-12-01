namespace Erio.Application;

public sealed class EditorialException(int status, string code, string detail) : Exception(detail)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public static EditorialException Missing() => new(404, "notFound", "The requested scope or resource is unavailable.");
    public static EditorialException Denied() => new(403, "permissionDenied", "This action requires an explicit capability.");
    public static EditorialException Invalid(string detail) => new(400, "validationFailed", detail);
    public static EditorialException Stale() => new(409, "staleVersion", "Refresh the current version before trying again.");
    public static EditorialException Conflict(string code, string detail) => new(409, code, detail);
}
