using FluentAssertions;
using NSubstitute;
using ynab.Budget;
using ynac.Scripting;
using static ynac.Tests.Scripting.ScriptingTestData;

namespace ynac.Tests.Scripting;

[TestClass]
public class LookupAndMoneyTests
{
    [TestMethod]
    [DataRow("1234.56", 1_234_560L)]
    [DataRow("-12.5", -12_500L)]
    [DataRow("$1,000", 1_000_000L)]
    [DataRow("+0.001", 1L)]
    public void Money_ParsesToMilliunits(string text, long expected)
    {
        Money.ParseToMilliunits(text).Should().Be(expected);
    }

    [TestMethod]
    [DataRow("1.0001")]
    [DataRow("abc")]
    [DataRow("")]
    public void Money_RejectsInvalid(string text)
    {
        var act = () => Money.ParseToMilliunits(text);
        act.Should().Throw<ScriptException>();
    }

    [TestMethod]
    [DataRow(-1_234_560L, "-1,234.56")]
    [DataRow(5L, "0.005")]
    public void Money_Formats(long milliunits, string expected)
    {
        Money.Format(milliunits).Should().Be(expected);
    }

    [TestMethod]
    public async Task ResolveAccount_ByIdExactNameSubstringAndAlias()
    {
        var data = new ScriptingTestData();
        var lookup = data.Lookup();
        lookup.AddAliases([new("401k-vu", data.Vanguard.Id.ToString()), new("cash-alias", "💵 cash")]);

        (await lookup.ResolveAccount(TestBudget, data.Hsa.Id.ToString())).Should().BeSameAs(data.Hsa);
        (await lookup.ResolveAccount(TestBudget, "🏦 si checking")).Should().BeSameAs(data.Checking);
        (await lookup.ResolveAccount(TestBudget, "Savings")).Should().BeSameAs(data.Savings);
        (await lookup.ResolveAccount(TestBudget, "401K-VU")).Should().BeSameAs(data.Vanguard);
        (await lookup.ResolveAccount(TestBudget, "cash-alias")).Should().BeSameAs(data.Cash);

        await data.Accounts.Received(1).GetBudgetAccounts(Arg.Any<Budget>());
    }

    [TestMethod]
    public async Task ResolveAccount_Ambiguous_ListsMatches()
    {
        var lookup = new ScriptingTestData().Lookup();

        var act = () => lookup.ResolveAccount(TestBudget, "VU");

        await act.Should().ThrowAsync<ScriptException>().WithMessage("*matches 2 accounts*401k - VU*HSA - VU*");
    }

    [TestMethod]
    public async Task BudgetResolver_DefaultsToLastUsed_WithoutLookup()
    {
        var budgets = Substitute.For<IBudgetQueryService>();
        var resolver = new BudgetResolver(budgets);

        (await resolver.Resolve(null)).Should().BeSameAs(Budget.LastUsedBudget);
        (await resolver.Resolve("last-used")).Should().BeSameAs(Budget.LastUsedBudget);
        budgets.ReceivedCalls().Should().BeEmpty();
    }

    [TestMethod]
    public async Task BudgetResolver_ByGuid_UsesTheBudgetsName()
    {
        var budgets = Substitute.For<IBudgetQueryService>();
        var home = new Budget { Id = Guid.NewGuid(), Name = "23andme" };
        budgets.GetBudgets().Returns([home]);
        var resolver = new BudgetResolver(budgets);

        (await resolver.Resolve(home.Id.ToString())).Should().BeSameAs(home);
    }

    [TestMethod]
    public async Task BudgetResolver_ByGuid_FallsBackToTheIdWhenNotListed()
    {
        var budgets = Substitute.For<IBudgetQueryService>();
        budgets.GetBudgets().Returns([]);
        var resolver = new BudgetResolver(budgets);
        var id = Guid.NewGuid();

        var budget = await resolver.Resolve(id.ToString());
        budget.BudgetId.Should().Be(id.ToString());
        budget.ToString().Should().Be(id.ToString());
    }

    [TestMethod]
    public async Task BudgetResolver_ByName()
    {
        var budgets = Substitute.For<IBudgetQueryService>();
        var home = new Budget { Id = Guid.NewGuid(), Name = "23andme" };
        var test = new Budget { Id = Guid.NewGuid(), Name = "Test Ynac" };
        budgets.GetBudgets().Returns([home, test]);
        var resolver = new BudgetResolver(budgets);

        (await resolver.Resolve("23AND")).Should().BeSameAs(home);
        var act = () => resolver.Resolve("zzz");
        await act.Should().ThrowAsync<ScriptException>();
    }
}
