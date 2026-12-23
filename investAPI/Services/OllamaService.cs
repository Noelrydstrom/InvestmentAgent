using System.Globalization;
using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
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
    string tickers,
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
    // Skriver å, ä och ö direkt i stället för \u00e5, vilket ger färre tokens till modellen.
    private static readonly JsonSerializerOptions ToolJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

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
        string tickers,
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
                    You extract trade orders from messages to an investment app.
                    Return only JSON with the order fields.

                    RULES:
                    - isTradeRequest is true only when the user gives a clear
                      instruction to buy or sell. Questions about buying or
                      selling are NOT orders.
                    - transactionType is "BUY" or "SELL".
                    - ticker must be one of the listed tickers. Match company
                      names to their ticker. Use null if no company is given.
                    - amount is always in SEK. Use null if no SEK amount is
                      given. Never convert a number of shares to an amount.
                    - Never invent a ticker or an amount.
                    - If it is not an order, all other fields are null.

                    EXAMPLES:
                    "Köp 1000 kr i KRNA"
                    {"isTradeRequest":true,"transactionType":"BUY","ticker":"KRNA","amount":1000}
                    "Sälj KRNA för 2000 kr"
                    {"isTradeRequest":true,"transactionType":"SELL","ticker":"KRNA","amount":2000}
                    "Köp 10 aktier i HLSA"
                    {"isTradeRequest":true,"transactionType":"BUY","ticker":"HLSA","amount":null}
                    "Borde jag köpa KRNA?"
                    {"isTradeRequest":false,"transactionType":null,"ticker":null,"amount":null}
                    """
                },
                new
                {
                    role = "user",
                    content = $"""
                    TICKERS:
                    {tickers}

                    USER MESSAGE:

                    {message}
                    """
                }
            },

            // Schemat tvingar fram exakt de här fälten, utan extra text.
            format = new
            {
                type = "object",
                properties = new
                {
                    isTradeRequest = new { type = "boolean" },
                    transactionType = new { @enum = new[] { "BUY", "SELL", null } },
                    ticker = new { type = new[] { "string", "null" } },
                    amount = new { type = new[] { "number", "null" } }
                },
                required = new[] { "isTradeRequest", "transactionType", "ticker", "amount" }
            },
            think = false,
            stream = false,
            keep_alive = "30m",

            options = new
            {
                num_predict = 100,
                temperature = 0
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

        // Nämns ett bolag skickas dess analys alltid med. Då kan modellen inte
        // svara utan riktiga siffror, och vi sparar ett extra AI-anrop.
        var mentioned = (await investmentAnalysisEngine.AnalyzeAsync(cancellationToken))
            .Where(a => IsMentioned(message, a))
            .ToList();

        var userContent = mentioned.Count == 0
            ? message
            : $"""
              {message}

              RESULT FROM get_investment_analysis (already retrieved, base your answer on these figures):
              {JsonSerializer.Serialize(mentioned, ToolJsonOptions)}
              """;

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
                    - Which stocks or companies are interesting or worth buying.
                    For these questions, name the highest-scoring companies
                    and why, and say that it is not financial advice.

                    If the user asks about a specific company,
                    provide its ticker when calling get_investment_analysis.

                    If the user asks to compare companies or identify
                    the most interesting companies, retrieve all analyses.

                    IMPORTANT RULES:

                    - Never invent portfolio information or analysis results.
                    - Only mention tickers that appear in tool results.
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
                    - Keep answers short: at most 4 sentences, no tables.
                    - The app already shows every holding on screen. Summarize
                    the portfolio instead of listing all details.
                    - You cannot place orders. Never claim that a trade has been
                    made or prepared. If the user wants to trade, ask them to
                    write for example "Köp 1000 kr i KRNA".
                    """
            },
            new
            {
                role = "user",
                content = userContent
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
                num_predict = 300,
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

                toolResult = SummarizePortfolio(portfolio);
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

                if (result.Count == 0)
                    toolResult = $"No analysis found for {ticker}.";
                else if (string.IsNullOrWhiteSpace(ticker))
                    toolResult = SummarizeAnalysis(result);
                else
                    toolResult = JsonSerializer.Serialize(result, ToolJsonOptions);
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
                num_predict = 300,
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

    // Matchar ticker som helt ord, eller första ordet i bolagsnamnet ("Kronan" i "Kronan Bank").
    private static bool IsMentioned(string message, InvestmentAnalysisResult company)
    {
        var name = company.CompanyName.Split(' ')[0];

        return new[] { company.Ticker, name }
            .Where(term => term.Length > 0)
            .Any(term => Regex.IsMatch(
                message,
                $@"\b{Regex.Escape(term)}s?\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
    }

    // Kurshistoriken utelämnas: den visas redan i appen och tar lång tid för modellen att läsa.
    private static string SummarizePortfolio(PortfolioOverviewDto portfolio)
    {
        return JsonSerializer.Serialize(new
        {
            portfolio.TotalAccountValue,
            portfolio.TotalPortfolioValue,
            portfolio.CashBalance,
            Holdings = portfolio.Holdings.Select(h => new
            {
                h.Name,
                h.Ticker,
                h.Currency,
                Shares = Math.Round(h.Shares, 2),
                h.AvgCostPrice,
                h.CurrentPrice,
                MarketValue = Math.Round(h.Shares * h.CurrentPrice, 2),
                h.ProfitLoss,
                h.ProfitLossPct
            })
        }, ToolJsonOptions);
    }

    // En rad per bolag i stället för JSON, så att fältnamnen inte upprepas.
    private static string SummarizeAnalysis(List<InvestmentAnalysisResult> results)
    {
        var lines = results.Select(r => string.Create(
            CultureInfo.InvariantCulture,
            $"{r.Ticker} | {r.CompanyName} | {r.InvestmentScore} | {r.LongTermReturn} | {r.Momentum} | {r.Trend}"));

        return "Ticker | Company | Investment score (0-100) | Long-term return % | Latest month % | Trend\n"
            + string.Join('\n', lines);
    }
}
