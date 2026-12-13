using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MaestriniDev.Services.PetAi;

public enum LiveDraftMode
{
    Ticket,
    Task,
    FreeText
}

public sealed record TemplateSlotDefinition(
    string Key,
    string Label,
    bool Required,
    string QuestionPrompt,
    string? DefaultValue = null);

public sealed record DraftPatchOp(
    string Op,
    string? Field = null,
    string? Value = null,
    int? Index = null);

public sealed class LiveDraftSession
{
    public static IReadOnlyList<TemplateSlotDefinition> TicketSlots { get; } =
    [
        new("titulo", "Título", true, "Qual título curto você quer dar para esse chamado?"),
        new("sistema_modulo", "Sistema / Módulo", true, "Em qual sistema ou módulo isso acontece?"),
        new("problema_objetivo", "Problema / Objetivo", true, "Qual é o problema atual ou objetivo principal?"),
        new("comportamento_esperado", "Comportamento Esperado", true, "Qual é o comportamento esperado?"),
        new("passos_reproducao", "Passos / Detalhes", false, "Quais passos reproduzem o problema?"),
        new("urgencia", "Urgência", false, "Qual a urgência ou impacto?", "Média")
    ];

    public static IReadOnlyList<TemplateSlotDefinition> TaskSlots { get; } =
    [
        new("titulo", "Título da Tarefa", true, "Qual é o título da tarefa?"),
        new("passo_1", "Passo 1", true, "Qual é o primeiro passo da tarefa?"),
        new("passo_2", "Passo 2", false, "Qual é o segundo passo?"),
        new("passo_3", "Passo 3", false, "Qual é o terceiro passo?"),
        new("observacoes", "Observações", false, "Alguma observação adicional?")
    ];

    public static IReadOnlyList<TemplateSlotDefinition> TextSlots { get; } =
    [
        new("titulo", "Título (opcional)", false, "Qual título você quer dar para este texto?"),
        new("paragrafo_1", "Parágrafo 1", true, "Dite ou escreva o 1º parágrafo."),
        new("paragrafo_2", "Parágrafo 2", false, "Dite ou escreva o 2º parágrafo."),
        new("paragrafo_3", "Parágrafo 3", false, "Dite ou escreva o 3º parágrafo.")
    ];

    private sealed record Snapshot(
        LiveDraftMode Mode,
        List<TemplateSlotDefinition> ExtraSlots,
        Dictionary<string, string> Fields,
        List<string> Items,
        List<string> Notes,
        bool IsFinalized);

    private readonly Stack<Snapshot> _undoStack = new();
    private readonly Stack<Snapshot> _redoStack = new();
    private readonly List<TemplateSlotDefinition> _extraSlots = new();

    public LiveDraftMode Mode { get; private set; } = LiveDraftMode.Ticket;
    public TriggerFormatRule? ActiveRule { get; private set; }
    public bool IsActive { get; private set; }
    public bool IsFinalized { get; private set; }
    public Dictionary<string, string> Fields { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Items { get; private set; } = new();
    public List<string> Notes { get; private set; } = new();

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;

    public IReadOnlyList<TemplateSlotDefinition> ActiveSlots
    {
        get
        {
            var baseSlots = Mode switch
            {
                LiveDraftMode.Task => TaskSlots,
                LiveDraftMode.FreeText => TextSlots,
                _ => TicketSlots
            };
            return _extraSlots.Count == 0
                ? baseSlots
                : baseSlots.Concat(_extraSlots).ToArray();
        }
    }

    public void StartTicketTemplate() => StartMode(LiveDraftMode.Ticket);
    public void StartTaskTemplate() => StartMode(LiveDraftMode.Task);
    public void StartTextTemplate() => StartMode(LiveDraftMode.FreeText);

    public void StartFromRule(TriggerFormatRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var mode = rule.TargetMode switch
        {
            "Task" => LiveDraftMode.Task,
            "FreeText" => LiveDraftMode.FreeText,
            _ => LiveDraftMode.Ticket
        };

        StartMode(mode);
        ActiveRule = rule;

        if (!string.IsNullOrWhiteSpace(rule.OutputTemplate))
        {
            var existingKeys = new HashSet<string>(ActiveSlots.Select(s => s.Key), StringComparer.OrdinalIgnoreCase);
            foreach (Match match in Regex.Matches(rule.OutputTemplate, @"\{([a-zA-Z0-9_]+)\}"))
            {
                var key = match.Groups[1].Value;
                if (existingKeys.Add(key))
                {
                    var label = FormatSlotLabel(key);
                    _extraSlots.Add(new TemplateSlotDefinition(key, label, false, $"Informe o campo '{label}'."));
                }
            }
        }
    }

    private void StartMode(LiveDraftMode mode)
    {
        Mode = mode;
        ActiveRule = null;
        IsActive = true;
        IsFinalized = false;
        _extraSlots.Clear();
        Fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Items = new List<string>();
        Notes = new List<string>();
        _undoStack.Clear();
        _redoStack.Clear();

        foreach (var slot in ActiveSlots)
        {
            if (!string.IsNullOrWhiteSpace(slot.DefaultValue))
                Fields[slot.Key] = slot.DefaultValue;
        }
    }

    public TemplateSlotDefinition? AddDynamicSlot()
    {
        if (Mode == LiveDraftMode.Ticket)
            return null;

        if (!IsActive)
            StartMode(Mode);

        PushUndoSnapshot();
        _redoStack.Clear();

        var prefix = Mode == LiveDraftMode.Task ? "passo_" : "paragrafo_";
        var existingCount = ActiveSlots.Count(s => s.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        var nextIndex = existingCount + 1;
        var slot = Mode == LiveDraftMode.Task
            ? new TemplateSlotDefinition($"{prefix}{nextIndex}", $"Passo {nextIndex}", false, $"Qual é o passo {nextIndex}?")
            : new TemplateSlotDefinition($"{prefix}{nextIndex}", $"Parágrafo {nextIndex}", false, $"Dite ou escreva o {nextIndex}º parágrafo.");

        _extraSlots.Add(slot);
        return slot;
    }

    public void Reset()
    {
        ActiveRule = null;
        IsActive = false;
        IsFinalized = false;
        _extraSlots.Clear();
        Fields.Clear();
        Items.Clear();
        Notes.Clear();
        _undoStack.Clear();
        _redoStack.Clear();
    }

    public void FinalizeDraft()
    {
        if (!IsActive)
            return;
        PushUndoSnapshot();
        IsFinalized = true;
    }

    public void SetFieldDirect(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(key))
            return;

        if (!IsActive)
            StartMode(Mode);

        PushUndoSnapshot();
        _redoStack.Clear();

        var trimmed = value?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
            Fields.Remove(key.Trim());
        else
            Fields[key.Trim()] = trimmed;
    }

    /// <summary>
    /// Extrai deterministicamente campos de um texto Markdown estruturado (ex.: # Titulo, **Sistema / Modulo:** ...).
    /// Retorna quantos campos foram preenchidos.
    /// </summary>
    public int TryExtractStructuredFields(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return 0;

        var lines = input.Replace("\r\n", "\n").Split('\n');
        var extracted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var extractedItems = new List<string>();
        var freeTextParagraphs = new List<string>();
        var currentFreeParagraph = new List<string>();
        string? currentSectionKey = null;
        var sectionBuffer = new List<string>();
        var nextTaskStep = 1;

        var checklistRegex = new Regex(
            @"^(?:(?<num>\d+)[\.\)]\s*(?:\[\s*[xX]?\s*\]\s*)?|[-*]\s*(?:\[\s*[xX]?\s*\]\s*)?)(?<text>.+)$",
            RegexOptions.Compiled);

        void FlushSection()
        {
            if (currentSectionKey != null && sectionBuffer.Count > 0)
            {
                var body = string.Join("\n", sectionBuffer).Trim();
                if (!string.IsNullOrWhiteSpace(body))
                    extracted[currentSectionKey] = body;
            }
            currentSectionKey = null;
            sectionBuffer.Clear();
        }

        void FlushFreeParagraph()
        {
            if (currentFreeParagraph.Count > 0)
            {
                var para = string.Join(" ", currentFreeParagraph).Trim();
                if (!string.IsNullOrWhiteSpace(para))
                    freeTextParagraphs.Add(para);
                currentFreeParagraph.Clear();
            }
        }

        foreach (var raw in lines)
        {
            var trimmed = raw.Trim();

            if (trimmed.StartsWith("# ", StringComparison.Ordinal))
            {
                FlushSection();
                FlushFreeParagraph();
                var titleVal = trimmed[2..].Trim();
                if (!string.IsNullOrWhiteSpace(titleVal))
                    extracted["titulo"] = titleVal;
                continue;
            }

            if (trimmed.StartsWith("## ", StringComparison.Ordinal))
            {
                FlushSection();
                FlushFreeParagraph();
                var heading = CommandTriggerDetector.NormalizeForMatch(trimmed[3..]);
                currentSectionKey = heading switch
                {
                    var h when h.Contains("problema") || h.Contains("objetivo") => "problema_objetivo",
                    var h when h.Contains("comportamento") || h.Contains("esperado") => "comportamento_esperado",
                    var h when h.Contains("passos") || h.Contains("detalhes") => Mode == LiveDraftMode.Task ? null : "passos_reproducao",
                    var h when h.Contains("observacoes") => "observacoes",
                    _ => null
                };
                continue;
            }

            if (TryMatchInlineField(trimmed, out var inlineKey, out var inlineValue))
            {
                FlushSection();
                FlushFreeParagraph();
                if (!string.IsNullOrWhiteSpace(inlineValue))
                    extracted[inlineKey] = inlineValue;
                continue;
            }

            if (currentSectionKey == null && checklistRegex.Match(trimmed) is { Success: true } listMatch)
            {
                var itemText = listMatch.Groups["text"].Value.Trim();
                if (!string.IsNullOrWhiteSpace(itemText))
                {
                    if (Mode == LiveDraftMode.Task)
                    {
                        var stepNum = listMatch.Groups["num"].Success && int.TryParse(listMatch.Groups["num"].Value, out var parsedNum) && parsedNum > 0
                            ? parsedNum
                            : nextTaskStep;
                        nextTaskStep = Math.Max(nextTaskStep, stepNum + 1);
                        extracted[$"passo_{stepNum}"] = itemText;
                        continue;
                    }

                    if (Mode == LiveDraftMode.Ticket)
                    {
                        extractedItems.Add(itemText);
                        continue;
                    }
                }
            }

            if (currentSectionKey != null)
            {
                if (!string.IsNullOrEmpty(trimmed) || sectionBuffer.Count > 0)
                    sectionBuffer.Add(raw.TrimEnd());
            }
            else if (Mode == LiveDraftMode.FreeText)
            {
                if (string.IsNullOrWhiteSpace(trimmed))
                    FlushFreeParagraph();
                else
                    currentFreeParagraph.Add(trimmed);
            }
        }

        FlushSection();
        FlushFreeParagraph();

        if (Mode == LiveDraftMode.FreeText && freeTextParagraphs.Count > 0)
        {
            for (var p = 0; p < freeTextParagraphs.Count; p++)
                extracted[$"paragrafo_{p + 1}"] = freeTextParagraphs[p];
        }

        if (extracted.Count == 0 && extractedItems.Count == 0)
            return 0;

        if (!IsActive)
            StartMode(Mode);

        PushUndoSnapshot();
        _redoStack.Clear();

        foreach (var (key, val) in extracted)
        {
            if (Mode == LiveDraftMode.Task && key.StartsWith("passo_", StringComparison.OrdinalIgnoreCase) &&
                !ActiveSlots.Any(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase)))
            {
                var numLabel = key["passo_".Length..];
                _extraSlots.Add(new TemplateSlotDefinition(key, $"Passo {numLabel}", false, $"Qual é o passo {numLabel}?"));
            }
            else if (Mode == LiveDraftMode.FreeText && key.StartsWith("paragrafo_", StringComparison.OrdinalIgnoreCase) &&
                !ActiveSlots.Any(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase)))
            {
                var numLabel = key["paragrafo_".Length..];
                _extraSlots.Add(new TemplateSlotDefinition(key, $"Parágrafo {numLabel}", false, $"Dite ou escreva o {numLabel}º parágrafo."));
            }

            Fields[key] = val;
        }

        foreach (var item in extractedItems)
            Items.Add(item);

        return extracted.Count + extractedItems.Count;
    }

    private static bool TryMatchInlineField(string trimmedLine, out string key, out string value)
    {
        key = string.Empty;
        value = string.Empty;

        var clean = trimmedLine.Replace("**", string.Empty).Trim();
        var colonIndex = clean.IndexOf(':');
        if (colonIndex <= 0)
            return false;

        var rawLabel = CommandTriggerDetector.NormalizeForMatch(clean[..colonIndex]);
        var rawValue = clean[(colonIndex + 1)..].Trim();

        key = rawLabel switch
        {
            "titulo" or "titulo da tarefa" => "titulo",
            "sistema modulo" or "sistema" or "modulo" => "sistema_modulo",
            "urgencia" or "prioridade" => "urgencia",
            "problema objetivo" or "problema" or "objetivo" => "problema_objetivo",
            "comportamento esperado" => "comportamento_esperado",
            "passos detalhes" or "passos reproducao" or "passos" => "passos_reproducao",
            "observacoes" => "observacoes",
            _ => string.Empty
        };

        if (string.IsNullOrEmpty(key))
            return false;

        value = rawValue;
        return true;
    }

    public void ApplyPatches(IEnumerable<DraftPatchOp>? ops)
    {
        if (ops == null)
            return;

        var opList = ops.Where(o => !string.IsNullOrWhiteSpace(o.Op)).ToList();
        if (opList.Count == 0)
            return;

        if (!IsActive)
            StartMode(Mode);

        PushUndoSnapshot();
        _redoStack.Clear();

        var allowedFields = new HashSet<string>(ActiveSlots.Select(s => s.Key), StringComparer.OrdinalIgnoreCase);

        foreach (var patch in opList)
        {
            var op = patch.Op.Trim().ToLowerInvariant();
            var value = patch.Value?.Trim() ?? string.Empty;
            var field = patch.Field?.Trim() ?? string.Empty;

            switch (op)
            {
                case "set_field" when !string.IsNullOrEmpty(field) && !string.IsNullOrEmpty(value) && allowedFields.Contains(field):
                    Fields[field] = value;
                    break;

                case "append_field" when !string.IsNullOrEmpty(field) && !string.IsNullOrEmpty(value) && allowedFields.Contains(field):
                    if (Fields.TryGetValue(field, out var existing) && !string.IsNullOrWhiteSpace(existing))
                        Fields[field] = $"{existing}\n{value}";
                    else
                        Fields[field] = value;
                    break;

                case "add_item" when !string.IsNullOrEmpty(value):
                    Items.Add(value);
                    break;

                case "replace_item" when patch.Index is >= 0 && patch.Index < Items.Count && !string.IsNullOrEmpty(value):
                    Items[patch.Index.Value] = value;
                    break;

                case "remove_item":
                    if (patch.Index is >= 0 && patch.Index < Items.Count)
                        Items.RemoveAt(patch.Index.Value);
                    else if (Items.Count > 0 && patch.Index is null)
                        Items.RemoveAt(Items.Count - 1);
                    break;

                case "add_note" when !string.IsNullOrEmpty(value):
                    Notes.Add(value);
                    break;
            }
        }
    }

    public bool Undo()
    {
        if (_undoStack.Count == 0)
            return false;

        _redoStack.Push(CaptureSnapshot());
        RestoreSnapshot(_undoStack.Pop());
        return true;
    }

    public bool Redo()
    {
        if (_redoStack.Count == 0)
            return false;

        _undoStack.Push(CaptureSnapshot());
        RestoreSnapshot(_redoStack.Pop());
        return true;
    }

    public IReadOnlyList<TemplateSlotDefinition> GetMissingRequiredSlots()
    {
        return ActiveSlots
            .Where(s => s.Required && (!Fields.TryGetValue(s.Key, out var val) || string.IsNullOrWhiteSpace(val)))
            .ToArray();
    }

    public (string Title, string[] Steps) BuildTaskProposalData()
    {
        var title = Fields.TryGetValue("titulo", out var t) && !string.IsNullOrWhiteSpace(t)
            ? t.Trim()
            : (Mode == LiveDraftMode.Task ? "Nova Tarefa do Pet" : "Chamado Maestrini Dev");

        var steps = new List<string>();

        if (Mode == LiveDraftMode.Task)
        {
            foreach (var slot in ActiveSlots.Where(s => s.Key.StartsWith("passo_", StringComparison.OrdinalIgnoreCase)))
            {
                if (Fields.TryGetValue(slot.Key, out var val) && !string.IsNullOrWhiteSpace(val))
                    steps.Add(val.Trim());
            }
            if (Fields.TryGetValue("observacoes", out var obs) && !string.IsNullOrWhiteSpace(obs))
                steps.Add($"Observações: {obs.Trim()}");
        }
        else if (Mode == LiveDraftMode.FreeText)
        {
            foreach (var slot in ActiveSlots.Where(s => s.Key.StartsWith("paragrafo_", StringComparison.OrdinalIgnoreCase)))
            {
                if (Fields.TryGetValue(slot.Key, out var val) && !string.IsNullOrWhiteSpace(val))
                    steps.Add(val.Trim());
            }
        }
        else
        {
            foreach (var slot in ActiveSlots.Where(s => s.Key != "titulo"))
            {
                if (Fields.TryGetValue(slot.Key, out var val) && !string.IsNullOrWhiteSpace(val))
                    steps.Add($"{slot.Label}: {val.Trim()}");
            }
        }

        foreach (var item in Items)
            if (!string.IsNullOrWhiteSpace(item))
                steps.Add(item.Trim());

        if (steps.Count == 0)
            steps.Add("Revisar detalhes da solicitação.");

        return (title, steps.ToArray());
    }

    public string ToStateJson()
    {
        var state = new
        {
            mode = Mode.ToString(),
            isActive = IsActive,
            isFinalized = IsFinalized,
            allowedFields = ActiveSlots.Select(s => s.Key).ToArray(),
            fields = Fields,
            items = Items,
            notes = Notes,
            missingRequiredSlots = GetMissingRequiredSlots().Select(s => s.Key).ToArray()
        };
        return JsonSerializer.Serialize(state);
    }

    public string RenderWithTemplate(string? customTemplate)
    {
        if (string.IsNullOrWhiteSpace(customTemplate))
            return RenderMarkdown();

        var rendered = customTemplate;
        var extraFilled = new List<(TemplateSlotDefinition Slot, string Value)>();
        foreach (var slot in ActiveSlots)
        {
            var placeholder = "{" + slot.Key + "}";
            var hasValue = Fields.TryGetValue(slot.Key, out var found) && !string.IsNullOrWhiteSpace(found);
            if (rendered.Contains(placeholder, StringComparison.OrdinalIgnoreCase))
            {
                var val = hasValue ? found! : (slot.DefaultValue ?? "_(não informado)_");
                rendered = rendered.Replace(placeholder, val, StringComparison.OrdinalIgnoreCase);
            }
            else if (hasValue)
            {
                extraFilled.Add((slot, found!));
            }
        }

        var sb = new StringBuilder(rendered.TrimEnd());
        if (extraFilled.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine();
            foreach (var (slot, value) in extraFilled)
            {
                if (Mode == LiveDraftMode.Task && slot.Key.StartsWith("passo_", StringComparison.OrdinalIgnoreCase))
                {
                    var num = slot.Key["passo_".Length..];
                    sb.AppendLine($"{num}. [ ] {value}");
                }
                else if (Mode == LiveDraftMode.FreeText && slot.Key.StartsWith("paragrafo_", StringComparison.OrdinalIgnoreCase))
                {
                    sb.AppendLine(value);
                    sb.AppendLine();
                }
                else
                {
                    sb.AppendLine($"**{slot.Label}:** {value}");
                }
            }
        }
        AppendItemsAndNotes(sb);
        return sb.ToString().TrimEnd();
    }

    private static string FormatSlotLabel(string key)
    {
        var words = key.Replace('_', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(" ", words.Select(w => char.ToUpper(w[0], CultureInfo.CurrentCulture) + w[1..]));
    }

    public string RenderMarkdown()
    {
        if (!IsActive && Fields.Count == 0 && Items.Count == 0 && Notes.Count == 0)
            return "Nenhum rascunho ativo. Escolha Chamado, Tarefa ou Texto, ou diga \"Panda, anota isso...\".";

        var sb = new StringBuilder();
        var title = Fields.TryGetValue("titulo", out var t) && !string.IsNullOrWhiteSpace(t)
            ? t
            : Mode switch
            {
                LiveDraftMode.Task => "Nova Tarefa",
                LiveDraftMode.FreeText => string.Empty,
                _ => "Chamado / Prompt em Construção"
            };

        if (Mode == LiveDraftMode.FreeText)
        {
            if (!string.IsNullOrWhiteSpace(title))
            {
                sb.AppendLine($"# {title}");
                sb.AppendLine();
            }

            var paragraphs = ActiveSlots
                .Where(s => s.Key.StartsWith("paragrafo_", StringComparison.OrdinalIgnoreCase))
                .Select(s => Fields.TryGetValue(s.Key, out var val) ? val?.Trim() : null)
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .ToList();

            if (paragraphs.Count == 0)
                sb.AppendLine("_(nenhum parágrafo ditado ainda)_");
            else
                sb.AppendLine(string.Join("\n\n", paragraphs!));

            AppendItemsAndNotes(sb);
            return sb.ToString().TrimEnd();
        }

        if (Mode == LiveDraftMode.Task)
        {
            sb.AppendLine($"# {title}");
            sb.AppendLine();
            var idx = 1;
            foreach (var slot in ActiveSlots.Where(s => s.Key.StartsWith("passo_", StringComparison.OrdinalIgnoreCase)))
            {
                var hasVal = Fields.TryGetValue(slot.Key, out var val) && !string.IsNullOrWhiteSpace(val);
                if (hasVal || slot.Required)
                    sb.AppendLine($"{idx}. [ ] {(hasVal ? val! : "_(pendente)_")}");
                idx++;
            }
            if (Fields.TryGetValue("observacoes", out var obs) && !string.IsNullOrWhiteSpace(obs))
            {
                sb.AppendLine();
                sb.AppendLine($"**Observações:** {obs}");
            }
            AppendItemsAndNotes(sb);
            return sb.ToString().TrimEnd();
        }

        sb.AppendLine($"# {title}");
        sb.AppendLine();

        foreach (var slot in ActiveSlots)
        {
            if (slot.Key == "titulo")
                continue;

            var hasValue = Fields.TryGetValue(slot.Key, out var val) && !string.IsNullOrWhiteSpace(val);
            var marker = hasValue ? val! : (slot.Required ? "_(pendente)_" : "_(opcional)_");
            sb.AppendLine($"**{slot.Label}:** {marker}");
        }

        AppendItemsAndNotes(sb);

        var missing = GetMissingRequiredSlots();
        sb.AppendLine();
        sb.AppendLine(missing.Count == 0
            ? (IsFinalized ? "> Status: Chamado finalizado." : "> Status: Completo (diga \"finaliza\" ou copie para usar).")
            : $"> Faltam {missing.Count} campo(s) obrigatório(s): {string.Join(", ", missing.Select(m => m.Label))}");

        return sb.ToString().TrimEnd();
    }

    private void AppendItemsAndNotes(StringBuilder sb)
    {
        if (Items.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Itens Adicionais");
            for (var i = 0; i < Items.Count; i++)
                sb.AppendLine($"{i + 1}. {Items[i]}");
        }

        if (Notes.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Observações");
            foreach (var note in Notes)
                sb.AppendLine($"- {note}");
        }
    }

    private void PushUndoSnapshot() => _undoStack.Push(CaptureSnapshot());

    private Snapshot CaptureSnapshot() => new(
        Mode,
        new List<TemplateSlotDefinition>(_extraSlots),
        new Dictionary<string, string>(Fields, StringComparer.OrdinalIgnoreCase),
        new List<string>(Items),
        new List<string>(Notes),
        IsFinalized);

    private void RestoreSnapshot(Snapshot snapshot)
    {
        Mode = snapshot.Mode;
        _extraSlots.Clear();
        _extraSlots.AddRange(snapshot.ExtraSlots);
        Fields = new Dictionary<string, string>(snapshot.Fields, StringComparer.OrdinalIgnoreCase);
        Items = new List<string>(snapshot.Items);
        Notes = new List<string>(snapshot.Notes);
        IsFinalized = snapshot.IsFinalized;
    }
}
