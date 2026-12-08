using ynab.Account;
using ynab.Transaction;
using Budget = ynab.Budget.Budget;
using Transaction = ynab.Transaction.Transaction;

namespace ynac.Scripting;

internal sealed record TransferAddPlan(Account From, Account To, DateOnly Date, long AmountMilliunits, string? Memo, string? CategoryName, SaveTransaction Transaction);

internal sealed record TransferMovePlan(Account From, Account To, Transaction Transfer, string CounterpartTransactionId, string? CounterpartAccountName, Guid NewPayeeId);

/// <summary>
/// Transfers between accounts (replaces add_transfer.py and move_transfer.py).
/// </summary>
internal class TransferPlanner(
    BudgetLookup lookup,
    ITransactionQueryService transactionQueryService,
    ITransactionCommandService transactionCommandService)
{
    /// <summary>
    /// Plans a transfer of <paramref name="amountMilliunits"/> (positive) out of <paramref name="fromKey"/> into
    /// <paramref name="toKey"/>. It is written as one transaction on the source account whose payee is the target
    /// account's transfer payee; YNAB creates the other side.
    /// </summary>
    public async Task<TransferAddPlan> PlanAdd(Budget budget, string fromKey, string toKey, DateOnly date, long amountMilliunits,
        string? memo, string? categoryKey, string cleared, bool approved = true)
    {
        if (amountMilliunits <= 0)
        {
            throw new ScriptException("Transfer amount must be positive (money leaves <from> and arrives in <to>); swap the accounts to reverse it");
        }

        ValidateMemo(memo);
        var from = await lookup.ResolveAccount(budget, fromKey);
        var to = await lookup.ResolveAccount(budget, toKey);
        if (from.Id == to.Id)
        {
            throw new ScriptException($"<from> and <to> are the same account ({from.Name})");
        }

        var transferPayeeId = to.TransferPayeeId ?? throw new ScriptException($"Account {to.Name} has no transfer payee");

        Guid? categoryId = null;
        string? categoryName = null;
        if (!string.IsNullOrWhiteSpace(categoryKey))
        {
            if (!from.OnBudget)
            {
                throw new ScriptException($"A category only applies when <from> is an on-budget account ({from.Name} is tracking)");
            }

            var category = await lookup.ResolveCategory(budget, categoryKey);
            categoryId = category.Id;
            categoryName = category.Name;
        }

        var transaction = new SaveTransaction
        {
            AccountId = from.Id,
            Date = date,
            Amount = -amountMilliunits,
            PayeeId = transferPayeeId,
            CategoryId = categoryId,
            Memo = string.IsNullOrWhiteSpace(memo) ? null : memo,
            Cleared = cleared,
            Approved = approved,
        };

        return new TransferAddPlan(from, to, date, amountMilliunits, transaction.Memo, categoryName, transaction);
    }

    public Task<Transaction?> ApplyAdd(Budget budget, TransferAddPlan plan) =>
        transactionCommandService.CreateTransaction(budget, plan.Transaction);

    /// <summary>
    /// Plans re-pointing an existing transfer that touches <paramref name="fromKey"/> on <paramref name="date"/> for
    /// <paramref name="amountMilliunits"/> (sign ignored) so it touches <paramref name="toKey"/> instead. The transfer's
    /// other side (e.g. the checking account entry) keeps its account; only its payee changes to the new target's
    /// transfer payee, and YNAB moves the mirrored side.
    /// </summary>
    public async Task<TransferMovePlan> PlanMove(Budget budget, string fromKey, string toKey, DateOnly date, long amountMilliunits)
    {
        var from = await lookup.ResolveAccount(budget, fromKey);
        var to = await lookup.ResolveAccount(budget, toKey);
        if (from.Id == to.Id)
        {
            throw new ScriptException($"<from> and <to> are the same account ({from.Name})");
        }

        var newPayeeId = to.TransferPayeeId ?? throw new ScriptException($"Account {to.Name} has no transfer payee");
        var magnitude = Math.Abs(amountMilliunits);

        var transactions = await transactionQueryService.GetAccountTransactions(budget, from.Id, date);
        var hits = transactions
            .Where(transaction => transaction.Date == date
                                  && Math.Abs(Money.ToMilliunits(transaction.Amount)) == magnitude
                                  && !string.IsNullOrEmpty(transaction.TransferTransactionId))
            .ToList();

        if (hits.Count != 1)
        {
            throw new ScriptException($"Expected exactly one transfer of {Money.Format(magnitude)} in {from.Name} on {Dates.ToText(date)}, found {hits.Count}");
        }

        var transfer = hits[0];
        if (transfer.TransferAccountId == to.Id)
        {
            throw new ScriptException($"That transfer's other side is already in {to.Name}; moving it there would transfer the account to itself");
        }

        var accounts = await lookup.GetAccounts(budget);
        var counterpartAccountName = accounts.FirstOrDefault(account => account.Id == transfer.TransferAccountId)?.Name;

        return new TransferMovePlan(from, to, transfer, transfer.TransferTransactionId!, counterpartAccountName, newPayeeId);
    }

    public Task<Transaction?> ApplyMove(Budget budget, TransferMovePlan plan) =>
        transactionCommandService.UpdateTransaction(budget, plan.CounterpartTransactionId, new SaveTransaction { PayeeId = plan.NewPayeeId });

    internal static void ValidateMemo(string? memo)
    {
        if (memo is { Length: > 500 })
        {
            throw new ScriptException($"Memo is {memo.Length} characters; YNAB allows at most 500");
        }
    }
}
