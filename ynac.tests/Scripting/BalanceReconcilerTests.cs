using FluentAssertions;
using NSubstitute;
using ynab.Transaction;
using ynac.Scripting;
using static ynac.Tests.Scripting.ScriptingTestData;

namespace ynac.Tests.Scripting;

[TestClass]
public class BalanceReconcilerTests
{
    private ScriptingTestData _data = null!;
    private BalanceReconciler _reconciler = null!;

    [TestInitialize]
    public void Setup()
    {
        _data = new ScriptingTestData();
        _reconciler = new BalanceReconciler(_data.Lookup(), _data.TransactionQueries, _data.TransactionCommands);
    }

    [TestMethod]
    public async Task Plan_AsOfBalance_IsLiveBalanceMinusLaterTransactions()
    {
        // live 300,000.00; 1,000.00 arrived after the day, 50.00 on the day itself
        _data.GivenAccountTransactions(_data.Vanguard,
            Tx("later", "2026-10-05", 1_000_000),
            Tx("same-day", "2026-09-30", 50_000));

        var plan = await _reconciler.Plan(TestBudget, [new BalanceTarget(new DateOnly(2026, 9, 30), "401k", 299_500_000)]);

        var row = plan.Rows.Single();
        row.AsOfMilliunits.Should().Be(299_000_000);
        row.DeltaMilliunits.Should().Be(500_000);
        row.Action.Should().Be(BalanceRowAction.Create);
        await _data.TransactionQueries.Received(1).GetAccountTransactions(TestBudget, _data.Vanguard.Id, new DateOnly(2026, 9, 30));
    }

    [TestMethod]
    public async Task Plan_TrackingAccount_CreatesReconciledAdjustmentWithoutCategory()
    {
        var plan = await _reconciler.Plan(TestBudget, [new BalanceTarget(new DateOnly(2026, 11, 30), "401k - VU", 311_642_870)]);

        var create = plan.Creates.Single();
        create.AccountId.Should().Be(_data.Vanguard.Id);
        create.Amount.Should().Be(11_642_870);
        create.PayeeId.Should().Be(_data.Adjustment.Id);
        create.PayeeName.Should().BeNull("YNAB rejects the internal payee by name");
        create.CategoryId.Should().BeNull();
        create.Cleared.Should().Be(TransactionClearedStatus.Reconciled);
        create.Approved.Should().BeTrue();
        create.Date.Should().Be(new DateOnly(2026, 11, 30));
        plan.Updates.Should().BeEmpty();
    }

    [TestMethod]
    public async Task Plan_OnBudgetAccount_UsesReadyToAssign()
    {
        var plan = await _reconciler.Plan(TestBudget, [new BalanceTarget(new DateOnly(2026, 11, 30), "SI Savings", 450_000)]);

        var create = plan.Creates.Single();
        create.Amount.Should().Be(-50_000);
        create.CategoryId.Should().Be(_data.ReadyToAssign.Id);
    }

    [TestMethod]
    public async Task Plan_ExistingAdjustmentOnSameDay_IsResizedNotDuplicated()
    {
        _data.GivenAccountTransactions(_data.Vanguard,
            Tx("adj-1", "2026-11-30", 2_000_000, _data.Adjustment.Id, TransactionClearedStatus.Reconciled));

        var plan = await _reconciler.Plan(TestBudget, [new BalanceTarget(new DateOnly(2026, 11, 30), "401k", 300_500_000)]);

        plan.Creates.Should().BeEmpty();
        var update = plan.Updates.Single();
        update.Id.Should().Be("adj-1");
        update.Amount.Should().Be(2_500_000);
        update.Cleared.Should().Be(TransactionClearedStatus.Reconciled);
        plan.Rows.Single().Action.Should().Be(BalanceRowAction.Update);
    }

    [TestMethod]
    public async Task Plan_NoDelta_ReconciledAdjustment_IsNoChange()
    {
        _data.GivenAccountTransactions(_data.Vanguard,
            Tx("adj-1", "2026-11-30", 2_000_000, _data.Adjustment.Id, TransactionClearedStatus.Reconciled));

        var plan = await _reconciler.Plan(TestBudget, [new BalanceTarget(new DateOnly(2026, 11, 30), "401k", 300_000_000)]);

        plan.HasChanges.Should().BeFalse();
        plan.Rows.Single().Action.Should().Be(BalanceRowAction.None);
    }

    [TestMethod]
    public async Task Plan_NoDelta_UnreconciledAdjustment_IsMarkedReconciled()
    {
        _data.GivenAccountTransactions(_data.Vanguard,
            Tx("adj-1", "2026-11-30", 2_000_000, _data.Adjustment.Id, TransactionClearedStatus.Cleared));

        var plan = await _reconciler.Plan(TestBudget, [new BalanceTarget(new DateOnly(2026, 11, 30), "401k", 300_000_000)]);

        plan.Updates.Single().Should().BeEquivalentTo(new { Id = "adj-1", Amount = 2_000_000m, Cleared = TransactionClearedStatus.Reconciled });
    }

    [TestMethod]
    public async Task Plan_SeveralDates_AppliedOldestFirst_EarlierAdjustmentsCountTowardLaterDays()
    {
        // live balance 300,000.00, nothing else recorded
        var plan = await _reconciler.Plan(TestBudget,
        [
            new BalanceTarget(new DateOnly(2026, 10, 31), "401k", 305_000_000),
            new BalanceTarget(new DateOnly(2026, 9, 30), "401k", 302_000_000),
        ]);

        plan.Rows.Select(row => row.Date).Should().ContainInOrder(new DateOnly(2026, 9, 30), new DateOnly(2026, 10, 31));
        plan.Rows[0].DeltaMilliunits.Should().Be(2_000_000);
        plan.Rows[1].AsOfMilliunits.Should().Be(302_000_000);
        plan.Rows[1].DeltaMilliunits.Should().Be(3_000_000);
        plan.Creates.Select(create => create.Amount).Should().Equal(2_000_000m, 3_000_000m);
        await _data.TransactionQueries.Received(1).GetAccountTransactions(TestBudget, _data.Vanguard.Id, new DateOnly(2026, 9, 30));
    }

    [TestMethod]
    public async Task Plan_NeverWrites()
    {
        await _reconciler.Plan(TestBudget, [new BalanceTarget(new DateOnly(2026, 11, 30), "401k", 1)]);

        _data.TransactionCommands.ReceivedCalls().Should().BeEmpty();
    }

    [TestMethod]
    public async Task Plan_UnknownAccount_FailsBeforeFetchingTransactions()
    {
        var act = () => _reconciler.Plan(TestBudget, [new BalanceTarget(new DateOnly(2026, 11, 30), "nope", 1)]);

        await act.Should().ThrowAsync<ScriptException>().WithMessage("*nope*");
        _data.TransactionQueries.ReceivedCalls().Should().BeEmpty();
    }

    [TestMethod]
    public async Task Apply_PatchesUpdatesAndPostsCreates()
    {
        _data.GivenAccountTransactions(_data.Vanguard,
            Tx("adj-1", "2026-11-30", 2_000_000, _data.Adjustment.Id, TransactionClearedStatus.Reconciled));
        var plan = await _reconciler.Plan(TestBudget,
        [
            new BalanceTarget(new DateOnly(2026, 11, 30), "401k", 301_000_000),
            new BalanceTarget(new DateOnly(2026, 11, 30), "HSA", 41_000_000),
        ]);

        var result = await _reconciler.Apply(TestBudget, plan);

        result.UpdatedCount.Should().Be(1);
        result.CreatedIds.Should().HaveCount(1);
        await _data.TransactionCommands.Received(1).UpdateTransactions(TestBudget,
            Arg.Is<IReadOnlyCollection<SaveTransaction>>(updates => updates.Single().Id == "adj-1" && updates.Single().Amount == 3_000_000));
        await _data.TransactionCommands.Received(1).CreateTransactions(TestBudget,
            Arg.Is<IReadOnlyCollection<SaveTransaction>>(creates => creates.Single().AccountId == _data.Hsa.Id && creates.Single().Amount == 1_000_000));
    }

    [TestMethod]
    public void ParseBalancesJson_DatedObject()
    {
        var targets = BalanceReconciler.ParseBalancesJson(
            """{"2026-10-31": {"401k": 305000}, "2026-09-30": {"401k": "302,000.50", "hsa": -1.5}}""", new DateOnly(2000, 1, 1));

        targets.Should().BeEquivalentTo(new[]
        {
            new BalanceTarget(new DateOnly(2026, 10, 31), "401k", 305_000_000),
            new BalanceTarget(new DateOnly(2026, 9, 30), "401k", 302_000_500),
            new BalanceTarget(new DateOnly(2026, 9, 30), "hsa", -1_500),
        });
    }

    [TestMethod]
    public void ParseBalancesJson_FlatObject_UsesDefaultDate()
    {
        var targets = BalanceReconciler.ParseBalancesJson("""{"401k-vu": 311642.87}""", new DateOnly(2026, 11, 30));

        targets.Should().Equal(new BalanceTarget(new DateOnly(2026, 11, 30), "401k-vu", 311_642_870));
    }

    [TestMethod]
    [DataRow("[1,2]")]
    [DataRow("{\"bad-date\": {\"a\": 1}}")]
    [DataRow("{\"a\": true}")]
    [DataRow("not json")]
    public void ParseBalancesJson_Invalid_Throws(string json)
    {
        var act = () => BalanceReconciler.ParseBalancesJson(json, new DateOnly(2026, 1, 1));

        act.Should().Throw<ScriptException>();
    }
}
