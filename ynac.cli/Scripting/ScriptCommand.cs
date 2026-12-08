using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console;
using Spectre.Console.Cli;
using ynab;
using ynac.Commands;
using Budget = ynab.Budget.Budget;

namespace ynac.Scripting;

/// <summary>Options shared by every non-interactive command.</summary>
public class ScriptSettings : CommandSettings
{
    [Description("Budget id, name (exact or unique substring) or 'last-used'. Defaults to Ynac:DefaultBudget in config.ini " +
                 "(or env Ynac__DefaultBudget), else YNAB's last-used budget.")]
    [CommandOption("-b|--budget <BUDGET>")]
    public string? Budget { get; init; }

    [Description("YNAB API token for this run only (not persisted). Defaults to env YnabApi__Token, then config.ini.")]
    [CommandOption("--api-token <TOKEN>")]
    public string? ApiToken { get; init; }

    [Description("Print machine-readable JSON to stdout instead of tables. Errors go to stderr.")]
    [CommandOption("--json")]
    [DefaultValue(false)]
    public bool Json { get; init; }

    [Description("JSON file of account aliases: {\"alias\": \"account id or name\"}. Defaults to Ynac:AccountAliases " +
                 "in config.ini (or env Ynac__AccountAliases).")]
    [CommandOption("--aliases <FILE>")]
    public string? AliasesFile { get; init; }

    [CommandOption("--debug-skip-config", IsHidden = true)]
    [DefaultValue(false)]
    public bool DebugSkipConfig { get; init; }
}

/// <summary>Options shared by commands that write to YNAB. Without --commit they only print the plan.</summary>
public class WriteScriptSettings : ScriptSettings
{
    [Description("Actually write to YNAB. Without it the command is a dry run that prints exactly what would change.")]
    [CommandOption("-y|--commit|--yes")]
    [DefaultValue(false)]
    public bool Commit { get; init; }
}

/// <summary>
/// Base class for the non-interactive (scriptable) commands: resolves the token and budget without prompting,
/// builds the service container, and turns every failure into a message on stderr plus exit code 1.
/// </summary>
public abstract class ScriptCommand<TSettings> : AsyncCommand<TSettings> where TSettings : ScriptSettings
{
    protected sealed override async Task<int> ExecuteAsync(CommandContext context, TSettings settings, CancellationToken cancellationToken)
    {
        // UTF-8 so account names with emoji survive pipes and redirection on Windows
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        try
        {
            Validate(settings);

            var configuration = new ConfigurationBuilder()
                .AddIniFile(Constants.ConfigFileName, optional: true)
                .AddEnvironmentVariables()
                .Build();

            var token = !string.IsNullOrWhiteSpace(settings.ApiToken) ? settings.ApiToken : configuration[Constants.YnabApiTokenConfigPath];
            if (string.IsNullOrWhiteSpace(token) || token == Constants.DefaultTokenString)
            {
                throw new ScriptException("No YNAB API token. Set the YnabApi__Token environment variable, put it in config.ini, or pass --api-token.");
            }

            await using var services = YnacConsoleProvider.BuildYnacServices(new YnacConsoleSettings(token, false));

            var lookup = services.GetRequiredService<BudgetLookup>();
            var aliasesFile = settings.AliasesFile ?? configuration[Constants.YnacAccountAliasesConfigPath];
            if (!string.IsNullOrWhiteSpace(aliasesFile))
            {
                lookup.LoadAliasFile(aliasesFile);
            }

            var budgetKey = settings.Budget ?? configuration[Constants.YnacDefaultBudgetConfigPath];
            var budget = await services.GetRequiredService<BudgetResolver>().Resolve(budgetKey);

            return await RunAsync(services, budget, settings);
        }
        catch (ScriptException ex)
        {
            return Fail(ex.Message);
        }
        catch (YnabAuthenticationException ex)
        {
            return Fail($"Authentication failed: {ex.Message}");
        }
        catch (YnabApiException ex)
        {
            return Fail(ex.InnerException is { } inner ? $"{ex.Message} ({inner.Message})" : ex.Message);
        }
    }

    /// <summary>Validates arguments before any API call. Throw <see cref="ScriptException"/> on bad input.</summary>
    protected virtual void Validate(TSettings settings)
    {
    }

    protected abstract Task<int> RunAsync(IServiceProvider services, Budget budget, TSettings settings);

    internal static int Fail(string message)
    {
        Console.Error.WriteLine($"error: {message}");
        return 1;
    }

    internal static void WriteJson<T>(T value, JsonTypeInfo<T> typeInfo) =>
        Console.Out.WriteLine(JsonSerializer.Serialize(value, typeInfo));

    internal static BudgetRef ToRef(Budget budget) => new(budget.BudgetId, budget.ToString());

    /// <summary>Reads a file argument; "-" reads stdin.</summary>
    internal static string ReadInput(string path)
    {
        if (path == "-")
        {
            return Console.In.ReadToEnd();
        }

        if (!File.Exists(path))
        {
            throw new ScriptException($"File not found: {path}");
        }

        return File.ReadAllText(path);
    }

    internal static void WriteDryRunFooter(bool committed)
    {
        if (!committed)
        {
            AnsiConsole.MarkupLine("[yellow]DRY RUN - nothing written. Re-run with --commit to write.[/]");
        }
    }

    internal static string Escape(string? text) => Markup.Escape(text ?? string.Empty);
}
