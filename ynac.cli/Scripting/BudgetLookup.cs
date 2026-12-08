using System.Text.Json;
using ynab.Account;
using ynab.Category;
using ynab.Payee;
using Budget = ynab.Budget.Budget;

namespace ynac.Scripting;

/// <summary>
/// Name/id resolution for accounts, payees and categories in one budget, fetching each list
/// at most once per run (YNAB allows 200 requests/hour).
/// </summary>
internal class BudgetLookup(
    IAccountQueryService accountQueryService,
    IPayeeQueryService payeeQueryService,
    ICategoryQueryService categoryQueryService)
{
    public const string ManualBalanceAdjustmentPayeeName = "Manual Balance Adjustment";
    public const string ReadyToAssignCategoryName = "Inflow: Ready to Assign";

    private IReadOnlyList<Account>? _accounts;
    private IReadOnlyList<Payee>? _payees;
    private IReadOnlyList<Category>? _categories;
    private readonly Dictionary<string, string> _aliases = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> Aliases => _aliases;

    /// <summary>
    /// Adds account aliases (alias → account id or exact name). Aliases are checked before names.
    /// </summary>
    public void AddAliases(IEnumerable<KeyValuePair<string, string>> aliases)
    {
        foreach (var (alias, target) in aliases)
        {
            _aliases[alias] = target;
        }
    }

    /// <summary>
    /// Loads an alias file: a JSON object of {"alias": "account id or name"}.
    /// </summary>
    public void LoadAliasFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new ScriptException($"Alias file not found: {path}");
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ScriptException($"Alias file {path} must be a JSON object of {{\"alias\": \"account id or name\"}}");
            }

            AddAliases(document.RootElement.EnumerateObject()
                .Where(property => property.Value.ValueKind == JsonValueKind.String)
                .Select(property => new KeyValuePair<string, string>(property.Name, property.Value.GetString()!)));
        }
        catch (JsonException ex)
        {
            throw new ScriptException($"Alias file {path} is not valid JSON: {ex.Message}");
        }
    }

    /// <summary>All non-deleted accounts (open and closed), as returned by YNAB.</summary>
    public async Task<IReadOnlyList<Account>> GetAccounts(Budget budget)
    {
        _accounts ??= (await accountQueryService.GetBudgetAccounts(budget))
            .Where(account => !account.Deleted && account.Id != Guid.Empty)
            .ToList();
        return _accounts;
    }

    /// <summary>
    /// Resolves an account by alias, id, exact name (case-insensitive) or unique name substring.
    /// Name matching only considers open accounts; an id may also point at a closed account.
    /// </summary>
    public async Task<Account> ResolveAccount(Budget budget, string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ScriptException("An account is required");
        }

        var original = key.Trim();
        key = _aliases.TryGetValue(original, out var aliased) ? aliased : original;

        var accounts = await GetAccounts(budget);
        if (Guid.TryParse(key, out var id))
        {
            return accounts.FirstOrDefault(account => account.Id == id)
                   ?? throw new ScriptException($"No account with id {id} in this budget");
        }

        var open = accounts.Where(account => !account.Closed).ToList();
        var exact = open.Where(account => account.Name.Equals(key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count == 1)
        {
            return exact[0];
        }

        var partial = open.Where(account => account.Name.Contains(key, StringComparison.OrdinalIgnoreCase)).ToList();
        return partial.Count switch
        {
            1 => partial[0],
            0 => throw new ScriptException($"No open account matches '{original}'"),
            _ => throw new ScriptException($"'{original}' matches {partial.Count} accounts: {string.Join(", ", partial.Select(a => a.Name))}"),
        };
    }

    public async Task<IReadOnlyList<Payee>> GetPayees(Budget budget)
    {
        _payees ??= (await payeeQueryService.GetBudgetPayees(budget)).ToList();
        return _payees;
    }

    /// <summary>
    /// Finds an existing payee by id or exact (case-insensitive) name. Returns null when there is
    /// none, in which case a write should send payee_name so YNAB creates the payee.
    /// </summary>
    public async Task<Payee?> FindPayee(Budget budget, string key)
    {
        var payees = await GetPayees(budget);
        key = key.Trim();
        if (Guid.TryParse(key, out var id))
        {
            return payees.FirstOrDefault(payee => payee.Id == id)
                   ?? throw new ScriptException($"No payee with id {id} in this budget");
        }

        var exact = payees.Where(payee => payee.Name.Equals(key, StringComparison.OrdinalIgnoreCase)).ToList();
        return exact.Count switch
        {
            0 => null,
            1 => exact[0],
            // YNAB payee names are unique in practice; prefer the exact-case one if there is a tie
            _ => exact.FirstOrDefault(payee => payee.Name == key)
                 ?? throw new ScriptException($"'{key}' matches {exact.Count} payees; use the payee id"),
        };
    }

    /// <summary>
    /// The budget's internal "Manual Balance Adjustment" payee. YNAB rejects that name as payee_name
    /// on writes, so adjustments must reference it by id.
    /// </summary>
    public async Task<Payee> GetManualBalanceAdjustmentPayee(Budget budget)
    {
        var payees = await GetPayees(budget);
        return payees.FirstOrDefault(payee => payee.Name == ManualBalanceAdjustmentPayeeName)
               ?? throw new ScriptException($"The budget has no '{ManualBalanceAdjustmentPayeeName}' payee");
    }

    public async Task<IReadOnlyList<Category>> GetCategories(Budget budget)
    {
        _categories ??= (await categoryQueryService.GetBudgetCategoriesAsync(budget))
            .Where(group => !group.Deleted)
            .SelectMany(group => group.Categories)
            .Where(category => !category.Deleted)
            .ToList();
        return _categories;
    }

    /// <summary>
    /// Resolves a category by id, exact (case-insensitive) name or unique name substring.
    /// </summary>
    public async Task<Category> ResolveCategory(Budget budget, string key)
    {
        var categories = await GetCategories(budget);
        key = key.Trim();
        if (Guid.TryParse(key, out var id))
        {
            return categories.FirstOrDefault(category => category.Id == id)
                   ?? throw new ScriptException($"No category with id {id} in this budget");
        }

        var exact = categories.Where(category => category.Name.Equals(key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count == 1)
        {
            return exact[0];
        }

        var partial = (exact.Count > 1 ? exact : categories.Where(category => category.Name.Contains(key, StringComparison.OrdinalIgnoreCase))).ToList();
        return partial.Count switch
        {
            1 => partial[0],
            0 => throw new ScriptException($"No category matches '{key}'"),
            _ => throw new ScriptException($"'{key}' matches {partial.Count} categories: {string.Join(", ", partial.Select(c => c.Name))}"),
        };
    }

    public Task<Category> GetReadyToAssignCategory(Budget budget) => ResolveExactCategory(budget, ReadyToAssignCategoryName);

    private async Task<Category> ResolveExactCategory(Budget budget, string name)
    {
        var categories = await GetCategories(budget);
        return categories.FirstOrDefault(category => category.Name == name)
               ?? throw new ScriptException($"The budget has no '{name}' category");
    }
}
