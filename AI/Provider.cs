namespace Taiye.AI;

public enum Provider { Compatible, OpenAI, DeepSeek, Gemini }

public static class Providers
{
    public static string Address(this Provider provider) => provider switch
    {
        Provider.OpenAI => "https://api.openai.com/v1",
        Provider.DeepSeek => "https://api.deepseek.com",
        Provider.Gemini => "https://generativelanguage.googleapis.com/v1beta/openai",
        Provider.Compatible => "",
        _ => throw new ArgumentOutOfRangeException(nameof(provider))
    };

    public static string DisplayName(this Provider provider) => provider switch
    {
        Provider.OpenAI => "ChatGPT",
        Provider.DeepSeek => "DeepSeek",
        Provider.Gemini => "Gemini",
        _ => "自定义"
    };
}
