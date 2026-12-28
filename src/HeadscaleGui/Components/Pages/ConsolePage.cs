using HeadscaleGui.Headscale;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace HeadscaleGui.Components.Pages;

public abstract class ConsolePage : ComponentBase
{
    [Inject] protected HeadscaleClient Api { get; set; } = default!;
    [Inject] protected AuditJournal Audit { get; set; } = default!;
    [Inject] protected IJSRuntime Js { get; set; } = default!;
    [Inject] protected HeadscaleGui.Auth.WriteGuard Guard { get; set; } = default!;
    protected bool Busy { get; private set; }
    protected string? Error { get; private set; }
    protected string? Notice { get; private set; }

    protected async Task Run(Func<Task> work, string? action = null, string? confirmation = null, bool preserveNotice = false)
    {
        if (Busy)
            return;

        Busy = true;
        Error = null;
        if (!preserveNotice)
            Notice = null;
        try
        {
            if (confirmation is not null && !await Js.InvokeAsync<bool>("confirm", confirmation))
                return;

            await work();
            if (action is not null)
            {
                Notice = action;
                try { await Audit.Record(action, await Guard.ActorAsync()); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Notice += " O registro de auditoria não pôde ser gravado.";
                }
            }
        }
        catch (HeadscaleException exception) { Error = exception.Message; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Error = "Não foi possível acessar o arquivo local.";
        }
        finally
        {
            Busy = false;
        }
    }

    protected static string[] Split(string value) =>
        value.Split([',', ' ', '\n', '\r'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal).ToArray();

    protected static bool Match(string query, params string?[] values) =>
        values.Any(value => value?.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase) == true);

    protected static string Date(DateTimeOffset? value) =>
        value is { Year: > 1970 } ? value.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm") : "—";
}
