using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Ecommerce.Integration.Tests.Setup;

using Microsoft.Extensions.Configuration;

public static class TestConfigHelper
{
    private static readonly IConfigurationRoot Config = new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("appsettings.Testing.json", optional: true)
        .AddEnvironmentVariables()
        .Build();

    public static string GetConnectionString(string name)
    {
        var value = Config.GetConnectionString(name);
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException(
                $"ConnectionStrings:{name} não encontrada. Configure no appsettings.Testing.json ou variável de ambiente.");

        return value;
    }

    public static string GetJwtSetting(string key)
    {
        var value = Config[$"JwtSettings:{key}"];
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException(
                $"JwtSettings:{key} não encontrada. Configure no appsettings.Testing.json ou variável de ambiente.");

        return value;
    }
}