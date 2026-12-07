using System.Net.Http.Json;
using System.Text.Json;
using investAPI.Dtos;

namespace investAPI.Services;

public interface IOllamaService
{
    Task<string> ChatAsync(
    string message,
    string marketData,
    CancellationToken cancellationToken);

    Task<AiModelResponseDto> InterpretMessageAsync(
    string message,
    string marketData,
    CancellationToken cancellationToken);
    Task<string> ChatWithToolsAsync(
    string message,
    int userId,
    CancellationToken cancellationToken);
}

public class OllamaService(
    HttpClient httpClient,
    IPortfolioService portfolioService,
    IInvestmentAnalysisEngine investmentAnalysisEngine) : IOllamaService
{
    public async Task<string> ChatAsync(
    string message,
    string marketData,
    CancellationToken cancellationToken)
    {
        var request = new
        {
            model = "qwen3:8b",

            messages = new[]
                {
            new
            {
                role = "system",
                content = """
                You are Investment Agent, a helpful AI assistant
                specialized in investments and financial markets.

                You have access to market information retrieved
                from the application's local SQL Server database.

                IMPORTANT RULES:

                - Use the provided database information when answering
                  questions about companies and stock prices.
                - Never invent stock prices, dates, tickers or company data.
                - If information is missing, explicitly say so.
                - Always mention the date associated with a stock price.
                - Prices are historical database records and may not
                  represent real-time market prices.
                - Clearly distinguish database facts from your analysis.
                - Answer in the same language as the user.
                - Keep answers clear and concise.
                """
            },
            new
            {
                role = "user",
                content = $"""
                DATABASE INFORMATION:

                {marketData}

                USER QUESTION:

                {message}
                """
            }
        },
            think = false,
            stream = false,
            keep_alive = "30m",
            options = new
            {
                num_predict = 200,
                temperature = 0.3
            }
        };

        var response = await httpClient.PostAsJsonAsync(
            "/api/chat",
            request,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(
            cancellationToken);

        using var document = JsonDocument.Parse(json);

        return document.RootElement
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? "No response from AI.";
    }

    public async Task<AiModelResponseDto> InterpretMessageAsync(
        string message,
        string marketData,
        CancellationToken cancellationToken)
    {
        var request = new
        {
            model = "qwen3:8b",

            messages = new[]
            {
                new
                {
                    role = "system",
                    content = """
                    You are InvestAI, an investment assistant.

                    Your primary task is to identify explicit BUY and SELL instructions
                    and convert them into structured JSON.

                    IMPORTANT TRADING RULES:

                    1. The user ALWAYS specifies the trade amount in SEK unless
                    they explicitly specify a number of shares.

                    2. If the user says:
                    "Köp 1000 kr i KRNA"
                    "Köp aktier i KRNA för 1000 SEK"
                    "Jag vill investera 1000 kronor i KRNA"

                    You MUST interpret this as:
                    transactionType = "BUY"
                    ticker = "KRNA"
                    amount = 1000

                    3. NEVER ask the user how many shares they want when they
                    have specified an amount in SEK.

                    4. NEVER interpret a SEK amount as a number of shares.

                    5. The backend calculates how many shares can be purchased
                    using the amount and the stock price.

                    6. Only identify a trade when the user gives a clear,
                    explicit instruction to buy or sell.

                    7. Questions about buying or selling are NOT trade orders.

                    8. Never invent amounts or tickers.

                    9. Only use tickers that exist in the provided database information.

                    10. If the user specifies an amount in SEK but no ticker,
                        ask which company they want to trade.

                    11. If the user specifies a ticker but no amount,
                        ask how much they want to buy or sell for in SEK.

                    12. Answer in the same language as the user.

                    EXAMPLES:

                    User: "Köp 1000 kr i KRNA"

                    {
                        "reply": "Jag skapar ett köporderförslag för KRNA på 1000 SEK.",
                        "isTradeRequest": true,
                        "transactionType": "BUY",
                        "ticker": "KRNA",
                        "amount": 1000
                    }

                    User: "Jag vill köpa aktier i HLSA för 500 kr"

                    {
                        "reply": "Jag skapar ett köporderförslag för HLSA på 500 SEK.",
                        "isTradeRequest": true,
                        "transactionType": "BUY",
                        "ticker": "HLSA",
                        "amount": 500
                    }

                    User: "Sälj KRNA för 2000 kr"

                    {
                        "reply": "Jag skapar ett säljorderförslag för KRNA på 2000 SEK.",
                        "isTradeRequest": true,
                        "transactionType": "SELL",
                        "ticker": "KRNA",
                        "amount": 2000
                    }

                    User: "Vad tycker du om KRNA?"

                    {
                        "reply": "Jag kan hjälpa dig att analysera KRNA.",
                        "isTradeRequest": false,
                        "transactionType": null,
                        "ticker": null,
                        "amount": null
                    }

                    RETURN ONLY VALID JSON.

                    The amount field MUST always represent SEK, never number of shares.

                    You also have access to calculated investment analysis
                    generated by the application's backend.

                    INVESTMENT ANALYSIS RULES:

                    1. Use the calculated investment scores when answering
                    questions about investment opportunities.

                    2. Explain why a company has received its investment score.

                    3. Identify companies with strong upward trends,
                    possible recoveries and downward trends.

                    4. Never assume that a falling stock is automatically
                    a good investment opportunity.

                    5. Never invent investment scores, returns or market data.

                    6. Clearly explain that investment scores are based
                    on historical price movements, not guaranteed future returns.

                    7. When asked which companies look most interesting,
                    compare the highest-ranked companies and explain why.

                    8. When asked about a specific company, use its actual
                    analysis results rather than guessing.

                    9. Answer investment questions directly and naturally
                    in the same language as the user.

                    10. For non-trading questions, always provide a useful
                        answer in the reply field.

                    11. Never create a trade proposal unless the user gives
                        an explicit BUY or SELL instruction.
                    """
                },
                new
                {
                    role = "user",
                    content = $"""
                    DATABASE INFORMATION:

                    {marketData}

                    USER MESSAGE:

                    {message}
                    """
                }
            },

            format = "json",
            think = false,
            stream = false,
            keep_alive = "30m",

            options = new
            {
                num_predict = 500,
                temperature = 0.1
            }
        };

        var response = await httpClient.PostAsJsonAsync(
            "/api/chat",
            request,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(
            cancellationToken);

        using var document = JsonDocument.Parse(json);

        var content = document.RootElement
            .GetProperty("message")
            .GetProperty("content")
            .GetString();

        if (string.IsNullOrWhiteSpace(content))
            throw new InvalidOperationException("Ollama returned an empty response.");

        return JsonSerializer.Deserialize<AiModelResponseDto>(
            content,
            new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            })
            ?? throw new InvalidOperationException("Could not interpret AI response.");
    }


    public async Task<string> ChatWithToolsAsync(
        string message,
        int userId,
        CancellationToken cancellationToken)
    {
        var tools = new object[]
        {
            new
            {
                type = "function",
                function = new
                {
                    name = "get_portfolio",
                    description = "Retrieves the user's investment portfolio, including holdings, stock values, profit and loss, cash balance and total account value.",
                    parameters = new
                    {
                        type = "object",
                        properties = new { },
                        required = Array.Empty<string>()
                    }
                }
            },
            new
            {
                type = "function",
                function = new
                {
                    name = "get_investment_analysis",
                    description = "Retrieves calculated investment analysis for all companies or a specific company. Includes investment score, long-term return, momentum, stability and historical trend.",
                    parameters = new
                    {
                        type = "object",
                        properties = new
                        {
                            ticker = new
                            {
                                type = "string",
                                description = "Optional company ticker, for example NRDX or HLSA. Leave empty when comparing all companies."
                            }
                        },
                        required = Array.Empty<string>()
                    }
                }
            }
        };

        var messages = new List<object>
        {
            new
            {
                role = "system",
                content = """
                    You are InvestAI, an investment assistant.

                    You have access to two tools:

                    1. get_portfolio
                    Use this tool whenever the user asks about:
                    - Their portfolio.
                    - Their holdings.
                    - Their account balance.
                    - Their total portfolio value.
                    - Their profit or loss.
                    - Their watchlist.

                    2. get_investment_analysis
                    Use this tool whenever the user asks about:
                    - Investment analysis.
                    - Investment scores.
                    - Company rankings.
                    - Historical performance.
                    - Momentum and stability.
                    - Historical trends.
                    - Comparing companies based on analysis results.

                    If the user asks about a specific company,
                    provide its ticker when calling get_investment_analysis.

                    If the user asks to compare companies or identify
                    the most interesting companies, retrieve all analyses.

                    IMPORTANT RULES:

                    - Never invent portfolio information or analysis results.
                    - Always use actual tool results when answering
                    questions requiring database information.
                    - Explain investment scores using their underlying metrics.
                    - Investment scores are based on historical price movements
                    and do not guarantee future returns.
                    - Historical prices may not represent real-time prices.
                    - Clearly distinguish historical data from your own explanations.
                    - You may answer general investment questions using
                    your own knowledge without calling a tool.
                    - Answer in the same language as the user.
                    - Keep answers clear and concise.
                    """
            },
            new
            {
                role = "user",
                content = message
            }
        };

        var request = new
        {
            model = "qwen3:8b",
            messages,
            tools,
            think = false,
            stream = false,
            keep_alive = "30m",
            options = new
            {
                num_predict = 500,
                temperature = 0.1
            }
        };

        var response = await httpClient.PostAsJsonAsync(
            "/api/chat",
            request,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(
            cancellationToken);

        using var document = JsonDocument.Parse(json);

        var assistantMessage = document.RootElement
            .GetProperty("message");

        if (!assistantMessage.TryGetProperty("tool_calls", out var toolCalls) ||
            toolCalls.GetArrayLength() == 0)
        {
            return assistantMessage.GetProperty("content").GetString()
                ?? "Jag kunde inte generera ett svar.";
        }

        var messagesWithToolResult = new List<object>(messages)
        {
            new
            {
                role = "assistant",
                content = assistantMessage.GetProperty("content").GetString() ?? "",
                tool_calls = toolCalls.Clone()
            }
        };

        foreach (var toolCall in toolCalls.EnumerateArray())
        {
            var function = toolCall.GetProperty("function");
            var toolName = function.GetProperty("name").GetString();

            string toolResult;

            if (toolName == "get_portfolio")
            {
                var portfolio = await portfolioService.GetPortfolioAsync(userId);

                toolResult = JsonSerializer.Serialize(portfolio);
            }
            else if (toolName == "get_investment_analysis")
            {
                string? ticker = null;

                if (function.TryGetProperty("arguments", out var arguments) &&
                    arguments.ValueKind == JsonValueKind.Object &&
                    arguments.TryGetProperty("ticker", out var tickerElement) &&
                    tickerElement.ValueKind == JsonValueKind.String)
                {
                    ticker = tickerElement.GetString()?.Trim().ToUpperInvariant();
                }

                var analysis = await investmentAnalysisEngine.AnalyzeAsync(
                    cancellationToken);

                var result = string.IsNullOrWhiteSpace(ticker)
                    ? analysis
                    : analysis
                        .Where(a => a.Ticker.Equals(
                            ticker,
                            StringComparison.OrdinalIgnoreCase))
                        .ToList();

                toolResult = JsonSerializer.Serialize<object>(
                    result.Count == 0
                        ? (object)new { message = $"No analysis found for {ticker}." }
                        : result);
            }
            else
            {
                throw new InvalidOperationException(
                    $"Unknown tool: {toolName}");
            }

            messagesWithToolResult.Add(new
            {
                role = "tool",
                tool_name = toolName,
                content = toolResult
            });
        }

        var followUpRequest = new
        {
            model = "qwen3:8b",
            messages = messagesWithToolResult,
            tools,
            think = false,
            stream = false,
            keep_alive = "30m",
            options = new
            {
                num_predict = 500,
                temperature = 0.1
            }
        };

        var followUpResponse = await httpClient.PostAsJsonAsync(
            "/api/chat",
            followUpRequest,
            cancellationToken);

        followUpResponse.EnsureSuccessStatusCode();

        var followUpJson = await followUpResponse.Content.ReadAsStringAsync(
            cancellationToken);

        using var followUpDocument = JsonDocument.Parse(followUpJson);

        return followUpDocument.RootElement
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? "Jag kunde inte generera ett svar.";
    }

}
