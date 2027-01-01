using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.FileProviders;

namespace FraudEngine.Infrastructure.Configuration;

public static class SharedSettingsConfiguration
{
    /// <summary>
    /// Loads the rule settings shared by both hosts. Inserted first, so each host's own appsettings and
    /// environment variables still override them.
    /// </summary>
    public static void AddSharedRuleSettings(this IConfigurationManager configuration) =>
        configuration.Sources.Insert(0, new JsonConfigurationSource
        {
            FileProvider = new PhysicalFileProvider(AppContext.BaseDirectory),
            Path = "fraudrules.json",
            Optional = false
        });
}
