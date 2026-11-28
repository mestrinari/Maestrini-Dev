# Tipografia (Arquitetura DDD em PT-BR)

Nova estrutura independente para classificação sintática (Roslyn) e tipografia personalizável no AvalonEdit, construída seguindo DDD (Domain-Driven Design) sem alterar nem apagar nada do código legado existente.

## Estrutura de camadas

- `Dominio/` — Regras de negócio puras (zero dependência de Roslyn, WPF ou AvalonEdit)
  - `Enumeracoes/` — `ElementoSintaticoCSharp`, `GrupoCategoria`, `RegiaoCodigo`, `OrigemClassificacao`
  - `ObjetosValor/` — `IdentificadorCategoria`, `IntervaloTexto`, `EstiloTipografico`, `TrechoClassificado`, `RegiaoSintatica`, `ElementoEncontrado`
  - `Entidades/` — `DefinicaoCategoria`, `RegraManualTipografia`, `PerfilTipografia` (Raiz de Agregado)
  - `Contratos/` — `IAnalisadorSintatico`, `IClassificadorCodigo`, `IMotorRegrasManuais`, `IRepositorioPerfilTipografia`
- `Aplicacao/` — Orquestração, fábricas e controle assíncrono
  - `Modelos/` — `InstantaneoDocumento`, `ResultadoClassificacao`, `OpcoesCoordenadorTipografia`
  - `Servicos/` — `FabricaPerfilTipografia`, `ServicoClassificacaoTipografia`
  - `Coordenadores/` — `CoordenadorTipografiaDocumento` (debounce, background, cancelamento e versão)
- `Infraestrutura/` — Implementações técnicas
  - `Roslyn/` — `AnalisadorSintaticoRoslyn`, `ClassificadorSintaticoRoslyn`
  - `RegrasManuais/` — `MotorRegrasManuaisRegex` (respeita comentários e strings multilinha do Roslyn)
  - `Persistencia/` — `RepositorioPerfilTipografiaJson` (leitura e escrita atômica em JSON)
- `Apresentacao/` — Adaptadores visuais para WPF / AvalonEdit
  - `AvalonEdit/` — `ConversorEstiloWpf`, `TransformadorTipografiaAvalonEdit`, `IntegradorEditorAvalonEdit`

## Como usar

### 1. Começar tudo do zero

```csharp
var perfil = FabricaPerfilTipografia.CriarDoZero("Meu Perfil");

perfil.AdicionarOuAtualizarCategoria(new DefinicaoCategoria(
    "minhas-classes",
    "Minhas Classes",
    GrupoCategoria.TiposEDeclaracoes,
    new EstiloTipografico(corHex: "#56CCF2", pesoFonte: "SemiBold")));

perfil.MapearElementoRoslyn(ElementoSintaticoCSharp.DeclaracaoClasse, "minhas-classes");
```

### 2. Aproveitar todos os padrões do Roslyn + adicionar itens manuais

```csharp
var perfil = FabricaPerfilTipografia.CriarPadraoRoslynCompleto();

// Personalizar uma categoria existente do Roslyn
perfil.DefinirEstiloPersonalizado(
    "declaracao-classe",
    new EstiloTipografico(corHex: "#56CCF2", pesoFonte: "Bold"));

// Incluir manualmente uma categoria e regra nova no perfil existente
perfil.AdicionarOuAtualizarCategoria(new DefinicaoCategoria(
    "aviso-critico",
    "Avisos Críticos",
    GrupoCategoria.RegraManual,
    new EstiloTipografico(corHex: "#FF5555", pesoFonte: "Bold")));

perfil.AdicionarOuAtualizarRegraManual(new RegraManualTipografia(
    id: "regra-aviso-critico",
    categoriaId: "aviso-critico",
    padraoRegex: @"\b(?:URGENTE|BUG|CRITICO)\b",
    linguagens: ["CS", "C#", ".cs"],
    regiao: RegiaoCodigo.Comentario,
    prioridade: 110,
    ignorarMaiusculas: true));
```

### 3. Persistir em JSON

```csharp
var repositorio = new RepositorioPerfilTipografiaJson();
await repositorio.SalvarAsync(perfil, caminhoJson);
var perfilCarregado = await repositorio.CarregarAsync(caminhoJson);
```

### 4. Conectar ao AvalonEdit quando quiser ativar

```csharp
var integrador = new IntegradorEditorAvalonEdit(
    EditorTextBox,
    () => SelectedLanguage,
    perfil);
```
