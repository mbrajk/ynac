using FluentAssertions;
using NSubstitute;
using ynab.Transaction;
using ynac.Scripting;
using static ynac.Tests.Scripting.ScriptingTestData;

namespace ynac.Tests.Scripting;

[TestClass]
public class TransferPlannerTests
{
    private ScriptingTestData _data = null!;
    private TransferPlanner _planner = null!;

    [TestInitialize]
    public void Setup()
    {
        _data = new ScriptingTestData();
        _planner = new TransferPlanner(_data.Lookup(), _data.TransactionQueries, _data.TransactionCommands);
    }

    [TestMethod]
    public async Task PlanAdd_WritesOutflowOnSourceWithTargetTransferPayee()
    {
        var plan = await _planner.PlanAdd(TestBudget, "SI Checking", "401k", new DateOnly(2026, 12, 1), 312_500, "monthly", null,
            TransactionClearedStatus.Cleared);

        plan.Transaction.Should().BeEquivalentTo(new SaveTransaction
        {
            AccountId = _data.Checking.Id,
            Date = new DateOnly(2026, 12, 1),
            Amount = -312_500,
            PayeeId = _data.Vanguard.TransferPayeeId,
            Memo = "monthly",
            Cleared = TransactionClearedStatus.Cleared,
            Approved = true,
        });
        _data.TransactionCommands.ReceivedCalls().Should().BeEmpty();
    }

    [TestMethod]
    public async Task ApplyAdd_PostsThePlannedTransaction()
    {
        var plan = await _planner.PlanAdd(TestBudget, "SI Checking", "SI Savings", new DateOnly(2026, 12, 1), 1_000, null, "Groceries",
            TransactionClearedStatus.Cleared);

        await _planner.ApplyAdd(TestBudget, plan);

        await _data.TransactionCommands.Received(1).CreateTransaction(TestBudget, plan.Transaction);
        plan.Transaction.CategoryId.Should().Be(_data.Groceries.Id);
    }

    [TestMethod]
    [DataRow("SI Checking", "SI Checking", 1000L, "same account")]
    [DataRow("SI Checking", "401k", -1000L, "positive")]
    [DataRow("SI", "401k", 1000L, "matches 2 accounts")]
    public async Task PlanAdd_InvalidInput_Throws(string from, string to, long amount, string message)
    {
        var act = () => _planner.PlanAdd(TestBudget, from, to, new DateOnly(2026, 12, 1), amount, null, null, TransactionClearedStatus.Cleared);

        await act.Should().ThrowAsync<ScriptException>().WithMessage($"*{message}*");
    }

    [TestMethod]
    public async Task PlanAdd_CategoryFromTrackingAccount_Throws()
    {
        var act = () => _planner.PlanAdd(TestBudget, "401k", "SI Checking", new DateOnly(2026, 12, 1), 1_000, null, "Groceries",
            TransactionClearedStatus.Cleared);

        await act.Should().ThrowAsync<ScriptException>().WithMessage("*tracking*");
    }

    [TestMethod]
    public async Task PlanMove_RepointsCounterpartToNewTargetTransferPayee()
    {
        _data.GivenAccountTransactions(_data.Hsa,
            Tx("hsa-side", "2026-11-15", 312_500, transferTransactionId: "checking-side", transferAccountId: _data.Checking.Id),
            Tx("other", "2026-11-15", 312_500));

        var plan = await _planner.PlanMove(TestBudget, "HSA", "401k", new DateOnly(2026, 11, 15), 312_500);
        await _planner.ApplyMove(TestBudget, plan);

        plan.CounterpartAccountName.Should().Be(_data.Checking.Name);
        await _data.TransactionCommands.Received(1).UpdateTransaction(TestBudget, "checking-side",
            Arg.Is<SaveTransaction>(update => update.PayeeId == _data.Vanguard.TransferPayeeId && update.Amount == null && update.AccountId == null));
    }

    [TestMethod]
    public async Task PlanMove_MatchesAmountIgnoringSign()
    {
        _data.GivenAccountTransactions(_data.Hsa,
            Tx("hsa-side", "2026-11-15", -312_500, transferTransactionId: "checking-side", transferAccountId: _data.Checking.Id));

        var plan = await _planner.PlanMove(TestBudget, "HSA", "401k", new DateOnly(2026, 11, 15), 312_500);

        plan.CounterpartTransactionId.Should().Be("checking-side");
    }

    [TestMethod]
    public async Task PlanMove_NoMatchingTransfer_Throws()
    {
        _data.GivenAccountTransactions(_data.Hsa, Tx("x", "2026-11-16", 312_500, transferTransactionId: "y"));

        var act = () => _planner.PlanMove(TestBudget, "HSA", "401k", new DateOnly(2026, 11, 15), 312_500);

        await act.Should().ThrowAsync<ScriptException>().WithMessage("*found 0*");
    }

    [TestMethod]
    public async Task PlanMove_CounterpartAlreadyInTarget_Throws()
    {
        _data.GivenAccountTransactions(_data.Hsa,
            Tx("hsa-side", "2026-11-15", 312_500, transferTransactionId: "vu-side", transferAccountId: _data.Vanguard.Id));

        var act = () => _planner.PlanMove(TestBudget, "HSA", "401k", new DateOnly(2026, 11, 15), 312_500);

        await act.Should().ThrowAsync<ScriptException>().WithMessage("*itself*");
    }
}
