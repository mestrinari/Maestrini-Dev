using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Windows.Input;

namespace MaestriniDev.Services;

public sealed class TeclaVirtualInfo
{
    public ushort Codigo { get; init; }
    public string NomeConstante { get; init; } = string.Empty;
    public string Rotulo { get; init; } = string.Empty;
    public string Categoria { get; init; } = string.Empty;

    public string Descricao => $"{Rotulo} ({NomeConstante} · 0x{Codigo:X2})";

    public override string ToString() => Descricao;
}

public sealed class PassoMacroTeclado
{
    public List<ushort> Teclas { get; set; } = new();
    public int AtrasoMs { get; set; } = 35;

    public string Resumo => CatalogoTeclasVirtuais.FormatarCombinacao(Teclas);

    public string ConstantesTexto => string.Join(" + ", Teclas.Select(CatalogoTeclasVirtuais.ObterNomeConstante));

    public PassoMacroTeclado Clonar() => new()
    {
        Teclas = new List<ushort>(Teclas),
        AtrasoMs = AtrasoMs
    };
}

public sealed class MacroTecladoConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string NomeBotao { get; set; } = "Macro";
    public double LarguraBotao { get; set; } = 116;
    public double AlturaBotao { get; set; } = 58;
    public List<PassoMacroTeclado> Passos { get; set; } = new();

    public string DescricaoLista => $"{ObterRotuloBotao()} — {ObterResumoCompleto()}";

    public string ObterRotuloBotao()
    {
        if (!string.IsNullOrWhiteSpace(NomeBotao))
            return NomeBotao.Trim();

        if (Passos.Count == 0)
            return "Configurar";

        if (Passos.Count == 1)
            return Passos[0].Resumo;

        return $"Macro ({Passos.Count})";
    }

    public string ObterResumoCompleto()
    {
        if (Passos.Count == 0)
            return "Nenhuma sequência configurada. Clique em ⚙ para configurar.";

        return string.Join(" → ", Passos.Select(p => p.Resumo));
    }

    public MacroTecladoConfig Clonar() => new()
    {
        Id = Id,
        NomeBotao = NomeBotao,
        LarguraBotao = LarguraBotao,
        AlturaBotao = AlturaBotao,
        Passos = Passos.Select(p => p.Clonar()).ToList()
    };

    private static string ObterCaminhoArquivoPadrao()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MaestriniDev");
        return Path.Combine(dir, "macro-configuravel.json");
    }

    private static string ObterCaminhoRepositorio()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MaestriniDev");
        return Path.Combine(dir, "macros-salvos.json");
    }

    public static List<MacroTecladoConfig> CarregarTodosSalvos()
    {
        try
        {
            var path = ObterCaminhoRepositorio();
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var lista = JsonSerializer.Deserialize<List<MacroTecladoConfig>>(json);
                if (lista is not null)
                {
                    foreach (var item in lista)
                    {
                        if (string.IsNullOrWhiteSpace(item.Id))
                            item.Id = Guid.NewGuid().ToString("N");
                        item.Passos ??= new List<PassoMacroTeclado>();
                    }
                    return lista;
                }
            }
        }
        catch
        {
            // Ignora erro de leitura
        }

        return new List<MacroTecladoConfig>();
    }

    public static void SalvarNoRepositorio(MacroTecladoConfig config)
    {
        try
        {
            var todos = CarregarTodosSalvos();
            var idx = todos.FindIndex(m => string.Equals(m.Id, config.Id, StringComparison.Ordinal));
            var clone = config.Clonar();

            if (idx >= 0)
                todos[idx] = clone;
            else
                todos.Add(clone);

            PersistirRepositorio(todos);
        }
        catch
        {
            // Ignora falha de persistência local
        }
    }

    public static void RemoverDoRepositorio(string id)
    {
        try
        {
            var todos = CarregarTodosSalvos();
            if (todos.RemoveAll(m => string.Equals(m.Id, id, StringComparison.Ordinal)) > 0)
                PersistirRepositorio(todos);
        }
        catch
        {
            // Ignora falha de persistência local
        }
    }

    private static void PersistirRepositorio(List<MacroTecladoConfig> todos)
    {
        var path = ObterCaminhoRepositorio();
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(todos, new JsonSerializerOptions
        {
            WriteIndented = true
        });
        File.WriteAllText(path, json);
    }

    public static MacroTecladoConfig CarregarPadrao()
    {
        try
        {
            var path = ObterCaminhoArquivoPadrao();
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var config = JsonSerializer.Deserialize<MacroTecladoConfig>(json);
                if (config is not null)
                {
                    config.Passos ??= new List<PassoMacroTeclado>();
                    return config;
                }
            }
        }
        catch
        {
            // Ignora erro de leitura e retorna configuração padrão
        }

        return new MacroTecladoConfig
        {
            NomeBotao = "Macro",
            Passos = new List<PassoMacroTeclado>()
        };
    }

    public static void SalvarPadrao(MacroTecladoConfig config)
    {
        try
        {
            var path = ObterCaminhoArquivoPadrao();
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(config, new JsonSerializerOptions
            {
                WriteIndented = true
            });
            File.WriteAllText(path, json);
        }
        catch
        {
            // Ignora falha de persistência local
        }
    }
}

public static class CatalogoTeclasVirtuais
{
    private static readonly Lazy<List<TeclaVirtualInfo>> _todasTeclas = new(CarregarDeTeclasVirtuais);
    private static readonly Lazy<Dictionary<ushort, TeclaVirtualInfo>> _porCodigo = new(ConstruirMapaPorCodigo);

    private static readonly HashSet<ushort> _modificadores = new()
    {
        TeclasVirtuais.TECLA_CTRL,
        TeclasVirtuais.TECLA_CTRL_ESQUERDO,
        TeclasVirtuais.TECLA_CTRL_DIREITO,
        TeclasVirtuais.TECLA_SHIFT,
        TeclasVirtuais.TECLA_SHIFT_ESQUERDO,
        TeclasVirtuais.TECLA_SHIFT_DIREITO,
        TeclasVirtuais.TECLA_ALT,
        TeclasVirtuais.TECLA_ALT_ESQUERDO,
        TeclasVirtuais.TECLA_ALT_DIREITO,
        TeclasVirtuais.TECLA_WINDOWS_ESQUERDO,
        TeclasVirtuais.TECLA_WINDOWS_DIREITO
    };

    private static readonly HashSet<ushort> _teclasEstendidas = new()
    {
        TeclasVirtuais.TECLA_CTRL_DIREITO,
        TeclasVirtuais.TECLA_ALT_DIREITO,
        TeclasVirtuais.TECLA_WINDOWS_ESQUERDO,
        TeclasVirtuais.TECLA_WINDOWS_DIREITO,
        TeclasVirtuais.TECLA_MENU_CONTEXTO,
        TeclasVirtuais.TECLA_INSERT,
        TeclasVirtuais.TECLA_DELETE,
        TeclasVirtuais.TECLA_HOME,
        TeclasVirtuais.TECLA_END,
        TeclasVirtuais.TECLA_PAGE_UP,
        TeclasVirtuais.TECLA_PAGE_DOWN,
        TeclasVirtuais.TECLA_ESQUERDA,
        TeclasVirtuais.TECLA_CIMA,
        TeclasVirtuais.TECLA_DIREITA,
        TeclasVirtuais.TECLA_BAIXO,
        TeclasVirtuais.TECLA_NUM_DIVIDIR,
        TeclasVirtuais.TECLA_PRINT_SCREEN
    };

    public static IReadOnlyList<TeclaVirtualInfo> TodasTeclasTeclado => _todasTeclas.Value;

    public static bool EhModificador(ushort codigo) => _modificadores.Contains(codigo);

    public static bool EhTeclaEstendida(ushort codigo) => _teclasEstendidas.Contains(codigo);

    public static TeclaVirtualInfo? ObterPorCodigo(ushort codigo)
    {
        return _porCodigo.Value.TryGetValue(codigo, out var info) ? info : null;
    }

    public static string FormatarTecla(ushort codigo)
    {
        if (_porCodigo.Value.TryGetValue(codigo, out var info))
            return info.Rotulo;

        return $"0x{codigo:X2}";
    }

    public static string ObterNomeConstante(ushort codigo)
    {
        if (_porCodigo.Value.TryGetValue(codigo, out var info))
            return info.NomeConstante;

        return $"0x{codigo:X2}";
    }

    public static string FormatarCombinacao(IEnumerable<ushort> teclas)
    {
        if (teclas is null)
            return string.Empty;

        return string.Join(" + ", teclas.Select(FormatarTecla));
    }

    public static ushort? ConverterDeWpfKey(Key key)
    {
        if (key == Key.None)
            return null;

        var vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk <= 0 || vk > ushort.MaxValue)
            return null;

        var codigo = (ushort)vk;

        if (_porCodigo.Value.ContainsKey(codigo))
            return codigo;

        return null;
    }

    private static List<TeclaVirtualInfo> CarregarDeTeclasVirtuais()
    {
        var campos = typeof(TeclasVirtuais).GetFields(BindingFlags.Public | BindingFlags.Static);
        var vistos = new HashSet<ushort>();
        var lista = new List<TeclaVirtualInfo>();

        foreach (var campo in campos)
        {
            if (campo.FieldType != typeof(ushort) || !campo.IsLiteral)
                continue;

            var nome = campo.Name;

            // Somente teclas de teclado (ignora mouse e gamepad)
            if (nome.StartsWith("TECLA_MOUSE_", StringComparison.Ordinal) ||
                nome.StartsWith("TECLA_GAMEPAD_", StringComparison.Ordinal))
                continue;

            var codigo = (ushort)campo.GetRawConstantValue()!;
            if (!vistos.Add(codigo))
                continue;

            lista.Add(new TeclaVirtualInfo
            {
                Codigo = codigo,
                NomeConstante = nome,
                Rotulo = CriarRotuloAmigavel(nome, codigo),
                Categoria = ClassificarCategoria(nome, codigo)
            });
        }

        return lista;
    }

    private static Dictionary<ushort, TeclaVirtualInfo> ConstruirMapaPorCodigo()
    {
        var mapa = new Dictionary<ushort, TeclaVirtualInfo>();
        foreach (var item in _todasTeclas.Value)
            mapa[item.Codigo] = item;

        return mapa;
    }

    private static string CriarRotuloAmigavel(string nomeConstante, ushort codigo)
    {
        return codigo switch
        {
            TeclasVirtuais.TECLA_CTRL => "Ctrl",
            TeclasVirtuais.TECLA_CTRL_ESQUERDO => "Ctrl",
            TeclasVirtuais.TECLA_CTRL_DIREITO => "Ctrl Dir",
            TeclasVirtuais.TECLA_SHIFT => "Shift",
            TeclasVirtuais.TECLA_SHIFT_ESQUERDO => "Shift",
            TeclasVirtuais.TECLA_SHIFT_DIREITO => "Shift Dir",
            TeclasVirtuais.TECLA_ALT => "Alt",
            TeclasVirtuais.TECLA_ALT_ESQUERDO => "Alt",
            TeclasVirtuais.TECLA_ALT_DIREITO => "AltGr",
            TeclasVirtuais.TECLA_WINDOWS_ESQUERDO => "Win",
            TeclasVirtuais.TECLA_WINDOWS_DIREITO => "Win Dir",
            TeclasVirtuais.TECLA_ENTER => "Enter",
            TeclasVirtuais.TECLA_ESPACO => "Espaço",
            TeclasVirtuais.TECLA_ESC => "Esc",
            TeclasVirtuais.TECLA_TAB => "Tab",
            TeclasVirtuais.TECLA_BACKSPACE => "Backspace",
            TeclasVirtuais.TECLA_CAPS_LOCK => "CapsLock",
            TeclasVirtuais.TECLA_PAGE_UP => "PageUp",
            TeclasVirtuais.TECLA_PAGE_DOWN => "PageDown",
            TeclasVirtuais.TECLA_PRINT_SCREEN => "PrtSc",
            TeclasVirtuais.TECLA_DELETE => "Del",
            TeclasVirtuais.TECLA_INSERT => "Ins",
            TeclasVirtuais.TECLA_ESQUERDA => "←",
            TeclasVirtuais.TECLA_CIMA => "↑",
            TeclasVirtuais.TECLA_DIREITA => "→",
            TeclasVirtuais.TECLA_BAIXO => "↓",
            TeclasVirtuais.TECLA_PONTO_E_VIRGULA => ";",
            TeclasVirtuais.TECLA_IGUAL => "=",
            TeclasVirtuais.TECLA_VIRGULA => ",",
            TeclasVirtuais.TECLA_HIFEN => "-",
            TeclasVirtuais.TECLA_PONTO => ".",
            TeclasVirtuais.TECLA_BARRA => "/",
            TeclasVirtuais.TECLA_ACENTO_GRAVE => "`",
            TeclasVirtuais.TECLA_COLCHETE_ESQUERDO => "[",
            TeclasVirtuais.TECLA_BARRA_INVERTIDA => "\\",
            TeclasVirtuais.TECLA_COLCHETE_DIREITO => "]",
            TeclasVirtuais.TECLA_ASPAS => "'",
            _ => FormatarNomeConstante(nomeConstante)
        };
    }

    private static string FormatarNomeConstante(string nomeConstante)
    {
        var semPrefixo = nomeConstante.StartsWith("TECLA_", StringComparison.Ordinal)
            ? nomeConstante["TECLA_".Length..]
            : nomeConstante;

        var partes = semPrefixo.Split('_', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(" ", partes.Select(p =>
            p.Length <= 2 ? p : char.ToUpperInvariant(p[0]) + p[1..].ToLowerInvariant()));
    }

    private static string ClassificarCategoria(string nome, ushort codigo)
    {
        if (EhModificador(codigo))
            return "Modificadores";
        if (codigo >= TeclasVirtuais.TECLA_A && codigo <= TeclasVirtuais.TECLA_Z)
            return "Letras";
        if (codigo >= TeclasVirtuais.TECLA_0 && codigo <= TeclasVirtuais.TECLA_9)
            return "Números";
        if (codigo >= TeclasVirtuais.TECLA_F1 && codigo <= TeclasVirtuais.TECLA_F24)
            return "Função";
        if (codigo >= TeclasVirtuais.TECLA_NUM_0 && codigo <= TeclasVirtuais.TECLA_NUM_DIVIDIR)
            return "Numérico";
        if (nome.Contains("VOLUME", StringComparison.Ordinal) ||
            nome.Contains("MIDIA", StringComparison.Ordinal) ||
            nome.Contains("NAVEGADOR", StringComparison.Ordinal))
            return "Mídia/Navegador";
        if (codigo >= TeclasVirtuais.TECLA_PAGE_UP && codigo <= TeclasVirtuais.TECLA_DELETE)
            return "Navegação";

        return "Teclado";
    }
}

