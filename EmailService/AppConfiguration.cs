using System.Configuration;

namespace EmailService;

internal static class AppConfiguration
{
    public static string? GetSetting(string appSettingKey, params string[] environmentVariableNames)
    {
        var environmentValue = GetEnvironmentValue(environmentVariableNames);
        if (!string.IsNullOrWhiteSpace(environmentValue))
        {
            return environmentValue;
        }

        var appSetting = ConfigurationManager.AppSettings[appSettingKey];
        return string.IsNullOrWhiteSpace(appSetting) ? null : appSetting;
    }

    public static string? GetConnectionString(string name, params string[] environmentVariableNames)
    {
        var environmentValue = GetEnvironmentValue(environmentVariableNames);
        if (!string.IsNullOrWhiteSpace(environmentValue))
        {
            return environmentValue;
        }

        var appSetting = ConfigurationManager.AppSettings[name];
        if (!string.IsNullOrWhiteSpace(appSetting))
        {
            return appSetting;
        }

        return ConfigurationManager.ConnectionStrings[name]?.ConnectionString;
    }

    private static string? GetEnvironmentValue(IEnumerable<string> environmentVariableNames)
    {
        foreach (var environmentVariableName in environmentVariableNames)
        {
            var environmentValue = Environment.GetEnvironmentVariable(environmentVariableName);
            if (!string.IsNullOrWhiteSpace(environmentValue))
            {
                return environmentValue;
            }
        }

        return null;
    }
}
