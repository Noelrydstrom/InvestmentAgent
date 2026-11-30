using investAPI.Data;
using Microsoft.EntityFrameworkCore;

namespace investAPI.Services;

public interface IInvestmentAnalysisEngine
{
    Task<List<InvestmentAnalysisResult>> AnalyzeAsync(
    CancellationToken cancellationToken);
}

public class InvestmentAnalysisEngine(
InvestmentDbContext dbContext) : IInvestmentAnalysisEngine
{
    public async Task<List<InvestmentAnalysisResult>> AnalyzeAsync(
    CancellationToken cancellationToken)
    {
        // Fetch all companies.
        var securities = await dbContext.Securities
        .AsNoTracking()
        .Select(s => new
        {
            s.Id,
            s.Name,
            s.Ticker,
            s.Sector,
            s.Currency
        })
        .ToListAsync(cancellationToken);

        if (securities.Count == 0)
            return [];

        var securityIds = securities.Select(s => s.Id).ToList();

        // Fetch all historical prices.
        var prices = await dbContext.PriceHistories
            .AsNoTracking()
            .Where(p => securityIds.Contains(p.SecurityId))
            .OrderBy(p => p.PriceDate)
            .Select(p => new
            {
                p.SecurityId,
                p.PriceDate,
                p.ClosePrice
            })
            .ToListAsync(cancellationToken);

        var results = new List<InvestmentAnalysisResult>();

        foreach (var security in securities)
        {
            var history = prices
                .Where(p => p.SecurityId == security.Id)
                .OrderBy(p => p.PriceDate)
                .ToList();

            if (history.Count < 2)
            {
                results.Add(new InvestmentAnalysisResult
                {
                    Ticker = security.Ticker,
                    CompanyName = security.Name,
                    Sector = security.Sector,
                    Currency = security.Currency,
                    LatestPrice = history.LastOrDefault()?.ClosePrice,
                    InvestmentScore = null,
                    Assessment = "Insufficient historical data",
                    Trend = "Insufficient data"
                });

                continue;
            }

            var firstPrice = history.First().ClosePrice;
            var latestPrice = history.Last().ClosePrice;
            var previousPrice = history[^2].ClosePrice;

            // 1. Long-term performance.
            var longTermReturn =
                ((latestPrice - firstPrice) / firstPrice) * 100;

            var longTermScore = Clamp(
                (longTermReturn + 30) / 60 * 100,
                0, 100);

            // 2. Latest monthly momentum.
            var momentum =
                ((latestPrice - previousPrice) / previousPrice) * 100;

            var momentumScore = Clamp(
                (momentum + 15) / 30 * 100,
                0, 100);

            // Calculate returns between historical price records.
            var periodReturns = new List<decimal>();

            for (int i = 1; i < history.Count; i++)
            {
                var previous = history[i - 1].ClosePrice;
                var current = history[i].ClosePrice;

                if (previous == 0)
                    continue;

                var periodReturn =
                    ((current - previous) / previous) * 100;

                periodReturns.Add(periodReturn);
            }

            // 3. Trend strength.
            var positivePeriods = periodReturns.Count(r => r > 0);

            var trendScore = periodReturns.Count > 0
                ? (decimal)positivePeriods / periodReturns.Count * 100
                : 0;

            // 4. Stability.
            // Lower variation between periods gives a higher score.
            var averageReturn = periodReturns.Average();

            var variance = periodReturns
                .Select(r => (double)(r - averageReturn))
                .Select(r => r * r)
                .Average();

            var standardDeviation = (decimal)Math.Sqrt(variance);

            var stabilityScore = Clamp(
                100 - standardDeviation * 5,
                0, 100);

            // Weighted investment score.
            var investmentScore =
                longTermScore * 0.35m +
                momentumScore * 0.25m +
                trendScore * 0.25m +
                stabilityScore * 0.15m;

            investmentScore = Math.Round(investmentScore, 1);

            // Identify the current historical trend.
            var trend = DetermineTrend(
                periodReturns,
                longTermReturn);

            // Generate an assessment.
            var assessment = GetAssessment(investmentScore);

            results.Add(new InvestmentAnalysisResult
            {
                Ticker = security.Ticker,
                CompanyName = security.Name,
                Sector = security.Sector,
                Currency = security.Currency,

                LatestPrice = latestPrice,
                PriceDate = history.Last().PriceDate,

                LongTermReturn = Math.Round(longTermReturn, 2),
                Momentum = Math.Round(momentum, 2),

                PositivePeriods = positivePeriods,
                TotalPeriods = periodReturns.Count,

                Stability = Math.Round(stabilityScore, 1),

                LongTermScore = Math.Round(longTermScore, 1),
                MomentumScore = Math.Round(momentumScore, 1),
                TrendScore = Math.Round(trendScore, 1),
                StabilityScore = Math.Round(stabilityScore, 1),

                InvestmentScore = investmentScore,
                Assessment = assessment,
                Trend = trend
            });
        }

        // Highest investment score first.
        return results
            .OrderByDescending(r => r.InvestmentScore ?? -1)
            .ToList();
    }

    private static decimal Clamp(
        decimal value,
        decimal min,
        decimal max)
    {
        return Math.Max(min, Math.Min(value, max));
    }

    private static string DetermineTrend(
        List<decimal> periodReturns,
        decimal longTermReturn)
    {
        var latestReturn = periodReturns.Last();

        if (latestReturn > 0 &&
            periodReturns.Count >= 2 &&
            periodReturns[^2] < 0)
        {
            return "Possible recovery";
        }

        if (longTermReturn > 0 &&
            periodReturns.Count(r => r > 0) >= 3)
        {
            return "Strong upward trend";
        }

        if (longTermReturn < 0 &&
            latestReturn < 0)
        {
            return "Downward trend";
        }

        return "Mixed / sideways";
    }

    private static string GetAssessment(decimal score)
    {
        return score switch
        {
            >= 80 => "Very interesting",
            >= 65 => "Interesting",
            >= 45 => "Neutral",
            _ => "Weak historical signals"
        };
    }

}

public class InvestmentAnalysisResult
{
    public string Ticker { get; set; } = "";
    public string CompanyName { get; set; } = "";
    public string? Sector { get; set; }
    public string Currency { get; set; } = "";

    public decimal? LatestPrice { get; set; }
    public DateOnly? PriceDate { get; set; }

    public decimal? LongTermReturn { get; set; }
    public decimal? Momentum { get; set; }

    public int? PositivePeriods { get; set; }
    public int? TotalPeriods { get; set; }

    public decimal? Stability { get; set; }

    public decimal? LongTermScore { get; set; }
    public decimal? MomentumScore { get; set; }
    public decimal? TrendScore { get; set; }
    public decimal? StabilityScore { get; set; }

    public decimal? InvestmentScore { get; set; }

    public string Assessment { get; set; } = "";
    public string Trend { get; set; } = "";

}
