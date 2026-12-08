using System.Text.RegularExpressions;
using FluentAssertions;
using NSubstitute;
using ynab.Transaction;
using ynac.Scripting;
using static ynac.Tests.Scripting.ScriptingTestData;

namespace ynac.Tests.Scripting;

[TestClass]
public class TransactionAdderTests
{
    private static readonly Regex WeekKey = new(@"\bWeek (\d+)\b", RegexOptions.IgnoreCase);

    private ScriptingTestData _data = null!;
    private TransactionAdder _adder = null!;

    [TestInitialize]
    public void Setup()
    {
        _data = new ScriptingTestData();
        _adder = new TransactionAdder(_data.Lookup(), _data.TransactionQueries, _data.TransactionCommands);
    }

    private static TransactionInput Payment(int week, long amount = -484_000) => new()
    {
        Account = "Cash",
        Date = Dates.Today(),
        AmountMilliunits = amount,
        Payee = "Maggie",
        Category = "Baby",
        Memo = $"Maggie Payment sheet - Week {week}",
    };

    [TestMethod]
    public async Task Plan_ResolvesExistingPayeeAndCategoryById()
    {
        var plan = await _adder.Plan(TestBudget, [Payment(14)], new DedupeOptions(null));

        var transaction = plan.Items.Single().Transaction;
        transaction.AccountId.Should().Be(_data.Cash.Id);
        transaction.PayeeId.Should().Be(_data.Maggie.Id);
        transaction.PayeeName.Should().BeNull();
        transaction.CategoryId.Should().Be(_data.Baby.Id);
        transaction.Amount.Should().Be(-484_000);
        transaction.Cleared.Should().Be(TransactionClearedStatus.Cleared);
        transaction.Approved.Should().BeTrue();
        _data.TransactionQueries.ReceivedCalls().Should().BeEmpty("no dedupe was requested");
    }

    [TestMethod]
    public async Task Plan_UnknownPayee_SendsPayeeName()
    {
        var plan = await _adder.Plan(TestBudget, [Payment(1) with { Payee = "New Shop" }], new DedupeOptions(null));

        var item = plan.Items.Single();
        item.NewPayee.Should().BeTrue();
        item.Transaction.PayeeId.Should().BeNull();
        item.Transaction.PayeeName.Should().Be("New Shop");
    }

    [TestMethod]
    public async Task Plan_MemoKeyDedupe_SkipsWeeksAlreadyOnThePayee_AndRepeatsInBatch()
    {
        _data.TransactionQueries.GetPayeeTransactions(TestBudget, _data.Maggie.Id, Arg.Any<DateOnly?>())
            .Returns([Tx("old", "2026-11-27", -500_000, _data.Maggie.Id, memo: "Week 13")]);

        var plan = await _adder.Plan(TestBudget, [Payment(13), Payment(14), Payment(14)], new DedupeOptions(WeekKey));

        plan.Items.Select(item => item.Status).Should().Equal(
            TransactionPlanStatus.Duplicate, TransactionPlanStatus.Add, TransactionPlanStatus.Duplicate);
        plan.ToAdd.Single().Memo.Should().EndWith("Week 14");
        await _data.TransactionQueries.Received(1).GetPayeeTransactions(TestBudget, _data.Maggie.Id, Dates.Today().AddDays(-400));
    }

    [TestMethod]
    public async Task Plan_ImportIdDedupe_ChecksTheAccount()
    {
        _data.GivenAccountTransactions(_data.Cash, Tx("old", "2026-11-27", -1_000, importId: "maggie-w13"));

        var plan = await _adder.Plan(TestBudget,
            [Payment(13) with { ImportId = "maggie-w13" }, Payment(14) with { ImportId = "maggie-w14" }],
            new DedupeOptions(null));

        plan.Items.Select(item => item.Status).Should().Equal(TransactionPlanStatus.Duplicate, TransactionPlanStatus.Add);
    }

    [TestMethod]
    public async Task Plan_CategoryOnTrackingAccount_Throws()
    {
        var act = () => _adder.Plan(TestBudget, [Payment(1) with { Account = "401k" }], new DedupeOptions(null));

        await act.Should().ThrowAsync<ScriptException>().WithMessage("*tracking*");
    }

    [TestMethod]
    public async Task Plan_InvalidRow_FailsWholeBatch()
    {
        var act = () => _adder.Plan(TestBudget, [Payment(1), Payment(2) with { Cleared = "maybe" }], new DedupeOptions(null));

        await act.Should().ThrowAsync<ScriptException>().WithMessage("Transaction 2:*");
        _data.TransactionCommands.ReceivedCalls().Should().BeEmpty();
    }

    [TestMethod]
    public async Task Apply_PostsOnlyNonDuplicatesInOneRequest()
    {
        _data.TransactionQueries.GetPayeeTransactions(TestBudget, _data.Maggie.Id, Arg.Any<DateOnly?>())
            .Returns([Tx("old", "2026-11-27", -500_000, _data.Maggie.Id, memo: "Week 13")]);
        var plan = await _adder.Plan(TestBudget, [Payment(13), Payment(14), Payment(15)], new DedupeOptions(WeekKey));

        var result = await _adder.Apply(TestBudget, plan);

        result.CreatedIds.Should().HaveCount(2);
        await _data.TransactionCommands.Received(1).CreateTransactions(TestBudget,
            Arg.Is<IReadOnlyCollection<SaveTransaction>>(transactions => transactions.Count == 2));
    }

    [TestMethod]
    public void ParseTransactionsJson_SupportsWrapperOutflowAndDefaults()
    {
        var inputs = TransactionAdder.ParseTransactionsJson(
            """{"transactions": [{"date": "2026-12-11", "outflow": 484, "memo": "Week 14"}, {"account": "Checking", "amount": "-1.5", "approved": false}]}""");

        var defaults = new TransactionInput { Account = "Cash", Payee = "Maggie", Date = new DateOnly(2026, 1, 1) };
        var merged = inputs.Select(input => input.WithDefaults(defaults)).ToList();

        merged[0].Should().BeEquivalentTo(new TransactionInput
        {
            Account = "Cash", Date = new DateOnly(2026, 12, 11), AmountMilliunits = -484_000, Payee = "Maggie", Memo = "Week 14",
        });
        merged[1].Account.Should().Be("Checking");
        merged[1].AmountMilliunits.Should().Be(-1_500);
        merged[1].Approved.Should().BeFalse();
        merged[1].Date.Should().Be(new DateOnly(2026, 1, 1));
    }

    [TestMethod]
    public void ParseTransactionsJson_TwoAmounts_Throws()
    {
        var act = () => TransactionAdder.ParseTransactionsJson("""[{"amount": 1, "outflow": 1}]""");

        act.Should().Throw<ScriptException>().WithMessage("*only one*");
    }

    [TestMethod]
    [DataRow(@"\bWeek (\d+)\b", "Maggie Payment sheet - Week 14, Dec 7-11", "14")]
    [DataRow(@"W\d+", "paid W7", "W7")]
    [DataRow(@"\bWeek (\d+)\b", "no marker", null)]
    public void ExtractKey_UsesFirstGroupElseWholeMatch(string pattern, string memo, string? expected)
    {
        TransactionAdder.ExtractKey(new Regex(pattern), memo).Should().Be(expected);
    }
}
