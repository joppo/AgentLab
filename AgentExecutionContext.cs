using System.Collections.Frozen;

public class AgentExecutionContext
{
    public string SessionId { get; }
    public bool ReadOnlyMode { get; }
    public IReadOnlySet<string> GrantedPermissions { get; }

    public AgentExecutionContext(
        string sessionId,
        bool readOnlyMode,
        IEnumerable<string> grantedPermissions)
    {
        SessionId = sessionId;
        ReadOnlyMode = readOnlyMode;
        GrantedPermissions = grantedPermissions.ToFrozenSet(StringComparer.Ordinal);
    }

    public bool HasPermission(string permission) => GrantedPermissions.Contains(permission);
}
