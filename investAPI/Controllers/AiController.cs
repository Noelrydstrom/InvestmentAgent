using investAPI.Dtos;
using investAPI.Services;
using Microsoft.AspNetCore.Mvc;

namespace investAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AiController(
    IOllamaService ollamaService,
    IInvestmentDataService investmentDataService,
    IInvestmentAnalysisEngine investmentAnalysisEngine,
    ITradingService tradingService) : ControllerBase
{
    // GET: api/ai/analysis
    [HttpGet("analysis")]
    public async Task<IActionResult> GetInvestmentAnalysis(
        CancellationToken cancellationToken)
    {
        try
        {
            var analysis = await investmentAnalysisEngine.AnalyzeAsync(
                cancellationToken);

            return Ok(analysis);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Investment Analysis Error: {ex}");

            return StatusCode(500, new
            {
                error = "Unable to perform investment analysis."
            });
        }
    }

    // POST: api/ai/chat
    [HttpPost("chat")]
    public async Task<IActionResult> Chat(
        [FromBody] ChatRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Message))
            return BadRequest("Message cannot be empty.");

        try
        {
            const int userId = 1;

            // Only messages that may contain an order need to be interpreted.
            // Other questions skip this step, which saves a slow AI call.
            if (TradeIntent.MayBeTrade(request.Message))
            {
                var tickers = await investmentDataService
                    .GetTickerListAsync(cancellationToken);

                var order = await ollamaService.InterpretMessageAsync(
                    request.Message,
                    tickers,
                    cancellationToken);

                if (order.IsTradeRequest)
                    return await CreateProposalAsync(userId, order);
            }

            // Handle normal questions using Tool Calling.
            var toolResponse = await ollamaService.ChatWithToolsAsync(
                request.Message,
                userId,
                cancellationToken);

            return Ok(new
            {
                reply = toolResponse,
                tradeProposal = (TradeProposalDto?)null
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"AI Controller Error: {ex}");

            return StatusCode(500, new
            {
                error = "Unable to process AI request."
            });
        }
    }

    private async Task<IActionResult> CreateProposalAsync(
        int userId,
        AiModelResponseDto order)
    {
        if (string.IsNullOrWhiteSpace(order.Ticker) ||
            order.Amount is null or <= 0 ||
            order.TransactionType is not ("BUY" or "SELL"))
        {
            return Ok(new
            {
                reply = "Jag behöver en tydlig aktie, köp- eller säljorder och ett belopp i SEK för att skapa ett orderförslag.",
                tradeProposal = (TradeProposalDto?)null
            });
        }

        var tradeProposal = await tradingService.CreateTradeProposalAsync(
            userId,
            new TradeRequestDto
            {
                Ticker = order.Ticker,
                TransactionType = order.TransactionType,
                Amount = order.Amount.Value
            });

        return Ok(new
        {
            reply = $"Jag har skapat ett orderförslag för {tradeProposal.CompanyName}. Granska uppgifterna och bekräfta om du vill genomföra affären.",
            tradeProposal
        });
    }
}

public record ChatRequest(string Message);