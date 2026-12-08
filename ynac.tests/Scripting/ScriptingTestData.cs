using NSubstitute;
using ynab.Account;
using ynab.Category;
using ynab.Payee;
using ynab.Transaction;
using ynac.Scripting;

namespace ynac.Tests.Scripting;

/// <summary>A small fake budget wired into substituted ynab query/command services.</summary>
internal sealed class ScriptingTestData
{
    public static readonly ynab.Budget.Budget TestBudget = new() { Id = Guid.NewGuid(), Name = "Test" };

    public Account Checking { get; } = NewAccount("🏦 SI Checking", onBudget: true, balance: 1_000_000);
    public Account Savings { get; } = NewAccount("🏦 SI Savings", onBudget: true, balance: 500_000);
    public Account Cash { get; } = NewAccount("💵 Cash", onBudget: true, balance: 49_000);
    public Account Vanguard { get; } = NewAccount("📈 401k - VU", onBudget: false, balance: 300_000_000);
    public Account Hsa { get; } = NewAccount("📈🏥 HSA - VU", onBudget: false, balance: 40_000_000);

    public Payee Adjustment { get; } = new() { Id = Guid.NewGuid(), Name = BudgetLookup.ManualBalanceAdjustmentPayeeName };
    public Payee Maggie { get; } = new() { Id = Guid.NewGuid(), Name = "Maggie" };

    public Category ReadyToAssign { get; } = new() { Id = Guid.NewGuid(), Name = BudgetLookup.ReadyToAssignCategoryName };
    public Category Baby { get; } = new() { Id = Guid.NewGuid(), Name = "👶 Baby" };
    public Category Groceries { get; } = new() { Id = Guid.NewGuid(), Name = "Groceries" };

    public IAccountQueryService Accounts { get; } = Substitute.For<IAccountQueryService>();
    public IPayeeQueryService Payees { get; } = Substitute.For<IPayeeQueryService>();
    public ICategoryQueryService Categories { get; } = Substitute.For<ICategoryQueryService>();
    public ITransactionQueryService TransactionQueries { get; } = Substitute.For<ITransactionQueryService>();
    public ITransactionCommandService TransactionCommands { get; } = Substitute.For<ITransactionCommandService>();

    public ScriptingTestData()
    {
        Accounts.GetBudgetAccounts(Arg.Any<ynab.Budget.Budget>()).Returns([Checking, Savings, Cash, Vanguard, Hsa]);
        Payees.GetBudgetPayees(Arg.Any<ynab.Budget.Budget>()).Returns([Adjustment, Maggie]);
        Categories.GetBudgetCategoriesAsync(Arg.Any<ynab.Budget.Budget>()).Returns(
        [
            new CategoryGroup { Name = "Internal Master Category", Categories = [ReadyToAssign] },
            new CategoryGroup { Name = "Everyday", Categories = [Baby, Groceries] },
        ]);
        TransactionQueries.GetAccountTransactions(Arg.Any<ynab.Budget.Budget>(), Arg.Any<Guid>(), Arg.Any<DateOnly?>())
            .Returns(Array.Empty<Transaction>());
        TransactionQueries.GetPayeeTransactions(Arg.Any<ynab.Budget.Budget>(), Arg.Any<Guid>(), Arg.Any<DateOnly?>())
            .Returns(Array.Empty<Transaction>());
        TransactionCommands.CreateTransactions(Arg.Any<ynab.Budget.Budget>(), Arg.Any<IReadOnlyCollection<SaveTransaction>>())
            .Returns(call => new SaveTransactionsResponse
            {
                TransactionIds = call.Arg<IReadOnlyCollection<SaveTransaction>>().Select((_, i) => $"new-{i}").ToList(),
            });
    }

    public BudgetLookup Lookup() => new(Accounts, Payees, Categories);

    public void GivenAccountTransactions(Account account, params Transaction[] transactions) =>
        TransactionQueries.GetAccountTransactions(Arg.Any<ynab.Budget.Budget>(), account.Id, Arg.Any<DateOnly?>())
            .Returns(transactions);

    public static Transaction Tx(string id, string date, long amount, Guid? payeeId = null, string cleared = TransactionClearedStatus.Cleared,
        string? memo = null, string? transferTransactionId = null, Guid? transferAccountId = null, string? importId = null) => new()
    {
        Id = id,
        Date = DateOnly.Parse(date),
        Amount = amount,
        PayeeId = payeeId,
        Cleared = cleared,
        Memo = memo,
        TransferTransactionId = transferTransactionId,
        TransferAccountId = transferAccountId,
        ImportId = importId,
    };

    private static Account NewAccount(string name, bool onBudget, long balance) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Type = onBudget ? "checking" : "otherAsset",
        OnBudget = onBudget,
        Balance = balance,
        TransferPayeeId = Guid.NewGuid(),
    };
}
