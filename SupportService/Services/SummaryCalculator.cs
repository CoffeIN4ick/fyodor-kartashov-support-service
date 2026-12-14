using Microsoft.EntityFrameworkCore;
using SupportService.Data;

namespace SupportService.Services;

public static class SummaryCalculator
{
    public static async Task<object> CalculateAsync(
        AppDbContext db,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        var categoryInfo = await db.Categories
            .AsNoTracking()
            .OrderBy(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.Name,
                x.ReactionTimeMinutes
            })
            .ToListAsync(cancellationToken);

        var ticketCounts = await db.Tickets
            .AsNoTracking()
            .GroupBy(x => x.CategoryId)
            .Select(g => new
            {
                CategoryId = g.Key,
                TotalTickets = g.Count(),
                OpenTickets = g.Count(
                    t => t.Status != "closed")
            })
            .ToListAsync(cancellationToken);

        var countsByCategory =
            ticketCounts.ToDictionary(x => x.CategoryId);

        var categories = categoryInfo
            .Select(category => new
            {
                category.Id,
                category.Name,
                category.ReactionTimeMinutes,

                OpenTickets = countsByCategory.TryGetValue(
                    category.Id, out var counts)
                        ? counts.OpenTickets
                        : 0
            })
            .ToList();

        var totalTickets =
            ticketCounts.Sum(x => x.TotalTickets);

        var violatedTickets = await db.Tickets
            .AsNoTracking()
            .CountAsync(ticket =>
                (
                    (
                        ticket.Comments
                            .Where(comment =>
                                comment.User.IsEmployee)
                            .Select(comment =>
                                (DateTime?)comment.CreatedAt)
                            .Min()
                        ?? now
                    )
                    - ticket.CreatedAt
                ).TotalMinutes >
                    ticket.Category.ReactionTimeMinutes,
                cancellationToken
            );

        var violationRate = totalTickets == 0
            ? 0
            : (double)violatedTickets / totalTickets;

        return new
        {
            TotalTickets = totalTickets,
            ViolatedTickets = violatedTickets,
            ViolationRate = violationRate,
            Categories = categories
        };
    }
}