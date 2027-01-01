using CDPT.Common.DependencyInjection;
using CDPT.Common.Security;
using FluentAssertions;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CDPT.Execution.UnitTests;

public class CorsAndJwtTests
{
    [Fact]
    public async Task AddCdptCors_WithOrigins_ConfiguresAllowlist()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cors:AllowedOrigins:0"] = "https://cdpt.example.com/",
                ["Cors:AllowedOrigins:1"] = "https://CDPT.example.com",
                ["Cors:AllowedOrigins:2"] = "http://localhost:5173"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddCdptCors(configuration);

        using var provider = services.BuildServiceProvider();
        var policy = await provider.GetRequiredService<ICorsPolicyProvider>()
            .GetPolicyAsync(new DefaultHttpContext(), null);

        policy.Should().NotBeNull();
        policy!.Origins.Should().Equal("https://cdpt.example.com", "http://localhost:5173");
    }

    [Fact]
    public async Task AddCdptCors_WithNoOrigins_LeavesCrossOriginDisabled()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddCdptCors(configuration);

        using var provider = services.BuildServiceProvider();
        var policy = await provider.GetRequiredService<ICorsPolicyProvider>()
            .GetPolicyAsync(new DefaultHttpContext(), null);

        policy.Should().NotBeNull();
        policy!.Origins.Should().BeEmpty();
    }

    [Theory]
    [InlineData("not-an-origin")]
    [InlineData("https://cdpt.example.com/path")]
    [InlineData("https://cdpt.example.com?query=1")]
    [InlineData("ftp://cdpt.example.com")]
    public void AddCdptCors_WithInvalidOrigin_Throws(string origin)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cors:AllowedOrigins:0"] = origin
            })
            .Build();
        var services = new ServiceCollection();

        var act = () => services.AddCdptCors(configuration);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Cors:AllowedOrigins contains an invalid origin*");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("short-key")]
    public void RequireSigningKey_WithMissingOrShortKey_Throws(string? key)
    {
        var act = () => JwtKeyValidator.RequireSigningKey(key);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Auth:JwtKey is missing or shorter than 32 UTF-8 bytes*");
    }

    [Fact]
    public void RequireSigningKey_With32Bytes_ReturnsKey()
    {
        var key = "0123456789abcdef0123456789abcdef";

        JwtKeyValidator.RequireSigningKey(key).Should().Be(key);
    }
}
