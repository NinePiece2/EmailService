namespace EmailService;

internal sealed class SolaceOptions
{
    public string Host { get; private init; } = "";

    public string VPNName { get; private init; } = "";

    public string Username { get; private init; } = "";

    public string Password { get; private init; } = "";

    public string QueueName { get; private init; } = "";

    public string TrustStoreDirectory { get; private init; } = "";

    public static SolaceOptions FromConfiguration() => new()
    {
        Host = GetValue("Host"),
        VPNName = GetValue("VPNName"),
        Username = GetValue("Username"),
        Password = GetValue("Password"),
        QueueName = GetValue("QueueName"),
        TrustStoreDirectory = GetValue("TrustStoreDirectory")
    };

    private static string GetValue(string name) =>
        AppConfiguration.GetSetting($"Solace:{name}", $"Solace_{name}", $"Solace__{name}") ?? "";
}
