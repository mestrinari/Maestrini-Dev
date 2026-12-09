using System;
using System.Collections.Generic;
using System.IO;
using Maestrini.Setup.Core.Contracts;

namespace Maestrini.Setup.Core.Validation;

public static class InstallPlanValidator
{
    public static IReadOnlyList<string> Validate(InstallPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var errors = new List<string>();

        if (plan.SchemaVersion != 1)
            errors.Add($"SchemaVersion '{plan.SchemaVersion}' não suportada.");

        if (string.IsNullOrWhiteSpace(plan.SessionId))
            errors.Add("SessionId é obrigatório.");

        if (string.IsNullOrWhiteSpace(plan.ProductVersion))
            errors.Add("ProductVersion é obrigatório.");

        ValidateDestination(plan.Destination, errors);

        if (plan.Tasks != null)
        {
            foreach (var task in plan.Tasks)
            {
                if (string.IsNullOrWhiteSpace(task) || !SetupTaskIds.AllAllowed.Contains(task.Trim()))
                    errors.Add($"Tarefa não permitida: '{task}'.");
            }
        }

        return errors;
    }

    public static IReadOnlyList<string> NormalizeTasks(IEnumerable<string>? tasks)
    {
        if (tasks == null)
            return Array.Empty<string>();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var raw in tasks)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrEmpty(trimmed))
                continue;
            if (!SetupTaskIds.AllAllowed.Contains(trimmed))
                throw new ArgumentException($"Tarefa não permitida: '{trimmed}'.", nameof(tasks));
            if (seen.Add(trimmed))
                result.Add(trimmed.ToLowerInvariant());
        }
        return result;
    }

    public static IReadOnlyList<string> BuildInnoArguments(
        InstallPlan plan,
        string logPath,
        string progressFilePath)
    {
        var errors = Validate(plan);
        if (errors.Count > 0)
            throw new ArgumentException(string.Join(" ", errors), nameof(plan));
        if (string.IsNullOrWhiteSpace(logPath))
            throw new ArgumentException("Caminho de log é obrigatório.", nameof(logPath));
        if (string.IsNullOrWhiteSpace(progressFilePath))
            throw new ArgumentException("Caminho de progresso é obrigatório.", nameof(progressFilePath));

        var normalizedDestination = Path.GetFullPath(plan.Destination.Trim());
        var normalizedTasks = NormalizeTasks(plan.Tasks);
        var tasksCsv = string.Join(",", normalizedTasks);

        return
        [
            "/SP-",
            "/VERYSILENT",
            "/SUPPRESSMSGBOXES",
            "/NORESTART",
            "/RESTARTEXITCODE=3010",
            "/ALLUSERS",
            $"/DIR={normalizedDestination}",
            $"/TASKS={tasksCsv}",
            $"/LOG={Path.GetFullPath(logPath)}",
            $"/PROGRESSFILE={Path.GetFullPath(progressFilePath)}",
            "/NOCLOSEAPPLICATIONS",
            "/NORESTARTAPPLICATIONS"
        ];
    }

    private static void ValidateDestination(string? destination, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(destination))
        {
            errors.Add("O diretório de destino é obrigatório.");
            return;
        }

        var trimmed = destination.Trim();
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal))
        {
            errors.Add("Caminhos UNC ou de dispositivo não são permitidos como destino.");
            return;
        }

        if (!Path.IsPathRooted(trimmed))
        {
            errors.Add("O diretório de destino deve ser um caminho absoluto.");
            return;
        }

        string full;
        try
        {
            full = Path.GetFullPath(trimmed).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception ex)
        {
            errors.Add($"Caminho de destino inválido: {ex.Message}");
            return;
        }

        var root = Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("Não é permitido instalar diretamente na raiz do volume.");
            return;
        }

        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrWhiteSpace(windowsDir))
        {
            var normalizedWin = Path.GetFullPath(windowsDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(full, normalizedWin, StringComparison.OrdinalIgnoreCase) ||
                full.StartsWith(normalizedWin + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("Não é permitido instalar dentro do diretório do Windows.");
            }
        }
    }
}

