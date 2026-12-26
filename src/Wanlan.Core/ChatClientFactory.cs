using System.ClientModel;
using Anthropic;
using Anthropic.Core;
using Microsoft.Extensions.AI;
using OpenAI;

namespace Wanlan;

public static class ChatClientFactory
{
    /// <summary>
    /// 按模型配置的 API 格式创建 IChatClient：
    /// openai → OpenAI Chat Completions 兼容协议；anthropic → Anthropic Messages 协议。
    /// </summary>
    public static IChatClient Create(HarnessConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.ApiKey))
        {
            throw new InvalidOperationException(
                "缺少 API Key。请在 设置 → 模型 中配置模型，或通过 WANLAN_API_KEY 提供。");
        }

        if (!Uri.TryCreate(config.Endpoint, UriKind.Absolute, out var endpoint))
        {
            throw new InvalidOperationException($"请求地址不是合法的绝对地址: {config.Endpoint}");
        }

        if (string.Equals(config.ApiFormat, "anthropic", StringComparison.OrdinalIgnoreCase))
        {
            var baseUrl = ResolveAnthropicBaseUrl(endpoint);
            var anthropicClient = new AnthropicClient(new ClientOptions
            {
                BaseUrl = baseUrl,
                ApiKey = config.ApiKey,
            });
            return anthropicClient.AsIChatClient(config.Model);
        }

        var baseEndpoint = ResolveOpenAiBaseEndpoint(endpoint);
        var options = new OpenAIClientOptions { Endpoint = baseEndpoint };
        var client = new OpenAIClient(new ApiKeyCredential(config.ApiKey), options);
        return client.GetChatClient(config.Model).AsIChatClient();
    }

    /// <summary>
    /// OpenAI SDK 会在 Endpoint 后追加 /chat/completions；
    /// 用户填写完整地址（已带 /chat/completions）时先去掉后缀，避免重复拼接。
    /// </summary>
    internal static Uri ResolveOpenAiBaseEndpoint(Uri endpoint)
    {
        var text = endpoint.ToString().TrimEnd('/');
        const string suffix = "/chat/completions";
        if (text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            text = text[..^suffix.Length];
        }

        return new Uri(text, UriKind.Absolute);
    }

    /// <summary>
    /// Anthropic SDK 会在 BaseUrl 后追加 /v1/messages；
    /// 去掉用户可能已经填写的 /v1/messages 或 /v1 后缀，避免重复拼接。
    /// </summary>
    internal static string ResolveAnthropicBaseUrl(Uri endpoint)
    {
        var text = endpoint.ToString().TrimEnd('/');
        const string messagesSuffix = "/v1/messages";
        const string versionSuffix = "/v1";
        if (text.EndsWith(messagesSuffix, StringComparison.OrdinalIgnoreCase))
        {
            text = text[..^messagesSuffix.Length];
        }
        else if (text.EndsWith(versionSuffix, StringComparison.OrdinalIgnoreCase))
        {
            text = text[..^versionSuffix.Length];
        }

        return text.TrimEnd('/');
    }
}
