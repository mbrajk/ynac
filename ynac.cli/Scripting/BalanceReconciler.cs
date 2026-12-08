using System.Text.Json;
using ynab.Account;
using ynab.Transaction;
using Budget = ynab.Budget.Budget;

namespace ynac.Scripting;

/// <summary>A requested balance: account (alias/id/name) should read <see cref="TargetMilliunits"/> at the end of <see cref="Date"/>.</summary>
internal sealed record BalanceTarget(DateOnly Date, string AccountKey, long TargetMilliunits);

internal enum BalanceRowAction
{
    /// <summary>The account already has the target balance on that day.</summary>
    None,
    /// <summary>A new Manual Balance Adjustment is created.</summary>
    Create,
    /// <summary>The day's existing adjustment is resized (and/or marked reconciled).</summary>
    Update,
}

internal sealed record BalanceRow(
    DateOnly Date,
    Account Account,
    long AsOfMilliunits,
    long TargetMilliunits,
    long DeltaMilliunits,
    BalanceRowAction Action,
    string? ExistingTransactionId,
    long AdjustmentMilliunits);

internal sealed record BalancePlan(
    IReadOnlyList<BalanceRow> Rows,
    IReadOnlyList<SaveTransaction> Creates,
    IReadOnlyList<SaveTransaction> Updates)
{
    public bool HasChanges => Creates.Count > 0 || Updates.Count > 0;
}

internal sealed record BalanceApplyResult(IReadOnlyCollection<string> CreatedIds, int UpdatedCount);

/// <summary>
/// Sets account balances as of a date by booking reconciled "Manual Balance Adjustment" transactions,
/// the same way update_balances.py did:
/// <list type="bullet">
/// <item>The as-of balance is the live balance minus everything dated after the day. YNAB's per-account
/// listing doesn't reach back to the account's start, so it is never summed from the beginning.</item>
/// <item>At most one adjustment per account per day: an existing one is resized instead of adding another.</item>
/// <item>On-budget accounts book the adjustment to "Inflow: Ready to Assign"; tracking accounts have no category.</item>
/// <item>Targets are applied oldest date first, and earlier adjustments in the same run count toward later days.</item>
/// </list>
/// </summary>
internal class BalanceReconciler(
    BudgetLookup lookup,
    ITransactionQueryService transactionQueryService,
    ITransactionCommandService transactionCommandService)
{
    private sealed class LedgerEntry
    {
        public string? Id { get; init; }
        public DateOnly Date { get; init; }
        public long Amount { get; set; }
        public Guid? PayeeId { get; init; }
        public string Cleared { get; set; } = TransactionClearedStatus.Uncleared;
    }

    public async Task<BalancePlan> Plan(Budget budget, IReadOnlyCollection<BalanceTarget> targets)
    {
        if (targets.Count == 0)
        {
            throw new ScriptException("No balances given");
        }

        // resolve every account before fetching anything else so typos fail fast
        var resolved = new List<(BalanceTarget Target, Account Account)>();
        foreach (var target in targets)
        {
            resolved.Add((target, await lookup.ResolveAccount(budget, target.AccountKey)));
        }

        var adjustmentPayee = await lookup.GetManualBalanceAdjustmentPayee(budget);
        Guid? readyToAssignId = resolved.Any(item => item.Account.OnBudget)
            ? (await lookup.GetReadyToAssignCategory(budget)).Id
            : null;

        // one fetch per account, starting at its oldest requested day: that is all the history we need
        var ledgers = new Dictionary<Guid, List<LedgerEntry>>();
        foreach (var group in resolved.GroupBy(item => item.Account.Id))
        {
            var since = group.Min(item => item.Target.Date);
            var transactions = await transactionQueryService.GetAccountTransactions(budget, group.Key, since);
            ledgers[group.Key] = transactions
                .Select(transaction => new LedgerEntry
                {
                    Id = transaction.Id,
                    Date = transaction.Date,
                    Amount = Money.ToMilliunits(transaction.Amount),
                    PayeeId = transaction.PayeeId,
                    Cleared = transaction.Cleared,
                })
                .ToList();
        }

        var rows = new List<BalanceRow>();
        var creates = new List<SaveTransaction>();
        var updates = new Dictionary<string, SaveTransaction>();
        var pending = new Dictionary<Guid, long>(); // milliunits this run adds, counted toward later days

        foreach (var (target, account) in resolved.OrderBy(item => item.Target.Date)) // stable: keeps input order within a day
        {
            var ledger = ledgers[account.Id];
            var after = ledger.Where(entry => entry.Date > target.Date).Sum(entry => entry.Amount);
            var asOf = Money.ToMilliunits(account.Balance) + pending.GetValueOrDefault(account.Id) - after;
            var delta = target.TargetMilliunits - asOf;
            pending[account.Id] = pending.GetValueOrDefault(account.Id) + delta;

            var existing = ledger.FirstOrDefault(entry => entry.Date == target.Date && entry.PayeeId == adjustmentPayee.Id);
            if (existing != null)
            {
                existing.Amount += delta;
                var needsWrite = delta != 0 || existing.Cleared != TransactionClearedStatus.Reconciled;
                if (needsWrite && existing.Id != null)
                {
                    updates[existing.Id] = new SaveTransaction
                    {
                        Id = existing.Id,
                        Amount = existing.Amount,
                        Cleared = TransactionClearedStatus.Reconciled,
                    };
                }
                else if (needsWrite)
                {
                    // an adjustment created earlier in this same run: fold the delta into it
                    var index = creates.FindIndex(create => create.AccountId == account.Id && create.Date == target.Date);
                    creates[index] = CreateAdjustment(account, target.Date, existing.Amount, adjustmentPayee.Id, readyToAssignId);
                }

                existing.Cleared = TransactionClearedStatus.Reconciled;
                rows.Add(new BalanceRow(target.Date, account, asOf, target.TargetMilliunits, delta,
                    needsWrite ? BalanceRowAction.Update : BalanceRowAction.None, existing.Id, existing.Amount));
            }
            else if (delta != 0)
            {
                creates.Add(CreateAdjustment(account, target.Date, delta, adjustmentPayee.Id, readyToAssignId));
                ledger.Add(new LedgerEntry
                {
                    Date = target.Date, Amount = delta, PayeeId = adjustmentPayee.Id, Cleared = TransactionClearedStatus.Reconciled,
                });
                rows.Add(new BalanceRow(target.Date, account, asOf, target.TargetMilliunits, delta, BalanceRowAction.Create, null, delta));
            }
            else
            {
                rows.Add(new BalanceRow(target.Date, account, asOf, target.TargetMilliunits, 0, BalanceRowAction.None, null, 0));
            }
        }

        return new BalancePlan(rows, creates, updates.Values.ToList());
    }

    public async Task<BalanceApplyResult> Apply(Budget budget, BalancePlan plan)
    {
        var updated = 0;
        if (plan.Updates.Count > 0)
        {
            await transactionCommandService.UpdateTransactions(budget, plan.Updates);
            updated = plan.Updates.Count;
        }

        IReadOnlyCollection<string> created = Array.Empty<string>();
        if (plan.Creates.Count > 0)
        {
            var response = await transactionCommandService.CreateTransactions(budget, plan.Creates);
            created = response.TransactionIds;
        }

        return new BalanceApplyResult(created, updated);
    }

    private static SaveTransaction CreateAdjustment(Account account, DateOnly date, long amount, Guid payeeId, Guid? readyToAssignId) => new()
    {
        AccountId = account.Id,
        Date = date,
        Amount = amount,
        PayeeId = payeeId,
        CategoryId = account.OnBudget ? readyToAssignId : null,
        Cleared = TransactionClearedStatus.Reconciled,
        Approved = true,
    };

    /// <summary>
    /// Parses a balances file. Either {"YYYY-MM-DD": {"account": amount, ...}, ...} for several days,
    /// or a flat {"account": amount, ...} dated <paramref name="defaultDate"/>. Amounts are numbers or strings.
    /// </summary>
    public static IReadOnlyList<BalanceTarget> ParseBalancesJson(string json, DateOnly defaultDate)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new ScriptException($"Balances file is not valid JSON: {ex.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new ScriptException("Balances file must be a JSON object");
            }

            var properties = root.EnumerateObject().ToList();
            var targets = new List<BalanceTarget>();
            if (properties.Count > 0 && properties.All(property => property.Value.ValueKind == JsonValueKind.Object))
            {
                foreach (var day in properties)
                {
                    var date = Dates.Parse(day.Name);
                    targets.AddRange(day.Value.EnumerateObject().Select(entry => new BalanceTarget(date, entry.Name, ParseAmount(entry))));
                }
            }
            else
            {
                targets.AddRange(properties.Select(entry => new BalanceTarget(defaultDate, entry.Name, ParseAmount(entry))));
            }

            return targets;
        }
    }

    private static long ParseAmount(JsonProperty entry) => entry.Value.ValueKind switch
    {
        JsonValueKind.Number => Money.ParseToMilliunits(entry.Value.GetRawText()),
        JsonValueKind.String => Money.ParseToMilliunits(entry.Value.GetString()!),
        _ => throw new ScriptException($"Balance for '{entry.Name}' must be a number"),
    };
}
