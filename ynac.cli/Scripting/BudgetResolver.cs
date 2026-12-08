using ynab.Budget;

namespace ynac.Scripting;

/// <summary>
/// Resolves the budget for a non-interactive command without ever prompting:
/// "last-used" (or nothing) → YNAB's last-used budget, a GUID → that budget (one budgets request,
/// for its name; the id is used as the name if the lookup fails), otherwise an exact
/// (case-insensitive) name, then a unique name substring.
/// </summary>
internal class BudgetResolver(IBudgetQueryService budgetQueryService)
{
    public const string LastUsedKey = "last-used";

    public async Task<Budget> Resolve(string? key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Trim().Equals(LastUsedKey, StringComparison.OrdinalIgnoreCase))
        {
            return Budget.LastUsedBudget;
        }

        key = key.Trim();
        if (Guid.TryParse(key, out var id))
        {
            // one request just for the display name; the id alone is enough to work with
            var match = (await budgetQueryService.GetBudgets()).FirstOrDefault(budget => budget.Id == id);
            return match ?? new Budget { Id = id, Name = key };
        }

        var budgets = (await budgetQueryService.GetBudgets())
            .Where(budget => budget.Type == BudgetType.UserBudget)
            .ToList();

        var exact = budgets.Where(budget => budget.Name.Equals(key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count == 1)
        {
            return exact[0];
        }

        var partial = budgets.Where(budget => budget.Name.Contains(key, StringComparison.OrdinalIgnoreCase)).ToList();
        return partial.Count switch
        {
            1 => partial[0],
            0 => throw new ScriptException($"No budget matches '{key}'. Budgets: {string.Join(", ", budgets.Select(b => b.Name))}"),
            _ => throw new ScriptException($"'{key}' matches {partial.Count} budgets: {string.Join(", ", partial.Select(b => b.Name))}"),
        };
    }
}
