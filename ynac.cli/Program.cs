using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Spectre.Console.Cli;
using ynac.Commands;
using ynac.Scripting;


namespace ynac;

internal class Program
{
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(BudgetCommand))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(BudgetCommandSettings))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, "Spectre.Console.Cli.ExplainCommand", "Spectre.Console.Cli")]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, "Spectre.Console.Cli.VersionCommand", "Spectre.Console.Cli")]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, "Spectre.Console.Cli.XmlDocCommand", "Spectre.Console.Cli")]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, "Spectre.Console.Cli.OpenCliGeneratorCommand", "Spectre.Console.Cli")]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(EmptyCommandSettings))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(AccountsCommand))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(AccountsSettings))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(BalanceSetCommand))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(BalanceSetSettings))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(TransferAddCommand))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(TransferAddSettings))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(TransferMoveCommand))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(TransferMoveSettings))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(TxAddCommand))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(TxAddSettings))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ScriptSettings))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(WriteScriptSettings))]
    public static async Task Main(string[] args)
    {
        var skipConfigCreation = args.Any(arg => arg.Equals("--debug-skip-config", StringComparison.OrdinalIgnoreCase));
        
        if (!skipConfigCreation)
        {
            await InitConfigFile();
        }

        var app = new CommandApp<BudgetCommand>();
        app.Configure(ConfigureScriptCommands);
        Environment.ExitCode = await app.RunAsync(args);
    }


    /// <summary>
    /// Non-interactive commands for scripts, agents and scheduled tasks. Write commands are dry runs unless
    /// --commit is given. A first argument matching one of these names selects the command; anything else is
    /// the interactive budget view's budget filter.
    /// </summary>
    internal static void ConfigureScriptCommands(IConfigurator config)
    {
        config.SetApplicationName("ynac");
        // reject unknown options instead of ignoring them: a typo such as --dat must not silently fall back to today
        config.UseStrictParsing();

        config.AddCommand<AccountsCommand>("accounts")
            .WithDescription("List account balances (read-only).")
            .WithExample("accounts", "--budget", "Household", "--json");

        config.AddBranch("balance", balance =>
        {
            balance.SetDescription("Account balances.");
            balance.AddCommand<BalanceSetCommand>("set")
                .WithDescription("Set account balances as of a date with reconciled Manual Balance Adjustments (dry run unless --commit).")
                .WithExample("balance", "set", "Vanguard 401k", "311642.87", "--date", "2026-11-30")
                .WithExample("balance", "set", "--file", "balances.json", "--commit");
        });

        config.AddBranch("transfer", transfer =>
        {
            transfer.SetDescription("Transfers between accounts.");
            transfer.AddCommand<TransferAddCommand>("add")
                .WithDescription("Record a transfer from one account to another (dry run unless --commit).")
                .WithExample("transfer", "add", "Checking", "Wealthfront", "500", "--date", "2026-12-01", "--memo", "monthly");
            transfer.AddCommand<TransferMoveCommand>("move")
                .WithDescription("Re-point an existing transfer from one account to another (dry run unless --commit).")
                .WithExample("transfer", "move", "HSA", "IRA", "312.50", "--date", "2026-11-15");
        });

        config.AddBranch("tx", tx =>
        {
            tx.SetDescription("Transactions.");
            tx.AddCommand<TxAddCommand>("add")
                .WithDescription("Add transactions, one from options or many from a JSON file (dry run unless --commit).")
                .WithExample("tx", "add", "--account", "Cash", "--outflow", "484", "--payee", "Maggie", "--category", "Baby", "--memo", "Week 14")
                .WithExample("tx", "add", "--file", "payments.json", "--dedupe-memo", @"Week (\d+)", "--commit");
        });
    }

    private static async Task InitConfigFile()
    {
        if (!File.Exists(Constants.ConfigFilePath))
        {
            await using var configFileStream = File.Create(Constants.ConfigFilePath);
            await using var streamWriter = new StreamWriter(configFileStream);

            var assembly = Assembly.GetExecutingAssembly();
            await using var configTemplateStream = assembly.GetManifestResourceStream(Constants.ConfigFileTemplate);
            if (configTemplateStream == null)
            {
                throw new FileNotFoundException("Embedded resource not found", Constants.ConfigFileTemplate);
            }
            await configTemplateStream.CopyToAsync(configFileStream);
            // stderr so a first run doesn't corrupt --json output on stdout
            Console.Error.WriteLine($"[YNAC] created {Constants.ConfigFilePath}");
        }
    }
}
