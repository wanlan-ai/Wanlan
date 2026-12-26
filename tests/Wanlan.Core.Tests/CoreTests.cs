using System.IO;
using Wanlan;
using Xunit;

namespace Wanlan.Core.Tests;

public sealed class EndpointResolutionTests
{
    [Theory]
    [InlineData("https://api.openai.com/v1", "https://api.openai.com/v1")]
    [InlineData("https://api.openai.com/v1/", "https://api.openai.com/v1")]
    [InlineData("https://api.openai.com/v1/chat/completions", "https://api.openai.com/v1")]
    public void OpenAiEndpoint_RemovesChatCompletionsSuffix(string input, string expected)
    {
        var result = ChatClientFactory.ResolveOpenAiBaseEndpoint(new Uri(input));

        Assert.Equal(expected, result.ToString().TrimEnd('/'));
    }

    [Theory]
    [InlineData("https://api.anthropic.com", "https://api.anthropic.com")]
    [InlineData("https://api.anthropic.com/v1", "https://api.anthropic.com")]
    [InlineData("https://api.anthropic.com/v1/messages", "https://api.anthropic.com")]
    public void AnthropicEndpoint_RemovesVersionSuffix(string input, string expected)
    {
        var result = ChatClientFactory.ResolveAnthropicBaseUrl(new Uri(input));

        Assert.Equal(expected, result);
    }
}

public sealed class WorkspaceLayoutTests
{
    [Fact]
    public void Paths_AreUnderWanlanDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "wanlan-layout-test");

        Assert.Equal(Path.Combine(root, ".wanlan"), WorkspaceLayout.DataDirectory(root));
        Assert.Equal(Path.Combine(root, ".wanlan", "sessions", "abc.json"),
            WorkspaceLayout.SessionFile(root, "abc"));
        Assert.Equal(Path.Combine(root, ".wanlan", "memory"), WorkspaceLayout.MemoryDirectory(root));
    }

    [Fact]
    public void EnsureMigrated_MovesLegacyDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "wanlan-migrate-" + Guid.NewGuid().ToString("N"));
        var legacy = Path.Combine(root, ".harness", "sessions");
        Directory.CreateDirectory(legacy);
        File.WriteAllText(Path.Combine(legacy, "demo.json"), "{}");

        try
        {
            WorkspaceLayout.EnsureMigrated(root);

            Assert.True(File.Exists(Path.Combine(root, ".wanlan", "sessions", "demo.json")));
            Assert.False(Directory.Exists(Path.Combine(root, ".harness")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
