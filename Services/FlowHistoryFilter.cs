using System.Globalization;

namespace MaestriniDev.Services;

internal enum FlowHttpFilter
{
    All,
    InProgress,
    Success,
    Errors,
    Interrupted
}

internal static class FlowHistoryFilter
{
    public static bool IsInProgress(ApiTrafficEntry item) => item.State is "Pendente" or "Recebendo";

    public static ApiTrafficEntry[] Http(IEnumerable<ApiTrafficEntry> entries, string query, FlowHttpFilter filter)
    {
        var terms = Terms(query);
        return entries.Where(item => MatchesState(item, filter) && terms.All(term =>
            Contains(item.Method, term) || Contains(item.Url, term) || Contains(item.StatusLabel, term)
            || Contains(item.Source, term) || Contains(item.State, term))).ToArray();
    }

    public static NetworkConnection[] Connections(IEnumerable<NetworkConnection> entries, string query)
    {
        var terms = Terms(query);
        return entries.Where(item => terms.All(term =>
            Contains(item.Process, term) || Contains(item.Pid.ToString(CultureInfo.InvariantCulture), term)
            || Contains(item.Protocol, term) || Contains(item.Local, term) || Contains(item.Remote, term)
            || Contains(item.State, term))).ToArray();
    }

    private static bool MatchesState(ApiTrafficEntry item, FlowHttpFilter filter) => filter switch
    {
        FlowHttpFilter.InProgress => IsInProgress(item),
        FlowHttpFilter.Success => item.State == "Concluída" && item.Status is >= 200 and < 400,
        FlowHttpFilter.Errors => item.State is "Erro HTTP" or "Falha" or "Timeout",
        FlowHttpFilter.Interrupted => item.State is "Cancelada" or "Captura encerrada",
        _ => true
    };

    private static string[] Terms(string query) =>
        query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static bool Contains(string field, string term) => field.Contains(term, StringComparison.OrdinalIgnoreCase);
}
