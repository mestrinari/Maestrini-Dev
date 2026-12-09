using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace MaestriniDev.Services.PetAi;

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

    private sealed record Snapshot(
        Dictionary<string, string> Fields,
        List<string> Items,
        List<string> Notes,
        bool IsFinalized);

    private readonly Stack<Snapshot> _undoStack = new();
    private readonly Stack<Snapshot> _redoStack = new();

    public bool IsActive { get; private set; }
    public bool IsFinalized { get; private set; }
    public Dictionary<string, string> Fields { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Items { get; private set; } = new();
    public List<string> Notes { get; private set; } = new();

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;

    public void StartTicketTemplate()
    {
        IsActive = true;
        IsFinalized = false;
        Fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Items = new List<string>();
        Notes = new List<string>();
        _undoStack.Clear();
        _redoStack.Clear();

        foreach (var slot in TicketSlots)
        {
            if (!string.IsNullOrWhiteSpace(slot.DefaultValue))
                Fields[slot.Key] = slot.DefaultValue;
        }
    }

    public void Reset()
    {
        IsActive = false;
        IsFinalized = false;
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

    public void ApplyPatches(IEnumerable<DraftPatchOp>? ops)
    {
        if (ops == null)
            return;

        var opList = ops.Where(o => !string.IsNullOrWhiteSpace(o.Op)).ToList();
        if (opList.Count == 0)
            return;

        if (!IsActive)
            StartTicketTemplate();

        PushUndoSnapshot();
        _redoStack.Clear();

        foreach (var patch in opList)
        {
            var op = patch.Op.Trim().ToLowerInvariant();
            var value = patch.Value?.Trim() ?? string.Empty;
            var field = patch.Field?.Trim() ?? string.Empty;

            switch (op)
            {
                case "set_field" when !string.IsNullOrEmpty(field) && !string.IsNullOrEmpty(value):
                    Fields[field] = value;
                    break;

                case "append_field" when !string.IsNullOrEmpty(field) && !string.IsNullOrEmpty(value):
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
        return TicketSlots
            .Where(s => s.Required && (!Fields.TryGetValue(s.Key, out var val) || string.IsNullOrWhiteSpace(val)))
            .ToArray();
    }

    public string ToStateJson()
    {
        var state = new
        {
            isActive = IsActive,
            isFinalized = IsFinalized,
            fields = Fields,
            items = Items,
            notes = Notes,
            missingRequiredSlots = GetMissingRequiredSlots().Select(s => s.Key).ToArray()
        };
        return JsonSerializer.Serialize(state);
    }

    public string RenderMarkdown()
    {
        if (!IsActive && Fields.Count == 0 && Items.Count == 0 && Notes.Count == 0)
            return "Nenhum chamado em andamento. Diga \"Panda, anota isso...\" ou clique em Iniciar Chamado.";

        var sb = new StringBuilder();
        var title = Fields.TryGetValue("titulo", out var t) && !string.IsNullOrWhiteSpace(t)
            ? t
            : "Chamado / Prompt em Construção";

        sb.AppendLine($"# {title}");
        sb.AppendLine();

        foreach (var slot in TicketSlots)
        {
            if (slot.Key == "titulo")
                continue;

            var hasValue = Fields.TryGetValue(slot.Key, out var val) && !string.IsNullOrWhiteSpace(val);
            var marker = hasValue ? val! : (slot.Required ? "_(pendente)_" : "_(opcional)_");
            sb.AppendLine($"**{slot.Label}:** {marker}");
        }

        if (Items.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Itens / Requisitos Adicionais");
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

        var missing = GetMissingRequiredSlots();
        sb.AppendLine();
        sb.AppendLine(missing.Count == 0
            ? (IsFinalized ? "> Status: Chamado finalizado." : "> Status: Completo (diga \"finaliza\" ou copie para usar).")
            : $"> Faltam {missing.Count} campo(s) obrigatório(s): {string.Join(", ", missing.Select(m => m.Label))}");

        return sb.ToString().TrimEnd();
    }

    private void PushUndoSnapshot() => _undoStack.Push(CaptureSnapshot());

    private Snapshot CaptureSnapshot() => new(
        new Dictionary<string, string>(Fields, StringComparer.OrdinalIgnoreCase),
        new List<string>(Items),
        new List<string>(Notes),
        IsFinalized);

    private void RestoreSnapshot(Snapshot snapshot)
    {
        Fields = new Dictionary<string, string>(snapshot.Fields, StringComparer.OrdinalIgnoreCase);
        Items = new List<string>(snapshot.Items);
        Notes = new List<string>(snapshot.Notes);
        IsFinalized = snapshot.IsFinalized;
    }
}

